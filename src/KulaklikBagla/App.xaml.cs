using System.Windows;
using System.Windows.Threading;

namespace KulaklikBagla
{
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            DispatcherUnhandledException += OnError;
            base.OnStartup(e);
        }

        private void OnError(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            MessageBox.Show("Beklenmeyen bir hata oluştu:\n\n" + e.Exception.Message, "Kulaklık Bağla",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            e.Handled = true;
        }
    }
}
