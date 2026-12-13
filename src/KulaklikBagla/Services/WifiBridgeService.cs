using System;
using System.IO;
using System.Collections.Concurrent;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Extensions.Logging;
using NAudio.Wave;

namespace KulaklikBagla.Services
{
    /// <summary>
    /// Bluetooth'suz bağlantı: bilgisayarın sesini yakalar ve yerel Wi‑Fi ağı üzerinden
    /// iPhone'daki Safari'ye gönderir. iPhone sesi kendisine bağlı AirPods'a iletir.
    /// </summary>
    public sealed class WifiBridgeService
    {
        public const int Port = 8730;
        public const int SecurePort = 8731;   // mikrofon için HTTPS (Safari mikrofonu yalnızca HTTPS'te verir)

        public readonly MicReceiver Mic = new MicReceiver();
        private Guid _micOwner = Guid.Empty;

        private WebApplication _web;
        private WasapiLoopbackCapture _capture;
        private readonly ConcurrentDictionary<Guid, Channel<Packet>> _clients = new ConcurrentDictionary<Guid, Channel<Packet>>();

        private sealed class Packet { public byte[] Data; public bool Text; }
        private int _sampleRate = 48000;
        private int _srcChannels = 2;
        private bool _srcFloat = true;
        private int _srcBits = 32;
        private DateTime _lastAudio = DateTime.MinValue;
        private Timer _silenceTimer;

        public bool Running { get; private set; }
        public string Url { get; private set; }
        /// <summary>Mikrofonlu kullanım için HTTPS adresi (sertifika üretilemezse null).</summary>
        public string SecureUrl { get; private set; }
        public string SecureError { get; private set; }
        public string DeviceName { get; private set; }
        public int ClientCount => _clients.Count;
        public event Action ClientsChanged;
        public event Action<float> Level;   // 0..1 ses seviyesi (gösterge için)

        public async Task<(bool ok, string message)> StartAsync()
        {
            if (Running) return (true, "Zaten çalışıyor.");
            try
            {
                var ip = GetLanIp();
                if (ip == null) return (false, "Bilgisayarın yerel ağ (Wi‑Fi / kablo) adresi bulunamadı. İnternete bağlı olduğunuzdan emin olun.");
                Url = $"http://{ip}:{Port}";

                var builder = WebApplication.CreateBuilder(new WebApplicationOptions { ContentRootPath = AppContext.BaseDirectory });
                builder.Logging.ClearProviders();
                X509Certificate2 cert = null;
                SecureUrl = null; SecureError = null;
                try { cert = CertService.GetServerCertificate(ip); SecureUrl = $"https://{ip}:{SecurePort}"; }
                catch (Exception cex) { SecureError = "Güvenli bağlantı sertifikası oluşturulamadı: " + cex.Message; }
                builder.WebHost.ConfigureKestrel(k =>
                {
                    k.ListenAnyIP(Port);
                    if (cert != null) k.ListenAnyIP(SecurePort, l => { l.Protocols = HttpProtocols.Http1; l.UseHttps(cert); });
                });
                _web = builder.Build();
                _web.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(10) });

                _web.MapGet("/", () => Results.Content(BridgePage.Html, "text/html; charset=utf-8"));
                _web.MapGet("/manifest.json", () => Results.Content(BridgePage.Manifest, "application/manifest+json"));
                _web.MapGet("/sertifika.cer", () => CertService.RootCer == null ? Results.NotFound()
                    : Results.File(CertService.RootCer, "application/x-x509-ca-cert", "KulaklikBagla-Sertifika.cer"));
                _web.Map("/ws", (RequestDelegate)HandleSocket);

                await _web.StartAsync();
                StartCapture();
                Running = true;
                return (true, "Köprü açık.");
            }
            catch (IOException ex) when (ex.Message.IndexOf("address", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                await StopAsync();
                return (false, $"{Port}/{SecurePort} numaralı bağlantı noktası kullanımda. Uygulamanın başka bir kopyası açık olabilir.");
            }
            catch (Exception ex)
            {
                await StopAsync();
                return (false, "Köprü başlatılamadı: " + ex.Message);
            }
        }

        public async Task StopAsync()
        {
            Running = false;
            try { _silenceTimer?.Dispose(); } catch { }
            _silenceTimer = null;
            try { _capture?.StopRecording(); _capture?.Dispose(); } catch { }
            _capture = null;
            _micOwner = Guid.Empty;
            Mic.End();
            foreach (var c in _clients.Values) c.Writer.TryComplete();
            _clients.Clear();
            ClientsChanged?.Invoke();
            if (_web != null)
            {
                try { await _web.StopAsync(); await _web.DisposeAsync(); } catch { }
                _web = null;
            }
        }

        /// <summary>Varsayılan ses çıkışı değişince yakalamayı yeniden başlatır.</summary>
        public void RestartCapture()
        {
            if (!Running) return;
            try { _capture?.StopRecording(); _capture?.Dispose(); } catch { }
            StartCapture();
            var header = Header();
            foreach (var c in _clients.Values) c.Writer.TryWrite(new Packet { Data = header, Text = true });
        }

        private void StartCapture()
        {
            _capture = new WasapiLoopbackCapture();
            var wf = _capture.WaveFormat;
            _sampleRate = wf.SampleRate;
            _srcChannels = wf.Channels;
            _srcBits = wf.BitsPerSample;
            _srcFloat = wf.Encoding == WaveFormatEncoding.IeeeFloat ||
                        (wf.Encoding == WaveFormatEncoding.Extensible && wf.BitsPerSample == 32);
            try { DeviceName = new NAudio.CoreAudioApi.MMDeviceEnumerator().GetDefaultAudioEndpoint(NAudio.CoreAudioApi.DataFlow.Render, NAudio.CoreAudioApi.Role.Multimedia).FriendlyName; } catch { DeviceName = "varsayılan ses çıkışı"; }
            _capture.DataAvailable += OnData;
            _capture.StartRecording();

            // Bilgisayarda ses çalmadığında Windows veri göndermez; bağlantı canlı kalsın diye sessizlik gönder
            _silenceTimer = new Timer(_ =>
            {
                if (!Running || _clients.IsEmpty) return;
                if ((DateTime.Now - _lastAudio).TotalMilliseconds < 200) return;
                Broadcast(new byte[(_sampleRate / 10) * 2 * 2]); // 100 ms sessizlik
            }, null, 200, 100);
        }

        private void OnData(object sender, WaveInEventArgs e)
        {
            if (e.BytesRecorded <= 0) return;
            _lastAudio = DateTime.Now;
            int bytesPerSample = _srcBits / 8;
            int frameBytes = bytesPerSample * _srcChannels;
            int frames = e.BytesRecorded / frameBytes;
            var outBuf = new byte[frames * 4]; // 16 bit, 2 kanal
            float peak = 0;
            for (int i = 0; i < frames; i++)
            {
                int baseIdx = i * frameBytes;
                float l = ReadSample(e.Buffer, baseIdx);
                float r = _srcChannels > 1 ? ReadSample(e.Buffer, baseIdx + bytesPerSample) : l;
                peak = Math.Max(peak, Math.Max(Math.Abs(l), Math.Abs(r)));
                short sl = (short)(Math.Max(-1f, Math.Min(1f, l)) * 32767);
                short sr = (short)(Math.Max(-1f, Math.Min(1f, r)) * 32767);
                outBuf[i * 4] = (byte)sl; outBuf[i * 4 + 1] = (byte)(sl >> 8);
                outBuf[i * 4 + 2] = (byte)sr; outBuf[i * 4 + 3] = (byte)(sr >> 8);
            }
            Level?.Invoke(peak);
            if (!_clients.IsEmpty) Broadcast(outBuf);
        }

        private float ReadSample(byte[] buf, int idx)
        {
            if (_srcFloat && _srcBits == 32) return BitConverter.ToSingle(buf, idx);
            if (_srcBits == 16) return BitConverter.ToInt16(buf, idx) / 32768f;
            if (_srcBits == 24) return ((buf[idx] << 8 | buf[idx + 1] << 16 | buf[idx + 2] << 24) >> 8) / 8388608f;
            if (_srcBits == 32) return BitConverter.ToInt32(buf, idx) / 2147483648f;
            return 0;
        }

        private void Broadcast(byte[] data)
        {
            var p = new Packet { Data = data };
            foreach (var c in _clients.Values) c.Writer.TryWrite(p);
        }

        private byte[] Header() => Encoding.UTF8.GetBytes("{\"sr\":" + _sampleRate + ",\"ch\":2}");

        private async Task HandleSocket(HttpContext ctx)
        {
            if (!ctx.WebSockets.IsWebSocketRequest) { ctx.Response.StatusCode = 400; return; }
            using (var ws = await ctx.WebSockets.AcceptWebSocketAsync())
            {
                var id = Guid.NewGuid();
                // Yavaş bir bağlantıda gecikme birikmesin diye eski paketler atılır
                var ch = Channel.CreateBounded<Packet>(new BoundedChannelOptions(40) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });
                _clients[id] = ch;
                ClientsChanged?.Invoke();
                var ct = ctx.RequestAborted;
                try
                {
                    var header = Header();
                    await ws.SendAsync(new ArraySegment<byte>(header), WebSocketMessageType.Text, true, ct);
                    var reader = Task.Run(async () =>
                    {
                        // iPhone'dan gelen: metin = mikrofon aç/kapa bilgisi, ikili = mikrofon sesi (16 bit, tek kanal)
                        var buf = new byte[64 * 1024];
                        while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
                        {
                            int len = 0;
                            WebSocketReceiveResult r;
                            do
                            {
                                if (len >= buf.Length) Array.Resize(ref buf, buf.Length * 2);
                                r = await ws.ReceiveAsync(new ArraySegment<byte>(buf, len, buf.Length - len), ct);
                                len += r.Count;
                            } while (!r.EndOfMessage && r.MessageType != WebSocketMessageType.Close);
                            if (r.MessageType == WebSocketMessageType.Close) break;
                            if (r.MessageType == WebSocketMessageType.Text) HandleControl(id, Encoding.UTF8.GetString(buf, 0, len));
                            else if (_micOwner == id) Mic.AddSamples(buf, len);
                        }
                    }, ct);

                    while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested && !reader.IsCompleted)
                    {
                        var readTask = ch.Reader.ReadAsync(ct).AsTask();
                        var done = await Task.WhenAny(readTask, reader);
                        if (done == reader) break;
                        var pk = await readTask;
                        await ws.SendAsync(new ArraySegment<byte>(pk.Data), pk.Text ? WebSocketMessageType.Text : WebSocketMessageType.Binary, true, ct);
                    }
                }
                catch { }
                finally
                {
                    _clients.TryRemove(id, out _);
                    if (_micOwner == id) { _micOwner = Guid.Empty; Mic.End(); }
                    ClientsChanged?.Invoke();
                    try { if (ws.State == WebSocketState.Open) await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "", CancellationToken.None); } catch { }
                }
            }
        }

        private void HandleControl(Guid id, string json)
        {
            try
            {
                // Basit biçim: {"mic":1,"sr":48000} veya {"mic":0}
                var m = System.Text.Json.JsonDocument.Parse(json).RootElement;
                if (!m.TryGetProperty("mic", out var micEl)) return;
                if (micEl.GetInt32() == 1)
                {
                    int sr = m.TryGetProperty("sr", out var srEl) ? srEl.GetInt32() : 48000;
                    _micOwner = id;   // son açan iPhone geçerli olur
                    Mic.Begin(sr);
                }
                else if (_micOwner == id)
                {
                    _micOwner = Guid.Empty;
                    Mic.End();
                }
            }
            catch { }
        }

        /// <summary>Bilgisayarın yerel ağdaki IPv4 adresini bulur (sanal adaptörleri atlar).</summary>
        public static string GetLanIp()
        {
            try
            {
                var candidates = NetworkInterface.GetAllNetworkInterfaces()
                    .Where(n => n.OperationalStatus == OperationalStatus.Up &&
                                n.NetworkInterfaceType != NetworkInterfaceType.Loopback &&
                                n.NetworkInterfaceType != NetworkInterfaceType.Tunnel)
                    .Where(n => !(n.Description + n.Name).ToLowerInvariant().Contains("virtual") &&
                                !(n.Description + n.Name).ToLowerInvariant().Contains("vmware") &&
                                !(n.Description + n.Name).ToLowerInvariant().Contains("hyper-v") &&
                                !(n.Description + n.Name).ToLowerInvariant().Contains("vethernet") &&
                                !(n.Description + n.Name).ToLowerInvariant().Contains("vpn"))
                    .Select(n => new { n, p = n.GetIPProperties() })
                    .OrderByDescending(x => x.p.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any)))
                    .ThenByDescending(x => x.n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211);
                foreach (var x in candidates)
                {
                    var ip = x.p.UnicastAddresses.FirstOrDefault(u => u.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(u.Address) && !u.Address.ToString().StartsWith("169.254."));
                    if (ip != null) return ip.Address.ToString();
                }
            }
            catch { }
            return null;
        }
    }
}
