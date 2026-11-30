using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using PhanLich.Database;
using PhanLich.Excel;
using PhanLich.Models;
using PhanLich.Services;
using PhanLich.Validation;

namespace PhanLich.ViewModels;

public sealed class ScheduleWorkspaceViewModel : INotifyPropertyChanged
{
    private readonly ExcelImportService _excel = new();
    private readonly IScheduleValidationService _validation;
    private readonly IScheduleRepository _repository;
    private ValidationSummary _summary = new(0, 0, 0, 0);
    private string _statusMessage = "Chưa có dữ liệu phân lịch trong bảng nháp.";
    private string _explorerStatusMessage = "Bấm \"Tải lịch toàn hệ thống\" (hoặc chọn khóa học) để xem lịch Tổng quát / Giáo viên / Xe.";
    private bool _isBusy;
    private bool _blockTeacherConflicts = true;
    private bool _explorerLoaded;
    private int _freeTeachersCount;
    private int _busyTeachersCount;
    private int _freeVehiclesCount;
    private int _busyVehiclesCount;
    private IReadOnlyList<Teacher> _allTeachers = [];
    private IReadOnlyList<TrainingVehicle> _allVehicles = [];
    private IReadOnlyList<CrossCourseVehicleScheduleRow> _rawVehicleSchedules = [];
    private IReadOnlyList<TeacherWorkScheduleRow> _rawTeacherWorkSchedules = [];

    public ObservableCollection<ScheduleImportRow> Rows { get; } = [];
    public ObservableCollection<ScheduledVehicleRow> ExistingSchedules { get; } = [];

    // Cross-course explorer collections
    public ObservableCollection<CrossCourseVehicleScheduleRow> FilteredOverviewSchedules { get; } = [];
    public ObservableCollection<TeacherAvailabilityRow> TeacherAvailabilities { get; } = [];
    public ObservableCollection<VehicleAvailabilityRow> VehicleAvailabilities { get; } = [];
    public ObservableCollection<CrossCourseVehicleScheduleRow> SelectedTeacherVehicleSchedules { get; } = [];
    public ObservableCollection<TeacherWorkScheduleRow> SelectedTeacherWorkSchedules { get; } = [];
    public ObservableCollection<CrossCourseVehicleScheduleRow> SelectedVehicleSchedules { get; } = [];

    public ValidationSummary Summary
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

    public string ExplorerStatusMessage
    {
        get => _explorerStatusMessage;
        private set { _explorerStatusMessage = value; OnPropertyChanged(); }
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

    public bool ExplorerLoaded => _explorerLoaded;
    public IReadOnlyList<Teacher> AllCenterTeachers => _allTeachers;
    public IReadOnlyList<TrainingVehicle> AllCenterVehicles => _allVehicles;
    public IReadOnlyList<CrossCourseVehicleScheduleRow> RawVehicleSchedules => _rawVehicleSchedules;
    public IReadOnlyList<TeacherWorkScheduleRow> RawTeacherWorkSchedules => _rawTeacherWorkSchedules;
    public int TotalRawSchedulesCount => _rawVehicleSchedules.Count;
    public int TotalRawTeacherWorkCount => _rawTeacherWorkSchedules.Count;
    public int FreeTeachersCount => _freeTeachersCount;
    public int BusyTeachersCount => _busyTeachersCount;
    public int FreeVehiclesCount => _freeVehiclesCount;
    public int BusyVehiclesCount => _busyVehiclesCount;

    public bool BlockTeacherConflicts
    {
        get => _blockTeacherConflicts;
        set
        {
            if (_blockTeacherConflicts == value) return;
            _blockTeacherConflicts = value;
            OnPropertyChanged();
            InvalidateValidationAfterRuleOrRowChange("Đã đổi chế độ kiểm tra trùng lịch giáo viên — hãy bấm Kiểm tra lại trước khi ghi.");
        }
    }

    public bool CanWrite =>
        !IsBusy &&
        Rows.Count > 0 &&
        Summary.Total == Rows.Count &&
        Summary.Errors == 0 &&
        Rows.All(r => r.Status is RowValidationStatus.Valid or RowValidationStatus.Warning);

    public event PropertyChangedEventHandler? PropertyChanged;

    public ScheduleWorkspaceViewModel(IScheduleRepository repository, IScheduleValidationService validation)
    {
        _repository = repository;
        _validation = validation;
        Rows.CollectionChanged += (_, e) =>
        {
            if (e.NewItems is not null)
                foreach (ScheduleImportRow row in e.NewItems) row.PropertyChanged += Row_PropertyChanged;
            if (e.OldItems is not null)
                foreach (ScheduleImportRow row in e.OldItems) row.PropertyChanged -= Row_PropertyChanged;
            RefreshDraftSummaryCounts();
            OnPropertyChanged(nameof(CanWrite));
        };
    }

    public async Task<ExcelImportResult> ImportAsync(string path, string? selectedCourseId, bool fillMissingCourseIds, CancellationToken cancellationToken = default)
    {
        if (IsBusy) throw new InvalidOperationException("Đang có một thao tác khác chạy.");
        IsBusy = true;
        StatusMessage = "Đang đọc workbook Excel…";
        try
        {
            var result = await Task.Run(() => _excel.Read(path, selectedCourseId, fillMissingCourseIds), cancellationToken);
            Rows.Clear();
            foreach (var row in result.Rows) Rows.Add(row);
            RefreshDraftSummaryCounts();
            StatusMessage = result.FilledCourseIds > 0
                ? $"Đã tự điền MaKH={selectedCourseId} cho {result.FilledCourseIds} dòng theo xác nhận của bạn. Hãy bấm Kiểm tra trước khi ghi."
                : $"Đã nhập {Rows.Count} dòng từ Excel. Bấm Kiểm tra để xác thực toàn bộ batch.";
            return result;
        }
        finally { IsBusy = false; }
    }

    public async Task ExportWorkbookAsync(
        string path,
        Course? selectedCourse,
        IReadOnlyList<Teacher> teachers,
        IReadOnlyList<TrainingVehicle> vehicles,
        CancellationToken cancellationToken = default)
    {
        if (IsBusy) throw new InvalidOperationException("Đang có một thao tác khác chạy.");
        IsBusy = true;
        try
        {
            var snapshotRows = Rows.ToList();
            await Task.Run(() => _excel.ExportWorkbook(path, selectedCourse, teachers, vehicles, snapshotRows), cancellationToken);
            StatusMessage = snapshotRows.Count > 0
                ? $"Đã xuất {snapshotRows.Count} dòng nháp ra file Excel."
                : "Đã xuất file Excel mẫu kèm danh mục giáo viên và xe của khóa học.";
        }
        finally { IsBusy = false; }
    }

    public ScheduleImportRow AddManualRow(
        string maKH,
        Teacher? teacher,
        TrainingVehicle? vehicle,
        DateTime? ngayBD,
        DateTime? ngayKT,
        string diaDiem,
        string ghiChu)
    {
        var nextNumber = Rows.Count == 0 ? 1 : Rows.Max(r => r.RowNumber) + 1;
        var row = new ScheduleImportRow
        {
            RowNumber = nextNumber,
            MaKH = maKH,
            MaGV = teacher?.MaGV ?? string.Empty,
            BienSoXe = vehicle?.BienSoXe ?? string.Empty,
            NgayBD = ngayBD,
            NgayKT = ngayKT,
            DiaDiem = diaDiem,
            GhiChu = ghiChu,
            TenGV = teacher?.DisplayName ?? string.Empty
        };
        Rows.Add(row);
        RefreshDraftSummaryCounts();
        StatusMessage = $"Đã thêm dòng #{nextNumber}. Hãy bấm Kiểm tra trước khi ghi vào Database.";
        return row;
    }

    public ScheduleImportRow DuplicateRow(ScheduleImportRow source)
    {
        var nextNumber = Rows.Count == 0 ? 1 : Rows.Max(r => r.RowNumber) + 1;
        var clone = new ScheduleImportRow
        {
            RowNumber = nextNumber,
            MaKH = source.MaKH,
            MaGV = source.MaGV,
            TenGV = source.TenGV,
            BienSoXe = source.BienSoXe,
            NgayBD = source.NgayBD,
            NgayKT = source.NgayKT,
            DiaDiem = source.DiaDiem,
            GhiChu = source.GhiChu
        };
        var idx = Rows.IndexOf(source);
        if (idx >= 0 && idx < Rows.Count - 1) Rows.Insert(idx + 1, clone);
        else Rows.Add(clone);
        RefreshDraftSummaryCounts();
        StatusMessage = $"Đã nhân bản dòng #{source.RowNumber} → dòng #{nextNumber}. Hãy chỉnh sửa và bấm Kiểm tra.";
        return clone;
    }

    public (int Added, int FreeTeachers, int FreeVehicles) AutoPairFreeResources(
        Course course,
        IReadOnlyList<Teacher> courseTeachers,
        IReadOnlyList<TrainingVehicle> courseVehicles,
        DateTime start,
        DateTime end,
        string diaDiem,
        string ghiChu)
    {
        if (start >= end) throw new InvalidOperationException("Ngày bắt đầu phải nhỏ hơn ngày kết thúc để ghép lịch tự động.");

        var busyVehicles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var busyTeachers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var existing in _rawVehicleSchedules)
        {
            if (!ScheduleConflictEngine.Overlaps(start, end, existing.NgayBD, existing.NgayKT)) continue;
            busyVehicles.Add(existing.BienSoXe);
            if (!string.IsNullOrWhiteSpace(existing.MaGV)) busyTeachers.Add(existing.MaGV);
        }

        foreach (var draft in Rows)
        {
            if (draft.NgayBD is not DateTime dStart || draft.NgayKT is not DateTime dEnd || dStart >= dEnd) continue;
            if (!ScheduleConflictEngine.Overlaps(start, end, dStart, dEnd)) continue;
            if (!string.IsNullOrWhiteSpace(draft.BienSoXe)) busyVehicles.Add(draft.BienSoXe);
            if (!string.IsNullOrWhiteSpace(draft.MaGV)) busyTeachers.Add(draft.MaGV);
        }

        var freeTeachers = courseTeachers
            .Where(t => t.TrangThai && (!BlockTeacherConflicts || !busyTeachers.Contains(t.MaGV)))
            .ToList();
        var freeVehicles = courseVehicles
            .Where(v => v.TrangThai && !busyVehicles.Contains(v.BienSoXe))
            .ToList();

        var pairCount = Math.Min(freeTeachers.Count, freeVehicles.Count);
        var nextNumber = Rows.Count == 0 ? 1 : Rows.Max(r => r.RowNumber) + 1;

        for (var i = 0; i < pairCount; i++)
        {
            var row = new ScheduleImportRow
            {
                RowNumber = nextNumber++,
                MaKH = course.MaKH,
                MaGV = freeTeachers[i].MaGV,
                TenGV = freeTeachers[i].DisplayName,
                BienSoXe = freeVehicles[i].BienSoXe,
                NgayBD = start,
                NgayKT = end,
                DiaDiem = diaDiem,
                GhiChu = ghiChu
            };
            Rows.Add(row);
        }

        RefreshDraftSummaryCounts();
        StatusMessage = pairCount > 0
            ? $"Đã tự động ghép {pairCount} cặp Giáo viên – Xe đang rảnh (GV rảnh: {freeTeachers.Count}, Xe rảnh: {freeVehicles.Count}). Hãy xem lại và bấm Kiểm tra."
            : $"Không ghép thêm được cặp nào (GV rảnh: {freeTeachers.Count}, Xe rảnh: {freeVehicles.Count} trong khung giờ đã chọn).";
        return (pairCount, freeTeachers.Count, freeVehicles.Count);
    }

    public void ApplyBulkFieldsToDraft(DateTime? start, DateTime? end, string? diaDiem, string? maKH)
    {
        if (Rows.Count == 0) return;
        foreach (var row in Rows)
        {
            if (!string.IsNullOrWhiteSpace(maKH)) row.MaKH = maKH;
            if (start is not null) row.NgayBD = start;
            if (end is not null) row.NgayKT = end;
            if (!string.IsNullOrWhiteSpace(diaDiem)) row.DiaDiem = diaDiem;
        }
        RefreshDraftSummaryCounts();
        StatusMessage = $"Đã cập nhật khung giờ / địa điểm cho {Rows.Count} dòng nháp. Hãy bấm Kiểm tra lại.";
    }

    public void RemoveRows(IReadOnlyList<ScheduleImportRow> toRemove)
    {
        if (toRemove.Count == 0) return;
        foreach (var row in toRemove) Rows.Remove(row);
        RefreshDraftSummaryCounts();
        InvalidateValidationAfterRuleOrRowChange($"Đã xóa {toRemove.Count} dòng. Hãy bấm Kiểm tra lại nếu còn dòng trong danh sách.");
    }

    public async Task<ValidationSummary> ValidateAsync(SqlConnectionSettings settings, CancellationToken cancellationToken = default)
    {
        IsBusy = true;
        try
        {
            Summary = await _validation.ValidateAsync(settings, Rows.ToList(), BlockTeacherConflicts, cancellationToken);
            StatusMessage = $"Kiểm tra hoàn tất: {Summary.Valid} hợp lệ, {Summary.Warnings} cảnh báo, {Summary.Errors} lỗi.";
            return Summary;
        }
        finally
        {
            IsBusy = false;
            OnPropertyChanged(nameof(CanWrite));
        }
    }

    public async Task<int> WriteAsync(SqlConnectionSettings settings, CancellationToken cancellationToken = default)
    {
        if (!CanWrite) throw new InvalidOperationException("Batch chưa hợp lệ hoàn toàn. Hãy chạy Kiểm tra lại trước khi ghi.");
        IsBusy = true;
        try
        {
            StatusMessage = $"Đang ghi {Rows.Count} lịch trong một transaction…";
            var count = await _repository.WriteBatchAsync(settings, Rows.ToList(), Environment.UserName, BlockTeacherConflicts, cancellationToken);
            Rows.Clear();
            Summary = new ValidationSummary(0, 0, 0, 0);
            StatusMessage = $"Đã tạo thành công {count} lịch sử dụng xe tập.";
            OnPropertyChanged(nameof(CanWrite));
            return count;
        }
        catch
        {
            StatusMessage = "Ghi thất bại. Không tự động retry để tránh tạo lịch trùng; đọc chi tiết lỗi kỹ thuật để biết trạng thái transaction.";
            throw;
        }
        finally
        {
            IsBusy = false;
            OnPropertyChanged(nameof(CanWrite));
        }
    }

    public async Task ReloadSchedulesAsync(SqlConnectionSettings settings, string courseId, CancellationToken cancellationToken = default)
    {
        var schedules = await _repository.LoadCourseSchedulesAsync(settings, courseId, cancellationToken);
        ExistingSchedules.Clear();
        foreach (var schedule in schedules) ExistingSchedules.Add(schedule);
    }

    public async Task LoadScheduleExplorerAsync(
        SqlConnectionSettings settings,
        GplxDatabaseAdapter adapter,
        DateTime? queryFrom,
        DateTime? queryTo,
        bool includeTeacherWorkSchedules,
        bool includeSubjectCols = false,
        CancellationToken cancellationToken = default)
    {
        var resourcesTask = adapter.LoadAllActiveResourcesAsync(settings, cancellationToken);
        var schedulesTask = _repository.LoadScheduleExplorerAsync(settings, queryFrom, queryTo, includeTeacherWorkSchedules, includeSubjectCols, cancellationToken);
        await Task.WhenAll(resourcesTask, schedulesTask);

        var (teachers, vehicles) = await resourcesTask;
        var explorer = await schedulesTask;

        _allTeachers = teachers;
        _allVehicles = vehicles;
        _rawVehicleSchedules = explorer.VehicleSchedules;
        _rawTeacherWorkSchedules = explorer.TeacherWorkSchedules;
        _explorerLoaded = true;
        OnPropertyChanged(nameof(ExplorerLoaded));
    }

    public void RefreshExplorerPresentation(
        Course? selectedCourse,
        IReadOnlyList<Teacher> courseTeachers,
        IReadOnlyList<TrainingVehicle> courseVehicles,
        DateTime? checkStart,
        DateTime? checkEnd,
        bool onlySelectedCourseResources,
        string? searchText,
        bool onlyFreeTeachers = false,
        bool onlyFreeVehicles = false)
    {
        var query = searchText?.Trim() ?? string.Empty;
        var hasWindow = checkStart is DateTime ws && checkEnd is DateTime we && ws < we;
        var wStart = checkStart ?? DateTime.MinValue;
        var wEnd = checkEnd ?? DateTime.MinValue;

        var courseTeacherSet = new HashSet<string>(courseTeachers.Select(t => t.MaGV), StringComparer.OrdinalIgnoreCase);
        var courseVehicleSet = new HashSet<string>(courseVehicles.Select(v => v.BienSoXe), StringComparer.OrdinalIgnoreCase);
        var filterByCourse = onlySelectedCourseResources && selectedCourse is not null;

        // 1. Overview schedules
        FilteredOverviewSchedules.Clear();
        foreach (var item in _rawVehicleSchedules)
        {
            if (filterByCourse &&
                !string.Equals(item.MaKH, selectedCourse!.MaKH, StringComparison.OrdinalIgnoreCase) &&
                !courseVehicleSet.Contains(item.BienSoXe) &&
                (string.IsNullOrWhiteSpace(item.MaGV) || !courseTeacherSet.Contains(item.MaGV)))
            {
                continue;
            }

            if (hasWindow && !ScheduleConflictEngine.Overlaps(wStart, wEnd, item.NgayBD, item.NgayKT))
                continue;

            if (!string.IsNullOrWhiteSpace(query) && !MatchesOverviewSearch(item, query))
                continue;

            FilteredOverviewSchedules.Add(item);
        }

        // 2. Per-Teacher availability
        var sourceTeachers = filterByCourse ? courseTeachers : (_allTeachers.Count > 0 ? _allTeachers : courseTeachers);
        var vehicleByTeacher = _rawVehicleSchedules
            .Where(s => !string.IsNullOrWhiteSpace(s.MaGV))
            .GroupBy(s => s.MaGV!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToArray(), StringComparer.OrdinalIgnoreCase);
        var workByTeacher = _rawTeacherWorkSchedules
            .GroupBy(s => s.MaGV, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToArray(), StringComparer.OrdinalIgnoreCase);

        TeacherAvailabilities.Clear();
        var busyTeacherCount = 0;
        var totalEvaluatedTeachers = 0;
        foreach (var t in sourceTeachers)
        {
            if (!string.IsNullOrWhiteSpace(query) &&
                !t.MaGV.Contains(query, StringComparison.OrdinalIgnoreCase) &&
                !t.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            vehicleByTeacher.TryGetValue(t.MaGV, out var vList);
            workByTeacher.TryGetValue(t.MaGV, out var wList);
            vList ??= [];
            wList ??= [];

            CrossCourseVehicleScheduleRow? overlap = hasWindow
                ? vList.FirstOrDefault(s => ScheduleConflictEngine.Overlaps(wStart, wEnd, s.NgayBD, s.NgayKT))
                : null;
            TeacherWorkScheduleRow? workOverlap = hasWindow
                ? wList.FirstOrDefault(s => ScheduleConflictEngine.Overlaps(wStart, wEnd, s.NgayBD, s.NgayKT))
                : null;

            var isBusy = overlap is not null;
            var isBusyWork = workOverlap is not null;
            totalEvaluatedTeachers++;
            if (isBusy) busyTeacherCount++;
            if (onlyFreeTeachers && (isBusy || isBusyWork)) continue;

            var statusText = !hasWindow
                ? $"{vList.Length} lịch xe"
                : (isBusy ? "BẬN DẠY XE" : "RẢNH XE");
            var detail = !hasWindow
                ? (vList.Length > 0 ? $"Gần nhất: khóa {vList[0].MaKH} (xe {vList[0].BienSoXe}, {ScheduleDateParser.Format(vList[0].NgayBD)} – {ScheduleDateParser.Format(vList[0].NgayKT)})" : "Chưa có lịch xe")
                : (overlap is not null
                    ? $"Trùng xe khóa {overlap.MaKH} (xe {overlap.BienSoXe}, {ScheduleDateParser.Format(overlap.NgayBD)} – {ScheduleDateParser.Format(overlap.NgayKT)})"
                    : "Rảnh lịch xe");

            var workStatusText = !hasWindow
                ? $"{wList.Length} lịch LV"
                : (isBusyWork ? $"CẤN LỊCH LV ({workOverlap!.MaKH})" : "RẢNH LỊCH LV");
            var workDetail = workOverlap is not null
                ? $"Cấn lịch LV khóa {workOverlap.MaKH} ({ScheduleDateParser.Format(workOverlap.NgayBD)} – {ScheduleDateParser.Format(workOverlap.NgayKT)})"
                : "Không cấn lịch làm việc";

            TeacherAvailabilities.Add(new TeacherAvailabilityRow(
                t.MaGV,
                t.DisplayName,
                t.LoaiHinhDaoTao,
                courseTeacherSet.Contains(t.MaGV),
                vList.Length,
                wList.Length,
                isBusy,
                statusText,
                detail,
                isBusyWork,
                workStatusText,
                workDetail));
        }

        // 3. Per-Vehicle availability
        var sourceVehicles = filterByCourse ? courseVehicles : (_allVehicles.Count > 0 ? _allVehicles : courseVehicles);
        var schedulesByPlate = _rawVehicleSchedules
            .GroupBy(s => s.BienSoXe, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToArray(), StringComparer.OrdinalIgnoreCase);

        VehicleAvailabilities.Clear();
        var busyVehicleCount = 0;
        var totalEvaluatedVehicles = 0;
        foreach (var v in sourceVehicles)
        {
            if (!string.IsNullOrWhiteSpace(query) &&
                !v.BienSoXe.Contains(query, StringComparison.OrdinalIgnoreCase) &&
                !(v.NhanHieu?.Contains(query, StringComparison.OrdinalIgnoreCase) == true) &&
                !(v.HangXe?.Contains(query, StringComparison.OrdinalIgnoreCase) == true))
            {
                continue;
            }

            schedulesByPlate.TryGetValue(v.BienSoXe, out var vList);
            vList ??= [];

            CrossCourseVehicleScheduleRow? overlap = hasWindow
                ? vList.FirstOrDefault(s => ScheduleConflictEngine.Overlaps(wStart, wEnd, s.NgayBD, s.NgayKT))
                : null;

            var isBusy = overlap is not null;
            totalEvaluatedVehicles++;
            if (isBusy) busyVehicleCount++;
            if (onlyFreeVehicles && isBusy) continue;

            var statusText = !hasWindow
                ? $"{vList.Length} lịch"
                : (isBusy ? "ĐANG KẸT LỊCH" : "RẢNH");
            var detail = !hasWindow
                ? (vList.Length > 0 ? $"Gần nhất: khóa {vList[0].MaKH} ({ScheduleDateParser.Format(vList[0].NgayBD)} – {ScheduleDateParser.Format(vList[0].NgayKT)})" : "Chưa có lịch sử dụng")
                : (overlap is not null
                    ? $"Kẹt khóa {overlap.MaKH} (GV {overlap.MaGV} {overlap.TenGV}, {ScheduleDateParser.Format(overlap.NgayBD)} – {ScheduleDateParser.Format(overlap.NgayKT)})"
                    : "Xe trống trong khung giờ đang xét");

            VehicleAvailabilities.Add(new VehicleAvailabilityRow(
                v.BienSoXe,
                v.NhanHieu,
                v.HangXe,
                v.LoaiXe,
                courseVehicleSet.Contains(v.BienSoXe),
                vList.Length,
                isBusy,
                statusText,
                detail));
        }

        _busyTeachersCount = busyTeacherCount;
        _freeTeachersCount = Math.Max(0, totalEvaluatedTeachers - busyTeacherCount);
        _busyVehiclesCount = busyVehicleCount;
        _freeVehiclesCount = Math.Max(0, totalEvaluatedVehicles - busyVehicleCount);
        OnPropertyChanged(nameof(TotalRawSchedulesCount));
        OnPropertyChanged(nameof(FreeTeachersCount));
        OnPropertyChanged(nameof(BusyTeachersCount));
        OnPropertyChanged(nameof(FreeVehiclesCount));
        OnPropertyChanged(nameof(BusyVehiclesCount));

        ExplorerStatusMessage = hasWindow
            ? $"Khung giờ {ScheduleDateParser.Format(wStart)} → {ScheduleDateParser.Format(wEnd)}: {FilteredOverviewSchedules.Count} lịch trùng · GV rảnh {_freeTeachersCount}/{totalEvaluatedTeachers} · Xe rảnh {_freeVehiclesCount}/{totalEvaluatedVehicles}."
            : $"Tổng quan toàn hệ thống: {_rawVehicleSchedules.Count} lịch đang hiệu lực (hiển thị {FilteredOverviewSchedules.Count}) · {totalEvaluatedTeachers} giáo viên · {totalEvaluatedVehicles} xe tập.";
    }

    public void SelectTeacherForDetail(string? maGV)
    {
        SelectedTeacherVehicleSchedules.Clear();
        SelectedTeacherWorkSchedules.Clear();
        if (string.IsNullOrWhiteSpace(maGV)) return;

        foreach (var item in _rawVehicleSchedules
                     .Where(s => string.Equals(s.MaGV, maGV, StringComparison.OrdinalIgnoreCase))
                     .OrderByDescending(s => s.NgayBD))
        {
            SelectedTeacherVehicleSchedules.Add(item);
        }

        foreach (var item in _rawTeacherWorkSchedules
                     .Where(s => string.Equals(s.MaGV, maGV, StringComparison.OrdinalIgnoreCase))
                     .OrderByDescending(s => s.NgayBD))
        {
            SelectedTeacherWorkSchedules.Add(item);
        }
    }

    public void SelectVehicleForDetail(string? bienSoXe)
    {
        SelectedVehicleSchedules.Clear();
        if (string.IsNullOrWhiteSpace(bienSoXe)) return;

        foreach (var item in _rawVehicleSchedules
                     .Where(s => string.Equals(s.BienSoXe, bienSoXe, StringComparison.OrdinalIgnoreCase))
                     .OrderByDescending(s => s.NgayBD))
        {
            SelectedVehicleSchedules.Add(item);
        }
    }

    public void ClearRows()
    {
        Rows.Clear();
        Summary = new ValidationSummary(0, 0, 0, 0);
        StatusMessage = "Đã xóa danh sách nhập.";
    }

    public void ClearExplorer()
    {
        _explorerLoaded = false;
        _allTeachers = [];
        _allVehicles = [];
        _rawVehicleSchedules = [];
        _rawTeacherWorkSchedules = [];
        FilteredOverviewSchedules.Clear();
        TeacherAvailabilities.Clear();
        VehicleAvailabilities.Clear();
        SelectedTeacherVehicleSchedules.Clear();
        SelectedTeacherWorkSchedules.Clear();
        SelectedVehicleSchedules.Clear();
        ExplorerStatusMessage = "Chưa tải dữ liệu tra cứu lịch.";
        OnPropertyChanged(nameof(ExplorerLoaded));
    }

    private void InvalidateValidationAfterRuleOrRowChange(string message)
    {
        if (Rows.Count == 0)
        {
            Summary = new ValidationSummary(0, 0, 0, 0);
            return;
        }
        foreach (var row in Rows)
        {
            if (row.Status is RowValidationStatus.Valid or RowValidationStatus.Warning)
                row.ResetValidation();
        }
        RefreshDraftSummaryCounts();
        StatusMessage = message;
        OnPropertyChanged(nameof(CanWrite));
    }

    private void RefreshDraftSummaryCounts()
    {
        Summary = new ValidationSummary(
            Rows.Count,
            Rows.Count(r => r.Status == RowValidationStatus.Valid),
            Rows.Count(r => r.Status == RowValidationStatus.Error),
            Rows.Count(r => r.Status == RowValidationStatus.Warning));
    }

    private static bool MatchesOverviewSearch(CrossCourseVehicleScheduleRow row, string query) =>
        row.MaKH.Contains(query, StringComparison.OrdinalIgnoreCase) ||
        row.TenKH.Contains(query, StringComparison.OrdinalIgnoreCase) ||
        row.BienSoXe.Contains(query, StringComparison.OrdinalIgnoreCase) ||
        (row.MaGV?.Contains(query, StringComparison.OrdinalIgnoreCase) == true) ||
        (row.TenGV?.Contains(query, StringComparison.OrdinalIgnoreCase) == true) ||
        (row.DiaDiem?.Contains(query, StringComparison.OrdinalIgnoreCase) == true);

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

    private void Row_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ScheduleImportRow.Status))
        {
            RefreshDraftSummaryCounts();
            OnPropertyChanged(nameof(CanWrite));
        }
    }
}
