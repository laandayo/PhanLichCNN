using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using PhanLich.Database;
using PhanLich.Excel;
using PhanLich.Models;

namespace PhanLich.ViewModels;

public sealed class StudentAdmissionWorkspaceViewModel : INotifyPropertyChanged
{
    private readonly IStudentAdmissionRepository _repository;
    private readonly StudentAdmissionExcelService _excel = new();

    private IReadOnlyList<DvhcItem> _dvhcCatalog = [];
    private IReadOnlyList<ProvinceOption> _provinces = [];
    private IReadOnlyList<LicenseClassOption> _licenseClasses = [];
    private IReadOnlyList<LicenseClassOption> _trainingClasses = [];
    private Dictionary<string, string> _provinceNameByCode = new(StringComparer.OrdinalIgnoreCase);
    private DvhcMatcher? _matcher;
    private bool _catalogLoaded;

    private IReadOnlyList<ExcelStudentAdmissionRawRow> _rawExcelRows = [];
    private IReadOnlyList<ExcelSheetInspection> _fileSheets = [];
    private IReadOnlyList<string> _selectedSheets = [];
    private string? _importFilePath;

    private bool _isBusy;
    private string _selectedHangGplx = string.Empty;
    private string _selectedHangDaoTao = string.Empty;
    private int _upgradeSoNamLaiXe = 5;
    private int _upgradeSoKmLaiXe = 50000;
    private string _upgradeHangGplxDaCo = string.Empty;
    private string _upgradeDvCapGplx = "44";
    private string _defaultNgayCapText = DateTime.Today.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
    private bool _autoNoiCapFromDvhcProvince = true;
    private string _defaultNoiCapCode = "44";
    private bool _autoFixGenderFromCccd = true;
    private bool _uppercaseFullNames = true;
    private bool _autoResequenceSoHoSoOnSort = true;
    private AdmissionSortMode _currentSortMode = AdmissionSortMode.ExcelOriginal;
    private string _statusMessage = "Bước 1: Chọn Khóa học cần thu nhận hồ sơ, sau đó nạp file Excel / CSV danh sách người học.";
    private bool _suppressRowCallbacks;

    public ObservableCollection<StudentAdmissionPreviewRow> PreviewRows { get; } = [];
    public ObservableCollection<CourseStudentRecord> ExistingCourseStudents { get; } = [];

    public Course? CurrentCourse { get; private set; }
    public AdmissionCourseMetadata? CourseMetadata { get; private set; }
    public IReadOnlyList<DvhcItem> DvhcCatalog => _dvhcCatalog;
    public IReadOnlyList<ProvinceOption> Provinces => _provinces;
    public IReadOnlyList<LicenseClassOption> LicenseClasses => _licenseClasses;
    public IReadOnlyList<LicenseClassOption> TrainingClasses => _trainingClasses;

    public string? ImportFilePath => _importFilePath;
    public IReadOnlyList<ExcelStudentAdmissionRawRow> LastImportedRawRows => _rawExcelRows;
    public IReadOnlyList<ExcelSheetInspection> FileSheets => _fileSheets;
    public IReadOnlyList<string> SelectedSheets => _selectedSheets;
    public bool CanSwitchSheet => !string.IsNullOrWhiteSpace(_importFilePath) && _fileSheets.Count > 1;
    public bool HasLoadedFile => _rawExcelRows.Count > 0;

    public string ImportFileBadge => string.IsNullOrWhiteSpace(_importFilePath)
        ? "Chưa chọn file Excel / CSV hồ sơ học viên"
        : FormatFileBadge(_importFilePath, _rawExcelRows.Count, _fileSheets, _selectedSheets);

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (_isBusy == value) return;
            _isBusy = value;
            OnPropertyChanged();
        }
    }

    public string SelectedHangGPLX
    {
        get => _selectedHangGplx;
        set
        {
            var cleaned = value?.Trim() ?? string.Empty;
            if (_selectedHangGplx == cleaned) return;
            _selectedHangGplx = cleaned;
            OnPropertyChanged();
            ReevaluateAllRows();
        }
    }

    public string SelectedHangDaoTao
    {
        get => _selectedHangDaoTao;
        set
        {
            var cleaned = value?.Trim() ?? string.Empty;
            if (_selectedHangDaoTao == cleaned) return;
            _selectedHangDaoTao = cleaned;
            _upgradeHangGplxDaCo = UpgradeCourseHelper.ExtractSourceLicenseClass(cleaned);
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsUpgradeCourse));
            OnPropertyChanged(nameof(UpgradeHangGplxDaCo));
            ReevaluateAllRows();
        }
    }

    public bool IsUpgradeCourse => UpgradeCourseHelper.IsUpgradeCourse(_selectedHangDaoTao);

    public int UpgradeSoNamLaiXe
    {
        get => _upgradeSoNamLaiXe;
        set
        {
            var normalized = Math.Max(value, 1);
            if (_upgradeSoNamLaiXe == normalized) return;
            _upgradeSoNamLaiXe = normalized;
            OnPropertyChanged();
        }
    }

    public int UpgradeSoKmLaiXe
    {
        get => _upgradeSoKmLaiXe;
        set
        {
            var normalized = Math.Max(value, 1000);
            if (_upgradeSoKmLaiXe == normalized) return;
            _upgradeSoKmLaiXe = normalized;
            OnPropertyChanged();
        }
    }

    public string UpgradeHangGplxDaCo
    {
        get => _upgradeHangGplxDaCo;
        set
        {
            var cleaned = value?.Trim() ?? string.Empty;
            if (_upgradeHangGplxDaCo == cleaned) return;
            _upgradeHangGplxDaCo = cleaned;
            OnPropertyChanged();
        }
    }

    public string UpgradeDvCapGplx
    {
        get => _upgradeDvCapGplx;
        set
        {
            var cleaned = value?.Trim() ?? string.Empty;
            if (_upgradeDvCapGplx == cleaned) return;
            _upgradeDvCapGplx = cleaned;
            OnPropertyChanged();
        }
    }

    public string DefaultNgayCapText
    {
        get => _defaultNgayCapText;
        set
        {
            var cleaned = value?.Trim() ?? string.Empty;
            if (_defaultNgayCapText == cleaned) return;
            _defaultNgayCapText = cleaned;
            OnPropertyChanged();
            RefreshNonManualDefaultsAndValidate();
        }
    }

    public bool AutoNoiCapFromDvhcProvince
    {
        get => _autoNoiCapFromDvhcProvince;
        set
        {
            if (_autoNoiCapFromDvhcProvince == value) return;
            _autoNoiCapFromDvhcProvince = value;
            OnPropertyChanged();
            RefreshNonManualDefaultsAndValidate();
        }
    }

    public string DefaultNoiCapCode
    {
        get => _defaultNoiCapCode;
        set
        {
            var cleaned = value?.Trim() ?? string.Empty;
            if (_defaultNoiCapCode == cleaned) return;
            _defaultNoiCapCode = cleaned;
            OnPropertyChanged();
            RefreshNonManualDefaultsAndValidate();
        }
    }

    public bool AutoFixGenderFromCccd
    {
        get => _autoFixGenderFromCccd;
        set
        {
            if (_autoFixGenderFromCccd == value) return;
            _autoFixGenderFromCccd = value;
            OnPropertyChanged();
            ApplyGenderRuleAndValidate();
        }
    }

    public bool UppercaseFullNames
    {
        get => _uppercaseFullNames;
        set
        {
            if (_uppercaseFullNames == value) return;
            _uppercaseFullNames = value;
            OnPropertyChanged();
            ApplyNameCasingToPreviewRows();
        }
    }

    public bool AutoResequenceSoHoSoOnSort
    {
        get => _autoResequenceSoHoSoOnSort;
        set
        {
            if (_autoResequenceSoHoSoOnSort == value) return;
            _autoResequenceSoHoSoOnSort = value;
            OnPropertyChanged();
            if (value && PreviewRows.Count > 0)
            {
                ResequenceSoHoSo(overwriteManual: false);
                ReevaluateAllRows();
            }
        }
    }

    public AdmissionSortMode CurrentSortMode => _currentSortMode;

    public string StatusMessage
    {
        get => _statusMessage;
        private set
        {
            if (_statusMessage == value) return;
            _statusMessage = value;
            OnPropertyChanged();
        }
    }

    public StudentAdmissionSummary Summary => new(
        TotalRows: PreviewRows.Count,
        ValidCount: PreviewRows.Count(r => r.Status == StudentAdmissionRowStatus.ValidReady),
        NoteCount: PreviewRows.Count(r => r.Status == StudentAdmissionRowStatus.ValidWithNote),
        ErrorCount: PreviewRows.Count(r => r.Status == StudentAdmissionRowStatus.InvalidError),
        UnmatchedDvhcCount: PreviewRows.Count(r => r.MatchedDvhc is null),
        DuplicateCccdCount: PreviewRows.Count(r => (r.IsAlreadyInCourse || r.IssuesText.Contains("CCCD", StringComparison.OrdinalIgnoreCase)) && r.Status == StudentAdmissionRowStatus.InvalidError),
        SelectedCount: PreviewRows.Count(r => r.IsSelectedToImport),
        ForceSelectedErrorCount: PreviewRows.Count(r => r.IsSelectedToImport && !r.CanImport));

    public ExistingCourseAuditSummary ExistingAuditSummary => new(
        TotalStudents: ExistingCourseStudents.Count,
        MissingPhotoCount: ExistingCourseStudents.Count(s => !s.HasPortraitPhoto),
        BadNgayCapCount: ExistingCourseStudents.Count(s => s.IsCccdDateMissingOrSameAsImport),
        AnyIssueCount: ExistingCourseStudents.Count(s => s.HasAdmissionProfileIssue),
        CompleteCount: ExistingCourseStudents.Count(s => !s.HasAdmissionProfileIssue),
        HasOtherLicenseCount: ExistingCourseStudents.Count(s => s.HasOtherDrivingLicense));

    public event PropertyChangedEventHandler? PropertyChanged;

    public StudentAdmissionWorkspaceViewModel(IStudentAdmissionRepository repository)
    {
        _repository = repository;
    }

    public void ResetSession()
    {
        CurrentCourse = null;
        CourseMetadata = null;
        _dvhcCatalog = [];
        _provinces = [];
        _licenseClasses = [];
        _trainingClasses = [];
        _provinceNameByCode.Clear();
        _matcher = null;
        _catalogLoaded = false;
        _rawExcelRows = [];
        _fileSheets = [];
        _selectedSheets = [];
        _importFilePath = null;
        PreviewRows.Clear();
        ExistingCourseStudents.Clear();
        OnPropertyChanged(nameof(LastImportedRawRows));
        StatusMessage = "Chưa kết nối CSDL — hãy kết nối SQL Server và chọn Khóa học để bắt đầu nhập hồ sơ.";
        NotifyAllSummaryProperties();
    }

    public async Task EnsureCatalogLoadedAsync(SqlConnectionSettings settings, bool forceReload = false, CancellationToken ct = default)
    {
        if (_catalogLoaded && !forceReload && _dvhcCatalog.Count > 0)
            return;

        var bundle = await _repository.LoadCatalogBundleAsync(settings, ct);
        ApplyCatalogBundle(bundle);
        _catalogLoaded = true;
    }

    public async Task LoadCourseContextAsync(
        SqlConnectionSettings settings,
        Course course,
        IReadOnlyList<CourseStudentRecord>? existingStudents = null,
        CancellationToken ct = default)
    {
        try
        {
            IsBusy = true;
            await EnsureCatalogLoadedAsync(settings, forceReload: false, ct: ct);
            var meta = await _repository.LoadCourseAdmissionMetadataAsync(settings, course.MaKH, ct);

            CurrentCourse = course;
            CourseMetadata = meta;

            if (!string.IsNullOrWhiteSpace(meta.MaHangGPLX))
                _selectedHangGplx = meta.MaHangGPLX;
            if (!string.IsNullOrWhiteSpace(meta.HangDaoTao))
                _selectedHangDaoTao = meta.HangDaoTao;
            _upgradeHangGplxDaCo = UpgradeCourseHelper.ExtractSourceLicenseClass(_selectedHangDaoTao);

            OnPropertyChanged(nameof(SelectedHangGPLX));
            OnPropertyChanged(nameof(SelectedHangDaoTao));
            OnPropertyChanged(nameof(IsUpgradeCourse));
            OnPropertyChanged(nameof(UpgradeHangGplxDaCo));
            OnPropertyChanged(nameof(CurrentCourse));
            OnPropertyChanged(nameof(CourseMetadata));

            ExistingCourseStudents.Clear();
            if (existingStudents is not null)
            {
                foreach (var st in existingStudents)
                    ExistingCourseStudents.Add(st);
            }

            if (PreviewRows.Count > 0)
            {
                ResequenceSoHoSo(overwriteManual: false);
                ReevaluateAllRows(autoSelectValid: false);
            }
            else
            {
                var capStr = meta.MaxStudents is int m ? $"{meta.ExistingStudentCount}/{m}" : $"{meta.ExistingStudentCount}";
                StatusMessage =
                    $"Khóa {course.DisplayName} (Hạng {meta.MaHangGPLX}) · Sĩ số hiện tại: {capStr} HV · Số hồ sơ tiếp theo: {VietnameseCccdHelper.FormatSoHoSo(meta.NextSoHoSoInt)} · Đã nạp {_dvhcCatalog.Count:N0} ĐVHC.";
            }

            NotifyAllSummaryProperties();
        }
        finally
        {
            IsBusy = false;
        }
    }

    public void UpdateExistingCourseStudentsSnapshot(IReadOnlyList<CourseStudentRecord> students)
    {
        ExistingCourseStudents.Clear();
        foreach (var s in students)
            ExistingCourseStudents.Add(s);
        OnPropertyChanged(nameof(ExistingCourseStudents));
        OnPropertyChanged(nameof(ExistingAuditSummary));

        if (PreviewRows.Count > 0)
        {
            RefreshAlreadyInCourseFlags();
            if (_autoResequenceSoHoSoOnSort)
                ResequenceSoHoSo(overwriteManual: false);
            ReevaluateAllRows(autoSelectValid: false);
        }
    }

    public IReadOnlyList<ExcelSheetInspection> InspectFileSheets(string path) =>
        _excel.InspectWorkbookSheets(path);

    public void LoadProfilesFile(string path, IReadOnlyCollection<string>? selectedSheetNames = null)
    {
        var sheets = _excel.InspectWorkbookSheets(path);
        var chosen = selectedSheetNames is { Count: > 0 }
            ? selectedSheetNames.ToList()
            : sheets.Where(s => s.IsVisible && s.IsMatchingFormat).Select(s => s.SheetName).ToList();

        if (chosen.Count == 0 && sheets.Count > 0)
            chosen = [sheets[0].SheetName];

        var rawRows = _excel.ReadProfilesFile(path, chosen);
        _importFilePath = path;
        _fileSheets = sheets;
        _selectedSheets = chosen;
        _rawExcelRows = rawRows;

        BuildPreviewFromRawRows(rawRows);
        OnPropertyChanged(nameof(ImportFilePath));
        OnPropertyChanged(nameof(LastImportedRawRows));
        OnPropertyChanged(nameof(ImportFileBadge));
        OnPropertyChanged(nameof(CanSwitchSheet));
        OnPropertyChanged(nameof(HasLoadedFile));
    }

    public void ClearImportedFile()
    {
        _importFilePath = null;
        _rawExcelRows = [];
        _fileSheets = [];
        _selectedSheets = [];
        PreviewRows.Clear();
        OnPropertyChanged(nameof(ImportFilePath));
        OnPropertyChanged(nameof(LastImportedRawRows));
        OnPropertyChanged(nameof(ImportFileBadge));
        OnPropertyChanged(nameof(CanSwitchSheet));
        OnPropertyChanged(nameof(HasLoadedFile));
        StatusMessage = CurrentCourse is not null
            ? $"Đã xóa dữ liệu nháp. Sẵn sàng nạp file Excel/CSV mới cho khóa {CurrentCourse.DisplayName}."
            : "Đã xóa dữ liệu nháp.";
        NotifyAllSummaryProperties();
    }

    public void SetCatalogAndCourseForTest(
        IReadOnlyList<DvhcItem> dvhcItems,
        IReadOnlyList<ProvinceOption> provinces,
        Course course,
        AdmissionCourseMetadata metadata)
    {
        ApplyCatalogBundle(new StudentAdmissionCatalogBundle(
            dvhcItems,
            provinces,
            [new(metadata.MaHangGPLX, metadata.MaHangGPLX)],
            [new(metadata.HangDaoTao, metadata.HangDaoTao)]));
        _catalogLoaded = true;
        CurrentCourse = course;
        CourseMetadata = metadata;
        _selectedHangGplx = metadata.MaHangGPLX;
        _selectedHangDaoTao = metadata.HangDaoTao;
    }

    public void LoadRawRowsForTest(IReadOnlyList<ExcelStudentAdmissionRawRow> rawRows, string sourceLabel = "Test.xlsx")
    {
        _importFilePath = sourceLabel;
        _rawExcelRows = rawRows;
        _fileSheets = [new ExcelSheetInspection("Sheet1", rawRows.Count + 2, true, true, "OK")];
        _selectedSheets = ["Sheet1"];
        BuildPreviewFromRawRows(rawRows);
        OnPropertyChanged(nameof(LastImportedRawRows));
    }

    public void ApplySort(AdmissionSortMode sortMode)
    {
        _currentSortMode = sortMode;
        OnPropertyChanged(nameof(CurrentSortMode));
        if (PreviewRows.Count == 0) return;

        var sorted = sortMode switch
        {
            AdmissionSortMode.VietnameseNameAsc => PreviewRows
                .OrderBy(r => r.HoVaTen, Comparer<string>.Create(VietnameseNameSorter.CompareVietnameseFullNames))
                .ThenBy(r => r.NgaySinh ?? DateTime.MaxValue)
                .ThenBy(r => r.OriginalIndex)
                .ToList(),

            AdmissionSortMode.VietnameseNameDesc => PreviewRows
                .OrderByDescending(r => r.HoVaTen, Comparer<string>.Create(VietnameseNameSorter.CompareVietnameseFullNames))
                .ThenBy(r => r.OriginalIndex)
                .ToList(),

            AdmissionSortMode.BirthDateAsc => PreviewRows
                .OrderBy(r => r.NgaySinh ?? DateTime.MaxValue)
                .ThenBy(r => r.HoVaTen, Comparer<string>.Create(VietnameseNameSorter.CompareVietnameseFullNames))
                .ToList(),

            AdmissionSortMode.StatusErrorsFirst => PreviewRows
                .OrderBy(r => r.Status switch
                {
                    StudentAdmissionRowStatus.InvalidError => 0,
                    StudentAdmissionRowStatus.ValidWithNote => 1,
                    _ => 2
                })
                .ThenBy(r => r.OriginalIndex)
                .ToList(),

            AdmissionSortMode.ProvinceAndWard => PreviewRows
                .OrderBy(r => r.MatchedDvhc?.ProvinceName ?? "\uFFFF", StringComparer.Create(CultureInfo.GetCultureInfo("vi-VN"), true))
                .ThenBy(r => r.MatchedDvhc?.TenDvhc ?? r.ExcelAddressRaw, StringComparer.Create(CultureInfo.GetCultureInfo("vi-VN"), true))
                .ThenBy(r => r.HoVaTen, Comparer<string>.Create(VietnameseNameSorter.CompareVietnameseFullNames))
                .ToList(),

            _ => PreviewRows
                .OrderBy(r => r.OriginalIndex)
                .ToList()
        };

        _suppressRowCallbacks = true;
        try
        {
            PreviewRows.Clear();
            for (var i = 0; i < sorted.Count; i++)
            {
                sorted[i].Stt = i + 1;
                PreviewRows.Add(sorted[i]);
            }
        }
        finally
        {
            _suppressRowCallbacks = false;
        }

        if (_autoResequenceSoHoSoOnSort)
            ResequenceSoHoSo(overwriteManual: false);

        ReevaluateAllRows(autoSelectValid: false);
    }

    public void ResequenceSoHoSo(bool overwriteManual)
    {
        if (PreviewRows.Count == 0) return;

        RefreshAlreadyInCourseFlags();

        var usedInDb = CourseMetadata?.UsedSoHoSoInts ?? new HashSet<int>();
        var usedRawInDb = CourseMetadata?.UsedSoHoSoRaw ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var reservedInts = new HashSet<int>(usedInDb);
        var reservedRaw = new HashSet<string>(usedRawInDb, StringComparer.OrdinalIgnoreCase);

        if (!overwriteManual)
        {
            foreach (var r in PreviewRows.Where(x => x.IsManualSoHoSo && !string.IsNullOrWhiteSpace(x.SoHoSo)))
            {
                reservedRaw.Add(r.SoHoSo);
                if (int.TryParse(r.SoHoSo, NumberStyles.Integer, CultureInfo.InvariantCulture, out var mNum) && mNum > 0)
                    reservedInts.Add(mNum);
            }
        }

        var nextCandidate = 1;
        _suppressRowCallbacks = true;
        try
        {
            foreach (var r in PreviewRows)
            {
                if (!overwriteManual && r.IsManualSoHoSo && !string.IsNullOrWhiteSpace(r.SoHoSo))
                    continue;

                // Students already in the course do NOT consume new SoHoSo numbers unless force-selected by user
                if (r.IsAlreadyInCourse && !r.IsForceSelectedByUser)
                {
                    r.SuppressCallbacks = true;
                    r.SoHoSo = string.Empty;
                    r.IsManualSoHoSo = false;
                    r.SuppressCallbacks = false;
                    continue;
                }

                while (reservedInts.Contains(nextCandidate) ||
                       reservedRaw.Contains(VietnameseCccdHelper.FormatSoHoSo(nextCandidate)))
                {
                    nextCandidate++;
                }

                var formatted = VietnameseCccdHelper.FormatSoHoSo(nextCandidate);
                r.SuppressCallbacks = true;
                r.SoHoSo = formatted;
                r.IsManualSoHoSo = false;
                r.SuppressCallbacks = false;

                reservedInts.Add(nextCandidate);
                reservedRaw.Add(formatted);
                nextCandidate++;
            }
        }
        finally
        {
            _suppressRowCallbacks = false;
        }
    }

    public int AssignManualDvhc(StudentAdmissionPreviewRow targetRow, DvhcItem chosen, bool applyToSameRawAddress)
    {
        var affected = 0;
        if (applyToSameRawAddress && _matcher is not null && !string.IsNullOrWhiteSpace(targetRow.ExcelAddressRaw))
        {
            _matcher.SetManualOverride(targetRow.ExcelAddressRaw, chosen);
            var targetKey = DvhcMatcher.NormalizeTonedLower(targetRow.ExcelAddressRaw);
            foreach (var row in PreviewRows)
            {
                if (ReferenceEquals(row, targetRow) ||
                    DvhcMatcher.NormalizeTonedLower(row.ExcelAddressRaw) == targetKey)
                {
                    ApplyChosenDvhcToRow(row, chosen);
                    affected++;
                }
            }
        }
        else
        {
            ApplyChosenDvhcToRow(targetRow, chosen);
            affected = 1;
        }

        ReevaluateAllRows(autoSelectValid: true);
        return affected;
    }

    public void ApplyDefaultNgayCapToAllRows()
    {
        _suppressRowCallbacks = true;
        try
        {
            foreach (var r in PreviewRows)
            {
                r.SuppressCallbacks = true;
                r.NgayCapInput = _defaultNgayCapText;
                r.IsManualNgayCap = false;
                r.SuppressCallbacks = false;
            }
        }
        finally
        {
            _suppressRowCallbacks = false;
        }
        ReevaluateAllRows(autoSelectValid: true);
    }

    public void SelectAllValidRows()
    {
        _suppressRowCallbacks = true;
        try
        {
            foreach (var r in PreviewRows)
            {
                r.SuppressCallbacks = true;
                r.IsSelectedToImport = r.CanImport;
                r.SuppressCallbacks = false;
            }
        }
        finally
        {
            _suppressRowCallbacks = false;
        }
        NotifyAllSummaryProperties();
    }

    public void SelectAllRowsIncludingErrors()
    {
        _suppressRowCallbacks = true;
        try
        {
            foreach (var r in PreviewRows)
            {
                r.SuppressCallbacks = false;
                r.IsSelectedToImport = true;
            }
        }
        finally
        {
            _suppressRowCallbacks = false;
        }
        UpdateSummaryStatusBanner();
        NotifyAllSummaryProperties();
    }

    public void ClearAllSelections()
    {
        _suppressRowCallbacks = true;
        try
        {
            foreach (var r in PreviewRows)
            {
                r.SuppressCallbacks = true;
                r.IsSelectedToImport = false;
                r.SuppressCallbacks = false;
            }
        }
        finally
        {
            _suppressRowCallbacks = false;
        }
        NotifyAllSummaryProperties();
    }

    public void RemoveRow(StudentAdmissionPreviewRow row)
    {
        if (!PreviewRows.Remove(row)) return;
        for (var i = 0; i < PreviewRows.Count; i++)
            PreviewRows[i].Stt = i + 1;
        if (_autoResequenceSoHoSoOnSort)
            ResequenceSoHoSo(overwriteManual: false);
        ReevaluateAllRows(autoSelectValid: false);
    }

    public async Task<AdmissionPreWriteRefreshResult> RefreshCourseMetadataBeforeWriteAsync(
        SqlConnectionSettings settings,
        CancellationToken ct = default)
    {
        if (CurrentCourse is null)
            throw new InvalidOperationException("Chưa chọn Khóa học đích.");

        var prevNext = CourseMetadata?.NextSoHoSoInt ?? 1;
        var prevSnapshot = PreviewRows.ToDictionary(
            r => r,
            r => (SoHoSo: r.SoHoSo, Already: r.IsAlreadyInCourse, WasSelected: r.IsSelectedToImport));

        CourseMetadata = await _repository.LoadCourseAdmissionMetadataAsync(settings, CurrentCourse.MaKH, ct);
        OnPropertyChanged(nameof(CourseMetadata));

        var usedRaw = CourseMetadata.UsedSoHoSoRaw ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var usedInts = CourseMetadata.UsedSoHoSoInts ?? new HashSet<int>();

        RefreshAlreadyInCourseFlags();

        var newlyAlreadyCount = 0;
        _suppressRowCallbacks = true;
        try
        {
            foreach (var r in PreviewRows)
            {
                var prev = prevSnapshot[r];
                if (!prev.Already && r.IsAlreadyInCourse && r.IsSelectedToImport && !r.IsForceSelectedByUser)
                {
                    r.SuppressCallbacks = true;
                    r.IsSelectedToImport = false;
                    r.SuppressCallbacks = false;
                    newlyAlreadyCount++;
                }

                if (r.IsManualSoHoSo && !string.IsNullOrWhiteSpace(r.SoHoSo))
                {
                    var isNum = int.TryParse(r.SoHoSo, NumberStyles.Integer, CultureInfo.InvariantCulture, out var mNum) && mNum > 0;
                    if (usedRaw.Contains(r.SoHoSo) || (isNum && usedInts.Contains(mNum)))
                    {
                        r.IsManualSoHoSo = false;
                    }
                }
            }
        }
        finally
        {
            _suppressRowCallbacks = false;
        }

        ResequenceSoHoSo(overwriteManual: false);

        var reassignedCount = 0;
        foreach (var r in PreviewRows)
        {
            if (r.IsSelectedToImport &&
                prevSnapshot.TryGetValue(r, out var prev) &&
                !string.Equals(prev.SoHoSo, r.SoHoSo, StringComparison.OrdinalIgnoreCase))
            {
                reassignedCount++;
            }
        }

        ReevaluateAllRows(autoSelectValid: false);
        NotifyAllSummaryProperties();

        return new AdmissionPreWriteRefreshResult(
            reassignedCount,
            newlyAlreadyCount,
            prevNext,
            CourseMetadata.NextSoHoSoInt);
    }

    public async Task<int> WriteSelectedToDatabaseAsync(
        SqlConnectionSettings settings,
        IProgress<(int Completed, int Total, string CurrentStudent)>? progress = null,
        int minDailyMaDkSequence = 0,
        CancellationToken ct = default)
    {
        if (CurrentCourse is null)
            throw new InvalidOperationException("Chưa chọn Khóa học đích.");

        ReevaluateAllRows(autoSelectValid: false);
        var toWrite = PreviewRows.Where(r => r.IsSelectedToImport).ToList();
        if (toWrite.Count == 0)
            throw new InvalidOperationException("Chưa có hồ sơ nào được tích chọn để lưu vào SQL Server.");

        var options = new StudentAdmissionBatchOptions(
            MaKH: CurrentCourse.MaKH,
            MaHangGPLX: _selectedHangGplx,
            HangDaoTao: string.IsNullOrWhiteSpace(_selectedHangDaoTao) ? _selectedHangGplx : _selectedHangDaoTao,
            GiayTo: IsUpgradeCourse ? "1,2,3,4,5," : "1,2,3,",
            AutoFillUpgradePlaceholders: IsUpgradeCourse,
            UpgradeSoNamLaiXe: _upgradeSoNamLaiXe,
            UpgradeSoKmLaiXe: _upgradeSoKmLaiXe,
            UpgradeHangGplxDaCo: _upgradeHangGplxDaCo,
            UpgradeDvCapGplx: string.IsNullOrWhiteSpace(_upgradeDvCapGplx) ? "44" : _upgradeDvCapGplx,
            MinDailyMaDkSequence: minDailyMaDkSequence);

        try
        {
            IsBusy = true;
            var inserted = await _repository.WriteStudentAdmissionsBatchAsync(
                settings,
                options,
                toWrite,
                uppercaseNames: _uppercaseFullNames,
                progress: progress,
                cancellationToken: ct);

            // Remove successfully imported rows from draft preview so remaining rows (if any) stay easy to inspect
            _suppressRowCallbacks = true;
            try
            {
                foreach (var done in toWrite)
                    PreviewRows.Remove(done);
                for (var i = 0; i < PreviewRows.Count; i++)
                    PreviewRows[i].Stt = i + 1;
            }
            finally
            {
                _suppressRowCallbacks = false;
            }

            // Reload fresh course admission metadata (updated count, used SoHoSo, existing CCCDs)
            CourseMetadata = await _repository.LoadCourseAdmissionMetadataAsync(settings, CurrentCourse.MaKH, ct);
            OnPropertyChanged(nameof(CourseMetadata));

            if (PreviewRows.Count > 0)
            {
                if (_autoResequenceSoHoSoOnSort)
                    ResequenceSoHoSo(overwriteManual: false);
                ReevaluateAllRows(autoSelectValid: false);
            }

            StatusMessage = $"Đã thu nhận thành công {inserted} hồ sơ học viên mới vào khóa {CurrentCourse.DisplayName}!";
            NotifyAllSummaryProperties();
            return inserted;
        }
        finally
        {
            IsBusy = false;
        }
    }

    public void ReevaluateAllRows(bool autoSelectValid = false)
    {
        if (_suppressRowCallbacks) return;

        var preparedExisting = BuildPreparedExistingIdentities();
        var usedSoHoSoRaw = CourseMetadata?.UsedSoHoSoRaw ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var usedSoHoSoInts = CourseMetadata?.UsedSoHoSoInts ?? new HashSet<int>();
        var minAge = CourseMetadata?.MinAge ?? 18;
        var referenceDate = CurrentCourse?.NgayKG ?? DateTime.Today;

        // First pass: check 3-field existing course matches & if user force-selected an already-existing row that lacked SoHoSo, resequence!
        var needsReseqForForced = false;
        var existingMatchMsgByRow = new Dictionary<StudentAdmissionPreviewRow, string>();
        foreach (var r in PreviewRows)
        {
            if (TryMatchExistingCourseStudent(r, preparedExisting, out var matchDetail, out var matchedShs))
            {
                r.IsAlreadyInCourse = true;
                r.ExistingMatchedSoHoSo = matchedShs;
                existingMatchMsgByRow[r] = matchDetail;
                if (r.IsForceSelectedByUser && string.IsNullOrWhiteSpace(r.SoHoSo))
                    needsReseqForForced = true;
            }
            else
            {
                var wasAlready = r.IsAlreadyInCourse;
                r.IsAlreadyInCourse = false;
                r.ExistingMatchedSoHoSo = null;
                if (wasAlready && string.IsNullOrWhiteSpace(r.SoHoSo))
                    needsReseqForForced = true;
            }
        }

        if (needsReseqForForced && _autoResequenceSoHoSoOnSort)
            ResequenceSoHoSo(overwriteManual: false);

        // Pre-index within-batch CCCDs, (Name + BirthYear), and SoHoSo to catch duplicates cleanly
        var cccdPositions = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
        var nameYearPositions = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        var soHoSoPositions = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);

        foreach (var r in PreviewRows)
        {
            if (!string.IsNullOrWhiteSpace(r.SoCCCD))
            {
                if (!cccdPositions.TryGetValue(r.SoCCCD, out var list))
                    cccdPositions[r.SoCCCD] = list = [];
                list.Add(r.Stt);
            }

            if (r.NgaySinh is DateTime rDob && !string.IsNullOrWhiteSpace(r.HoVaTen))
            {
                var nyKey = $"{StudentIdentityNormalizer.NormalizeUnsignedName(r.HoVaTen)}|{rDob.Year}";
                if (!nameYearPositions.TryGetValue(nyKey, out var nyList))
                    nameYearPositions[nyKey] = nyList = [];
                nyList.Add(r.Stt);
            }

            if (!string.IsNullOrWhiteSpace(r.SoHoSo))
            {
                var key = int.TryParse(r.SoHoSo, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) && n > 0
                    ? $"INT:{n}"
                    : $"RAW:{r.SoHoSo}";
                if (!soHoSoPositions.TryGetValue(key, out var sList))
                    soHoSoPositions[key] = sList = [];
                sList.Add(r.Stt);
            }
        }

        foreach (var r in PreviewRows)
        {
            // Re-run DVHC match if not ManualOverride (or if raw address changed)
            if (_matcher is not null && r.DvhcMatchKind != DvhcMatchKind.ManualOverride)
            {
                r.ApplyDvhcMatch(_matcher.Match(r.ExcelAddressRaw));
            }

            // Refresh NoiCap code & display label
            if (!r.IsManualNoiCap)
            {
                var resolvedNoiCap = _autoNoiCapFromDvhcProvince && !string.IsNullOrWhiteSpace(r.MatchedDvhc?.MaDVQL)
                    ? r.MatchedDvhc!.MaDVQL
                    : _defaultNoiCapCode;

                r.SuppressCallbacks = true;
                r.NoiCapCode = resolvedNoiCap;
                r.IsManualNoiCap = false;
                r.SuppressCallbacks = false;
            }

            r.NoiCapDisplay = FormatNoiCapDisplay(r.NoiCapCode);

            var errors = new List<string>();
            var notes = new List<string>();

            if (existingMatchMsgByRow.TryGetValue(r, out var alreadyMsg))
                errors.Add(alreadyMsg);

            if (string.IsNullOrWhiteSpace(r.HoVaTen) || r.HoVaTen.Length < 2)
                errors.Add("Thiếu Họ và tên");

            if (r.NgaySinh is not DateTime dob || dob.Year < 1930 || dob > DateTime.Today.AddYears(-14))
            {
                errors.Add(string.IsNullOrWhiteSpace(r.NgaySinhInput)
                    ? "Thiếu Ngày sinh"
                    : $"Ngày sinh '{r.NgaySinhInput}' không hợp lệ");
            }
            else
            {
                var age = CalculateAgeOnDate(dob, referenceDate);
                if (age < minAge)
                    errors.Add($"Chưa đủ {minAge} tuổi tính đến ngày KG {referenceDate:dd/MM/yyyy} (mới {age} tuổi)");

                if (!string.IsNullOrWhiteSpace(r.HoVaTen))
                {
                    var nyKey = $"{StudentIdentityNormalizer.NormalizeUnsignedName(r.HoVaTen)}|{dob.Year}";
                    if (nameYearPositions.TryGetValue(nyKey, out var nyDups) && nyDups.Count > 1 &&
                        (!cccdPositions.TryGetValue(r.SoCCCD, out var sameCccdList) || sameCccdList.Count <= 1))
                    {
                        var others = string.Join(", ", nyDups.Where(idx => idx != r.Stt).Select(idx => $"#{idx}"));
                        errors.Add($"Trùng Họ tên & Năm sinh ({dob.Year}) ngay trong file với dòng {others}");
                    }
                }
            }

            if (string.IsNullOrWhiteSpace(r.GioiTinhSqlCode))
                errors.Add("Giới tính phải là Nam hoặc Nữ");

            if (string.IsNullOrWhiteSpace(r.SoCCCD))
            {
                errors.Add("Thiếu số CCCD/CMND");
            }
            else if (r.SoCCCD.All(char.IsDigit) && r.SoCCCD.Length is not (9 or 12))
            {
                errors.Add($"Số CCCD/CMND '{r.SoCCCD}' có {r.SoCCCD.Length} chữ số (chuẩn là 12 hoặc 9 số)");
            }
            else if (r.SoCCCD.Length < 7)
            {
                errors.Add($"Số CCCD/HC '{r.SoCCCD}' quá ngắn");
            }
            else
            {
                if (cccdPositions.TryGetValue(r.SoCCCD, out var dupRows) && dupRows.Count > 1)
                {
                    var others = string.Join(", ", dupRows.Where(idx => idx != r.Stt).Select(idx => $"#{idx}"));
                    errors.Add($"Trùng CCCD ngay trong file với dòng {others}");
                }
            }

            if (r.NgayCap is not DateTime capDate || capDate.Year < 1990 || capDate > DateTime.Today.AddDays(1))
            {
                errors.Add(string.IsNullOrWhiteSpace(r.NgayCapInput)
                    ? "Thiếu Ngày cấp CCCD"
                    : $"Ngày cấp '{r.NgayCapInput}' không hợp lệ");
            }
            else if (r.NgaySinh is DateTime validDob && capDate <= validDob.AddYears(12))
            {
                errors.Add($"Ngày cấp ({capDate:dd/MM/yyyy}) không khớp với Ngày sinh ({validDob:dd/MM/yyyy})");
            }

            if (string.IsNullOrWhiteSpace(r.NoiCapCode))
                errors.Add("Thiếu mã Nơi cấp CCCD");

            if (r.MatchedDvhc is null)
            {
                errors.Add(r.DvhcMatchNote ?? "Chưa quy đổi được Nơi thường trú sang mã DM_DVHC");
            }
            else if (!string.IsNullOrWhiteSpace(r.DvhcMatchNote))
            {
                notes.Add(r.DvhcMatchNote!);
            }

            if (string.IsNullOrWhiteSpace(r.SoHoSo))
            {
                if (!r.IsAlreadyInCourse || r.IsForceSelectedByUser)
                    errors.Add("Thiếu Số hồ sơ");
            }
            else
            {
                var isNum = int.TryParse(r.SoHoSo, NumberStyles.Integer, CultureInfo.InvariantCulture, out var shsInt) && shsInt > 0;
                if (usedSoHoSoRaw.Contains(r.SoHoSo) || (isNum && usedSoHoSoInts.Contains(shsInt)))
                {
                    errors.Add($"Số hồ sơ '{r.SoHoSo}' đã được sử dụng trong khóa học");
                }
                else
                {
                    var key = isNum ? $"INT:{shsInt}" : $"RAW:{r.SoHoSo}";
                    if (soHoSoPositions.TryGetValue(key, out var shsDups) && shsDups.Count > 1)
                    {
                        var others = string.Join(", ", shsDups.Where(idx => idx != r.Stt).Select(idx => $"#{idx}"));
                        errors.Add($"Trùng Số hồ sơ '{r.SoHoSo}' với dòng {others}");
                    }
                }
            }

            if (string.IsNullOrWhiteSpace(_selectedHangGplx))
                errors.Add("Chưa xác định Hạng GPLX của khóa học");

            // Soft informational notes on valid 12-digit CCCD
            if (VietnameseCccdHelper.TryDetectGenderFromCccd(r.SoCCCD, out var cccdGender, out var expectedBirthYr))
            {
                if (r.GenderAutoCorrected)
                    notes.Add($"Đã tự chuẩn hóa Giới tính ({r.RawExcelGender} → {r.GioiTinhDisplay}) theo CCCD");
                else if (!string.Equals(r.GioiTinhDisplay, cccdGender, StringComparison.OrdinalIgnoreCase))
                    notes.Add($"Lưu ý: Số thứ 4 CCCD là giới tính {cccdGender} (hiện đang để {r.GioiTinhDisplay})");

                if (r.NgaySinh is DateTime b && expectedBirthYr is int expYr && b.Year != expYr)
                    notes.Add($"Lưu ý: Năm sinh trên CCCD ({expYr}) khác Ngày sinh ({b.Year})");
            }

            r.UsesUpgradeGplxPlaceholder = IsUpgradeCourse && !r.HasExcelGplx;
            r.NotifyGplxDisplayChanged();
            if (r.UsesUpgradeGplxPlaceholder)
            {
                notes.Add("⚠ Khóa nâng hạng: Excel trống GPLX — sẽ tự điền placeholder GPLX để lưu");
            }
            else if (r.HasExcelGplx && r.GplxNgayCap is null && !string.IsNullOrWhiteSpace(r.GplxNgayCapInput))
            {
                notes.Add("Lưu ý: Ngày cấp GPLX trong Excel không đúng định dạng ngày");
            }

            if (errors.Count > 0)
            {
                r.SetEvaluatedState(StudentAdmissionRowStatus.InvalidError, string.Join(" · ", errors), autoSelectIfNewlyValid: false);
            }
            else if (notes.Count > 0)
            {
                r.SetEvaluatedState(StudentAdmissionRowStatus.ValidWithNote, string.Join(" · ", notes), autoSelectIfNewlyValid: autoSelectValid);
            }
            else
            {
                r.SetEvaluatedState(StudentAdmissionRowStatus.ValidReady, "Đầy đủ thông tin & khớp chuẩn ĐVHC 2 cấp", autoSelectIfNewlyValid: autoSelectValid);
            }
        }

        UpdateSummaryStatusBanner();
        NotifyAllSummaryProperties();
    }

    private void BuildPreviewFromRawRows(IReadOnlyList<ExcelStudentAdmissionRawRow> rawRows)
    {
        _suppressRowCallbacks = true;
        try
        {
            PreviewRows.Clear();
            var idx = 1;
            foreach (var raw in rawRows)
            {
                var displayName = _uppercaseFullNames
                    ? VietnameseCccdHelper.NormalizeUpperFullName(raw.HoVaTen)
                    : raw.HoVaTen.Trim();

                var excelGenderNorm = StudentIdentityNormalizer.NormalizeGender(raw.GioiTinhRaw);
                var finalGender = string.IsNullOrWhiteSpace(excelGenderNorm) ? "Nam" : excelGenderNorm;
                var autoFixedGender = false;

                if (_autoFixGenderFromCccd &&
                    VietnameseCccdHelper.TryDetectGenderFromCccd(raw.SoCCCD, out var detectedGender, out _) &&
                    !string.Equals(finalGender, detectedGender, StringComparison.OrdinalIgnoreCase))
                {
                    finalGender = detectedGender;
                    autoFixedGender = true;
                }

                var hasExcelNgayCap = raw.NgayCap is not null || !string.IsNullOrWhiteSpace(raw.NgayCapRaw);
                var ngayCapText = raw.NgayCap is DateTime cap
                    ? cap.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)
                    : !string.IsNullOrWhiteSpace(raw.NgayCapRaw)
                        ? raw.NgayCapRaw
                        : _defaultNgayCapText;

                var preview = new StudentAdmissionPreviewRow
                {
                    SuppressCallbacks = true,
                    OriginalIndex = idx,
                    Stt = idx,
                    SourceSheetAndRow = $"{raw.SheetName} #{raw.RowNumber}",
                    RawExcelGender = string.IsNullOrWhiteSpace(raw.GioiTinhRaw) ? "(Trống)" : raw.GioiTinhRaw,
                    SoDienThoai = raw.SoDienThoai,
                    HoVaTen = displayName,
                    NgaySinhInput = raw.NgaySinh is DateTime d ? d.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) : raw.NgaySinhRaw,
                    GioiTinhDisplay = finalGender,
                    IsManualGender = false,
                    GenderAutoCorrected = autoFixedGender,
                    SoCCCD = raw.SoCCCD,
                    NgayCapInput = ngayCapText,
                    IsManualNgayCap = hasExcelNgayCap,
                    ExcelAddressRaw = raw.HoKhauThuongTru,
                    GhiChu = string.Empty,
                    CanBoTuyenSinh = raw.CanBoTuyenSinh.Trim(),
                    GplxSo = raw.GplxSo,
                    GplxNgayCapInput = raw.GplxNgayCap is DateTime gd
                        ? gd.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)
                        : raw.GplxNgayCapRaw,
                    GplxHangRaw = raw.GplxHangRaw
                };

                if (!string.IsNullOrWhiteSpace(raw.SoHoSoRaw))
                {
                    preview.SoHoSo = raw.SoHoSoRaw;
                    preview.IsManualSoHoSo = true;
                }

                if (_matcher is not null)
                    preview.ApplyDvhcMatch(_matcher.Match(raw.HoKhauThuongTru));

                preview.SuppressCallbacks = false;
                preview.RowEditedCallback = () => ReevaluateAllRows(autoSelectValid: false);
                PreviewRows.Add(preview);
                idx++;
            }
        }
        finally
        {
            _suppressRowCallbacks = false;
        }

        if (_currentSortMode != AdmissionSortMode.ExcelOriginal)
        {
            ApplySort(_currentSortMode);
        }
        else
        {
            ResequenceSoHoSo(overwriteManual: false);
            ReevaluateAllRows(autoSelectValid: true);
        }

        // Select all valid rows initially
        SelectAllValidRows();
        UpdateSummaryStatusBanner();
    }

    private void ApplyCatalogBundle(StudentAdmissionCatalogBundle bundle)
    {
        _dvhcCatalog = bundle.DvhcItems;
        _provinces = bundle.Provinces;
        _licenseClasses = bundle.LicenseClasses;
        _trainingClasses = bundle.TrainingClasses;
        _provinceNameByCode = _provinces.ToDictionary(p => p.MaDVQL, p => p.ProvinceName, StringComparer.OrdinalIgnoreCase);
        _matcher = new DvhcMatcher(_dvhcCatalog);

        if (_provinces.Count > 0 && !_provinceNameByCode.ContainsKey(_defaultNoiCapCode))
        {
            var qt = _provinces.FirstOrDefault(p => p.MaDVQL == "44") ?? _provinces[0];
            _defaultNoiCapCode = qt.MaDVQL;
            OnPropertyChanged(nameof(DefaultNoiCapCode));
        }

        OnPropertyChanged(nameof(DvhcCatalog));
        OnPropertyChanged(nameof(Provinces));
        OnPropertyChanged(nameof(LicenseClasses));
        OnPropertyChanged(nameof(TrainingClasses));
    }

    private void ApplyChosenDvhcToRow(StudentAdmissionPreviewRow row, DvhcItem chosen)
    {
        row.ApplyDvhcMatch(new DvhcMatchResult(
            chosen,
            DvhcMatchKind.ManualOverride,
            $"Đã gán thủ công ĐVHC: {chosen.DisplayLabel} (Mã {chosen.MaDvhc})"));

        if (!row.IsManualNoiCap && _autoNoiCapFromDvhcProvince && !string.IsNullOrWhiteSpace(chosen.MaDVQL))
        {
            row.SuppressCallbacks = true;
            row.NoiCapCode = chosen.MaDVQL;
            row.IsManualNoiCap = false;
            row.SuppressCallbacks = false;
        }
    }

    private void RefreshNonManualDefaultsAndValidate()
    {
        if (PreviewRows.Count == 0) return;
        _suppressRowCallbacks = true;
        try
        {
            foreach (var r in PreviewRows)
            {
                r.SuppressCallbacks = true;
                if (!r.IsManualNgayCap)
                {
                    r.NgayCapInput = _defaultNgayCapText;
                    r.IsManualNgayCap = false;
                }
                if (!r.IsManualNoiCap)
                {
                    r.NoiCapCode = _autoNoiCapFromDvhcProvince && !string.IsNullOrWhiteSpace(r.MatchedDvhc?.MaDVQL)
                        ? r.MatchedDvhc!.MaDVQL
                        : _defaultNoiCapCode;
                    r.IsManualNoiCap = false;
                }
                r.SuppressCallbacks = false;
            }
        }
        finally
        {
            _suppressRowCallbacks = false;
        }

        ReevaluateAllRows(autoSelectValid: true);
    }

    private void ApplyGenderRuleAndValidate()
    {
        if (PreviewRows.Count == 0) return;
        _suppressRowCallbacks = true;
        try
        {
            foreach (var r in PreviewRows)
            {
                if (r.IsManualGender) continue;
                r.SuppressCallbacks = true;
                var rawNorm = StudentIdentityNormalizer.NormalizeGender(r.RawExcelGender);
                var baseGender = string.IsNullOrWhiteSpace(rawNorm) || r.RawExcelGender == "(Trống)" ? "Nam" : rawNorm;

                if (_autoFixGenderFromCccd &&
                    VietnameseCccdHelper.TryDetectGenderFromCccd(r.SoCCCD, out var cccdGender, out _) &&
                    !string.Equals(baseGender, cccdGender, StringComparison.OrdinalIgnoreCase))
                {
                    r.GioiTinhDisplay = cccdGender;
                    r.IsManualGender = false;
                    r.GenderAutoCorrected = true;
                }
                else
                {
                    r.GioiTinhDisplay = baseGender;
                    r.IsManualGender = false;
                    r.GenderAutoCorrected = false;
                }
                r.SuppressCallbacks = false;
            }
        }
        finally
        {
            _suppressRowCallbacks = false;
        }

        ReevaluateAllRows(autoSelectValid: false);
    }

    private void ApplyNameCasingToPreviewRows()
    {
        if (PreviewRows.Count == 0) return;
        _suppressRowCallbacks = true;
        try
        {
            foreach (var r in PreviewRows)
            {
                r.SuppressCallbacks = true;
                if (_uppercaseFullNames)
                    r.HoVaTen = VietnameseCccdHelper.NormalizeUpperFullName(r.HoVaTen);
                r.SuppressCallbacks = false;
            }
        }
        finally
        {
            _suppressRowCallbacks = false;
        }
    }

    private string FormatNoiCapDisplay(string? code)
    {
        if (string.IsNullOrWhiteSpace(code)) return "—";
        return _provinceNameByCode.TryGetValue(code, out var pName) && !string.IsNullOrWhiteSpace(pName)
            ? $"{code} - {pName}"
            : code;
    }

    private void UpdateSummaryStatusBanner()
    {
        var s = Summary;
        if (s.TotalRows == 0) return;

        var capacityWarn = string.Empty;
        if (CourseMetadata?.MaxStudents is int max && max > 0)
        {
            var projected = CourseMetadata.ExistingStudentCount + s.SelectedCount;
            if (projected > max)
                capacityWarn = $" · ⚠ Lưu ý: Sĩ số dự kiến ({projected}) vượt chỉ tiêu khóa ({max})";
        }

        var upgradePlaceholderCount = IsUpgradeCourse ? PreviewRows.Count(r => !r.HasExcelGplx) : 0;
        var upgradeWarn = upgradePlaceholderCount > 0
            ? $" · ⚠ {upgradePlaceholderCount} HV nâng hạng trống GPLX (dùng placeholder)"
            : string.Empty;

        StatusMessage = s.ErrorCount == 0
            ? $"✔ Sẵn sàng thu nhận {s.SelectedCount}/{s.TotalRows} hồ sơ hợp lệ (Chuẩn: {s.ValidCount}, Đã tự chuẩn hóa: {s.NoteCount}){upgradeWarn}{capacityWarn}."
            : $"⚠ Có {s.ErrorCount}/{s.TotalRows} dòng báo đỏ (Đã có trong khóa / Trùng: {s.DuplicateCccdCount}, Chưa khớp ĐVHC: {s.UnmatchedDvhcCount}) · Đang chọn nhập: {s.SelectedCount} dòng{upgradeWarn}{capacityWarn}.";
    }

    private sealed record PreparedExistingIdentity(
        string MaDK,
        string SoHoSo,
        string HoVaTen,
        string NameExact,
        string NameUnsigned,
        int? BirthYear,
        string IdNorm);

    private List<PreparedExistingIdentity> BuildPreparedExistingIdentities()
    {
        var list = new List<PreparedExistingIdentity>();
        var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddEntry(string maDk, string soHoSo, string hoVaTen, int? birthYear, string soCccd)
        {
            var idNorm = StudentIdentityNormalizer.NormalizeIdCard(soCccd);
            var nameExact = StudentIdentityNormalizer.NormalizeName(hoVaTen);
            var nameUnsigned = StudentIdentityNormalizer.NormalizeUnsignedName(hoVaTen);
            var dedupKey = !string.IsNullOrWhiteSpace(maDk)
                ? $"DK:{maDk}"
                : $"{nameUnsigned}|{birthYear}|{idNorm}";

            if (!seenKeys.Add(dedupKey)) return;
            list.Add(new PreparedExistingIdentity(maDk, soHoSo, hoVaTen, nameExact, nameUnsigned, birthYear, idNorm));
        }

        // Prefer ExistingCourseStudents first (contains rich loaded student records), then supplement from CourseMetadata
        foreach (var s in ExistingCourseStudents)
            AddEntry(s.MaDK, s.SoHoSo, s.HoVaTen, s.BirthYear, s.SoCCCD);

        if (CourseMetadata?.ExistingIdentities is { Count: > 0 } metaIds)
        {
            foreach (var m in metaIds)
                AddEntry(m.MaDK, m.SoHoSo, m.HoVaTen, m.BirthYear, m.SoCCCD);
        }

        if (CourseMetadata?.ExistingNormalizedCccds is { Count: > 0 } rawCccds)
        {
            var coveredIds = new HashSet<string>(list.Where(x => !string.IsNullOrEmpty(x.IdNorm)).Select(x => x.IdNorm), StringComparer.OrdinalIgnoreCase);
            foreach (var cccd in rawCccds)
            {
                if (!string.IsNullOrWhiteSpace(cccd) && !coveredIds.Contains(cccd))
                    AddEntry(string.Empty, string.Empty, string.Empty, null, cccd);
            }
        }

        return list;
    }

    private void RefreshAlreadyInCourseFlags()
    {
        var prepared = BuildPreparedExistingIdentities();
        foreach (var r in PreviewRows)
        {
            if (TryMatchExistingCourseStudent(r, prepared, out _, out var matchedShs))
            {
                r.IsAlreadyInCourse = true;
                r.ExistingMatchedSoHoSo = matchedShs;
            }
            else
            {
                r.IsAlreadyInCourse = false;
                r.ExistingMatchedSoHoSo = null;
            }
        }
    }

    /// <summary>
    /// 3-field duplicate check against students already saved in the selected course:
    /// Compares Họ và tên + Năm sinh + CCCD so even if one field (especially CCCD) was corrected
    /// inside the software after initial import, re-importing the Excel file recognizes them immediately.
    /// </summary>
    private static bool TryMatchExistingCourseStudent(
        StudentAdmissionPreviewRow row,
        List<PreparedExistingIdentity> existingList,
        out string matchMessage,
        out string? matchedSoHoSo)
    {
        matchMessage = string.Empty;
        matchedSoHoSo = null;
        if (existingList.Count == 0) return false;

        var rowId = StudentIdentityNormalizer.NormalizeIdCard(row.SoCCCD);
        var rowNameExact = StudentIdentityNormalizer.NormalizeName(row.HoVaTen);
        var rowNameUnsigned = StudentIdentityNormalizer.NormalizeUnsignedName(row.HoVaTen);
        int? rowYear = row.NgaySinh?.Year
            ?? (StudentIdentityNormalizer.TryExtractBirthYear(row.NgaySinhInput, null, out var y) ? y : null);

        static string FormatShsTag(PreparedExistingIdentity db) =>
            !string.IsNullOrWhiteSpace(db.SoHoSo) ? $"Số HS {db.SoHoSo}" :
            !string.IsNullOrWhiteSpace(db.MaDK) ? db.MaDK : "trong khóa";

        // 1. Exact 3-field match (CCCD + Họ tên + Năm sinh)
        if (!string.IsNullOrEmpty(rowId) && rowYear is not null && !string.IsNullOrEmpty(rowNameUnsigned))
        {
            var exact3 = existingList.FirstOrDefault(db =>
                !string.IsNullOrEmpty(db.IdNorm) &&
                StudentIdentityNormalizer.SameIdCard(rowId, db.IdNorm) &&
                db.BirthYear == rowYear &&
                (db.NameExact == rowNameExact || db.NameUnsigned == rowNameUnsigned));

            if (exact3 is not null)
            {
                matchedSoHoSo = exact3.SoHoSo;
                matchMessage = $"ĐÃ CÓ TRONG KHÓA ({FormatShsTag(exact3)} — trùng khớp cả 3: Họ tên, Năm sinh {rowYear} & CCCD)";
                return true;
            }
        }

        // 2. Exact CCCD match (even if Name or BirthYear was edited in software)
        if (!string.IsNullOrEmpty(rowId))
        {
            var byCccd = existingList.FirstOrDefault(db =>
                !string.IsNullOrEmpty(db.IdNorm) &&
                StudentIdentityNormalizer.SameIdCard(rowId, db.IdNorm));

            if (byCccd is not null)
            {
                matchedSoHoSo = byCccd.SoHoSo;
                var who = !string.IsNullOrWhiteSpace(byCccd.HoVaTen) ? $" '{byCccd.HoVaTen}'" : string.Empty;
                matchMessage = $"ĐÃ CÓ TRONG KHÓA ({FormatShsTag(byCccd)}{who} — trùng số CCCD)";
                return true;
            }
        }

        // 3. Họ và tên + Năm sinh match (CRITICAL: catches students whose wrong Excel CCCD was corrected inside FPT software!)
        if (!string.IsNullOrEmpty(rowNameUnsigned) && rowYear is not null)
        {
            var byNameAndYear = existingList.FirstOrDefault(db =>
                !string.IsNullOrEmpty(db.NameUnsigned) &&
                db.BirthYear == rowYear &&
                (db.NameExact == rowNameExact || db.NameUnsigned == rowNameUnsigned));

            if (byNameAndYear is not null)
            {
                matchedSoHoSo = byNameAndYear.SoHoSo;
                var dbCccdInfo = !string.IsNullOrWhiteSpace(byNameAndYear.IdNorm)
                    ? $"; CCCD trong phần mềm đã lưu là '{byNameAndYear.IdNorm}'"
                    : string.Empty;
                matchMessage = $"ĐÃ CÓ TRONG KHÓA ({FormatShsTag(byNameAndYear)} — trùng Họ tên & Năm sinh {rowYear}{dbCccdInfo})";
                return true;
            }
        }

        // 4. Họ và tên + near-match CCCD (1-2 digit typo in CCCD when BirthYear also differed)
        if (!string.IsNullOrEmpty(rowNameUnsigned) && !string.IsNullOrEmpty(rowId) && rowId.Length >= 9)
        {
            var byNameAndNearId = existingList.FirstOrDefault(db =>
                !string.IsNullOrEmpty(db.NameUnsigned) &&
                !string.IsNullOrEmpty(db.IdNorm) &&
                (db.NameExact == rowNameExact || db.NameUnsigned == rowNameUnsigned) &&
                IsNearIdCard(rowId, db.IdNorm));

            if (byNameAndNearId is not null)
            {
                matchedSoHoSo = byNameAndNearId.SoHoSo;
                matchMessage = $"ĐÃ CÓ TRONG KHÓA ({FormatShsTag(byNameAndNearId)} — trùng Họ tên & CCCD gần giống '{byNameAndNearId.IdNorm}')";
                return true;
            }
        }

        return false;
    }

    private static bool IsNearIdCard(string a, string b)
    {
        if (a.Length != b.Length || a.Length < 9) return false;
        var diffs = 0;
        for (var i = 0; i < a.Length; i++)
        {
            if (a[i] != b[i] && ++diffs > 2)
                return false;
        }
        return diffs is 1 or 2;
    }

    private static int CalculateAgeOnDate(DateTime birthDate, DateTime onDate)
    {
        var age = onDate.Year - birthDate.Year;
        if (birthDate.Date > onDate.Date.AddYears(-age))
            age--;
        return age;
    }

    private static string FormatFileBadge(
        string path,
        int rowCount,
        IReadOnlyList<ExcelSheetInspection> allSheets,
        IReadOnlyList<string> selectedSheets)
    {
        var fileName = Path.GetFileName(path);
        if (allSheets.Count <= 1)
            return $"{fileName} ({rowCount} hồ sơ)";
        var sheetLabel = selectedSheets.Count == 1
            ? $"Sheet: {selectedSheets[0]}"
            : $"{selectedSheets.Count}/{allSheets.Count} sheet";
        return $"{fileName} [{sheetLabel}] ({rowCount} hồ sơ)";
    }

    private void NotifyAllSummaryProperties()
    {
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(ExistingAuditSummary));
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
