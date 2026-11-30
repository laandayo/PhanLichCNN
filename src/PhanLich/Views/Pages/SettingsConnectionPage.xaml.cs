using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using PhanLich.Database;
using PhanLich.Settings;
using PhanLich.Themes;
using PhanLich.ViewModels;

namespace PhanLich.Views.Pages;

public partial class SettingsConnectionPage : UserControl
{
    private readonly AppShellController _shell;
    private bool _syncingUi;

    public SettingsConnectionPage(AppShellController shell)
    {
        InitializeComponent();
        _shell = shell;
        _shell.StateChanged += RefreshFromShell;
        LoadControlsFromSettings(includeConnectionFields: true);
        RefreshFromShell();
    }

    private void LoadControlsFromSettings(bool includeConnectionFields)
    {
        _syncingUi = true;
        try
        {
            var s = _shell.Settings;
            if (includeConnectionFields)
            {
                ServerBox.Text = s.LastServer;
                DatabaseBox.Text = s.LastDatabase;
                WindowsAuthCheck.IsChecked = s.UseWindowsAuthentication;
                UserBox.Text = s.LastUserName;
            }

            RememberConnCheck.IsChecked = s.RememberConnectionInfo;
            ThemeModeBox.SelectedIndex = s.IsDarkTheme ? 1 : 0;
            FontSizeBox.SelectedIndex = s.BaseFontSize switch
            {
                <= 12.2 => 0,
                >= 14.0 => 2,
                _ => 1
            };

            DefaultStartTimeBox.Text = $"{s.DefaultStartHour:D2}:{s.DefaultStartMinute:D2}";
            DefaultEndTimeBox.Text = $"{s.DefaultEndHour:D2}:{s.DefaultEndMinute:D2}";
            DefaultLocationBox.Text = s.DefaultLocation;
            DefaultBlockTeacherCheck.IsChecked = s.BlockTeacherDoubleBooking;
            AutoLoadExplorerCheck.IsChecked = s.AutoLoadExplorerOnConnect;
            SettingsPathText.Text = _shell.SettingsService.ActiveFilePath;
            ApplyAuthInputState();
        }
        finally { _syncingUi = false; }
    }

    public void RefreshFromShell()
    {
        _syncingUi = true;
        try
        {
            var idle = _shell.IsIdle;
            TestConnBtn.IsEnabled = idle;
            DiscoverBtn.IsEnabled = idle;
            ConnStatusText.Text = _shell.ConnectionBanner;
            CompatStatusText.Text = _shell.CompatibilityBanner;
            CapabilityListBox.ItemsSource = _shell.CapabilityLines;
            ThemeModeBox.SelectedIndex = ThemeManager.IsDark ? 1 : 0;
            SettingsPathText.Text = _shell.SettingsService.ActiveFilePath;
        }
        finally { _syncingUi = false; }
    }

    private void AuthMode_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        ApplyAuthInputState();
    }

    private void ApplyAuthInputState()
    {
        if (UserBox is null || PasswordBox is null || WindowsAuthCheck is null) return;
        var winAuth = WindowsAuthCheck.IsChecked == true;
        UserBox.IsEnabled = !winAuth;
        PasswordBox.IsEnabled = !winAuth;
    }

    private SqlConnectionSettings ReadCandidateConnection()
    {
        _shell.Settings.RememberConnectionInfo = RememberConnCheck.IsChecked == true;
        return new SqlConnectionSettings(
            ServerBox.Text,
            DatabaseBox.Text,
            WindowsAuthCheck.IsChecked == true,
            UserBox.Text,
            PasswordBox.Password);
    }

    private async void TestConn_Click(object sender, RoutedEventArgs e)
    {
        var dbs = await _shell.TestConnectionAsync(ReadCandidateConnection());
        if (dbs.Count > 0)
        {
            var currentText = DatabaseBox.Text;
            DatabaseBox.ItemsSource = dbs;
            DatabaseBox.Text = currentText;
        }
    }

    private async void Discover_Click(object sender, RoutedEventArgs e)
    {
        var candidate = ReadCandidateConnection();
        if (string.IsNullOrWhiteSpace(candidate.Database))
        {
            var dbs = await _shell.TestConnectionAsync(candidate);
            if (dbs.Count > 0)
            {
                DatabaseBox.ItemsSource = dbs;
                DatabaseBox.IsDropDownOpen = true;
            }
            return;
        }

        var wasReadyBefore = _shell.CanEnterScheduling;
        var ok = await _shell.DiscoverDatabaseAsync(candidate);
        if (ok && !wasReadyBefore)
            _shell.RequestNavigate(AppPageId.Overview);
    }

    private void ThemeModeBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || _syncingUi) return;
        var tag = (ThemeModeBox.SelectedItem as ComboBoxItem)?.Tag?.ToString();
        _shell.Settings.Theme = string.Equals(tag, "Dark", StringComparison.OrdinalIgnoreCase) ? "Dark" : "Light";
        _shell.SaveAndApplySettings();
    }

    private void FontSizeBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || _syncingUi) return;
        var tag = (FontSizeBox.SelectedItem as ComboBoxItem)?.Tag?.ToString();
        if (double.TryParse(tag, NumberStyles.Float, CultureInfo.InvariantCulture, out var size))
        {
            _shell.Settings.BaseFontSize = size;
            _shell.SaveAndApplySettings();
        }
    }

    private void SaveSettings_Click(object sender, RoutedEventArgs e)
    {
        if (!TryParseHourMinute(DefaultStartTimeBox.Text, out var sh, out var sm))
        {
            _shell.RequestMessage("Giờ bắt đầu mặc định không hợp lệ. Hãy nhập theo định dạng HH:mm (ví dụ: 08:00).");
            return;
        }
        if (!TryParseHourMinute(DefaultEndTimeBox.Text, out var eh, out var em))
        {
            _shell.RequestMessage("Giờ kết thúc mặc định không hợp lệ. Hãy nhập theo định dạng HH:mm (ví dụ: 17:00).");
            return;
        }

        var s = _shell.Settings;
        s.RememberConnectionInfo = RememberConnCheck.IsChecked == true;
        s.Theme = ThemeModeBox.SelectedIndex == 1 ? "Dark" : "Light";
        s.DefaultStartHour = sh;
        s.DefaultStartMinute = sm;
        s.DefaultEndHour = eh;
        s.DefaultEndMinute = em;
        s.DefaultLocation = DefaultLocationBox.Text.Trim();
        s.BlockTeacherDoubleBooking = DefaultBlockTeacherCheck.IsChecked == true;
        s.AutoLoadExplorerOnConnect = AutoLoadExplorerCheck.IsChecked == true;

        _shell.SaveAndApplySettings();
        LoadControlsFromSettings(includeConnectionFields: false);
        _shell.RequestMessage($"Đã lưu cài đặt thành công vào:\n{_shell.SettingsService.ActiveFilePath}");
    }

    private void ResetDefaults_Click(object sender, RoutedEventArgs e)
    {
        var fresh = new AppSettings
        {
            LastServer = _shell.Settings.LastServer,
            LastDatabase = _shell.Settings.LastDatabase,
            UseWindowsAuthentication = _shell.Settings.UseWindowsAuthentication,
            LastUserName = _shell.Settings.LastUserName
        };
        _shell.Settings.Theme = fresh.Theme;
        _shell.Settings.BaseFontSize = fresh.BaseFontSize;
        _shell.Settings.DefaultStartHour = fresh.DefaultStartHour;
        _shell.Settings.DefaultStartMinute = fresh.DefaultStartMinute;
        _shell.Settings.DefaultEndHour = fresh.DefaultEndHour;
        _shell.Settings.DefaultEndMinute = fresh.DefaultEndMinute;
        _shell.Settings.DefaultLocation = fresh.DefaultLocation;
        _shell.Settings.BlockTeacherDoubleBooking = fresh.BlockTeacherDoubleBooking;
        _shell.Settings.AutoLoadExplorerOnConnect = fresh.AutoLoadExplorerOnConnect;

        _shell.SaveAndApplySettings();
        LoadControlsFromSettings(includeConnectionFields: false);
    }

    private void OpenSettingsFile_Click(object sender, RoutedEventArgs e)
    {
        _shell.SettingsService.TrySave(_shell.Settings);
        OpenPathSafely(_shell.SettingsService.ActiveFilePath);
    }

    private void OpenLogsDir_Click(object sender, RoutedEventArgs e)
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PhanLich", "logs");
        try { Directory.CreateDirectory(dir); } catch { }
        OpenPathSafely(dir);
    }

    private void CopySettingsPath_Click(object sender, RoutedEventArgs e) =>
        DataGridContextHelper.CopyToClipboard(_shell.SettingsService.ActiveFilePath);

    private void CtxCopyCapLine_Click(object sender, RoutedEventArgs e) =>
        DataGridContextHelper.CopyToClipboard(CapabilityListBox.SelectedItem?.ToString());

    private void CtxCopyAllCaps_Click(object sender, RoutedEventArgs e) =>
        DataGridContextHelper.CopyToClipboard(string.Join(Environment.NewLine, _shell.CapabilityLines));

    private void OpenPathSafely(string target)
    {
        try
        {
            Process.Start(new ProcessStartInfo { FileName = target, UseShellExecute = true });
        }
        catch (Exception ex)
        {
            _shell.ReportError("Không mở được đường dẫn", ex);
        }
    }

    private static bool TryParseHourMinute(string? input, out int hour, out int minute)
    {
        hour = 8;
        minute = 0;
        if (string.IsNullOrWhiteSpace(input)) return false;
        var parts = input.Trim().Split(':');
        if (parts.Length != 2) return false;
        if (!int.TryParse(parts[0], out hour) || !int.TryParse(parts[1], out minute)) return false;
        return hour is >= 0 and <= 23 && minute is >= 0 and <= 59;
    }
}
