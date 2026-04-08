using System.Windows;
using AnimalTreatmentManager.Storage;

namespace AnimalTreatmentManager.DataLoader;

public partial class App : Application
{
    public bool ExitAfterAction { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        DotEnvLoader.LoadDefault();
        var args = e.Args ?? Array.Empty<string>();
        ExitAfterAction = args.Any(a => string.Equals(a, "--exit-after-action", StringComparison.OrdinalIgnoreCase));

        DispatcherUnhandledException += (_, a) =>
        {
            try
            {
                MessageBox.Show(
                    a.Exception.ToString(),
                    "Unhandled error — Animal Treatment Data Loader",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
            catch
            {
                /* ignore */
            }
            a.Handled = true;
        };

        base.OnStartup(e);
    }
}
