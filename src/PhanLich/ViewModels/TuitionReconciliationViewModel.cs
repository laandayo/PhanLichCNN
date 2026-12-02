using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using PhanLich.Database;
using PhanLich.Excel;
using PhanLich.Models;

namespace PhanLich.ViewModels;

public sealed class TuitionReconciliationViewModel : INotifyPropertyChanged
{
    private readonly IStudentResultRepository _repository;
    private readonly TuitionExcelService _excel = new();

    private IReadOnlyList<CourseStudentRecord> _courseStudents = [];
    private IReadOnlyList<TuitionPaidExcelRow> _paidRows = [];
    private IReadOnlyList<ExcelSheetInspection> _fileSheets = [];
    private IReadOnlyList<string> _selectedSheets = [];
    private string? _paidFilePath;
    private bool _isBusy;
    private bool _fillPhoneFromExcelWhenDbEmpty = true;
    private bool _extractShortClassIntoNote = true;
    private string _statusMessage = "Bước 1: Chọn khóa học cần đối soát trước, sau đó nạp file Danh sách Đã nộp tiền (.xlsx / .csv).";

    public ObservableCollection<TuitionReconciliationPreviewRow> PreviewRows { get; } = [];
    public ObservableCollection<UnmatchedTuitionExcelRow> UnmatchedPaidRows { get; } = [];

    public Course? CurrentCourse { get; private set; }
    public string? PaidFilePath => _paidFilePath;
    public IReadOnlyList<ExcelSheetInspection> FileSheets => _fileSheets;
    public IReadOnlyList<string> SelectedSheets => _selectedSheets;
    public bool CanSwitchSheet => !string.IsNullOrWhiteSpace(_paidFilePath) && _fileSheets.Count > 1;
    public bool HasLoadedCourseStudents => CurrentCourse is not null && _courseStudents.Count > 0;
    public bool HasPaidFile => !string.IsNullOrWhiteSpace(_paidFilePath) && _paidRows.Count > 0;

    public string PaidFileBadge => string.IsNullOrWhiteSpace(_paidFilePath)
        ? "Chưa chọn file Đã nộp tiền"
        : FormatFileBadge(_paidFilePath, _paidRows.Count, _fileSheets, _selectedSheets);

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

    public bool FillPhoneFromExcelWhenDbEmpty
    {
        get => _fillPhoneFromExcelWhenDbEmpty;
        set
        {
            if (_fillPhoneFromExcelWhenDbEmpty == value) return;
            _fillPhoneFromExcelWhenDbEmpty = value;
            OnPropertyChanged();
            if (_courseStudents.Count > 0 && _paidRows.Count > 0)
                RebuildReconciliation();
        }
    }

    public bool ExtractShortClassIntoNote
    {
        get => _extractShortClassIntoNote;
        set
        {
            if (_extractShortClassIntoNote == value) return;
            _extractShortClassIntoNote = value;
            OnPropertyChanged();
            if (_courseStudents.Count > 0 && _paidRows.Count > 0)
                RebuildReconciliation();
        }
    }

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

    public TuitionReconciliationSummary Summary => new(
        TotalCourseStudents: PreviewRows.Count,
        PaidExactCount: PreviewRows.Count(r => r.Status == TuitionMatchStatus.PaidExactMatch),
        PaidPartialCount: PreviewRows.Count(r => r.Status == TuitionMatchStatus.PaidPartialMismatch),
        UnpaidCount: PreviewRows.Count(r => r.Status == TuitionMatchStatus.UnpaidNotFound),
        SelectedForExportCount: PreviewRows.Count(r => r.IsSelectedForExport),
        UnmatchedPaidFileRowsCount: UnmatchedPaidRows.Count);

    public IReadOnlyList<string> AvailableClassNotes =>
        PreviewRows
            .Select(r => string.IsNullOrWhiteSpace(r.GhiChuExport) ? "(Trống)" : r.GhiChuExport)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(s => s == "(Trống)" ? 1 : 0)
            .ThenBy(s => s, StringComparer.OrdinalIgnoreCase)
            .ToList();

    public event PropertyChangedEventHandler? PropertyChanged;

    public TuitionReconciliationViewModel(IStudentResultRepository repository)
    {
        _repository = repository;
    }

    public void ResetSession()
    {
        CurrentCourse = null;
        _courseStudents = [];
        _paidRows = [];
        _fileSheets = [];
        _selectedSheets = [];
        _paidFilePath = null;
        PreviewRows.Clear();
        UnmatchedPaidRows.Clear();
        StatusMessage = "Chưa kết nối hoặc chưa chọn khóa học.";
        RaiseAllChanged();
    }

    public void ClearImportedPaidFile()
    {
        _paidRows = [];
        _fileSheets = [];
        _selectedSheets = [];
        _paidFilePath = null;
        RebuildReconciliation();
        StatusMessage = "Đã xóa file danh sách nộp tiền đang nạp.";
        RaiseAllChanged();
    }

    public async Task LoadCourseStudentsAsync(SqlConnectionSettings settings, Course course, CancellationToken ct = default)
    {
        try
        {
            IsBusy = true;
            CurrentCourse = course;
            StatusMessage = $"Đang tải danh sách học viên của khóa {course.DisplayName}…";
            var loaded = await _repository.LoadCourseStudentsAsync(settings, course.MaKH, ct);
            SetCourseStudents(course, loaded);
        }
        finally
        {
            IsBusy = false;
        }
    }

    public void SetCourseStudents(Course course, IReadOnlyList<CourseStudentRecord> students)
    {
        CurrentCourse = course;
        _courseStudents = students;
        RebuildReconciliation();

        StatusMessage = students.Count == 0
            ? $"Khóa {course.DisplayName} hiện chưa có học viên nào trong CSDL."
            : (_paidRows.Count > 0
                ? BuildSummaryStatusText()
                : $"Đã nạp {students.Count} học viên của khóa {course.DisplayName}. Giờ bạn có thể chọn File Đã nộp tiền để đối soát.");
        RaiseAllChanged();
    }

    public Task<IReadOnlyList<ExcelSheetInspection>> InspectSheetsAsync(string path) =>
        Task.Run(() => _excel.InspectWorkbookSheets(path));

    public async Task ImportPaidFileAsync(
        string path,
        IReadOnlyCollection<string>? selectedSheets = null,
        IReadOnlyList<ExcelSheetInspection>? preInspected = null)
    {
        try
        {
            IsBusy = true;
            StatusMessage = $"Đang đọc file danh sách nộp tiền: {Path.GetFileName(path)}…";
            var sheets = preInspected ?? await Task.Run(() => _excel.InspectWorkbookSheets(path));
            var chosen = selectedSheets?.ToList() ?? [];
            var rows = await Task.Run(() => _excel.ReadPaidStudentsFile(path, chosen.Count > 0 ? chosen : null));

            _paidFilePath = path;
            _fileSheets = sheets;
            _selectedSheets = chosen;
            _paidRows = rows;

            RebuildReconciliation();
            StatusMessage = BuildSummaryStatusText();
            RaiseAllChanged();
        }
        finally
        {
            IsBusy = false;
        }
    }

    public void SelectRowsByCondition(Func<TuitionReconciliationPreviewRow, bool> predicate)
    {
        foreach (var row in PreviewRows)
            row.IsSelectedForExport = predicate(row);
        OnPropertyChanged(nameof(Summary));
    }

    public void ExportStandardExcel(string path, IReadOnlyList<TuitionReconciliationPreviewRow> rowsToExport, bool includeSttColumn, bool includeDetailSheet)
    {
        _excel.ExportStandardClassWorkbook(path, rowsToExport, includeSttColumn, includeDetailSheet, PreviewRows);
    }

    /// <summary>
    /// Core reconciliation engine comparing Course Students (in Software DB) vs Paid Students (in Excel/CSV)
    /// using the 3 requested fields: Họ tên, CCCD/CMND, and Năm sinh.
    /// </summary>
    public void RebuildReconciliation()
    {
        foreach (var old in PreviewRows)
            old.PropertyChanged -= OnRowPropertyChanged;

        PreviewRows.Clear();
        UnmatchedPaidRows.Clear();

        var hasPaidFile = _paidRows.Count > 0;
        var claimedIndices = new HashSet<int>();

        // Precompute normalized tokens for paid rows
        var normalizedPaid = _paidRows.Select((r, idx) => new PaidCandidate(
            Index: idx,
            Row: r,
            IdNorm: StudentIdentityNormalizer.NormalizeIdCard(r.SoCCCD),
            NameExact: StudentIdentityNormalizer.NormalizeName(r.HoVaTen),
            NameUnsigned: StudentIdentityNormalizer.NormalizeUnsignedName(r.HoVaTen),
            BirthYear: r.NamSinh)).ToArray();

        // Pass 1: Exact 3-field matches first so exact matches always claim their row before partial matches
        var matchedForStudent = new Dictionary<int, (PaidCandidate Candidate, TuitionMatchStatus Status, string Detail)>();

        for (var sIdx = 0; sIdx < _courseStudents.Count; sIdx++)
        {
            if (!hasPaidFile) break;
            var st = _courseStudents[sIdx];
            var stNameExact = StudentIdentityNormalizer.NormalizeName(st.HoVaTen);
            var stNameUnsigned = StudentIdentityNormalizer.NormalizeUnsignedName(st.HoVaTen);
            var stYear = st.BirthYear;

            var exactHit = normalizedPaid.FirstOrDefault(c =>
                !claimedIndices.Contains(c.Index) &&
                !string.IsNullOrEmpty(st.SoCCCD) && !string.IsNullOrEmpty(c.IdNorm) &&
                StudentIdentityNormalizer.SameIdCard(st.SoCCCD, c.IdNorm) &&
                stYear is not null && c.BirthYear == stYear &&
                (c.NameExact == stNameExact || c.NameUnsigned == stNameUnsigned));

            if (exactHit is not null)
            {
                claimedIndices.Add(exactHit.Index);
                var note = exactHit.NameExact == stNameExact
                    ? $"Khớp chuẩn cả 3 tiêu chí (Họ tên + CCCD + Năm sinh {stYear}) · {exactHit.Row.SheetName}#{exactHit.Row.RowNumber}"
                    : $"Khớp CCCD + Năm sinh {stYear} + Họ tên ('{exactHit.Row.HoVaTen}', khác nhẹ dấu) · {exactHit.Row.SheetName}#{exactHit.Row.RowNumber}";
                matchedForStudent[sIdx] = (exactHit, TuitionMatchStatus.PaidExactMatch, note);
            }
        }

        // Pass 2: High-confidence 2-of-3 matches for real-world data entry typos between Tuition & Training systems
        for (var sIdx = 0; sIdx < _courseStudents.Count; sIdx++)
        {
            if (!hasPaidFile || matchedForStudent.ContainsKey(sIdx)) continue;
            var st = _courseStudents[sIdx];
            var stNameExact = StudentIdentityNormalizer.NormalizeName(st.HoVaTen);
            var stNameUnsigned = StudentIdentityNormalizer.NormalizeUnsignedName(st.HoVaTen);
            var stYear = st.BirthYear;

            // 2a: CCCD + BirthYear match (Name has slight typo, e.g. "Hoàng Thảo Hà" vs "HOÀNG THỊ HÀ", "Nguyến" vs "Nguyễn")
            var idAndYear = normalizedPaid.FirstOrDefault(c =>
                !claimedIndices.Contains(c.Index) &&
                !string.IsNullOrEmpty(st.SoCCCD) && !string.IsNullOrEmpty(c.IdNorm) &&
                StudentIdentityNormalizer.SameIdCard(st.SoCCCD, c.IdNorm) &&
                stYear is not null && c.BirthYear == stYear);

            if (idAndYear is not null)
            {
                claimedIndices.Add(idAndYear.Index);
                matchedForStudent[sIdx] = (
                    idAndYear,
                    TuitionMatchStatus.PaidPartialMismatch,
                    $"Khớp CCCD + Năm sinh {stYear}, nhưng Họ tên file nộp tiền ghi '{idAndYear.Row.HoVaTen}' ({idAndYear.Row.SheetName}#{idAndYear.Row.RowNumber})");
                continue;
            }

            // 2b: CCCD + Name match (BirthYear typo or missing, e.g. 2006 vs 2003)
            var idAndName = normalizedPaid.FirstOrDefault(c =>
                !claimedIndices.Contains(c.Index) &&
                !string.IsNullOrEmpty(st.SoCCCD) && !string.IsNullOrEmpty(c.IdNorm) &&
                StudentIdentityNormalizer.SameIdCard(st.SoCCCD, c.IdNorm) &&
                (c.NameExact == stNameExact || c.NameUnsigned == stNameUnsigned));

            if (idAndName is not null)
            {
                claimedIndices.Add(idAndName.Index);
                var yrNote = idAndName.BirthYear?.ToString() ?? "trống";
                matchedForStudent[sIdx] = (
                    idAndName,
                    TuitionMatchStatus.PaidPartialMismatch,
                    $"Khớp CCCD + Họ tên, nhưng Năm sinh file nộp tiền ghi '{yrNote}' vs phần mềm '{stYear?.ToString() ?? "trống"}' ({idAndName.Row.SheetName}#{idAndName.Row.RowNumber})");
                continue;
            }

            // 2c: Name + BirthYear unique match (CCCD has 1-2 digit typo or missing on one side)
            if (!string.IsNullOrEmpty(stNameUnsigned) && stYear is not null)
            {
                var nameYearCandidates = normalizedPaid.Where(c =>
                    !claimedIndices.Contains(c.Index) &&
                    c.BirthYear == stYear &&
                    (c.NameExact == stNameExact || c.NameUnsigned == stNameUnsigned)).ToList();

                if (nameYearCandidates.Count == 1)
                {
                    var hit = nameYearCandidates[0];
                    claimedIndices.Add(hit.Index);
                    var bothMissingId = string.IsNullOrWhiteSpace(st.SoCCCD) && string.IsNullOrWhiteSpace(hit.Row.SoCCCD);
                    matchedForStudent[sIdx] = (
                        hit,
                        bothMissingId ? TuitionMatchStatus.PaidExactMatch : TuitionMatchStatus.PaidPartialMismatch,
                        bothMissingId
                            ? $"Khớp Họ tên + Năm sinh {stYear} (cả 2 bên trống CCCD) · {hit.Row.SheetName}#{hit.Row.RowNumber}"
                            : $"Khớp Họ tên + Năm sinh {stYear}, nhưng CCCD file nộp tiền ghi '{hit.Row.SoCCCD}' vs phần mềm '{st.SoCCCD}' ({hit.Row.SheetName}#{hit.Row.RowNumber})");
                }
            }
        }

        // Build PreviewRows in course order
        for (var sIdx = 0; sIdx < _courseStudents.Count; sIdx++)
        {
            var st = _courseStudents[sIdx];
            var preview = new TuitionReconciliationPreviewRow
            {
                Stt = sIdx + 1,
                Student = st
            };

            if (!hasPaidFile)
            {
                preview.ApplyDefaultFromDbOnly();
            }
            else if (matchedForStudent.TryGetValue(sIdx, out var match))
            {
                preview.ApplyMatchResult(
                    matchedRow: match.Candidate.Row,
                    status: match.Status,
                    detail: match.Detail,
                    fillPhoneFromExcelWhenDbEmpty: _fillPhoneFromExcelWhenDbEmpty,
                    extractShortClassIntoNote: _extractShortClassIntoNote,
                    autoSelectForExport: true);
            }
            else
            {
                preview.ApplyMatchResult(
                    matchedRow: null,
                    status: TuitionMatchStatus.UnpaidNotFound,
                    detail: "Không tìm thấy trong file Danh sách Đã nộp tiền (chưa nộp học phí hoặc lệch cả 2/3 thông tin).",
                    fillPhoneFromExcelWhenDbEmpty: _fillPhoneFromExcelWhenDbEmpty,
                    extractShortClassIntoNote: _extractShortClassIntoNote,
                    autoSelectForExport: false);
            }

            preview.PropertyChanged += OnRowPropertyChanged;
            PreviewRows.Add(preview);
        }

        // Collect unmatched rows from Paid file for transparency
        if (hasPaidFile)
        {
            for (var i = 0; i < normalizedPaid.Length; i++)
            {
                if (claimedIndices.Contains(i)) continue;
                var u = normalizedPaid[i].Row;
                UnmatchedPaidRows.Add(new UnmatchedTuitionExcelRow(
                    SheetAndRow: $"{u.SheetName}#{u.RowNumber}",
                    HoVaTen: u.HoVaTen,
                    NgaySinhRaw: u.NgaySinhRaw,
                    SoCCCD: u.SoCCCD,
                    LopHocRaw: u.LopHocRaw,
                    ShortClassCode: u.ShortClassCode,
                    SoDienThoai: u.SoDienThoai,
                    CanBoTuyenSinh: u.CanBoTuyenSinh,
                    Reason: "Có trong file nộp tiền nhưng chưa thuộc khóa đang chọn trên phần mềm"));
            }
        }

        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(AvailableClassNotes));
    }

    private sealed record PaidCandidate(
        int Index,
        TuitionPaidExcelRow Row,
        string IdNorm,
        string NameExact,
        string NameUnsigned,
        int? BirthYear);

    private string BuildSummaryStatusText()
    {
        var s = Summary;
        return $"Đối soát khóa {CurrentCourse?.DisplayName}: {s.TotalPaidCount}/{s.TotalCourseStudents} HV đã nộp tiền " +
               $"(Chuẩn: {s.PaidExactCount}, Lệch nhẹ 1 TT: {s.PaidPartialCount}) · Chưa nộp: {s.UnpaidCount} · Đang chọn xuất: {s.SelectedForExportCount}.";
    }

    private static string FormatFileBadge(string path, int rowCount, IReadOnlyList<ExcelSheetInspection> allSheets, IReadOnlyList<string> chosen)
    {
        var name = Path.GetFileName(path);
        if (allSheets.Count <= 1)
            return $"✓ {name} ({rowCount} dòng nộp tiền)";
        var sheetLabel = chosen.Count > 0 ? string.Join(", ", chosen) : "Tất cả sheet hợp lệ";
        return $"✓ {name} [{sheetLabel}] ({rowCount} dòng)";
    }

    private void OnRowPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TuitionReconciliationPreviewRow.IsSelectedForExport))
            OnPropertyChanged(nameof(Summary));
        else if (e.PropertyName == nameof(TuitionReconciliationPreviewRow.GhiChuExport))
            OnPropertyChanged(nameof(AvailableClassNotes));
    }

    private void RaiseAllChanged()
    {
        OnPropertyChanged(nameof(PaidFilePath));
        OnPropertyChanged(nameof(PaidFileBadge));
        OnPropertyChanged(nameof(CanSwitchSheet));
        OnPropertyChanged(nameof(HasLoadedCourseStudents));
        OnPropertyChanged(nameof(HasPaidFile));
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(AvailableClassNotes));
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
