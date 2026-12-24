using System.IO;
using System.Windows;
using PhanLich.Settings;
using PhanLich.Themes;
using PhanLich.Views;

namespace PhanLich;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var settingsService = new AppSettingsService();
        var settings = settingsService.Load();
        ThemeManager.ApplyTheme(settings.IsDarkTheme);

        var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PhanLich", "logs");
        try
        {
            Directory.CreateDirectory(directory);
            File.AppendAllText(Path.Combine(directory, $"app-{DateTime.Now:yyyy-MM-dd}.log"), $"{DateTimeOffset.Now:O} application startup{Environment.NewLine}");
        }
        catch (IOException) { /* unavailable local logging must not stop the app */ }
        catch (UnauthorizedAccessException) { /* unavailable local logging must not stop the app */ }

        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        var mainOpened = false;
        var intro = new IntroSplashWindow();

        void OpenMainWindowOnce()
        {
            if (mainOpened) return;
            mainOpened = true;

            var mainWindow = new MainWindow();
            MainWindow = mainWindow;
            ShutdownMode = ShutdownMode.OnMainWindowClose;
            mainWindow.WindowState = WindowState.Maximized;
            mainWindow.Show();
            mainWindow.Activate();

            if (intro.IsVisible)
                intro.Close();
        }

        intro.IntroCompleted += OpenMainWindowOnce;
        intro.Show();
    }
}
