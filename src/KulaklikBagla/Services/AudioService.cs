using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;

namespace KulaklikBagla.Services
{
    /// <summary>Ses çıkış/giriş cihazlarını listeleme ve varsayılan cihazı değiştirme.</summary>
    public sealed class AudioService
    {
        // PKEY_Device_InstanceId: cihazın Bluetooth (BTHENUM / BTHHFENUM) olup olmadığını anlamak için
        private static readonly PropertyKey PKEY_Device_InstanceId = new PropertyKey(new Guid("78c34fc8-104a-4aca-9ea4-524d52996e57"), 256);

        public sealed class AudioDevice
        {
            public string Id;
            public string Name;
            public bool IsDefault;
            public bool IsDefaultComm;
            public bool IsBluetooth;
            public bool IsHandsFree;   // düşük kaliteli "telefon görüşmesi" modu
            public bool IsInput;
            public int Volume;
        }

        public List<AudioDevice> GetDevices(bool input)
        {
            var list = new List<AudioDevice>();
            using (var en = new MMDeviceEnumerator())
            {
                var flow = input ? DataFlow.Capture : DataFlow.Render;
                string defId = null, commId = null;
                try { defId = en.GetDefaultAudioEndpoint(flow, Role.Multimedia).ID; } catch { }
                try { commId = en.GetDefaultAudioEndpoint(flow, Role.Communications).ID; } catch { }

                foreach (var d in en.EnumerateAudioEndPoints(flow, DeviceState.Active))
                {
                    string name = d.FriendlyName ?? "";
                    string inst = "";
                    try { if (d.Properties.Contains(PKEY_Device_InstanceId)) inst = d.Properties[PKEY_Device_InstanceId].Value as string ?? ""; } catch { }
                    var dev = new AudioDevice
                    {
                        Id = d.ID,
                        Name = name,
                        IsDefault = d.ID == defId,
                        IsDefaultComm = d.ID == commId,
                        IsInput = input,
                        IsBluetooth = inst.IndexOf("BTH", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                      name.IndexOf("AirPods", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                      name.IndexOf("Bluetooth", StringComparison.OrdinalIgnoreCase) >= 0,
                        IsHandsFree = name.IndexOf("Hands-Free", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                      name.IndexOf("Handsfree", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                      name.IndexOf("Eller Serbest", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                      name.IndexOf("Mikrofonlu kulaklık", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                      name.StartsWith("Headset", StringComparison.OrdinalIgnoreCase) ||
                                      inst.IndexOf("BTHHFENUM", StringComparison.OrdinalIgnoreCase) >= 0
                    };
                    try { dev.Volume = (int)Math.Round(d.AudioEndpointVolume.MasterVolumeLevelScalar * 100); } catch { }
                    list.Add(dev);
                    d.Dispose();
                }
            }
            return list.OrderByDescending(x => x.IsBluetooth).ThenBy(x => x.IsHandsFree).ThenBy(x => x.Name).ToList();
        }

        /// <summary>Cihazı varsayılan yapar. communications=true ise görüşme cihazı da olur.</summary>
        public bool SetDefault(string deviceId, bool alsoCommunications)
        {
            try
            {
                var policy = (IPolicyConfig)new CPolicyConfigClient();
                Marshal.ThrowExceptionForHR(policy.SetDefaultEndpoint(deviceId, ERole.eConsole));
                Marshal.ThrowExceptionForHR(policy.SetDefaultEndpoint(deviceId, ERole.eMultimedia));
                if (alsoCommunications) Marshal.ThrowExceptionForHR(policy.SetDefaultEndpoint(deviceId, ERole.eCommunications));
                Marshal.ReleaseComObject(policy);
                return true;
            }
            catch { return false; }
        }

        public void SetVolume(string deviceId, int percent)
        {
            try
            {
                using (var en = new MMDeviceEnumerator())
                using (var d = en.GetDevice(deviceId))
                    d.AudioEndpointVolume.MasterVolumeLevelScalar = Math.Max(0, Math.Min(100, percent)) / 100f;
            }
            catch { }
        }

        /// <summary>AirPods için en uygun (yüksek kaliteli stereo) çıkışı bulur.</summary>
        public AudioDevice FindBestHeadphone(string nameHint = "AirPods")
        {
            var outs = GetDevices(false);
            return outs.FirstOrDefault(d => !d.IsHandsFree && d.Name.IndexOf(nameHint, StringComparison.OrdinalIgnoreCase) >= 0)
                ?? outs.FirstOrDefault(d => d.IsBluetooth && !d.IsHandsFree);
        }

        // ---- Windows'un belgelenmemiş ama yaygın kullanılan PolicyConfig arayüzü ----
        private enum ERole { eConsole = 0, eMultimedia = 1, eCommunications = 2 }

        [ComImport, Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")]
        private class CPolicyConfigClient { }

        [ComImport, Guid("f8679f50-850a-41cf-9c72-430f290290c8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPolicyConfig
        {
            [PreserveSig] int GetMixFormat(string pszDeviceName, IntPtr ppFormat);
            [PreserveSig] int GetDeviceFormat(string pszDeviceName, bool bDefault, IntPtr ppFormat);
            [PreserveSig] int ResetDeviceFormat(string pszDeviceName);
            [PreserveSig] int SetDeviceFormat(string pszDeviceName, IntPtr pEndpointFormat, IntPtr mixFormat);
            [PreserveSig] int GetProcessingPeriod(string pszDeviceName, bool bDefault, IntPtr pmftDefaultPeriod, IntPtr pmftMinimumPeriod);
            [PreserveSig] int SetProcessingPeriod(string pszDeviceName, IntPtr pmftPeriod);
            [PreserveSig] int GetShareMode(string pszDeviceName, IntPtr pMode);
            [PreserveSig] int SetShareMode(string pszDeviceName, IntPtr mode);
            [PreserveSig] int GetPropertyValue(string pszDeviceName, bool bFxStore, IntPtr key, IntPtr pv);
            [PreserveSig] int SetPropertyValue(string pszDeviceName, bool bFxStore, IntPtr key, IntPtr pv);
            [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, ERole role);
            [PreserveSig] int SetEndpointVisibility(string pszDeviceName, bool bVisible);
        }
    }
}
