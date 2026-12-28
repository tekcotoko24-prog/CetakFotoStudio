using System.IO;
using System.Windows;

namespace CetakFotoStudio;

public partial class App : System.Windows.Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += (s, ex) =>
        {
            var detail = ex.Exception.InnerException != null
                ? $"{ex.Exception.Message}\n\nDetail: {ex.Exception.InnerException.Message}"
                : ex.Exception.Message;
            try
            {
                var logDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CetakFotoStudio");
                Directory.CreateDirectory(logDir);
                File.AppendAllText(Path.Combine(logDir, "error.log"), $"[{DateTime.Now:O}] {ex.Exception}\n\n");
            }
            catch { }

            System.Windows.MessageBox.Show(
                $"Terjadi kesalahan:\n{detail}",
                "CetakFoto Studio",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            ex.Handled = true;
        };
    }
}
