using System;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using KulaklikBagla.Services;

namespace KulaklikBagla
{
    public partial class App : Application
    {
        private Mutex _single;
        private EventWaitHandle _show;

        protected override void OnStartup(StartupEventArgs e)
        {
            DispatcherUnhandledException += OnError;
            base.OnStartup(e);

            // Uygulama zaten tepside çalışıyorsa ikinci kopya açılmaz, var olan pencere öne gelir
            _single = new Mutex(true, @"Local\KulaklikBagla.Tek", out bool first);
            _show = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\KulaklikBagla.Goster");
            if (!first) { _show.Set(); Shutdown(); return; }

            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var w = new MainWindow();
            MainWindow = w;
            if (e.Args.Contains(AppSettings.BackgroundArg)) _ = w.StartHiddenAsync();
            else w.Show();

            new Thread(() => { while (_show.WaitOne()) Dispatcher.BeginInvoke(new Action(w.ShowFromTray)); }) { IsBackground = true }.Start();
        }

        private void OnError(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            MessageBox.Show("Beklenmeyen bir hata oluştu:\n\n" + e.Exception.Message, "Kulaklık Bağla",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            e.Handled = true;
        }
    }
}
