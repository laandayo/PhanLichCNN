using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using PhanLich.Database;
using PhanLich.Models;

namespace PhanLich.ViewModels;

public sealed class LegacyCourseCopyViewModel : INotifyPropertyChanged
{
    private readonly LegacyCourseMigrationRepository _repository;
    private bool _isBusy;
    private double _progressValue;
    private string _progressText = "Sẵn sàng.";
    private string _selectedSourceDatabase = string.Empty;
    private string _selectedTargetDatabase = "gplx_csdt";
    private string _siblingDatabase = string.Empty;
    private string _targetCsdt = "44001";
    private string _hangGplxInput = string.Empty;
    private bool _backupTargetBeforeCopy = true;
    private string _backupFolder = @"D:\GPLX_2026_back_2025CopyDoima";
    private string _targetImageRootOverride = string.Empty;
    private LegacyChonInGplxMode _chonInMode = LegacyChonInGplxMode.Auto;
    private LegacyCourseSourceInfo? _selectedCourse;
    private LegacyCoursePreflightReport? _preflightReport;
    private LegacyCourseComparisonReport? _comparisonReport;
    private int _copiedStudentCount;
    private int _copiedPhotoCount;
    private string _elapsedDisplay = "00:00";

    public ObservableCollection<string> AvailableDatabases { get; } = [];
    public ObservableCollection<LegacyCourseSourceInfo> SourceCourses { get; } = [];
    public ObservableCollection<LegacyCourseSourceInfo> TargetCourses { get; } = [];
    public ObservableCollection<string> LogLines { get; } = [];

    public bool IsBusy
    {
        get => _isBusy;
        private set { if (_isBusy == value) return; _isBusy = value; OnPropertyChanged(); }
    }

    public double ProgressValue
    {
        get => _progressValue;
        private set { if (Math.Abs(_progressValue - value) < 0.01) return; _progressValue = value; OnPropertyChanged(); }
    }

    public string ProgressText
    {
        get => _progressText;
        private set { if (_progressText == value) return; _progressText = value; OnPropertyChanged(); }
    }

    public string SelectedSourceDatabase
    {
        get => _selectedSourceDatabase;
        set { var v = value?.Trim() ?? string.Empty; if (_selectedSourceDatabase == v) return; _selectedSourceDatabase = v; OnPropertyChanged(); }
    }

    public string SelectedTargetDatabase
    {
        get => _selectedTargetDatabase;
        set { var v = value?.Trim() ?? string.Empty; if (_selectedTargetDatabase == v) return; _selectedTargetDatabase = v; OnPropertyChanged(); }
    }

    public string SiblingDatabase
    {
        get => _siblingDatabase;
        set { var v = value?.Trim() ?? string.Empty; if (_siblingDatabase == v) return; _siblingDatabase = v; OnPropertyChanged(); }
    }

    public string TargetCsdt
    {
        get => _targetCsdt;
        set { var v = value?.Trim() ?? string.Empty; if (_targetCsdt == v) return; _targetCsdt = v; OnPropertyChanged(); }
    }

    public string HangGplxInput
    {
        get => _hangGplxInput;
        set { var v = value?.Trim() ?? string.Empty; if (_hangGplxInput == v) return; _hangGplxInput = v; OnPropertyChanged(); }
    }

    public bool BackupTargetBeforeCopy
    {
        get => _backupTargetBeforeCopy;
        set { if (_backupTargetBeforeCopy == value) return; _backupTargetBeforeCopy = value; OnPropertyChanged(); }
    }

    public string BackupFolder
    {
        get => _backupFolder;
        set { var v = value?.Trim() ?? string.Empty; if (_backupFolder == v) return; _backupFolder = v; OnPropertyChanged(); }
    }

    public string TargetImageRootOverride
    {
        get => _targetImageRootOverride;
        set { var v = value?.Trim() ?? string.Empty; if (_targetImageRootOverride == v) return; _targetImageRootOverride = v; OnPropertyChanged(); }
    }

    public LegacyChonInGplxMode ChonInMode
    {
        get => _chonInMode;
        set { if (_chonInMode == value) return; _chonInMode = value; OnPropertyChanged(); }
    }

    public LegacyCourseSourceInfo? SelectedCourse
    {
        get => _selectedCourse;
        set { if (ReferenceEquals(_selectedCourse, value)) return; _selectedCourse = value; OnPropertyChanged(); }
    }

    public LegacyCoursePreflightReport? PreflightReport
    {
        get => _preflightReport;
        private set { _preflightReport = value; OnPropertyChanged(); }
    }

    public LegacyCourseComparisonReport? ComparisonReport
    {
        get => _comparisonReport;
        private set { _comparisonReport = value; OnPropertyChanged(); }
    }

    public int CopiedStudentCount
    {
        get => _copiedStudentCount;
        private set { if (_copiedStudentCount == value) return; _copiedStudentCount = value; OnPropertyChanged(); }
    }

    public int CopiedPhotoCount
    {
        get => _copiedPhotoCount;
        private set { if (_copiedPhotoCount == value) return; _copiedPhotoCount = value; OnPropertyChanged(); }
    }

    public string ElapsedDisplay
    {
        get => _elapsedDisplay;
        private set { if (_elapsedDisplay == value) return; _elapsedDisplay = value; OnPropertyChanged(); }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public LegacyCourseCopyViewModel(LegacyCourseMigrationRepository repository)
    {
        _repository = repository;
    }

    public void ResetSession()
    {
        AvailableDatabases.Clear();
        SourceCourses.Clear();
        TargetCourses.Clear();
        SelectedCourse = null;
        PreflightReport = null;
        ComparisonReport = null;
        ProgressValue = 0;
        ProgressText = "Chưa kết nối SQL Server.";
    }

    public void ClearLogs()
    {
        LogLines.Clear();
        OnPropertyChanged(nameof(LogLines));
    }

    public string ExportLogsText() => string.Join(Environment.NewLine, LogLines);

    public async Task LoadDatabasesAsync(SqlConnectionSettings baseSettings, CancellationToken ct = default)
    {
        IsBusy = true;
        try
        {
            var dbs = await _repository.ListServerDatabasesAsync(baseSettings, ct);
            AvailableDatabases.Clear();
            foreach (var db in dbs)
                AvailableDatabases.Add(db);

            if (string.IsNullOrWhiteSpace(_selectedSourceDatabase))
            {
                _selectedSourceDatabase = !string.IsNullOrWhiteSpace(baseSettings.Database)
                    ? baseSettings.Database.Trim()
                    : (dbs.FirstOrDefault(d => d.Contains("MOTO", StringComparison.OrdinalIgnoreCase) || d.Contains("OTO", StringComparison.OrdinalIgnoreCase)) ?? string.Empty);
                OnPropertyChanged(nameof(SelectedSourceDatabase));
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task LoadSourceCoursesAsync(SqlConnectionSettings baseSettings, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(_selectedSourceDatabase))
            throw new InvalidOperationException("Chưa chọn Database nguồn.");

        IsBusy = true;
        try
        {
            var courses = await _repository.LoadSourceCoursesAsync(baseSettings, _selectedSourceDatabase, ct);
            SourceCourses.Clear();
            foreach (var c in courses)
                SourceCourses.Add(c);

            SelectedCourse = SourceCourses.FirstOrDefault();
            if (SelectedCourse is not null)
                HangGplxInput = SelectedCourse.HangGPLX;
            else
                PreflightReport = null;
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task LoadTargetCoursesAsync(SqlConnectionSettings baseSettings, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(_selectedTargetDatabase))
        {
            TargetCourses.Clear();
            return;
        }

        try
        {
            var courses = await _repository.LoadSourceCoursesAsync(baseSettings, _selectedTargetDatabase, ct);
            TargetCourses.Clear();
            foreach (var c in courses)
                TargetCourses.Add(c);
        }
        catch
        {
            TargetCourses.Clear();
        }
    }

    public LegacyCourseCopyOptions BuildOptions() =>
        new(
            SourceDatabase: _selectedSourceDatabase,
            TargetDatabase: _selectedTargetDatabase,
            SiblingNewDatabase: _siblingDatabase,
            TargetCsdt: _targetCsdt,
            HangGplxOverride: _hangGplxInput,
            BackupTargetBeforeCopy: _backupTargetBeforeCopy,
            BackupFolder: _backupFolder,
            TargetImageRootOverride: string.IsNullOrWhiteSpace(_targetImageRootOverride) ? null : _targetImageRootOverride,
            ChonInGplxMode: _chonInMode);

    public async Task CompareSelectedCourseAsync(
        SqlConnectionSettings baseSettings,
        string? explicitTargetMaKH = null,
        CancellationToken ct = default)
    {
        if (SelectedCourse is null)
        {
            ComparisonReport = null;
            return;
        }

        IsBusy = true;
        try
        {
            ComparisonReport = await _repository.CompareCourseParityAsync(
                baseSettings,
                BuildOptions(),
                SelectedCourse.MaKH,
                explicitTargetMaKH,
                ct);
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task<int> FixTargetChonInGplxAsync(
        SqlConnectionSettings baseSettings,
        string targetMaKH,
        int chonInValue,
        CancellationToken ct = default)
    {
        IsBusy = true;
        try
        {
            return await _repository.UpdateTargetCourseChonInGplxAsync(
                baseSettings,
                _selectedTargetDatabase,
                targetMaKH,
                chonInValue,
                ct);
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task RefreshPreflightAsync(SqlConnectionSettings baseSettings, CancellationToken ct = default)
    {
        if (SelectedCourse is null)
        {
            PreflightReport = null;
            return;
        }

        IsBusy = true;
        try
        {
            PreflightReport = await _repository.InspectPreflightAsync(baseSettings, BuildOptions(), SelectedCourse.MaKH, ct);
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task<LegacyCourseCopyResult> ExecuteCopyAsync(
        SqlConnectionSettings baseSettings,
        Action<string> appendLogOnUi,
        CancellationToken ct = default)
    {
        if (SelectedCourse is null)
            throw new InvalidOperationException("Chưa chọn khóa học nguồn để copy.");

        IsBusy = true;
        ProgressValue = 0;
        ProgressText = "Đang khởi tạo…";

        try
        {
            var progress = new Progress<(double Pct, string Step)>(p =>
            {
                ProgressValue = p.Pct;
                ProgressText = p.Step;
            });

            var result = await _repository.ExecuteCopyCourseAsync(
                baseSettings,
                BuildOptions(),
                SelectedCourse.MaKH,
                appendLogOnUi,
                progress,
                ct);

            CopiedStudentCount = result.HoSoCount;
            CopiedPhotoCount = result.PhotosCopied;
            ElapsedDisplay = $"{(int)result.Elapsed.TotalMinutes:D2}:{result.Elapsed.Seconds:D2}";
            ProgressValue = 100;
            ProgressText = $"Hoàn thành · MaKH mới = {result.FinalMaKH}";
            return result;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
