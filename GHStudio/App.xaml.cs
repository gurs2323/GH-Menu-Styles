using System.Windows;

namespace GHStudio
{
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            DispatcherUnhandledException += (s, a) =>
            {
                MessageBox.Show(a.Exception.Message, "GH Menu Styles Studio", MessageBoxButton.OK, MessageBoxImage.Warning);
                a.Handled = true;
            };
            base.OnStartup(e);
        }
    }
}
