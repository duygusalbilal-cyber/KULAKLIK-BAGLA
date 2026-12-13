using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;
using Windows.Devices.Radios;

namespace KulaklikBagla.Services
{
    /// <summary>Bilgisayardaki Bluetooth donanımı, tarama ve eşleştirme işlemleri.</summary>
    public sealed class BluetoothService
    {
        public sealed class RadioInfo
        {
            public bool Exists;
            public bool IsOn;
            public string Name;
            public bool AccessDenied;
        }

        public sealed class BtDevice
        {
            public string Id;
            public string Name;
            public bool IsPaired;
            public bool IsConnected;
            public bool IsApple => Name != null &&
                (Name.IndexOf("AirPods", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 Name.IndexOf("Beats", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 Name.IndexOf("Powerbeats", StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private Radio _radio;

        /// <summary>Bluetooth donanımı var mı, açık mı?</summary>
        public async Task<RadioInfo> GetRadioAsync()
        {
            var info = new RadioInfo();
            try
            {
                var access = await Radio.RequestAccessAsync();
                info.AccessDenied = access != RadioAccessStatus.Allowed;
                var radios = await Radio.GetRadiosAsync();
                _radio = radios.FirstOrDefault(r => r.Kind == RadioKind.Bluetooth);
                if (_radio != null)
                {
                    info.Exists = true;
                    info.IsOn = _radio.State == RadioState.On;
                    info.Name = _radio.Name;
                }
            }
            catch
            {
                // Bazı sürücülerde Radio API hata verebilir; adaptörü ayrıca dene
            }

            if (!info.Exists)
            {
                try
                {
                    var adapter = await BluetoothAdapter.GetDefaultAsync();
                    if (adapter != null)
                    {
                        info.Exists = true;
                        info.IsOn = true;
                        info.Name = "Bluetooth";
                    }
                }
                catch { }
            }
            return info;
        }

        /// <summary>Bluetooth'u açar (Windows izin veriyorsa).</summary>
        public async Task<bool> TurnOnAsync()
        {
            if (_radio == null) await GetRadioAsync();
            if (_radio == null) return false;
            try
            {
                var r = await _radio.SetStateAsync(RadioState.On);
                return r == RadioAccessStatus.Allowed;
            }
            catch { return false; }
        }

        /// <summary>Eşleşmiş Bluetooth cihazlarını listeler.</summary>
        public async Task<List<BtDevice>> GetPairedAsync()
        {
            var list = new List<BtDevice>();
            try
            {
                var selector = BluetoothDevice.GetDeviceSelectorFromPairingState(true);
                var devices = await DeviceInformation.FindAllAsync(selector, new[] { "System.Devices.Aep.IsConnected" });
                foreach (var d in devices)
                {
                    bool connected = false;
                    if (d.Properties.TryGetValue("System.Devices.Aep.IsConnected", out var c) && c is bool b) connected = b;
                    list.Add(new BtDevice { Id = d.Id, Name = string.IsNullOrWhiteSpace(d.Name) ? "(adsız cihaz)" : d.Name, IsPaired = true, IsConnected = connected });
                }
            }
            catch { }
            return list.OrderByDescending(x => x.IsApple).ThenBy(x => x.Name).ToList();
        }

        private DeviceWatcher _watcher;
        public event Action<BtDevice> DeviceFound;
        public event Action<string> DeviceRemoved;
        public event Action ScanCompleted;

        /// <summary>Eşleşmemiş (yeni) Bluetooth cihazlarını aramaya başlar.</summary>
        public void StartScan()
        {
            StopScan();
            var selector = BluetoothDevice.GetDeviceSelectorFromPairingState(false);
            _watcher = DeviceInformation.CreateWatcher(selector, null, DeviceInformationKind.AssociationEndpoint);
            _watcher.Added += (s, d) =>
            {
                if (string.IsNullOrWhiteSpace(d.Name)) return;
                DeviceFound?.Invoke(new BtDevice { Id = d.Id, Name = d.Name, IsPaired = false });
            };
            _watcher.Updated += (s, u) => { };
            _watcher.Removed += (s, u) => DeviceRemoved?.Invoke(u.Id);
            _watcher.EnumerationCompleted += (s, e) => ScanCompleted?.Invoke();
            _watcher.Stopped += (s, e) => { };
            _watcher.Start();
        }

        public void StopScan()
        {
            if (_watcher == null) return;
            try
            {
                if (_watcher.Status == DeviceWatcherStatus.Started || _watcher.Status == DeviceWatcherStatus.EnumerationCompleted)
                    _watcher.Stop();
            }
            catch { }
            _watcher = null;
        }

        /// <summary>Cihazı eşleştirir. Sonuç Türkçe bir açıklama olarak döner.</summary>
        public async Task<(bool ok, string message)> PairAsync(string id)
        {
            try
            {
                var di = await DeviceInformation.CreateFromIdAsync(id);
                if (di.Pairing.IsPaired) return (true, "Bu cihaz zaten eşleşmiş.");
                if (!di.Pairing.CanPair) return (false, "Bu cihaz şu anda eşleştirilemiyor. AirPods kutusunun arkasındaki düğmeye basılı tutup ışık beyaz yanıp sönene kadar bekleyin, sonra tekrar deneyin.");

                var custom = di.Pairing.Custom;
                custom.PairingRequested += (s, a) =>
                {
                    // AirPods PIN istemez; onay gerektiren durumlarda otomatik kabul et
                    if (a.PairingKind == DevicePairingKinds.ProvidePin) a.Accept("0000");
                    else a.Accept();
                };
                var kinds = DevicePairingKinds.ConfirmOnly | DevicePairingKinds.ConfirmPinMatch | DevicePairingKinds.DisplayPin | DevicePairingKinds.ProvidePin;
                var result = await custom.PairAsync(kinds, DevicePairingProtectionLevel.Default);
                switch (result.Status)
                {
                    case DevicePairingResultStatus.Paired:
                    case DevicePairingResultStatus.AlreadyPaired:
                        return (true, "Eşleştirme başarılı! Windows ses sürücülerini birkaç saniye içinde kuracak.");
                    case DevicePairingResultStatus.AuthenticationTimeout:
                    case DevicePairingResultStatus.ConnectionRejected:
                        return (false, "Kulaklık yanıt vermedi. Kutunun kapağını açık tutun, arkadaki düğmeye basılı tutun ve tekrar deneyin.");
                    case DevicePairingResultStatus.NotReadyToPair:
                        return (false, "Kulaklık eşleştirme modunda değil. Kutunun arkasındaki düğmeye ışık beyaz yanıp sönene kadar basılı tutun.");
                    default:
                        return (false, "Eşleştirme tamamlanamadı (" + result.Status + "). Windows Bluetooth ayarlarından da deneyebilirsiniz.");
                }
            }
            catch (Exception ex)
            {
                return (false, "Eşleştirme sırasında hata: " + ex.Message);
            }
        }

        /// <summary>Eşleşmeyi kaldırır (sorunlu bağlantıyı sıfırlamak için).</summary>
        public async Task<(bool ok, string message)> UnpairAsync(string id)
        {
            try
            {
                var di = await DeviceInformation.CreateFromIdAsync(id);
                var r = await di.Pairing.UnpairAsync();
                return r.Status == DeviceUnpairingResultStatus.Unpaired || r.Status == DeviceUnpairingResultStatus.AlreadyUnpaired
                    ? (true, "Eşleşme kaldırıldı. Şimdi 'Bağla' bölümünden yeniden eşleştirebilirsiniz.")
                    : (false, "Eşleşme kaldırılamadı (" + r.Status + ").");
            }
            catch (Exception ex) { return (false, "Hata: " + ex.Message); }
        }

        /// <summary>
        /// Eşleşmiş kulaklığa bağlanmayı tetiklemeye çalışır.
        /// Windows'ta ses cihazlarına doğrudan "bağlan" API'si yoktur; cihazın servislerini
        /// sorgulamak genellikle bağlantıyı başlatır.
        /// </summary>
        public async Task<(bool ok, string message)> TryConnectAsync(string id)
        {
            try
            {
                var dev = await BluetoothDevice.FromIdAsync(id);
                if (dev == null) return (false, "Cihaz bulunamadı.");
                await dev.GetRfcommServicesAsync(BluetoothCacheMode.Uncached);
                await Task.Delay(2500);
                bool connected = dev.ConnectionStatus == BluetoothConnectionStatus.Connected;
                dev.Dispose();
                return connected
                    ? (true, "Bağlandı. Ses çıkışını 'Ses' bölümünden kulaklığa alabilirsiniz.")
                    : (false, "Bağlantı kurulamadı. AirPods'u kutudan çıkarıp kulağınıza takın ve tekrar deneyin; olmazsa Windows Bluetooth ayarlarından 'Bağlan'a basın.");
            }
            catch (Exception ex) { return (false, "Hata: " + ex.Message); }
        }
    }
}
