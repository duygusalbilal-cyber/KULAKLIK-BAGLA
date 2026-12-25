using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.IO;
using System.Windows.Threading;
using KulaklikBagla.Services;

namespace KulaklikBagla
{
    public sealed class Row
    {
        public string Id { get; set; }
        public string Icon { get; set; }
        public string Name { get; set; }
        public string Sub { get; set; }
        public string Badge { get; set; }
        public Brush BadgeBrush { get; set; }
        public Visibility BadgeVisibility => string.IsNullOrEmpty(Badge) ? Visibility.Collapsed : Visibility.Visible;
        public object Tag { get; set; }
    }

    public partial class MainWindow : Window
    {
        private readonly BluetoothService _bt = new BluetoothService();
        private readonly AirPodsBatteryService _bat = new AirPodsBatteryService();
        private readonly AudioService _audio = new AudioService();
        private readonly WifiBridgeService _bridge = new WifiBridgeService();
        private DateTime _lastLevelUi = DateTime.MinValue;
        private DateTime _lastMicUi = DateTime.MinValue;
        private bool _micListLock;

        private readonly ObservableCollection<Row> _found = new ObservableCollection<Row>();
        private readonly ObservableCollection<Row> _paired = new ObservableCollection<Row>();
        private readonly ObservableCollection<Row> _outs = new ObservableCollection<Row>();
        private readonly ObservableCollection<Row> _ins = new ObservableCollection<Row>();

        private bool _scanning;
        private bool _hasBt;
        private bool _volLock;
        private AirPodsBatteryService.Status _best;
        private readonly DispatcherTimer _batTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };

        private static readonly Brush BGreen = new SolidColorBrush(Color.FromRgb(0x1E, 0x4D, 0x2E));
        private static readonly Brush BBlue = new SolidColorBrush(Color.FromRgb(0x1C, 0x3A, 0x5E));
        private static readonly Brush BOrange = new SolidColorBrush(Color.FromRgb(0x5A, 0x3A, 0x12));
        private static readonly Brush BGray = new SolidColorBrush(Color.FromRgb(0x33, 0x39, 0x46));

        public MainWindow()
        {
            InitializeComponent();
            LstFound.ItemsSource = _found;
            LstPaired.ItemsSource = _paired;
            LstOut.ItemsSource = _outs;
            LstIn.ItemsSource = _ins;
            var v = Assembly.GetExecutingAssembly().GetName().Version;
            TxtVersion.Text = $"Sürüm {v.Major}.{v.Minor}.{v.Build}";

            _bt.DeviceFound += d => Dispatcher.Invoke(() => AddFound(d));
            _bt.DeviceRemoved += id => Dispatcher.Invoke(() => { var r = _found.FirstOrDefault(x => x.Id == id); if (r != null) _found.Remove(r); UpdateFoundEmpty(); });
            _bt.ScanCompleted += () => Dispatcher.Invoke(() => TxtScan.Text = "Arama sürüyor… AirPods listede yoksa eşleştirme düğmesine tekrar basılı tutun.");
            _bat.Updated += s => Dispatcher.Invoke(() => OnBattery(s));
            _batTimer.Tick += (s, e) => RefreshBatteryAge();

            _bridge.ClientsChanged += () => Dispatcher.BeginInvoke(new Action(UpdateBridgeUi));
            _bridge.Level += lv => { if ((DateTime.Now - _lastLevelUi).TotalMilliseconds < 80) return; _lastLevelUi = DateTime.Now;
                Dispatcher.BeginInvoke(new Action(() => { double w = (BarLevel.Parent as Border)?.ActualWidth ?? 200; BarLevel.Width = Math.Min(w, w * Math.Min(1, lv * 1.4)); })); };

            _bridge.Mic.StateChanged += () => Dispatcher.BeginInvoke(new Action(UpdateMicUi));
            _bridge.Mic.Level += lv => { if ((DateTime.Now - _lastMicUi).TotalMilliseconds < 80) return; _lastMicUi = DateTime.Now;
                Dispatcher.BeginInvoke(new Action(() => { double w = (BarMic.Parent as Border)?.ActualWidth ?? 200; BarMic.Width = Math.Min(w, w * Math.Min(1, lv * 1.6)); })); };
            try { ChkMic.IsChecked = Properties_MicMode; } catch { }
            var micTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            micTimer.Tick += (s2, e2) => { if (PageKopru.Visibility == Visibility.Visible) UpdateMicUi(); };
            micTimer.Start();

            BuildHelp();
            InitBackground();
            Loaded += async (s, e) => { LoadMicOutputs(); await RefreshAllAsync(); EnsureWatching(); };
            Closed += (s, e) => { _bt.StopScan(); _bat.Stop(); Task.Run(() => _bridge.StopAsync()).Wait(1500); };
        }

        // ================== Gezinme ==================
        private void Nav_Checked(object sender, RoutedEventArgs e)
        {
            if (PageDurum == null) return;
            var tag = (sender as RadioButton)?.Tag as string;
            PageDurum.Visibility = tag == "Durum" ? Visibility.Visible : Visibility.Collapsed;
            PageBagla.Visibility = tag == "Bagla" ? Visibility.Visible : Visibility.Collapsed;
            PageKopru.Visibility = tag == "Kopru" ? Visibility.Visible : Visibility.Collapsed;
            PagePil.Visibility = tag == "Pil" ? Visibility.Visible : Visibility.Collapsed;
            PageSes.Visibility = tag == "Ses" ? Visibility.Visible : Visibility.Collapsed;
            PageYardim.Visibility = tag == "Yardim" ? Visibility.Visible : Visibility.Collapsed;

            if (tag == "Kopru") LoadMicOutputs();
            if (tag == "Bagla") _ = LoadPairedAsync();
            if (tag == "Ses") LoadAudio();
            if (tag == "Pil") StartBattery();
            if (tag == "Durum") _ = RefreshAllAsync();
        }
        private void GoPil_Click(object sender, RoutedEventArgs e) => NavPil.IsChecked = true;
        private void BtnGoPair_Click(object sender, RoutedEventArgs e) => NavBagla.IsChecked = true;
        private void GoKopru_Click(object sender, RoutedEventArgs e) => NavKopru.IsChecked = true;

        // ================== Wi-Fi Köprüsü ==================
        private async void BtnBridge_Click(object sender, RoutedEventArgs e)
        {
            BtnBridge.IsEnabled = false;
            if (_bridge.Running)
            {
                await _bridge.StopAsync();
                TxtBridgeResult.Text = "Köprü kapatıldı.";
            }
            else
            {
                TxtBridgeResult.Text = "Başlatılıyor…";
                var (ok, msg) = await _bridge.StartAsync();
                TxtBridgeResult.Text = ok ? "Windows güvenlik duvarı izin isterse 'İzin ver'e basın (Özel ve Ortak ağları işaretleyin). iPhone bağlanamazsa 'Güvenlik duvarı izni ver' düğmesini kullanın." : "⚠ " + msg;
                if (ok) ShowQr(CurrentUrl);
                if (ok && ChkMic.IsChecked == true && _bridge.SecureUrl == null) TxtBridgeResult.Text = "⚠ " + (_bridge.SecureError ?? "Güvenli adres açılamadı; mikrofon kullanılamaz.");
            }
            BtnBridge.IsEnabled = true;
            UpdateBridgeUi();
        }

        private void UpdateBridgeUi()
        {
            bool on = _bridge.Running;
            BtnBridge.Content = on ? "⏹  Köprüyü durdur" : "▶  Köprüyü başlat";
            TxtBridgeTitle.Text = on ? "📡 Köprü açık" : "Köprü kapalı";
            TxtBridgeDesc.Text = on ? "iPhone'da Safari ile bu adresi açın veya QR kodu okutun:" : "Başlatmak için düğmeye basın.";
            TxtBridgeUrl.Text = on ? CurrentUrl : "";
            TxtBridgeUrl.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            QrBox.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            LevelRow.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            int n = _bridge.ClientCount;
            TxtBridgeClients.Text = !on ? "" : n == 0 ? "Bağlı cihaz yok — iPhone'da sayfayı açıp ▶'ye dokunun." : $"✅ {n} cihaz dinliyor · kaynak: {_bridge.DeviceName}";
            if (!on) BarLevel.Width = 0;
            UpdateMicUi();
        }

        private void ShowQr(string url)
        {
            try
            {
                using (var gen = new QRCoder.QRCodeGenerator())
                using (var data = gen.CreateQrCode(url, QRCoder.QRCodeGenerator.ECCLevel.M))
                {
                    var png = new QRCoder.PngByteQRCode(data).GetGraphic(8);
                    var bmp = new BitmapImage();
                    using (var ms = new MemoryStream(png))
                    {
                        bmp.BeginInit(); bmp.CacheOption = BitmapCacheOption.OnLoad; bmp.StreamSource = ms; bmp.EndInit();
                    }
                    bmp.Freeze();
                    ImgQr.Source = bmp;
                }
            }
            catch { QrBox.Visibility = Visibility.Collapsed; }
        }

        private void BtnCopyUrl_Click(object sender, RoutedEventArgs e)
        {
            if (!_bridge.Running) { TxtBridgeResult.Text = "Önce köprüyü başlatın."; return; }
            try { Clipboard.SetText(CurrentUrl); TxtBridgeResult.Text = "Adres kopyalandı: " + CurrentUrl; } catch { }
        }

        private void BtnFirewall_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var exe = Process.GetCurrentProcess().MainModule?.FileName ?? "";
                var args = $"advfirewall firewall add rule name=\"Kulaklik Bagla Wi-Fi Koprusu\" dir=in action=allow protocol=TCP localport={WifiBridgeService.Port},{WifiBridgeService.SecurePort} profile=any";
                Process.Start(new ProcessStartInfo("netsh", args) { Verb = "runas", UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden });
                TxtBridgeResult.Text = "İzin isteği gönderildi. Windows 'Evet' sorarsa onaylayın; sonra iPhone'da sayfayı yenileyin.";
            }
            catch { TxtBridgeResult.Text = "İzin verilmedi. Windows Güvenlik → Güvenlik duvarı → 'Uygulamaya izin ver' bölümünden Kulaklık Bağla'ya izin verin."; }
        }

        // ================== Yayın mikrofonu ==================
        private string CurrentUrl => ChkMic?.IsChecked == true && _bridge.SecureUrl != null ? _bridge.SecureUrl : _bridge.Url;

        private static string MicModeFile => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KulaklikBagla", "mikrofon-modu.txt");
        private static bool Properties_MicMode
        {
            get { try { return File.Exists(MicModeFile) && File.ReadAllText(MicModeFile).Trim() == "1"; } catch { return false; } }
            set { try { Directory.CreateDirectory(Path.GetDirectoryName(MicModeFile)); File.WriteAllText(MicModeFile, value ? "1" : "0"); } catch { } }
        }

        private void ChkMic_Changed(object sender, RoutedEventArgs e)
        {
            if (TxtBridgeUrl == null) return;
            Properties_MicMode = ChkMic.IsChecked == true;
            if (_bridge.Running)
            {
                ShowQr(CurrentUrl);
                TxtBridgeResult.Text = ChkMic.IsChecked == true
                    ? (_bridge.SecureUrl != null ? "Yayın modu açık: iPhone ile yeni QR kodu okutun (https://…). Safari uyarı verirse 'Ayrıntıları Göster → bu web sitesini ziyaret et'." : "⚠ " + (_bridge.SecureError ?? "Güvenli adres yok."))
                    : "Normal mod: yalnızca dinleme.";
            }
            UpdateBridgeUi();
        }

        private void LoadMicOutputs()
        {
            if (CmbMicOut == null) return;
            _micListLock = true;
            var outs = MicReceiver.GetOutputs();
            CmbMicOut.Items.Clear();
            CmbMicOut.Items.Add(new MicReceiver.OutDevice { Id = null, Name = "Otomatik (VB-CABLE)" });
            foreach (var o in outs) CmbMicOut.Items.Add(new MicReceiver.OutDevice { Id = o.Id, Name = o.Name + (o.IsVirtualCable ? "  ✓ sanal mikrofon" : o.IsDefault ? "  (varsayılan hoparlör — önerilmez)" : ""), IsVirtualCable = o.IsVirtualCable, IsDefault = o.IsDefault });
            var sel = CmbMicOut.Items.Cast<MicReceiver.OutDevice>().FirstOrDefault(x => x.Id == _bridge.Mic.OutputDeviceId);
            CmbMicOut.SelectedItem = sel ?? CmbMicOut.Items[0];
            _micListLock = false;

            var cable = outs.FirstOrDefault(x => x.IsVirtualCable);
            var def = outs.FirstOrDefault(x => x.IsDefault);
            BtnFixDefault.Visibility = Visibility.Collapsed;
            if (cable == null)
            {
                TxtCable.Text = "⚠ Sanal mikrofon (VB-CABLE) kurulu değil. Windows'ta başka bir uygulamanın sesini mikrofon olarak kullanmak için bu ücretsiz sürücü gerekir.";
                TxtCable.Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0xD0, 0x8A));
                BtnCableDl.Visibility = Visibility.Visible;
            }
            else if (def != null && def.IsVirtualCable)
            {
                TxtCable.Text = "⚠ VB-CABLE kurulunca Windows varsayılan hoparlörü 'CABLE Input' yapmış. Bu durumda oyun sesi mikrofona karışır. Düzeltmek için düğmeye basın.";
                TxtCable.Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0xD0, 0x8A));
                BtnCableDl.Visibility = Visibility.Collapsed;
                BtnFixDefault.Visibility = Visibility.Visible;
            }
            else
            {
                TxtCable.Text = "✅ Sanal mikrofon hazır: " + cable.Name + "\nTikTok LIVE Studio'da mikrofon olarak 'CABLE Output (VB-Audio Virtual Cable)' seçin.";
                TxtCable.Foreground = new SolidColorBrush(Color.FromRgb(0x9E, 0xE6, 0xB0));
                BtnCableDl.Visibility = Visibility.Collapsed;
            }
            UpdateMicUi();
        }

        private void UpdateMicUi()
        {
            if (TxtMicState == null) return;
            var m = _bridge.Mic;
            if (!_bridge.Running) TxtMicState.Text = "Mikrofon kapalı. Köprüyü başlatın.";
            else if (!m.Active) TxtMicState.Text = ChkMic.IsChecked == true ? "iPhone'da '🎙 Mikrofonu aç'a dokunmanız bekleniyor…" : "Mikrofon için 'Mikrofonu da kullan' kutusunu işaretleyin.";
            else if (m.ActiveDeviceName == null) TxtMicState.Text = "🎙 iPhone'dan mikrofon geliyor ama gidecek yer yok. " + (m.LastError ?? "");
            else TxtMicState.Text = "🔴 Mikrofon açık → " + m.ActiveDeviceName + (m.LastError != null ? "\n⚠ " + m.LastError : "");
            var defOut = MicReceiver.GetOutputs().FirstOrDefault(x => x.IsDefault);
            if (defOut != null && defOut.IsVirtualCable)
                TxtMicState.Text += "\n⚠ Windows ses çıkışı şu an '" + defOut.Name + "'. Oyun sesi mikrofona karışır ve kendi sesinizi geri duyarsınız. Sağ alttaki hoparlör simgesinden gerçek çıkışı (Dijital Çıkış / G274F) seçin veya 'Varsayılan hoparlörü düzelt'e basın.";
            if (BtnFixDefault != null) BtnFixDefault.Visibility = defOut != null && defOut.IsVirtualCable ? Visibility.Visible : Visibility.Collapsed;
            if (!m.Active) BarMic.Width = 0;
        }

        private void CmbMicOut_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_micListLock || CmbMicOut.SelectedItem is not MicReceiver.OutDevice d) return;
            _bridge.Mic.OutputDeviceId = d.Id;
            UpdateMicUi();
        }

        private void SldMicGain_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (TxtMicGain == null) return;
            _bridge.Mic.Gain = (float)(SldMicGain.Value / 100.0);
            TxtMicGain.Text = "%" + (int)SldMicGain.Value;
        }

        /// <summary>
        /// Windows'ta varsayılan mikrofonu "CABLE Output", varsayılan hoparlörü (görüşme dahil) gerçek çıkış yapar.
        /// Böylece Steam, Discord, TikTok LIVE Studio gibi "varsayılan cihaz" kullanan tüm uygulamalar AirPods mikrofonunu alır.
        /// </summary>
        private void BtnMicAllApps_Click(object sender, RoutedEventArgs e)
        {
            var ins = _audio.GetDevices(true);
            var cableOut = ins.FirstOrDefault(d => d.Name.IndexOf("CABLE Output", StringComparison.OrdinalIgnoreCase) >= 0)
                        ?? ins.FirstOrDefault(d => d.Name.IndexOf("VB-Audio", StringComparison.OrdinalIgnoreCase) >= 0);
            if (cableOut == null) { TxtCable.Text = "⚠ 'CABLE Output' kayıt cihazı bulunamadı. VB-CABLE'ı kurup bilgisayarı yeniden başlatın."; return; }

            var outs = MicReceiver.GetOutputs();
            var def = outs.FirstOrDefault(x => x.IsDefault);
            var speaker = def != null && !def.IsVirtualCable ? def : outs.FirstOrDefault(x => !x.IsVirtualCable);

            bool okMic = _audio.SetDefault(cableOut.Id, true);
            bool okSpk = speaker != null && _audio.SetDefault(speaker.Id, true);
            if (_bridge.Running) _bridge.RestartCapture();
            LoadMicOutputs();
            TxtCable.Text = (okMic ? "✅ Varsayılan mikrofon: " + cableOut.Name : "⚠ Mikrofon ayarlanamadı")
                + "\n" + (okSpk ? "✅ Varsayılan hoparlör (görüşme dahil): " + speaker.Name : "⚠ Hoparlör ayarlanamadı")
                + "\nSteam / Discord'da ses cihazları 'Varsayılan' ise artık AirPods mikrofonunu kullanır. Uygulama açıksa sesli kanaldan çıkıp tekrar girin.";
            TxtCable.Foreground = new SolidColorBrush(Color.FromRgb(0x9E, 0xE6, 0xB0));
        }

        private void BtnMicRefresh_Click(object sender, RoutedEventArgs e) => LoadMicOutputs();

        private void BtnCableDl_Click(object sender, RoutedEventArgs e)
        {
            try { Process.Start(new ProcessStartInfo("https://vb-audio.com/Cable/") { UseShellExecute = true }); } catch { }
        }

        private void BtnFixDefault_Click(object sender, RoutedEventArgs e)
        {
            var target = MicReceiver.GetOutputs().FirstOrDefault(x => !x.IsVirtualCable);
            if (target == null) { TxtCable.Text = "Sanal kablo dışında bir ses çıkışı bulunamadı."; return; }
            _audio.SetDefault(target.Id, true);
            if (_bridge.Running) _bridge.RestartCapture();
            LoadMicOutputs();
            TxtBridgeResult.Text = "Varsayılan hoparlör: " + target.Name;
        }

        // ================== Durum ==================
        private async Task RefreshAllAsync()
        {
            TxtBtIcon.Text = "⏳";
            TxtBtTitle.Text = "Bluetooth kontrol ediliyor…";
            TxtBtDesc.Text = "Lütfen bekleyin.";
            var r = await _bt.GetRadioAsync();
            _hasBt = r.Exists;
            BtnBtOn.Visibility = Visibility.Collapsed;
            BtnGoPair.Visibility = Visibility.Collapsed;
            CardNoBt.Visibility = Visibility.Collapsed;

            if (!r.Exists)
            {
                TxtBtIcon.Text = "✖";
                BtIconBg.Background = new SolidColorBrush(Color.FromRgb(0x4A, 0x1E, 0x1E));
                TxtBtTitle.Text = "Bu bilgisayarda Bluetooth bulunamadı";
                TxtBtDesc.Text = "AirPods'u bağlamak için Bluetooth gerekir. Aşağıdaki adımlara bakın. Bir adaptör taktıysanız sürücünün kurulmasını bekleyip 'Tekrar kontrol et'e basın.";
                CardNoBt.Visibility = Visibility.Visible;
            }
            else if (!r.IsOn)
            {
                TxtBtIcon.Text = "⏻";
                BtIconBg.Background = BOrange;
                TxtBtTitle.Text = "Bluetooth kapalı";
                TxtBtDesc.Text = "Bluetooth donanımı var ama kapalı. Açmak için düğmeye basın.";
                BtnBtOn.Visibility = Visibility.Visible;
            }
            else
            {
                TxtBtIcon.Text = "✔";
                BtIconBg.Background = BGreen;
                TxtBtTitle.Text = "Bluetooth hazır";
                TxtBtDesc.Text = "Bluetooth açık ve çalışıyor." + (r.AccessDenied ? " (Windows bu uygulamanın Bluetooth'u açıp kapatmasına izin vermiyor; Ayarlar > Gizlilik > Radyolar bölümünden izin verebilirsiniz.)" : "");
                BtnGoPair.Visibility = Visibility.Visible;
            }

            var paired = _hasBt ? await _bt.GetPairedAsync() : new System.Collections.Generic.List<BluetoothService.BtDevice>();
            var apple = paired.Where(p => p.IsApple).ToList();
            TxtPairedSummary.Text = apple.Count == 0
                ? "Eşleşmiş AirPods yok. 'Bağla / Eşleştir' bölümünden ekleyin."
                : "Eşleşmiş: " + string.Join(", ", apple.Select(a => a.Name + (a.IsConnected ? " (bağlı)" : " (bağlı değil)")));
            try
            {
                var def = _audio.GetDevices(false).FirstOrDefault(d => d.IsDefault);
                TxtOutputSummary.Text = "Şu anki ses çıkışı: " + (def?.Name ?? "bilinmiyor") + (def != null && def.IsHandsFree ? "  ⚠ düşük kalite modu" : "");
            }
            catch { TxtOutputSummary.Text = ""; }
        }

        private async void BtnRecheck_Click(object sender, RoutedEventArgs e) => await RefreshAllAsync();

        private async void BtnBtOn_Click(object sender, RoutedEventArgs e)
        {
            bool ok = await _bt.TurnOnAsync();
            if (!ok) Open("ms-settings:bluetooth");
            await Task.Delay(1200);
            await RefreshAllAsync();
        }

        private void OpenBtSettings_Click(object sender, RoutedEventArgs e) => Open("ms-settings:bluetooth");

        // ================== Bağla ==================
        private void BtnScan_Click(object sender, RoutedEventArgs e)
        {
            if (!_hasBt) { TxtPairResult.Text = "Önce Bluetooth gerekli. 'Durum' sayfasına bakın."; return; }
            if (_scanning)
            {
                _bt.StopScan(); _scanning = false;
                BtnScan.Content = "🔍  Aramayı başlat"; TxtScan.Text = "Arama durduruldu.";
                return;
            }
            _found.Clear(); UpdateFoundEmpty();
            _bt.StartScan(); _scanning = true;
            BtnScan.Content = "⏹  Aramayı durdur";
            TxtScan.Text = "Aranıyor…";
            TxtFoundEmpty.Text = "Aranıyor… AirPods kutusunun kapağı açık ve ışık beyaz yanıp sönüyor olmalı.";
        }

        private void AddFound(BluetoothService.BtDevice d)
        {
            if (_found.Any(x => x.Id == d.Id)) return;
            var row = new Row
            {
                Id = d.Id, Name = d.Name, Tag = d,
                Icon = d.IsApple ? "🎧" : "📶",
                Sub = d.IsApple ? "Apple kulaklık — eşleştirmeye hazır" : "Bluetooth cihazı",
                Badge = d.IsApple ? "AirPods" : null, BadgeBrush = BBlue
            };
            if (d.IsApple) { _found.Insert(0, row); LstFound.SelectedItem = row; }
            else _found.Add(row);
            UpdateFoundEmpty();
        }
        private void UpdateFoundEmpty() => TxtFoundEmpty.Visibility = _found.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        private async void BtnPair_Click(object sender, RoutedEventArgs e)
        {
            if (!(LstFound.SelectedItem is Row row)) { TxtPairResult.Text = "Önce listeden AirPods'u seçin."; return; }
            BtnPair.IsEnabled = false;
            TxtPairResult.Text = "Eşleştiriliyor… (Windows bir onay penceresi gösterirse 'İzin ver'e basın)";
            _bt.StopScan(); _scanning = false; BtnScan.Content = "🔍  Aramayı başlat";
            var (ok, msg) = await _bt.PairAsync(row.Id);
            TxtPairResult.Text = (ok ? "✅ " : "⚠ ") + msg;
            BtnPair.IsEnabled = true;
            if (ok)
            {
                _found.Remove(row);
                await Task.Delay(4000);
                await LoadPairedAsync();
                var best = _audio.FindBestHeadphone(row.Name);
                if (best != null && _audio.SetDefault(best.Id, true))
                    TxtPairResult.Text += "\nSes çıkışı otomatik olarak " + best.Name + " yapıldı.";
            }
        }

        private async Task LoadPairedAsync()
        {
            _paired.Clear();
            if (!_hasBt) { TxtPairedEmpty.Visibility = Visibility.Visible; return; }
            foreach (var d in await _bt.GetPairedAsync())
            {
                _paired.Add(new Row
                {
                    Id = d.Id, Name = d.Name, Tag = d,
                    Icon = d.IsApple ? "🎧" : "📶",
                    Sub = d.IsConnected ? "Bağlı" : "Eşleşmiş, şu an bağlı değil",
                    Badge = d.IsConnected ? "Bağlı" : null, BadgeBrush = BGreen
                });
            }
            TxtPairedEmpty.Visibility = _paired.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            var firstApple = _paired.FirstOrDefault(p => ((BluetoothService.BtDevice)p.Tag).IsApple);
            if (firstApple != null) LstPaired.SelectedItem = firstApple;
        }

        private async void BtnRefreshPaired_Click(object sender, RoutedEventArgs e) => await LoadPairedAsync();

        private async void BtnConnect_Click(object sender, RoutedEventArgs e)
        {
            if (!(LstPaired.SelectedItem is Row row)) { TxtPairedResult.Text = "Önce listeden bir cihaz seçin."; return; }
            TxtPairedResult.Text = "Bağlanılıyor… AirPods kutudan çıkmış veya kapağı açık olmalı.";
            var (ok, msg) = await _bt.TryConnectAsync(row.Id);
            TxtPairedResult.Text = (ok ? "✅ " : "⚠ ") + msg;
            if (ok)
            {
                await Task.Delay(1500);
                var best = _audio.FindBestHeadphone(row.Name);
                if (best != null && _audio.SetDefault(best.Id, true)) TxtPairedResult.Text += "\nSes çıkışı: " + best.Name;
            }
            else Open("ms-settings:bluetooth");
            await LoadPairedAsync();
        }

        private async void BtnUnpair_Click(object sender, RoutedEventArgs e)
        {
            if (!(LstPaired.SelectedItem is Row row)) { TxtPairedResult.Text = "Önce listeden bir cihaz seçin."; return; }
            if (MessageBox.Show(row.Name + " eşleşmesi kaldırılsın mı?\nSorunlu bağlantıları sıfırlamak için kullanılır; sonra yeniden eşleştirmeniz gerekir.",
                "Eşleşmeyi kaldır", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            var (ok, msg) = await _bt.UnpairAsync(row.Id);
            TxtPairedResult.Text = (ok ? "✅ " : "⚠ ") + msg;
            await LoadPairedAsync();
        }

        // ================== Pil ==================
        private void StartBattery()
        {
            if (!_hasBt) { TxtModel.Text = "Bluetooth gerekli"; TxtBatInfo.Text = "Pil bilgisini okumak için bilgisayarda Bluetooth olmalıdır."; return; }
            if (_bat.Running) return;
            _bat.Start();
            _batTimer.Start();
            BtnBat.Content = "Okumayı durdur";
            if (_bat.LastError != null) TxtBatInfo.Text = "Bluetooth sinyali okunamadı: " + _bat.LastError;
        }

        private void BtnBat_Click(object sender, RoutedEventArgs e)
        {
            if (_bat.Running) { _bat.Stop(); _batTimer.Stop(); BtnBat.Content = "Okumayı başlat"; TxtBatInfo.Text = "Durduruldu."; }
            else StartBattery();
        }

        private void OnBattery(AirPodsBatteryService.Status s)
        {
            OnBackgroundSignal(s);
            // Birden fazla AirPods yakınsa en güçlü sinyali (en yakını) tercih et
            if (_best != null && (DateTime.Now - _best.At).TotalSeconds < 6 && s.Rssi < _best.Rssi - 8) return;
            _best = s;
            TxtModel.Text = "🎧  " + s.Model;
            SetBat(TxtL, BarL, TxtLc, s.Left, s.LeftCharging);
            SetBat(TxtR, BarR, TxtRc, s.Right, s.RightCharging);
            SetBat(TxtC, BarC, TxtCc, s.Case, s.CaseCharging);
            RefreshBatteryAge();
        }

        private void RefreshBatteryAge()
        {
            if (_best == null) return;
            int sec = (int)(DateTime.Now - _best.At).TotalSeconds;
            TxtBatInfo.Text = $"Son güncelleme: {(sec < 2 ? "şimdi" : sec + " sn önce")} · sinyal {_best.Rssi} dBm";
        }

        private static void SetBat(TextBlock t, Border bar, TextBlock c, int? v, bool charging)
        {
            if (v == null) { t.Text = "—"; bar.Width = 0; c.Text = "kutuda / bağlı değil"; return; }
            t.Text = "%" + v;
            double parent = (bar.Parent as Border)?.ActualWidth ?? 120;
            bar.Width = Math.Max(4, parent * v.Value / 100.0);
            bar.Background = v <= 20 ? (Brush)Application.Current.Resources["Red"] : v <= 40 ? (Brush)Application.Current.Resources["Orange"] : (Brush)Application.Current.Resources["Green"];
            c.Text = charging ? "⚡ şarj oluyor" : v <= 20 ? "⚠ düşük" : "";
        }

        // ================== Ses ==================
        private void LoadAudio()
        {
            try
            {
                _outs.Clear(); _ins.Clear();
                foreach (var d in _audio.GetDevices(false)) _outs.Add(ToRow(d));
                foreach (var d in _audio.GetDevices(true)) _ins.Add(ToRow(d));
                LstOut.SelectedItem = _outs.FirstOrDefault(x => ((AudioService.AudioDevice)x.Tag).IsDefault);
                TxtAudioResult.Text = "";
            }
            catch (Exception ex) { TxtAudioResult.Text = "Ses cihazları okunamadı: " + ex.Message; }
        }

        private Row ToRow(AudioService.AudioDevice d)
        {
            string sub = d.IsHandsFree ? "Düşük kalite (Hands-Free / görüşme modu)" : d.IsBluetooth ? "Bluetooth · yüksek kalite stereo" : d.IsInput ? "Mikrofon" : "Ses çıkışı";
            if (d.IsDefaultComm && !d.IsDefault) sub += " · görüşme cihazı";
            return new Row
            {
                Id = d.Id, Name = d.Name, Tag = d, Sub = sub,
                Icon = d.IsInput ? "🎙" : d.IsBluetooth ? "🎧" : "🔈",
                Badge = d.IsDefault ? "Varsayılan" : d.IsHandsFree ? "Düşük kalite" : null,
                BadgeBrush = d.IsDefault ? BGreen : BOrange
            };
        }

        private void LstOut_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!(LstOut.SelectedItem is Row r)) return;
            _volLock = true;
            SldVol.Value = ((AudioService.AudioDevice)r.Tag).Volume;
            TxtVol.Text = "%" + (int)SldVol.Value;
            _volLock = false;
        }

        private void SldVol_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (TxtVol == null) return;
            TxtVol.Text = "%" + (int)SldVol.Value;
            if (_volLock || !(LstOut.SelectedItem is Row r)) return;
            _audio.SetVolume(r.Id, (int)SldVol.Value);
            ((AudioService.AudioDevice)r.Tag).Volume = (int)SldVol.Value;
        }

        private void BtnSetOut_Click(object sender, RoutedEventArgs e)
        {
            if (!(LstOut.SelectedItem is Row r)) { TxtAudioResult.Text = "Önce listeden bir cihaz seçin."; return; }
            var d = (AudioService.AudioDevice)r.Tag;
            bool ok = _audio.SetDefault(d.Id, ChkComm.IsChecked == true);
            TxtAudioResult.Text = ok ? "✅ Ses çıkışı: " + d.Name + (d.IsHandsFree ? "\n⚠ Bu düşük kaliteli görüşme modudur; müzik ve oyun için 'Kulaklık / Stereo' olanı seçin." : "") : "⚠ Varsayılan cihaz değiştirilemedi. 'Windows ses ayarları' düğmesini kullanın.";
            LoadAudio();
        }

        private void BtnSetIn_Click(object sender, RoutedEventArgs e)
        {
            if (!(LstIn.SelectedItem is Row r)) return;
            bool ok = _audio.SetDefault(r.Id, true);
            TxtAudioResult.Text = ok ? "✅ Mikrofon: " + r.Name : "⚠ Mikrofon değiştirilemedi.";
            LoadAudio();
        }

        private async void BtnBestOut_Click(object sender, RoutedEventArgs e)
        {
            var best = _audio.FindBestHeadphone();
            string msg;
            if (best == null)
                msg = "AirPods ses çıkışı bulunamadı. AirPods'u kulağınıza takın veya 'Bağla / Eşleştir' bölümünden 'Bağlan'a basın.";
            else if (_audio.SetDefault(best.Id, true))
                msg = "✅ Ses artık " + best.Name + " üzerinden, yüksek kalitede.";
            else
                msg = "⚠ Ses çıkışı değiştirilemedi; Windows ses ayarlarından seçin.";
            if (PageSes.Visibility == Visibility.Visible) { TxtAudioResult.Text = msg; LoadAudio(); }
            else { MessageBox.Show(msg, "Kulaklık Bağla"); await RefreshAllAsync(); }
        }

        private void BtnRefreshAudio_Click(object sender, RoutedEventArgs e) => LoadAudio();
        private void OpenSound_Click(object sender, RoutedEventArgs e) => Open("ms-settings:sound");
        private void OpenMmsys_Click(object sender, RoutedEventArgs e) => Open("mmsys.cpl");

        // ================== Yardım ==================
        private void BuildHelp()
        {
            var items = new (string q, string a)[]
            {
                ("Ses boğuk, tek kanallı veya telefon gibi geliyor",
                 "Windows, AirPods mikrofonu kullanıldığında 'Hands-Free' moduna geçer ve ses kalitesi düşer. 'Ses Ayarı' sayfasındaki 'AirPods'a geç (en iyi kalite)' düğmesine basın ve mikrofon olarak bilgisayarın veya ayrı bir mikrofonu seçin. Discord / yayın programında da giriş cihazını AirPods dışında bir mikrofon yapın."),
                ("Bağlandı ama ses gelmiyor",
                 "'Ses Ayarı' sayfasında AirPods'un 'Kulaklık / Stereo' çıkışını varsayılan yapın. Ses düzeyinin sıfır olmadığından emin olun."),
                ("AirPods listede görünmüyor",
                 "Kulaklıklar kutudayken kapağı açın ve arkadaki düğmeye ışık beyaz yanıp sönene kadar basılı tutun. iPhone yakınsa AirPods ona bağlanmaya çalışabilir; eşleştirme sırasında iPhone'un Bluetooth'unu kısa süre kapatın."),
                ("Bağlantı sık sık kopuyor",
                 "USB Bluetooth adaptörünü kasanın arkası yerine bir USB uzatma kablosuyla masa üstüne alın. Adaptörü USB 3.0 (mavi) girişlerden uzak bir USB 2.0 girişine takmak parazitleri azaltır. Wi‑Fi'yi 5 GHz'de kullanmak da yardımcı olur."),
                ("Oyunda ses gecikmeli",
                 "Bluetooth kulaklıklarda Windows'ta gecikme olması normaldir ve tamamen giderilemez. Rekabetçi oyunlarda (ör. PUBG) ayak sesleri için kablolu kulaklık daha iyidir. Video ve müzikte bu gecikme genelde hissedilmez."),
                ("iPhone'a geri geçmek istiyorum",
                 "AirPods'un Apple cihazları arasındaki otomatik geçişi Windows'ta çalışmaz. iPhone'da Ayarlar → Bluetooth → AirPods'a dokunun veya Denetim Merkezi'nden ses çıkışını AirPods yapın."),
                ("Pil durumu görünmüyor",
                 "Kutunun kapağını bilgisayarın yakınında açın. Bilgi, AirPods'un yaydığı sinyal geldikçe güncellenir; birkaç saniye sürebilir. Uygulama Windows'un Bluetooth sinyallerini okumasına izin verilmiş olmalıdır."),
                ("Her şey bozuldu, baştan başlamak istiyorum",
                 "'Bağla / Eşleştir' sayfasında AirPods'u seçip 'Eşleşmeyi kaldır'a basın. AirPods'u sıfırlamak için kulaklıkları kutuya koyun, kapağı açık tutun ve arkadaki düğmeye ışık önce turuncu sonra beyaz yanıp sönene kadar (yaklaşık 15 saniye) basılı tutun. Sonra yeniden eşleştirin.")
            };
            foreach (var (q, a) in items)
            {
                var b = new Border { Style = (Style)FindResource("CardBorder") };
                var sp = new StackPanel();
                sp.Children.Add(new TextBlock { Text = "❓  " + q, Style = (Style)FindResource("H2") });
                sp.Children.Add(new TextBlock { Text = a, Style = (Style)FindResource("Sub"), LineHeight = 21 });
                b.Child = sp;
                HelpPanel.Children.Add(b);
            }
        }

        private static void Open(string target)
        {
            try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); } catch { }
        }
    }
}
