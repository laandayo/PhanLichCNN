using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using PhanLich.Database;
using PhanLich.Excel;
using PhanLich.Models;

namespace PhanLich.ViewModels;

public sealed record StudentExamSummary(
    int TotalCourseStudents,
    int ValidBothFilesCount,
    int SelectedToWriteCount,
    int MissingDatOnlyCount,
    int MissingScoreOnlyCount,
    int MissingBothFilesCount,
    int ErrorOrMismatchCount,
    int UnmatchedExcelRowsCount);

public sealed class StudentExamWorkspaceViewModel : INotifyPropertyChanged
{
    private readonly IStudentResultRepository _repository;
    private readonly StudentExamExcelService _excel = new();

    private IReadOnlyList<CourseStudentRecord> _courseStudents = [];
    private IReadOnlyList<ExcelFiveScoresRow> _scoreRows = [];
    private IReadOnlyList<ExcelDatDistanceRow> _datRows = [];
    private IReadOnlyList<ExcelSheetInspection> _scoreFileSheets = [];
    private IReadOnlyList<ExcelSheetInspection> _datFileSheets = [];
    private IReadOnlyList<string> _selectedScoreSheets = [];
    private IReadOnlyList<string> _selectedDatSheets = [];

    private string? _scoreFilePath;
    private string? _datFilePath;
    private bool _roundToOneDecimal = true;
    private string _statusMessage = "Chọn khóa học, nhập 2 thông số Thực hành Hình của khóa, sau đó nạp File Excel Điểm 5 môn và File Excel DAT để xem trước đối soát.";
    private bool _isBusy;

    // Course-level common fields
    private string _gioHinhText = string.Empty;
    private string _kmHinhText = string.Empty;
    private string _tgBatDauText = DateTime.Today.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
    private string _tgKetThucText = DateTime.Today.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
    private string _ngayCapGiayText = DateTime.Today.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
    private string _ketLuanCsdtCode = "1";

    private StudentExamSummary _summary = new(0, 0, 0, 0, 0, 0, 0, 0);

    public ObservableCollection<StudentExamPreviewRow> PreviewRows { get; } = [];
    public ObservableCollection<UnmatchedExcelStudentRow> UnmatchedExcelRows { get; } = [];
    public IReadOnlyList<CourseStudentRecord> LoadedCourseStudents => _courseStudents;

    public string? ScoreFilePath => _scoreFilePath;
    public string? DatFilePath => _datFilePath;
    public IReadOnlyList<ExcelSheetInspection> ScoreFileSheets => _scoreFileSheets;
    public IReadOnlyList<ExcelSheetInspection> DatFileSheets => _datFileSheets;
    public IReadOnlyList<string> SelectedScoreSheets => _selectedScoreSheets;
    public IReadOnlyList<string> SelectedDatSheets => _selectedDatSheets;
    public bool CanSwitchScoreSheet => !string.IsNullOrWhiteSpace(_scoreFilePath) && _scoreFileSheets.Count > 1;
    public bool CanSwitchDatSheet => !string.IsNullOrWhiteSpace(_datFilePath) && _datFileSheets.Count > 1;

    public string ScoreFileBadge
    {
        get
        {
            if (string.IsNullOrWhiteSpace(_scoreFilePath)) return "Chưa chọn File Điểm 5 môn";
            var sheetInfo = _selectedScoreSheets.Count > 0 ? $" [Sheet: {string.Join(", ", _selectedScoreSheets)}]" : string.Empty;
            return $"{Path.GetFileName(_scoreFilePath)}{sheetInfo} ({_scoreRows.Count} dòng)";
        }
    }

    public string DatFileBadge
    {
        get
        {
            if (string.IsNullOrWhiteSpace(_datFilePath)) return "Chưa chọn File DAT (Giờ/Km)";
            var sheetInfo = _selectedDatSheets.Count > 0 ? $" [Sheet: {string.Join(", ", _selectedDatSheets)}]" : string.Empty;
            return $"{Path.GetFileName(_datFilePath)}{sheetInfo} ({_datRows.Count} dòng)";
        }
    }

    public bool HasLoadedFiles => _scoreRows.Count > 0 || _datRows.Count > 0;

    public bool RoundToOneDecimal
    {
        get => _roundToOneDecimal;
        set
        {
            if (_roundToOneDecimal == value) return;
            _roundToOneDecimal = value;
            OnPropertyChanged();
            RebuildPreview();
        }
    }

    public string GioHinhText
    {
        get => _gioHinhText;
        set { if (_gioHinhText == value) return; _gioHinhText = value; OnPropertyChanged(); OnPropertyChanged(nameof(CanWrite)); }
    }

    public string KmHinhText
    {
        get => _kmHinhText;
        set { if (_kmHinhText == value) return; _kmHinhText = value; OnPropertyChanged(); OnPropertyChanged(nameof(CanWrite)); }
    }

    public string TgBatDauText
    {
        get => _tgBatDauText;
        set { if (_tgBatDauText == value) return; _tgBatDauText = value; OnPropertyChanged(); OnPropertyChanged(nameof(CanWrite)); }
    }

    public string TgKetThucText
    {
        get => _tgKetThucText;
        set { if (_tgKetThucText == value) return; _tgKetThucText = value; OnPropertyChanged(); OnPropertyChanged(nameof(CanWrite)); }
    }

    public string NgayCapGiayText
    {
        get => _ngayCapGiayText;
        set { if (_ngayCapGiayText == value) return; _ngayCapGiayText = value; OnPropertyChanged(); OnPropertyChanged(nameof(CanWrite)); }
    }

    public string KetLuanCsdtCode
    {
        get => _ketLuanCsdtCode;
        set { if (_ketLuanCsdtCode == value) return; _ketLuanCsdtCode = value; OnPropertyChanged(); }
    }

    public StudentExamSummary Summary
    {
        get => _summary;
        private set
        {
            _summary = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CanWrite));
        }
    }

    public string StatusMessage
    {
        get => _statusMessage;
        private set { _statusMessage = value; OnPropertyChanged(); }
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            _isBusy = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CanWrite));
        }
    }

    public bool CanWrite =>
        !IsBusy &&
        Summary.SelectedToWriteCount > 0 &&
        TryBuildCommonParameters(out _, out _);

    public event PropertyChangedEventHandler? PropertyChanged;

    public StudentExamWorkspaceViewModel(IStudentResultRepository repository)
    {
        _repository = repository;
    }

    public Task<IReadOnlyList<ExcelSheetInspection>> InspectSheetsAsync(string path, ExamExcelKind kind, CancellationToken cancellationToken = default) =>
        Task.Run(() => _excel.InspectWorkbookSheets(path, kind), cancellationToken);

    public async Task LoadCourseStudentsAsync(SqlConnectionSettings settings, Course course, CancellationToken cancellationToken = default)
    {
        IsBusy = true;
        try
        {
            _courseStudents = await _repository.LoadCourseStudentsAsync(settings, course.MaKH, cancellationToken);

            TgBatDauText = (course.NgayKG ?? DateTime.Today).ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
            var suggestedEnd = course.NgayBG ?? DateTime.Today;
            TgKetThucText = suggestedEnd.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
            NgayCapGiayText = suggestedEnd.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

            if (string.IsNullOrWhiteSpace(GioHinhText))
            {
                var existingGioHinh = _courseStudents.FirstOrDefault(s => s.ExistingGioHinh is > 0)?.ExistingGioHinh;
                if (existingGioHinh is double gh) GioHinhText = StudentExamPreviewRow.FormatNumber(gh, RoundToOneDecimal);
            }
            if (string.IsNullOrWhiteSpace(KmHinhText))
            {
                var existingKmHinh = _courseStudents.FirstOrDefault(s => s.ExistingKmHinh is > 0)?.ExistingKmHinh;
                if (existingKmHinh is double kh) KmHinhText = StudentExamPreviewRow.FormatNumber(kh, RoundToOneDecimal);
            }

            RebuildPreview();
            StatusMessage = _courseStudents.Count == 0
                ? $"Khóa {course.DisplayName} hiện chưa có học viên nào trong CSDL."
                : $"Đã tải {_courseStudents.Count} học viên của khóa {course.DisplayName}. Hãy chọn 2 file Excel (Điểm 5 môn & DAT) để đối soát.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task ImportFiveScoresFileAsync(
        string path,
        IReadOnlyList<ExcelSheetInspection>? inspectedSheets = null,
        IReadOnlyCollection<string>? selectedSheets = null,
        CancellationToken cancellationToken = default)
    {
        if (IsBusy) throw new InvalidOperationException("Đang có thao tác khác chạy.");
        IsBusy = true;
        try
        {
            _scoreFileSheets = inspectedSheets ?? await Task.Run(() => _excel.InspectWorkbookSheets(path, ExamExcelKind.FiveScores), cancellationToken);
            _selectedScoreSheets = selectedSheets?.ToList() ?? (_scoreFileSheets.Count == 1 ? [_scoreFileSheets[0].SheetName] : []);
            _scoreRows = await Task.Run(() => _excel.ReadFiveScoresWorkbook(path, _selectedScoreSheets), cancellationToken);
            _scoreFilePath = path;

            OnPropertyChanged(nameof(ScoreFileBadge));
            OnPropertyChanged(nameof(CanSwitchScoreSheet));
            OnPropertyChanged(nameof(HasLoadedFiles));
            RebuildPreview();
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task ImportDatDistanceFileAsync(
        string path,
        IReadOnlyList<ExcelSheetInspection>? inspectedSheets = null,
        IReadOnlyCollection<string>? selectedSheets = null,
        CancellationToken cancellationToken = default)
    {
        if (IsBusy) throw new InvalidOperationException("Đang có thao tác khác chạy.");
        IsBusy = true;
        try
        {
            _datFileSheets = inspectedSheets ?? await Task.Run(() => _excel.InspectWorkbookSheets(path, ExamExcelKind.DatDistance), cancellationToken);
            _selectedDatSheets = selectedSheets?.ToList() ?? (_datFileSheets.Count == 1 ? [_datFileSheets[0].SheetName] : []);
            _datRows = await Task.Run(() => _excel.ReadDatDistanceWorkbook(path, _selectedDatSheets), cancellationToken);
            _datFilePath = path;

            OnPropertyChanged(nameof(DatFileBadge));
            OnPropertyChanged(nameof(CanSwitchDatSheet));
            OnPropertyChanged(nameof(HasLoadedFiles));
            RebuildPreview();
        }
        finally
        {
            IsBusy = false;
        }
    }

    public void LoadParsedExcelDataForTesting(
        IReadOnlyList<CourseStudentRecord> students,
        IReadOnlyList<ExcelFiveScoresRow> scoreRows,
        IReadOnlyList<ExcelDatDistanceRow> datRows)
    {
        _courseStudents = students;
        _scoreRows = scoreRows;
        _datRows = datRows;
        _scoreFilePath = scoreRows.Count > 0 ? "Diem5Mon.xlsx" : null;
        _datFilePath = datRows.Count > 0 ? "DAT.xlsx" : null;
        RebuildPreview();
    }

    public void ClearImportedFiles()
    {
        _scoreRows = [];
        _datRows = [];
        _scoreFileSheets = [];
        _datFileSheets = [];
        _selectedScoreSheets = [];
        _selectedDatSheets = [];
        _scoreFilePath = null;
        _datFilePath = null;
        OnPropertyChanged(nameof(ScoreFileBadge));
        OnPropertyChanged(nameof(DatFileBadge));
        OnPropertyChanged(nameof(CanSwitchScoreSheet));
        OnPropertyChanged(nameof(CanSwitchDatSheet));
        OnPropertyChanged(nameof(HasLoadedFiles));
        RebuildPreview();
        StatusMessage = "Đã xóa 2 file Excel đang nạp khỏi bảng nháp.";
    }

    public void SetSelectionForAllValidRows(bool selected)
    {
        foreach (var r in PreviewRows)
        {
            if (r.Status == StudentResultPreviewStatus.ValidReady)
                r.IsSelectedToWrite = selected;
        }
        RecalculateSummary();
    }

    public bool TryBuildCommonParameters(out CourseExamBatchParameters? parameters, out string errorMessage)
    {
        parameters = null;
        if (!StudentIdentityNormalizer.TryParseDouble(GioHinhText, out var gioHinh) || gioHinh < 0)
        {
            errorMessage = "Hãy nhập 'Thời gian thực hành hình (giờ)' hợp lệ (>= 0) cho khóa học.";
            return false;
        }
        if (!StudentIdentityNormalizer.TryParseDouble(KmHinhText, out var kmHinh) || kmHinh < 0)
        {
            errorMessage = "Hãy nhập 'Quãng đường thực hành hình (km)' hợp lệ (>= 0) cho khóa học.";
            return false;
        }
        if (!StudentIdentityNormalizer.TryParseDate(TgBatDauText, out var tgBd))
        {
            errorMessage = "Thời gian bắt đầu thực tế chưa đúng định dạng dd/MM/yyyy.";
            return false;
        }
        if (!StudentIdentityNormalizer.TryParseDate(TgKetThucText, out var tgKt))
        {
            errorMessage = "Thời gian kết thúc thực tế chưa đúng định dạng dd/MM/yyyy.";
            return false;
        }
        if (tgBd > tgKt)
        {
            errorMessage = "Thời gian bắt đầu thực tế không được lớn hơn Thời gian kết thúc thực tế.";
            return false;
        }
        if (!StudentIdentityNormalizer.TryParseDate(NgayCapGiayText, out var ngayCap))
        {
            errorMessage = "Ngày cấp giấy HTKH chưa đúng định dạng dd/MM/yyyy.";
            return false;
        }

        if (RoundToOneDecimal)
        {
            gioHinh = StudentIdentityNormalizer.RoundOneDecimal(gioHinh);
            kmHinh = StudentIdentityNormalizer.RoundOneDecimal(kmHinh);
        }

        parameters = new CourseExamBatchParameters(
            ThoiGianBatDauThucTe: tgBd,
            ThoiGianKetThucThucTe: tgKt,
            ThoiGianThucHanhHinhGio: gioHinh,
            QuangDuongThucHanhHinhKm: kmHinh,
            NgayCapGiayHtkh: ngayCap,
            KetLuanCsdtCode: string.IsNullOrWhiteSpace(KetLuanCsdtCode) ? "1" : KetLuanCsdtCode);
        errorMessage = string.Empty;
        return true;
    }

    public async Task ExportPreviewWorkbookAsync(string path, Course? selectedCourse, CancellationToken cancellationToken = default)
    {
        IsBusy = true;
        try
        {
            TryBuildCommonParameters(out var commonParams, out _);
            var rowsSnap = PreviewRows.ToList();
            var unSnap = UnmatchedExcelRows.ToList();
            await Task.Run(() => _excel.ExportPreviewReport(path, selectedCourse, commonParams, rowsSnap, unSnap), cancellationToken);
            StatusMessage = $"Đã xuất báo cáo đối soát kết quả đào tạo ra Excel ({rowsSnap.Count} học viên).";
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task<int> WriteValidRowsAsync(SqlConnectionSettings settings, Course course, CancellationToken cancellationToken = default)
    {
        if (!TryBuildCommonParameters(out var commonParams, out var paramErr) || commonParams is null)
            throw new InvalidOperationException(paramErr);

        var targetRows = PreviewRows
            .Where(r => r.IsSelectedToWrite && r.Status == StudentResultPreviewStatus.ValidReady)
            .ToList();

        if (targetRows.Count == 0)
            throw new InvalidOperationException("Chưa có học viên hợp lệ nào được tích chọn để lưu vào CSDL.");

        IsBusy = true;
        try
        {
            StatusMessage = $"Đang cập nhật kết quả đào tạo cho {targetRows.Count} học viên hợp lệ vào SQL Server…";
            var written = await _repository.WriteStudentResultsBatchAsync(settings, course.MaKH, commonParams, targetRows, cancellationToken);
            StatusMessage = $"Đã lưu thành công kết quả đào tạo cho {written} học viên hợp lệ của khóa {course.DisplayName}.";
            return written;
        }
        finally
        {
            IsBusy = false;
            OnPropertyChanged(nameof(CanWrite));
        }
    }

    public void ResetSession()
    {
        _courseStudents = [];
        _scoreRows = [];
        _datRows = [];
        _scoreFileSheets = [];
        _datFileSheets = [];
        _selectedScoreSheets = [];
        _selectedDatSheets = [];
        _scoreFilePath = null;
        _datFilePath = null;
        DetachAndClearPreviewRows();
        UnmatchedExcelRows.Clear();
        Summary = new StudentExamSummary(0, 0, 0, 0, 0, 0, 0, 0);
        StatusMessage = "Chưa tải danh sách học viên.";
        OnPropertyChanged(nameof(ScoreFileBadge));
        OnPropertyChanged(nameof(DatFileBadge));
        OnPropertyChanged(nameof(CanSwitchScoreSheet));
        OnPropertyChanged(nameof(CanSwitchDatSheet));
        OnPropertyChanged(nameof(HasLoadedFiles));
    }

    public void RebuildPreview()
    {
        DetachAndClearPreviewRows();
        UnmatchedExcelRows.Clear();

        var stt = 1;
        foreach (var student in _courseStudents)
        {
            var defaultCert = !string.IsNullOrWhiteSpace(student.ExistingSoGiayCNTN)
                ? student.ExistingSoGiayCNTN!
                : string.IsNullOrWhiteSpace(student.HangDaoTao)
                    ? student.MaDK
                    : $"{student.MaDK}-{student.HangDaoTao}";

            var row = new StudentExamPreviewRow
            {
                Stt = stt++,
                Student = student
            };
            row.BeginBatchUpdate();
            row.SoGiayCNTN = defaultCert;
            row.SetScoresFromExcel(null, "—", _roundToOneDecimal);
            row.SetDatFromExcel(null, "—", _roundToOneDecimal);
            row.EndBatchUpdate(autoCheckWhenValid: false);
            row.PropertyChanged += PreviewRow_PropertyChanged;
            PreviewRows.Add(row);
        }

        if (PreviewRows.Count > 0)
        {
            foreach (var row in PreviewRows) row.BeginBatchUpdate();

            MatchScoreRowsToCourse();
            MatchDatRowsToCourse();

            foreach (var row in PreviewRows)
                row.EndBatchUpdate(autoCheckWhenValid: true);
        }

        RecalculateSummary();
        UpdateBannerStatusMessage();
    }

    private void MatchScoreRowsToCourse()
    {
        var matchedRowByStudent = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        foreach (var ex in _scoreRows)
        {
            var (target, badge, warning) = FindMatchingCourseStudent(ex.MaHV, ex.HoVaTen, ex.NgaySinh, ex.NgaySinhRaw, ex.SoCCCD, "File Điểm");
            if (target is null)
            {
                UnmatchedExcelRows.Add(new UnmatchedExcelStudentRow(
                    SourceFileLabel: "File Điểm 5 môn",
                    SheetAndRow: $"{ex.SheetName} · Dòng {ex.RowNumber}",
                    MaHV: ex.MaHV,
                    HoVaTen: ex.HoVaTen,
                    NgaySinhText: ex.NgaySinhRaw,
                    SoCCCD: ex.SoCCCD,
                    ExtraContext: ex.SectionCourseHint,
                    Reason: warning ?? "Không thuộc danh sách học viên của khóa đang chọn"));
                continue;
            }

            if (matchedRowByStudent.TryGetValue(target.MaDK, out var firstExcelRow))
            {
                target.IdentityWarnings.Add($"Bị lặp 2 dòng trong File Điểm 5 môn (dòng {firstExcelRow} và dòng {ex.RowNumber}).");
                continue;
            }

            matchedRowByStudent[target.MaDK] = ex.RowNumber;
            if (!string.IsNullOrWhiteSpace(warning))
                target.IdentityWarnings.Add(warning);
            target.SetScoresFromExcel(ex, badge, _roundToOneDecimal);
        }
    }

    private void MatchDatRowsToCourse()
    {
        var matchedRowByStudent = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        foreach (var ex in _datRows)
        {
            var (target, badge, warning) = FindMatchingCourseStudent(ex.MaHV, ex.HoVaTen, ex.NgaySinh, ex.NgaySinhRaw, ex.SoCCCD, "File DAT");
            if (target is null)
            {
                UnmatchedExcelRows.Add(new UnmatchedExcelStudentRow(
                    SourceFileLabel: "File DAT (Giờ/Km)",
                    SheetAndRow: $"{ex.SheetName} · Dòng {ex.RowNumber}",
                    MaHV: ex.MaHV,
                    HoVaTen: ex.HoVaTen,
                    NgaySinhText: ex.NgaySinhRaw,
                    SoCCCD: ex.SoCCCD,
                    ExtraContext: ex.KhoaHocText,
                    Reason: warning ?? "Không thuộc danh sách học viên của khóa đang chọn"));
                continue;
            }

            if (matchedRowByStudent.TryGetValue(target.MaDK, out var firstExcelRow))
            {
                target.IdentityWarnings.Add($"Bị lặp 2 dòng trong File DAT (dòng {firstExcelRow} và dòng {ex.RowNumber}).");
                continue;
            }

            matchedRowByStudent[target.MaDK] = ex.RowNumber;
            if (!string.IsNullOrWhiteSpace(warning))
                target.IdentityWarnings.Add(warning);
            target.SetDatFromExcel(ex, badge, _roundToOneDecimal);
        }
    }

    private (StudentExamPreviewRow? Target, string Badge, string? IdentityMismatchWarning) FindMatchingCourseStudent(
        string excelMaHv,
        string excelName,
        DateTime? excelDob,
        string excelDobRaw,
        string excelIdCard,
        string fileLabel)
    {
        var normExName = StudentIdentityNormalizer.NormalizeName(excelName);
        var normExId = StudentIdentityNormalizer.NormalizeIdCard(excelIdCard);

        if (!string.IsNullOrEmpty(normExId))
        {
            var idMatches = PreviewRows
                .Where(r => StudentIdentityNormalizer.SameIdCard(r.SoCCCD, normExId))
                .ToList();

            if (idMatches.Count == 1)
            {
                var hit = idMatches[0];
                var mismatches = BuildCrossCheckWarnings(hit, normExName, excelName, excelDob, normExId, excelIdCard, fileLabel, checkId: false);
                return (hit, "✓ CCCD", mismatches);
            }
        }

        if (!string.IsNullOrWhiteSpace(excelMaHv))
        {
            var codeHit = PreviewRows.FirstOrDefault(r => string.Equals(r.MaDK, excelMaHv.Trim(), StringComparison.OrdinalIgnoreCase));
            if (codeHit is not null)
            {
                var mismatches = BuildCrossCheckWarnings(codeHit, normExName, excelName, excelDob, normExId, excelIdCard, fileLabel, checkId: true);
                return (codeHit, "✓ Mã HV", mismatches);
            }
        }

        if (!string.IsNullOrEmpty(normExName) && excelDob is DateTime exDate)
        {
            var nameDobMatches = PreviewRows
                .Where(r => StudentIdentityNormalizer.NormalizeName(r.HoVaTen) == normExName &&
                            r.Student.NgaySinh is DateTime dbDate &&
                            dbDate.Date == exDate.Date)
                .ToList();

            if (nameDobMatches.Count == 1)
            {
                var hit = nameDobMatches[0];
                var mismatches = BuildCrossCheckWarnings(hit, normExName, excelName, excelDob, normExId, excelIdCard, fileLabel, checkId: true);
                return (hit, "✓ Tên+NS", mismatches);
            }

            if (nameDobMatches.Count > 1)
            {
                foreach (var dup in nameDobMatches)
                    dup.IdentityWarnings.Add($"{fileLabel}: Có {nameDobMatches.Count} học viên trùng Họ tên '{excelName}' + Ngày sinh {exDate:dd/MM/yyyy}, cần khớp bằng CCCD hoặc Mã HV.");
                return (null, string.Empty, "Trùng Họ tên + Ngày sinh nhiều học viên trong khóa");
            }
        }

        if (!string.IsNullOrEmpty(normExName))
        {
            var sameNameInCourse = PreviewRows
                .Where(r => StudentIdentityNormalizer.NormalizeName(r.HoVaTen) == normExName)
                .ToList();

            if (sameNameInCourse.Count == 1)
            {
                var candidate = sameNameInCourse[0];
                var bothHaveDob = candidate.Student.NgaySinh is not null && excelDob is not null;
                var bothHaveDiffId = !string.IsNullOrEmpty(normExId) &&
                                     !string.IsNullOrWhiteSpace(candidate.SoCCCD) &&
                                     !StudentIdentityNormalizer.SameIdCard(candidate.SoCCCD, normExId);

                if (!bothHaveDob && !bothHaveDiffId)
                {
                    return (candidate, "✓ Họ tên", null);
                }

                return (null, string.Empty,
                    $"Trùng tên '{candidate.HoVaTen}' trong khóa nhưng lệch Ngày sinh/CCCD (DB: {candidate.NgaySinhDisplay}, CCCD {candidate.SoCCCD})");
            }
        }

        return (null, string.Empty, null);
    }

    private static string? BuildCrossCheckWarnings(
        StudentExamPreviewRow dbRow,
        string normExName,
        string rawExName,
        DateTime? excelDob,
        string normExId,
        string rawExId,
        string fileLabel,
        bool checkId)
    {
        var issues = new List<string>();
        var normDbName = StudentIdentityNormalizer.NormalizeName(dbRow.HoVaTen);

        if (!string.IsNullOrEmpty(normExName) && !string.IsNullOrEmpty(normDbName) && normExName != normDbName)
        {
            issues.Add($"{fileLabel}: Lệch Họ tên (DB='{dbRow.HoVaTen}' ≠ Excel='{rawExName}')");
        }

        if (dbRow.Student.NgaySinh is DateTime dbDob && excelDob is DateTime exDob && dbDob.Date != exDob.Date)
        {
            issues.Add($"{fileLabel}: Lệch Ngày sinh (DB={dbDob:dd/MM/yyyy} ≠ Excel={exDob:dd/MM/yyyy})");
        }

        if (checkId && !string.IsNullOrEmpty(normExId) && !string.IsNullOrWhiteSpace(dbRow.SoCCCD) &&
            !StudentIdentityNormalizer.SameIdCard(dbRow.SoCCCD, normExId))
        {
            issues.Add($"{fileLabel}: Lệch CCCD (DB='{dbRow.SoCCCD}' ≠ Excel='{rawExId}')");
        }

        return issues.Count == 0 ? null : string.Join("; ", issues);
    }

    private void PreviewRow_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(StudentExamPreviewRow.Status) or nameof(StudentExamPreviewRow.IsSelectedToWrite))
        {
            RecalculateSummary();
        }
    }

    private void RecalculateSummary()
    {
        var total = PreviewRows.Count;
        var valid = PreviewRows.Count(r => r.Status == StudentResultPreviewStatus.ValidReady);
        var selected = PreviewRows.Count(r => r.Status == StudentResultPreviewStatus.ValidReady && r.IsSelectedToWrite);
        var missDat = PreviewRows.Count(r => r.Status == StudentResultPreviewStatus.MissingDatFile);
        var missScore = PreviewRows.Count(r => r.Status == StudentResultPreviewStatus.MissingScoreFile);
        var missBoth = PreviewRows.Count(r => r.Status == StudentResultPreviewStatus.MissingBothFiles);
        var err = PreviewRows.Count(r => r.Status == StudentResultPreviewStatus.IdentityOrValueError);

        Summary = new StudentExamSummary(total, valid, selected, missDat, missScore, missBoth, err, UnmatchedExcelRows.Count);
    }

    private void UpdateBannerStatusMessage()
    {
        if (PreviewRows.Count == 0) return;
        if (_scoreRows.Count == 0 && _datRows.Count == 0)
        {
            StatusMessage = $"Đang hiển thị {PreviewRows.Count} học viên của khóa. Hãy nạp cả 2 file Excel (Điểm 5 môn & DAT) để đối soát.";
            return;
        }
        if (_scoreRows.Count == 0)
        {
            StatusMessage = $"Đã nạp File DAT ({_datRows.Count} dòng) — Còn thiếu File Excel Điểm 5 môn nên chưa có học viên nào đủ điều kiện lưu.";
            return;
        }
        if (_datRows.Count == 0)
        {
            StatusMessage = $"Đã nạp File Điểm 5 môn ({_scoreRows.Count} dòng) — Còn thiếu File Excel DAT (Giờ/Km) nên chưa có học viên nào đủ điều kiện lưu.";
            return;
        }

        StatusMessage =
            $"Đối soát hoàn tất: {Summary.ValidBothFilesCount}/{Summary.TotalCourseStudents} học viên HỢP LỆ đủ 2 file · " +
            $"Thiếu DAT: {Summary.MissingDatOnlyCount} · Thiếu Điểm: {Summary.MissingScoreOnlyCount} · " +
            $"Chưa có trong 2 file: {Summary.MissingBothFilesCount} · Lỗi/Lệch: {Summary.ErrorOrMismatchCount}.";
    }

    private void DetachAndClearPreviewRows()
    {
        foreach (var row in PreviewRows)
            row.PropertyChanged -= PreviewRow_PropertyChanged;
        PreviewRows.Clear();
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
