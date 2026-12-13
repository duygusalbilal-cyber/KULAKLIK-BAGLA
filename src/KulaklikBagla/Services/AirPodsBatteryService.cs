using System;
using System.Linq;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Storage.Streams;

namespace KulaklikBagla.Services
{
    /// <summary>
    /// AirPods'un yaydığı Bluetooth LE "yakınlık" sinyalini okuyarak pil seviyelerini çözer.
    /// Apple bu sinyali kulaklıklar kutudan çıkınca veya kapak açılınca yayar.
    /// Pil değerleri %10'luk adımlarla gelir.
    /// </summary>
    public sealed class AirPodsBatteryService
    {
        public sealed class Status
        {
            public string Model = "AirPods";
            public int? Left;      // 0–100, null = bilinmiyor
            public int? Right;
            public int? Case;
            public bool LeftCharging, RightCharging, CaseCharging;
            public short Rssi;
            public DateTime At = DateTime.Now;
        }

        private const ushort AppleCompanyId = 0x004C;
        private BluetoothLEAdvertisementWatcher _watcher;
        public event Action<Status> Updated;
        public bool Running => _watcher != null && _watcher.Status == BluetoothLEAdvertisementWatcherStatus.Started;
        public string LastError { get; private set; }

        public void Start()
        {
            Stop();
            try
            {
                _watcher = new BluetoothLEAdvertisementWatcher { ScanningMode = BluetoothLEScanningMode.Active };
                var filter = new BluetoothLEManufacturerData { CompanyId = AppleCompanyId };
                _watcher.AdvertisementFilter.Advertisement.ManufacturerData.Add(filter);
                _watcher.Received += OnReceived;
                _watcher.Start();
                LastError = null;
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                _watcher = null;
            }
        }

        public void Stop()
        {
            if (_watcher == null) return;
            try { _watcher.Received -= OnReceived; _watcher.Stop(); } catch { }
            _watcher = null;
        }

        private void OnReceived(BluetoothLEAdvertisementWatcher sender, BluetoothLEAdvertisementReceivedEventArgs args)
        {
            // Çok uzaktaki (başkasına ait) AirPods'ları yok say
            if (args.RawSignalStrengthInDBm < -70) return;

            foreach (var md in args.Advertisement.ManufacturerData.Where(m => m.CompanyId == AppleCompanyId))
            {
                var data = new byte[md.Data.Length];
                using (var reader = DataReader.FromBuffer(md.Data)) reader.ReadBytes(data);
                var st = Parse(data);
                if (st == null) continue;
                st.Rssi = args.RawSignalStrengthInDBm;
                Updated?.Invoke(st);
            }
        }

        /// <summary>
        /// Apple "proximity pairing" mesajını çözer (tip 0x07, 25 bayt veri).
        /// Yapı açık kaynak topluluk çalışmalarına (OpenPods, AirPodsDesktop) dayanır.
        /// </summary>
        public static Status Parse(byte[] data)
        {
            if (data == null || data.Length < 9 || data[0] != 0x07) return null;
            int len = data[1];
            if (len < 7 || data.Length < 2 + Math.Min(len, 9)) return null;

            var st = new Status();
            int model = (data[3] << 8) | data[4];
            st.Model = ModelName(model);

            byte statusByte = data[5];
            bool flipped = (statusByte & 0x20) == 0;   // hangi kulaklığın "birincil" olduğu

            int b1 = (data[6] >> 4) & 0x0F;  // birincil
            int b2 = data[6] & 0x0F;         // ikincil
            int caseVal = data[7] & 0x0F;
            int chg = (data[7] >> 4) & 0x0F;

            int leftRaw = flipped ? b1 : b2;
            int rightRaw = flipped ? b2 : b1;

            st.Left = ToPercent(leftRaw);
            st.Right = ToPercent(rightRaw);
            st.Case = ToPercent(caseVal);

            bool c1 = (chg & 0x01) != 0, c2 = (chg & 0x02) != 0;
            st.LeftCharging = flipped ? c2 : c1;
            st.RightCharging = flipped ? c1 : c2;
            st.CaseCharging = (chg & 0x04) != 0;

            // AirPods Max gibi tek parçalı modeller
            if (model == 0x0A20) { st.Right = null; st.Case = null; }
            return st;
        }

        private static int? ToPercent(int v) => v >= 0 && v <= 10 ? v * 10 : (int?)null;

        public static string ModelName(int code)
        {
            switch (code)
            {
                case 0x0220: return "AirPods (1. nesil)";
                case 0x0F20: return "AirPods (2. nesil)";
                case 0x1320: return "AirPods (3. nesil)";
                case 0x1920: return "AirPods 4";
                case 0x1B20: return "AirPods 4 (ANC)";
                case 0x0E20: return "AirPods Pro";
                case 0x1420: return "AirPods Pro (2. nesil)";
                case 0x2420: return "AirPods Pro (2. nesil, USB-C)";
                case 0x0A20: return "AirPods Max";
                case 0x1F20: return "AirPods Max (USB-C)";
                case 0x0B20: return "Powerbeats Pro";
                case 0x0520: return "BeatsX";
                case 0x1020: return "Beats Flex";
                case 0x0620: return "Beats Solo 3";
                case 0x0920: return "Beats Studio 3";
                case 0x1120: return "Beats Studio Buds";
                case 0x1220: return "Beats Fit Pro";
                default: return "AirPods / Beats";
            }
        }
    }
}
