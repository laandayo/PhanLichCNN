namespace PhanLich.Settings;

public sealed class AppSettings
{
    public static string AppVersion => AppMetadata.Version;

    public string Theme { get; set; } = "Light";
    public bool IsSidebarCollapsed { get; set; } = false;
    public bool RememberConnectionInfo { get; set; } = true;
    public string LastServer { get; set; } = string.Empty;
    public string LastDatabase { get; set; } = string.Empty;
    public bool UseWindowsAuthentication { get; set; } = true;
    public string LastUserName { get; set; } = string.Empty;
    public string LastPasswordProtected { get; set; } = string.Empty;

    public bool CompanionDbEnabled { get; set; } = false;
    public string CompanionServer { get; set; } = string.Empty;
    public string CompanionDatabase { get; set; } = "PhanLich_Support";
    public bool CompanionUseWindowsAuthentication { get; set; } = true;
    public string CompanionUserName { get; set; } = string.Empty;
    public string CompanionPasswordProtected { get; set; } = string.Empty;

    public string LegacyCopySourceDatabase { get; set; } = string.Empty;
    public string LegacyCopyTargetDatabase { get; set; } = "gplx_csdt";
    public string LegacyCopySiblingDatabase { get; set; } = string.Empty;
    public string LegacyCopyTargetCsdt { get; set; } = "44001";
    public bool LegacyCopyBackupEnabled { get; set; } = true;
    public string LegacyCopyBackupFolder { get; set; } = @"D:\GPLX_2026_back_2025CopyDoima";
    public string LegacyCopyTargetImageRoot { get; set; } = string.Empty;
    public string LegacyCopyChonInMode { get; set; } = "Auto";

    public int DefaultStartHour { get; set; } = 8;
    public int DefaultStartMinute { get; set; } = 0;
    public int DefaultEndHour { get; set; } = 17;
    public int DefaultEndMinute { get; set; } = 0;
    public string DefaultLocation { get; set; } = "Sân tập lái";
    public bool BlockTeacherDoubleBooking { get; set; } = true;
    public bool AutoLoadExplorerOnConnect { get; set; } = true;
    public double BaseFontSize { get; set; } = 13.0;

    public bool IsDarkTheme => string.Equals(Theme, "Dark", StringComparison.OrdinalIgnoreCase);

    public AppSettings Sanitize()
    {
        Theme = IsDarkTheme ? "Dark" : "Light";
        DefaultStartHour = Math.Clamp(DefaultStartHour, 0, 23);
        DefaultStartMinute = Math.Clamp(DefaultStartMinute, 0, 59);
        DefaultEndHour = Math.Clamp(DefaultEndHour, 0, 23);
        DefaultEndMinute = Math.Clamp(DefaultEndMinute, 0, 59);
        BaseFontSize = Math.Clamp(BaseFontSize, 11.5, 16.0);
        if (string.IsNullOrWhiteSpace(DefaultLocation)) DefaultLocation = "Sân tập lái";
        if (string.IsNullOrWhiteSpace(CompanionDatabase)) CompanionDatabase = "PhanLich_Support";
        if (string.IsNullOrWhiteSpace(LegacyCopyTargetDatabase)) LegacyCopyTargetDatabase = "gplx_csdt";
        if (string.IsNullOrWhiteSpace(LegacyCopyTargetCsdt)) LegacyCopyTargetCsdt = "44001";
        if (string.IsNullOrWhiteSpace(LegacyCopyBackupFolder)) LegacyCopyBackupFolder = @"D:\GPLX_2026_back_2025CopyDoima";
        if (string.IsNullOrWhiteSpace(LegacyCopyChonInMode)) LegacyCopyChonInMode = "Auto";
        return this;
    }
}
