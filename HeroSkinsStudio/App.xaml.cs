using System.Windows;

namespace HeroSkinsStudio
{
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            DispatcherUnhandledException += (s, a) =>
            {
                MessageBox.Show(a.Exception.Message, "Hero Skins Studio", MessageBoxButton.OK, MessageBoxImage.Warning);
                a.Handled = true;
            };
            base.OnStartup(e);
        }
    }
}
