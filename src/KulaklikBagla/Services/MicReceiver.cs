using System;
using System.Collections.Generic;
using System.Linq;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace KulaklikBagla.Services
{
    /// <summary>
    /// iPhone'dan Wi‑Fi ile gelen AirPods mikrofon sesini bilgisayarda bir ses çıkışına çalar.
    /// Bu çıkış VB-CABLE gibi sanal bir kablo olursa, karşı ucu ("CABLE Output")
    /// TikTok LIVE Studio / OBS / Discord'da mikrofon olarak seçilebilir.
    /// </summary>
    public sealed class MicReceiver : IDisposable
    {
        private readonly object _lock = new object();
        private BufferedWaveProvider _buffer;
        private WasapiOut _out;
        private int _sampleRate;
        private DateTime _lastData = DateTime.MinValue;
        private float _gain = 1f;

        /// <summary>Mikrofon sesinin çalınacağı çıkış cihazı. null: otomatik (VB-CABLE).</summary>
        public string OutputDeviceId { get; set; }
        public bool Active { get; private set; }
        public string ActiveDeviceName { get; private set; }
        public string LastError { get; private set; }
        public event Action StateChanged;
        public event Action<float> Level;

        public float Gain { get => _gain; set => _gain = Math.Max(0f, Math.Min(4f, value)); }

        public sealed class OutDevice { public string Id; public string Name; public bool IsVirtualCable; public bool IsDefault; public override string ToString() => Name; }

        public static List<OutDevice> GetOutputs()
        {
            var list = new List<OutDevice>();
            try
            {
                using (var en = new MMDeviceEnumerator())
                {
                    string defId = null;
                    try { defId = en.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia).ID; } catch { }
                    foreach (var d in en.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
                    {
                        var name = d.FriendlyName ?? "";
                        list.Add(new OutDevice { Id = d.ID, Name = name, IsVirtualCable = IsCable(name), IsDefault = d.ID == defId });
                    }
                }
            }
            catch { }
            // "CABLE Input" (2 kanal) "CABLE In 16ch"ten önce gelsin
            return list.OrderByDescending(x => x.IsVirtualCable)
                       .ThenByDescending(x => (x.Name ?? "").IndexOf("CABLE Input", StringComparison.OrdinalIgnoreCase) >= 0)
                       .ThenBy(x => x.Name).ToList();
        }

        public static bool IsCable(string name)
        {
            name = (name ?? "").ToLowerInvariant();
            return name.Contains("cable input") || name.Contains("cable in ") || name.Contains("vb-audio") || name.Contains("voicemeeter input") || name.Contains("virtual cable");
        }

        public static OutDevice FindCable() => GetOutputs().FirstOrDefault(x => x.IsVirtualCable);

        /// <summary>iPhone mikrofon göndermeye başladı.</summary>
        public void Begin(int sampleRate)
        {
            lock (_lock)
            {
                StopInternal();
                LastError = null;
                _sampleRate = sampleRate <= 0 ? 48000 : sampleRate;
                try
                {
                    MMDevice dev = null;
                    using (var en = new MMDeviceEnumerator())
                    {
                        var id = OutputDeviceId ?? FindCable()?.Id;
                        if (id == null)
                        {
                            LastError = "Sanal mikrofon (VB-CABLE) bulunamadı. Mikrofon sesi alınıyor ama bir yere gönderilemiyor.";
                            Active = true; ActiveDeviceName = null;
                            _buffer = NewBuffer();
                            return;
                        }
                        dev = en.GetDevice(id);
                    }
                    // Mikrofon sesi köprünün dinlediği (varsayılan) çıkışa giderse iPhone'a geri döner ve yankı olur
                    try
                    {
                        using (var en2 = new MMDeviceEnumerator())
                            if (en2.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia).ID == dev.ID)
                                LastError = "Seçilen çıkış, bilgisayarın varsayılan hoparlörü. Kendi sesinizi gecikmeli duyarsınız; VB-CABLE kullanın.";
                    }
                    catch { }

                    ActiveDeviceName = dev.FriendlyName;
                    var mix = dev.AudioClient.MixFormat;
                    _buffer = NewBuffer();
                    ISampleProvider sp = new GainProvider(_buffer.ToSampleProvider(), this);
                    if (mix.SampleRate != _sampleRate) sp = new WdlResamplingSampleProvider(sp, mix.SampleRate);
                    sp = new MonoToMulti(sp, Math.Max(1, Math.Min(16, mix.Channels)));
                    _out = new WasapiOut(dev, AudioClientShareMode.Shared, true, 40);
                    _out.Init(sp);
                    _out.Play();
                    Active = true;
                }
                catch (Exception ex)
                {
                    LastError = "Mikrofon çıkışı açılamadı: " + ex.Message;
                    StopInternal();
                    Active = true;
                    _buffer = NewBuffer();
                }
            }
            StateChanged?.Invoke();
        }

        private BufferedWaveProvider NewBuffer() => new BufferedWaveProvider(new WaveFormat(_sampleRate, 16, 1))
        {
            BufferDuration = TimeSpan.FromSeconds(2),
            DiscardOnBufferOverflow = true,
            ReadFully = true
        };

        public void AddSamples(byte[] data, int count)
        {
            var b = _buffer;
            if (b == null || count <= 1) return;
            // Gecikme birikmesin: tampon 0,25 sn'yi geçerse eskisini at
            if (b.BufferedDuration.TotalMilliseconds > 250) b.ClearBuffer();
            b.AddSamples(data, 0, count - (count & 1));
            _lastData = DateTime.Now;

            float peak = 0;
            for (int i = 0; i + 1 < count; i += 2)
            {
                float v = Math.Abs((short)(data[i] | data[i + 1] << 8) / 32768f);
                if (v > peak) peak = v;
            }
            Level?.Invoke(Math.Min(1f, peak * _gain));
        }

        public void End()
        {
            lock (_lock) { StopInternal(); Active = false; ActiveDeviceName = null; }
            Level?.Invoke(0);
            StateChanged?.Invoke();
        }

        private void StopInternal()
        {
            try { _out?.Stop(); } catch { }
            try { _out?.Dispose(); } catch { }
            _out = null;
            _buffer = null;
        }

        public void Dispose() => End();

        private sealed class GainProvider : ISampleProvider
        {
            private readonly ISampleProvider _src; private readonly MicReceiver _owner;
            public GainProvider(ISampleProvider src, MicReceiver owner) { _src = src; _owner = owner; }
            public WaveFormat WaveFormat => _src.WaveFormat;
            public int Read(float[] buffer, int offset, int count)
            {
                int n = _src.Read(buffer, offset, count);
                float g = _owner._gain;
                if (g != 1f) for (int i = 0; i < n; i++) { float v = buffer[offset + i] * g; buffer[offset + i] = v > 1f ? 1f : v < -1f ? -1f : v; }
                return n;
            }
        }

        /// <summary>Tek kanallı sesi cihazın kanal sayısına çoğaltır.</summary>
        private sealed class MonoToMulti : ISampleProvider
        {
            private readonly ISampleProvider _src; private readonly int _ch; private float[] _tmp = new float[0];
            public MonoToMulti(ISampleProvider src, int channels) { _src = src; _ch = channels; WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(src.WaveFormat.SampleRate, channels); }
            public WaveFormat WaveFormat { get; }
            public int Read(float[] buffer, int offset, int count)
            {
                int frames = count / _ch;
                if (_tmp.Length < frames) _tmp = new float[frames];
                int got = _src.Read(_tmp, 0, frames);
                for (int i = 0; i < got; i++)
                    for (int c = 0; c < _ch; c++) buffer[offset + i * _ch + c] = _tmp[i];
                return got * _ch;
            }
        }
    }
}
