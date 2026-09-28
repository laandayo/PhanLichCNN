using System.Windows;

namespace PhanLich;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PhanLich", "logs");
        try
        {
            Directory.CreateDirectory(directory);
            File.AppendAllText(Path.Combine(directory, $"app-{DateTime.Now:yyyy-MM-dd}.log"), $"{DateTimeOffset.Now:O} application startup{Environment.NewLine}");
        }
        catch (IOException) { /* unavailable local logging must not stop the app */ }
        catch (UnauthorizedAccessException) { /* unavailable local logging must not stop the app */ }
    }
}
