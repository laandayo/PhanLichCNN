using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using ClosedXML.Excel;
using PhanLich.Excel;
using PhanLich.Models;
using PhanLich.Services;

namespace PhanLich.ViewModels;

public sealed class PhotoAuditViewModel : INotifyPropertyChanged
{
    public const string EmptyRecruiterFilterToken = "(Chưa có CBTS)";

    private readonly TuitionExcelService _recruiterExcel = new();
    private readonly StudentAdmissionExcelService _admissionExcel = new();
    private readonly RecruiterCacheService _recruiterCache;
    private IReadOnlyList<CourseStudentRecord> _courseStudents = [];
    private IReadOnlyList<TuitionReconciliationPreviewRow> _tuitionRows = [];
    private IReadOnlyList<ExcelStudentAdmissionRawRow> _admissionExcelRows = [];
    private IReadOnlyList<RecruiterCompanionEntry> _companionDbRows = [];
    private IReadOnlyList<TuitionPaidExcelRow> _recruiterExcelRows = [];
    private IReadOnlyList<ExcelSheetInspection> _recruiterSheets = [];
    private IReadOnlyList<string> _selectedRecruiterSheets = [];
    private string? _recruiterFilePath;
    private bool _isBusy;
    private string _statusMessage = "Chọn khóa học trên thanh tiêu đề để tự động dò đường dẫn ảnh theo Mã học viên.";

    public PhotoAuditViewModel(RecruiterCacheService? recruiterCache = null)
    {
        _recruiterCache = recruiterCache ?? new RecruiterCacheService();
    }

    public ObservableCollection<PhotoAuditRow> Rows { get; } = [];
    public Course? CurrentCourse { get; private set; }
    public string? RecruiterFilePath => _recruiterFilePath;
    public IReadOnlyList<ExcelSheetInspection> RecruiterFileSheets => _recruiterSheets;
    public IReadOnlyList<string> SelectedRecruiterSheets => _selectedRecruiterSheets;
    public bool HasRecruiterFile => !string.IsNullOrWhiteSpace(_recruiterFilePath) && _recruiterExcelRows.Count > 0;
    public bool CanSwitchRecruiterSheet => !string.IsNullOrWhiteSpace(_recruiterFilePath) && _recruiterSheets.Count > 1;

    public string RecruiterFileBadge
    {
        get
        {
            if (string.IsNullOrWhiteSpace(_recruiterFilePath))
                return "Chưa nạp file Excel CBTS (tự lấy từ file Nhập hồ sơ / Đối soát Học phí / bộ nhớ cục bộ nếu có)";
            var sheetInfo = _selectedRecruiterSheets.Count == 1
                ? $" [Sheet: {_selectedRecruiterSheets[0]}]"
                : (_selectedRecruiterSheets.Count > 1 ? $" [{_selectedRecruiterSheets.Count} sheet]" : string.Empty);
            return $"{Path.GetFileName(_recruiterFilePath)}{sheetInfo} ({_recruiterExcelRows.Count} dòng)";
        }
    }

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

    public PhotoAuditSummary Summary => new(
        TotalStudents: Rows.Count,
        HasPhotoCount: Rows.Count(r => r.Status == PhotoAuditStatus.HasValidPhoto),
        MissingPhotoCount: Rows.Count(r => r.Status == PhotoAuditStatus.MissingPhotoPath),
        MismatchCount: Rows.Count(r => r.Status == PhotoAuditStatus.PathMaDkMismatch),
        DiskMissingCount: Rows.Count(r => r.Status == PhotoAuditStatus.FileMissingOnDisk));

    public IReadOnlyList<string> AvailableRecruiters
    {
        get
        {
            var list = Rows
                .Select(r => r.CanBoTuyenSinh)
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(s => s, StringComparer.Create(CultureInfo.GetCultureInfo("vi-VN"), ignoreCase: true))
                .ToList();

            if (Rows.Any(r => string.IsNullOrWhiteSpace(r.CanBoTuyenSinh)))
                list.Add(EmptyRecruiterFilterToken);

            return list;
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public IReadOnlyList<ExcelSheetInspection> InspectRecruiterFileSheets(string path)
    {
        try
        {
            var sheets = _recruiterExcel.InspectWorkbookSheets(path);
            if (sheets.Any(s => s.IsMatchingFormat))
                return sheets;
        }
        catch (InvalidDataException) { }
        catch (IOException) { }

        return _admissionExcel.InspectWorkbookSheets(path);
    }

    public void ResetSession()
    {
        CurrentCourse = null;
        _courseStudents = [];
        _tuitionRows = [];
        _admissionExcelRows = [];
        _companionDbRows = [];
        _recruiterExcelRows = [];
        _recruiterSheets = [];
        _selectedRecruiterSheets = [];
        _recruiterFilePath = null;
        Rows.Clear();
        StatusMessage = "Chưa kết nối hoặc chưa chọn khóa học.";
        RaiseAllChanged();
    }

    public void SetCourseStudents(
        Course? course,
        IReadOnlyList<CourseStudentRecord> students,
        IReadOnlyList<TuitionReconciliationPreviewRow>? tuitionRows = null)
    {
        CurrentCourse = course;
        _courseStudents = students;
        _tuitionRows = tuitionRows ?? [];
        RebuildAudit();
    }

    public void UpdateTuitionRecruitersSnapshot(IReadOnlyList<TuitionReconciliationPreviewRow>? tuitionRows)
    {
        _tuitionRows = tuitionRows ?? [];
        if (_tuitionRows.Count > 0)
        {
            _recruiterCache.UpsertEntries(_tuitionRows.Select(tr => (
                (string?)tr.SoCCCD,
                (string?)tr.HoVaTen,
                tr.Student?.BirthYear,
                (string?)tr.CanBoTuyenSinh)));
        }

        if (CurrentCourse is not null && _courseStudents.Count > 0)
            RebuildAudit();
    }

    public void UpdateAdmissionRecruitersSnapshot(IReadOnlyList<ExcelStudentAdmissionRawRow>? admissionRows)
    {
        _admissionExcelRows = admissionRows ?? [];
        if (_admissionExcelRows.Count > 0)
        {
            _recruiterCache.UpsertEntries(_admissionExcelRows.Select(ar => (
                (string?)ar.SoCCCD,
                (string?)ar.HoVaTen,
                ar.NgaySinh?.Year,
                (string?)ar.CanBoTuyenSinh)));
        }

        if (CurrentCourse is not null && _courseStudents.Count > 0)
            RebuildAudit();
    }

    public void UpdateCompanionDbRecruiters(IReadOnlyList<RecruiterCompanionEntry>? entries)
    {
        _companionDbRows = entries ?? [];
        if (_companionDbRows.Count > 0)
        {
            _recruiterCache.UpsertEntries(_companionDbRows.Select(e => (
                (string?)e.SoCCCD,
                (string?)e.HoVaTen,
                e.NamSinh,
                (string?)e.CanBoTuyenSinh)));
        }

        if (CurrentCourse is not null && _courseStudents.Count > 0)
            RebuildAudit();
    }

    public IReadOnlyList<RecruiterCompanionEntry> BuildCompanionEntriesFromLastImportedRecruiterFile(string maKH) =>
        _recruiterExcelRows
            .Where(r => !string.IsNullOrWhiteSpace(r.CanBoTuyenSinh))
            .Select(r => new RecruiterCompanionEntry(
                MaKH: maKH,
                SoCCCD: r.SoCCCD,
                HoVaTen: r.HoVaTen,
                NamSinh: r.NamSinh,
                CanBoTuyenSinh: r.CanBoTuyenSinh.Trim(),
                NguonNhap: string.IsNullOrWhiteSpace(_recruiterFilePath) ? "Excel" : Path.GetFileName(_recruiterFilePath)))
            .ToList();

    public async Task ImportRecruiterExcelAsync(
        string path,
        IReadOnlyList<ExcelSheetInspection>? inspectedSheets = null,
        IReadOnlyCollection<string>? selectedSheetNames = null,
        CancellationToken ct = default)
    {
        IsBusy = true;
        try
        {
            var sheets = inspectedSheets ?? await Task.Run(() => InspectRecruiterFileSheets(path), ct);
            var chosen = selectedSheetNames is { Count: > 0 }
                ? selectedSheetNames.ToList()
                : sheets.Where(s => s.IsVisible && s.IsMatchingFormat).Select(s => s.SheetName).ToList();
            if (chosen.Count == 0 && sheets.Count > 0)
                chosen = [sheets[0].SheetName];

            IReadOnlyList<TuitionPaidExcelRow> rows;
            try
            {
                rows = await Task.Run(() => _recruiterExcel.ReadPaidStudentsFile(path, chosen), ct);
            }
            catch (InvalidDataException)
            {
                var admRows = await Task.Run(() => _admissionExcel.ReadProfilesFile(path, chosen), ct);
                rows = admRows.Select(a => new TuitionPaidExcelRow(
                    SheetName: a.SheetName,
                    RowNumber: a.RowNumber,
                    MaSV: string.Empty,
                    HoVaTen: a.HoVaTen,
                    NgaySinh: a.NgaySinh,
                    NgaySinhRaw: a.NgaySinhRaw,
                    NamSinh: a.NgaySinh?.Year,
                    SoCCCD: a.SoCCCD,
                    LopHocRaw: string.Empty,
                    ShortClassCode: string.Empty,
                    SoDienThoai: a.SoDienThoai,
                    HoKhauThuongTru: a.HoKhauThuongTru,
                    CanBoTuyenSinh: a.CanBoTuyenSinh,
                    GhiChuFileNopTien: a.GhiChu,
                    HocPhiDot1: string.Empty)).ToList();
            }

            _recruiterCache.UpsertEntries(rows.Select(er => (
                (string?)er.SoCCCD,
                (string?)er.HoVaTen,
                er.NamSinh,
                (string?)er.CanBoTuyenSinh)));

            _recruiterFilePath = path;
            _recruiterSheets = sheets;
            _selectedRecruiterSheets = chosen;
            _recruiterExcelRows = rows;
            RebuildAudit();
        }
        finally
        {
            IsBusy = false;
            RaiseAllChanged();
        }
    }

    public void ClearRecruiterExcel()
    {
        _recruiterFilePath = null;
        _recruiterSheets = [];
        _selectedRecruiterSheets = [];
        _recruiterExcelRows = [];
        RebuildAudit();
        RaiseAllChanged();
    }

    public void RebuildAudit()
    {
        Rows.Clear();
        if (CurrentCourse is null || _courseStudents.Count == 0)
        {
            StatusMessage = CurrentCourse is null
                ? "Hãy chọn khóa học trên thanh tiêu đề để bắt đầu dò ảnh."
                : $"Khóa {CurrentCourse.DisplayName} hiện chưa có học viên nào trong CSDL.";
            RaiseAllChanged();
            return;
        }

        // Index optional TuitionWorkspace matches by MaDK
        var tuitionCbtsByMaDk = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var tr in _tuitionRows)
        {
            if (!string.IsNullOrWhiteSpace(tr.MaDK) && !string.IsNullOrWhiteSpace(tr.CanBoTuyenSinh))
                tuitionCbtsByMaDk[tr.MaDK] = tr.CanBoTuyenSinh.Trim();
        }

        // Index optional direct recruiter Excel rows
        var recruiterByMaDk = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var recruiterByCccd = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var recruiterByNameYear = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var er in _recruiterExcelRows)
        {
            var cbts = er.CanBoTuyenSinh?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(cbts)) continue;

            if (!string.IsNullOrWhiteSpace(er.MaSV))
                recruiterByMaDk.TryAdd(er.MaSV.Trim(), cbts);

            var normId = StudentIdentityNormalizer.NormalizeIdCard(er.SoCCCD);
            if (!string.IsNullOrWhiteSpace(normId))
                recruiterByCccd.TryAdd(normId, cbts);

            var normName = StudentIdentityNormalizer.NormalizeUnsignedName(er.HoVaTen);
            if (!string.IsNullOrWhiteSpace(normName) && er.NamSinh is int yr)
                recruiterByNameYear.TryAdd($"{normName}|{yr}", cbts);
        }

        // Index companion SQL Server DB recruiter rows
        var companionByCccd = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var companionByNameYear = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var ce in _companionDbRows)
        {
            var cbts = ce.CanBoTuyenSinh?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(cbts)) continue;

            var normId = StudentIdentityNormalizer.NormalizeIdCard(ce.SoCCCD);
            if (!string.IsNullOrWhiteSpace(normId))
                companionByCccd.TryAdd(normId, cbts);

            var normName = StudentIdentityNormalizer.NormalizeUnsignedName(ce.HoVaTen);
            if (!string.IsNullOrWhiteSpace(normName) && ce.NamSinh is int cyr)
                companionByNameYear.TryAdd($"{normName}|{cyr}", cbts);
        }

        // Index optional admission Excel rows loaded in this session
        var admissionByCccd = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var admissionByNameYear = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var ar in _admissionExcelRows)
        {
            var cbts = ar.CanBoTuyenSinh?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(cbts)) continue;

            var normId = StudentIdentityNormalizer.NormalizeIdCard(ar.SoCCCD);
            if (!string.IsNullOrWhiteSpace(normId))
                admissionByCccd.TryAdd(normId, cbts);

            var normName = StudentIdentityNormalizer.NormalizeUnsignedName(ar.HoVaTen);
            if (!string.IsNullOrWhiteSpace(normName) && ar.NgaySinh is DateTime dob)
                admissionByNameYear.TryAdd($"{normName}|{dob.Year}", cbts);
        }

        string ResolveRecruiter(CourseStudentRecord st)
        {
            if (!string.IsNullOrWhiteSpace(st.MaDK) && recruiterByMaDk.TryGetValue(st.MaDK.Trim(), out var r1))
                return r1;

            var normId = StudentIdentityNormalizer.NormalizeIdCard(st.SoCCCD);
            if (!string.IsNullOrWhiteSpace(normId) && recruiterByCccd.TryGetValue(normId, out var r2))
                return r2;

            var normName = StudentIdentityNormalizer.NormalizeUnsignedName(st.HoVaTen);
            if (!string.IsNullOrWhiteSpace(normName) && st.BirthYear is int yr &&
                recruiterByNameYear.TryGetValue($"{normName}|{yr}", out var r3))
            {
                return r3;
            }

            if (!string.IsNullOrWhiteSpace(normId) && companionByCccd.TryGetValue(normId, out var rComp1))
                return rComp1;

            if (!string.IsNullOrWhiteSpace(normName) && st.BirthYear is int yrComp &&
                companionByNameYear.TryGetValue($"{normName}|{yrComp}", out var rComp2))
            {
                return rComp2;
            }

            if (tuitionCbtsByMaDk.TryGetValue(st.MaDK, out var rTuition))
                return rTuition;

            if (!string.IsNullOrWhiteSpace(normId) && admissionByCccd.TryGetValue(normId, out var rAdm1))
                return rAdm1;

            if (!string.IsNullOrWhiteSpace(normName) && st.BirthYear is int yrAdm &&
                admissionByNameYear.TryGetValue($"{normName}|{yrAdm}", out var rAdm2))
            {
                return rAdm2;
            }

            var cached = _recruiterCache.TryResolve(st.SoCCCD, st.HoVaTen, st.BirthYear);
            if (!string.IsNullOrWhiteSpace(cached))
                return cached;

            return st.CanBoTuyenSinh ?? string.Empty;
        }

        var ordered = _courseStudents
            .OrderBy(s => ParseSoHoSoOrMax(s.SoHoSo))
            .ThenBy(s => s.MaDK, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var stt = 1;
        foreach (var student in ordered)
        {
            Rows.Add(new PhotoAuditRow(stt++, student, ResolveRecruiter(student)));
        }

        UpdateSummaryStatus();
        RaiseAllChanged();
    }

    public async Task VerifyUncFilesOnDiskAsync(
        IProgress<(int Completed, int Total)>? progress = null,
        CancellationToken ct = default)
    {
        var targets = Rows.Where(r => !string.IsNullOrWhiteSpace(r.DuongDanAnh)).ToList();
        if (targets.Count == 0)
        {
            StatusMessage = "Chưa có học viên nào có đường dẫn ảnh để kiểm tra file UNC.";
            return;
        }

        IsBusy = true;
        try
        {
            var results = new List<(PhotoAuditRow Row, bool Exists)>(targets.Count);
            await Task.Run(() =>
            {
                for (var i = 0; i < targets.Count; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    var row = targets[i];
                    var exists = false;
                    try
                    {
                        exists = File.Exists(row.DuongDanAnh);
                    }
                    catch
                    {
                        exists = false;
                    }
                    results.Add((row, exists));
                    progress?.Report((i + 1, targets.Count));
                }
            }, ct);

            foreach (var (row, exists) in results)
                row.SetDiskExists(exists);

            UpdateSummaryStatus(checkedDisk: true);
            RaiseAllChanged();
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task ExportAuditWorkbookAsync(
        string path,
        IReadOnlyList<PhotoAuditRow> rowsToExport,
        CancellationToken ct = default)
    {
        IsBusy = true;
        try
        {
            var courseTitle = CurrentCourse?.DisplayName ?? string.Empty;
            await Task.Run(() =>
            {
                using var wb = new XLWorkbook();
                var ws = wb.Worksheets.Add("DoAnh");

                string[] headers =
                [
                    "STT", "Số HS", "Mã học viên (MaDK)", "Họ và tên", "Ngày sinh",
                    "CCCD / HC", "SĐT", "Hạng", "Cán bộ tuyển sinh",
                    "Trạng thái ảnh", "Đường dẫn ảnh", "Chi tiết đối chiếu"
                ];

                ws.Cell(1, 1).Value = $"BÁO CÁO DÒ ẢNH HỒ SƠ — {courseTitle}";
                ws.Range(1, 1, 1, headers.Length).Merge();
                ws.Cell(1, 1).Style.Font.Bold = true;
                ws.Cell(1, 1).Style.Font.FontSize = 13;

                for (var i = 0; i < headers.Length; i++)
                {
                    var cell = ws.Cell(2, i + 1);
                    cell.Value = headers[i];
                    cell.Style.Font.Bold = true;
                    cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#1E3A8A");
                    cell.Style.Font.FontColor = XLColor.White;
                }

                var r = 3;
                foreach (var item in rowsToExport)
                {
                    ws.Cell(r, 1).Value = item.Stt;
                    ws.Cell(r, 2).Value = item.SoHoSo;
                    ws.Cell(r, 3).Value = item.MaDK;
                    ws.Cell(r, 4).Value = item.HoVaTen;
                    ws.Cell(r, 5).Value = item.NgaySinhDisplay;
                    ws.Cell(r, 6).Value = item.SoCCCD;
                    ws.Cell(r, 7).Value = item.SoDienThoai;
                    ws.Cell(r, 8).Value = item.HangDaoTao;
                    ws.Cell(r, 9).Value = item.CanBoTuyenSinh;
                    ws.Cell(r, 10).Value = item.StatusBadge;
                    ws.Cell(r, 11).Value = item.DuongDanAnh;
                    ws.Cell(r, 12).Value = item.DetailNote;

                    if (item.Status is PhotoAuditStatus.MissingPhotoPath or PhotoAuditStatus.FileMissingOnDisk)
                        ws.Range(r, 1, r, headers.Length).Style.Fill.BackgroundColor = XLColor.FromHtml("#FEE2E2");
                    else if (item.Status == PhotoAuditStatus.PathMaDkMismatch)
                        ws.Range(r, 1, r, headers.Length).Style.Fill.BackgroundColor = XLColor.FromHtml("#FEF3C7");

                    r++;
                }

                ws.Columns().AdjustToContents();
                wb.SaveAs(path);
            }, ct);

            StatusMessage = $"Đã xuất báo cáo dò ảnh ({rowsToExport.Count} học viên) ra file Excel.";
        }
        finally
        {
            IsBusy = false;
            RaiseAllChanged();
        }
    }

    private void UpdateSummaryStatus(bool checkedDisk = false)
    {
        var s = Summary;
        var extra = checkedDisk
            ? $" · Mất file UNC: {s.DiskMissingCount}"
            : string.Empty;
        var missingTotal = s.MissingPhotoCount + s.MismatchCount + s.DiskMissingCount;

        StatusMessage = missingTotal == 0
            ? $"✔ Toàn bộ {s.TotalStudents} học viên đều có đường dẫn ảnh khớp Mã học viên{extra}."
            : $"⚠ Phát hiện {s.MissingPhotoCount} thiếu đường dẫn ảnh · {s.MismatchCount} lệch Mã HV trong tên file{extra} (đã có ảnh chuẩn: {s.HasPhotoCount}/{s.TotalStudents}).";
    }

    private static int ParseSoHoSoOrMax(string? soHoSo) =>
        int.TryParse(soHoSo, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) && n > 0 ? n : int.MaxValue;

    private void RaiseAllChanged()
    {
        OnPropertyChanged(nameof(CurrentCourse));
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(AvailableRecruiters));
        OnPropertyChanged(nameof(RecruiterFileBadge));
        OnPropertyChanged(nameof(HasRecruiterFile));
        OnPropertyChanged(nameof(CanSwitchRecruiterSheet));
        OnPropertyChanged(nameof(StatusMessage));
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
