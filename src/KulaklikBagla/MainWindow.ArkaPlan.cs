using System;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using KulaklikBagla.Services;
using Forms = System.Windows.Forms;

namespace KulaklikBagla
{
    /// <summary>Windows'la açılma, sistem tepsisi, otomatik bağlanma ve düşük pil uyarısı.</summary>
    public partial class MainWindow
    {
        private readonly AppSettings _set = AppSettings.Load();
        private readonly LowBatteryWatch _low = new LowBatteryWatch();
        private Forms.NotifyIcon _tray;
        private bool _exit, _setLock = true, _connecting;
        private DateTime _lastSignal = DateTime.MinValue, _lastTry = DateTime.MinValue;

        private void InitBackground()
        {
            ChkStartup.IsChecked = AppSettings.StartsWithWindows;
            ChkTray.IsChecked = _set.Tray;
            ChkAuto.IsChecked = _set.AutoConnect;
            ChkLow.IsChecked = _set.LowBattery;
            foreach (ComboBoxItem i in CmbLow.Items) if ((string)i.Tag == _set.LowLevel.ToString()) CmbLow.SelectedItem = i;
            if (CmbLow.SelectedItem == null) CmbLow.SelectedIndex = 1;
            _setLock = false;
            AppSettings.RefreshStartPath();
            Application.Current.SessionEnding += (s, e) => _exit = true;   // bilgisayar kapanırken tepside kalmayı deneme

            _tray = new Forms.NotifyIcon { Text = "Kulaklık Bağla", Visible = true };
            try
            {
                using (var s = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/app.ico")).Stream) _tray.Icon = new System.Drawing.Icon(s);
            }
            catch { _tray.Icon = System.Drawing.SystemIcons.Application; }
            var menu = new Forms.ContextMenuStrip();
            menu.Items.Add("Aç", null, (s, e) => ShowFromTray());
            menu.Items.Add("AirPods'a bağlan", null, async (s, e) => await ConnectAppleAsync(true));
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add("Çıkış", null, (s, e) => { _exit = true; Close(); });
            _tray.ContextMenuStrip = menu;
            _tray.DoubleClick += (s, e) => ShowFromTray();
            _tray.BalloonTipClicked += (s, e) => ShowFromTray();
        }

        /// <summary>Windows açılışında pencere gösterilmeden tepside başlar.</summary>
        public async Task StartHiddenAsync()
        {
            var r = await _bt.GetRadioAsync();
            _hasBt = r.Exists;
            EnsureWatching();
        }

        public void ShowFromTray()
        {
            Show();
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Activate();
        }

        /// <summary>Pil sinyali hem otomatik bağlanma hem düşük pil uyarısı için gerekir.</summary>
        private void EnsureWatching()
        {
            if (_hasBt && !_bat.Running && (_set.AutoConnect || _set.LowBattery)) StartBattery();
        }

        private void Balloon(string title, string text)
        {
            try { _tray?.ShowBalloonTip(6000, title, text, Forms.ToolTipIcon.Info); } catch { }
        }

        private void OnBackgroundSignal(AirPodsBatteryService.Status s)
        {
            bool appeared = (DateTime.Now - _lastSignal).TotalSeconds > 45;   // kutu yeni açıldı / kulaklık yeni takıldı
            _lastSignal = DateTime.Now;
            if (_tray != null)
            {
                string t = "AirPods" + (s.Left != null ? "  Sol %" + s.Left : "") + (s.Right != null ? "  Sağ %" + s.Right : "") + (s.Case != null ? "  Kutu %" + s.Case : "");
                _tray.Text = t.Length > 63 ? t.Substring(0, 63) : t;
            }
            if (s.Rssi < -62) return;   // uzaktaki kulaklık başkasının olabilir
            if (_set.LowBattery)
            {
                var low = _low.Check(s, _set.LowLevel);
                if (low != null) Balloon("AirPods pili azaldı", low + ". Kutusuna koyup şarj et.");
            }
            if (_set.AutoConnect && appeared && (DateTime.Now - _lastTry).TotalSeconds > 60) _ = ConnectAppleAsync(false);
        }

        private async Task ConnectAppleAsync(bool asked)
        {
            if (_connecting) return;
            _connecting = true; _lastTry = DateTime.Now;
            try
            {
                var dev = (await _bt.GetPairedAsync()).FirstOrDefault(d => d.IsApple);
                if (dev == null) { if (asked) Balloon("Eşleşmiş AirPods yok", "Uygulamayı açıp 'Bağla / Eşleştir' bölümünden ekle."); return; }
                bool was = dev.IsConnected;
                if (!was)
                {
                    var (ok, msg) = await _bt.TryConnectAsync(dev.Id);
                    if (!ok) { if (asked) Balloon("Bağlanılamadı", msg); return; }
                    await Task.Delay(1500);
                }
                var best = _audio.FindBestHeadphone(dev.Name);
                if (best != null && (!was || asked)) _audio.SetDefault(best.Id, true);
                if (!was || asked) Balloon(dev.Name + " bağlandı", best != null ? "Ses artık kulaklıktan geliyor." : "Ses çıkışını 'Ses Ayarı' bölümünden seçebilirsin.");
            }
            catch (Exception ex) { if (asked) Balloon("Bağlanılamadı", ex.Message); }
            finally { _connecting = false; }
        }

        private void Setting_Changed(object sender, RoutedEventArgs e)
        {
            if (_setLock) return;
            _set.Tray = ChkTray.IsChecked == true;
            _set.AutoConnect = ChkAuto.IsChecked == true;
            _set.LowBattery = ChkLow.IsChecked == true;
            if (CmbLow.SelectedItem is ComboBoxItem i && int.TryParse(i.Tag as string, out var n)) _set.LowLevel = n;
            _set.Save();
            TxtSet.Text = "";
            if (ReferenceEquals(sender, ChkStartup) && !AppSettings.SetStartWithWindows(ChkStartup.IsChecked == true))
                TxtSet.Text = "⚠ Windows açılış ayarı değiştirilemedi.";
            else if ((_set.AutoConnect || _set.LowBattery) && !_hasBt)
                TxtSet.Text = "Otomatik bağlanma ve pil uyarısı için bilgisayarda Bluetooth gerekir.";
            EnsureWatching();
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            if (!_exit && _set.Tray)
            {
                e.Cancel = true; Hide();
                if (!_set.TrayHintShown)
                {
                    _set.TrayHintShown = true; _set.Save();
                    Balloon("Kulaklık Bağla arka planda", "Saatin yanındaki simgeden açabilir veya tamamen kapatabilirsin.");
                }
                return;
            }
            base.OnClosing(e);
        }

        protected override void OnClosed(EventArgs e)
        {
            base.OnClosed(e);
            if (_tray != null) { _tray.Visible = false; _tray.Dispose(); _tray = null; }
            Application.Current.Shutdown();
        }
    }
}
