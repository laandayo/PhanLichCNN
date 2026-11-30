using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using PhanLich.Database;
using PhanLich.Excel;
using PhanLich.Models;
using PhanLich.Services;
using PhanLich.Validation;

namespace PhanLich.ViewModels;

public sealed class TeacherWorkWorkspaceViewModel : INotifyPropertyChanged
{
    private readonly ExcelImportService _excel = new();
    private readonly IScheduleRepository _repository;
    private readonly ITeacherWorkValidationService _validation;
    private ValidationSummary _summary = new(0, 0, 0, 0);
    private string _statusMessage = "Tích chọn các môn học và ngày giờ ở trên, sau đó nạp danh sách giáo viên của khóa để phân lịch hàng loạt.";
    private bool _isBusy;

    public ObservableCollection<TeacherWorkImportRow> Rows { get; } = [];
    public ObservableCollection<TeacherWorkScheduleRow> ExistingCourseWorkSchedules { get; } = [];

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
        Rows.Count > 0 &&
        Summary.Total == Rows.Count &&
        Summary.Errors == 0 &&
        Rows.All(r => r.Status is RowValidationStatus.Valid or RowValidationStatus.Warning);

    public event PropertyChangedEventHandler? PropertyChanged;

    public TeacherWorkWorkspaceViewModel(IScheduleRepository repository, ITeacherWorkValidationService validation)
    {
        _repository = repository;
        _validation = validation;
        Rows.CollectionChanged += (_, e) =>
        {
            if (e.NewItems is not null)
                foreach (TeacherWorkImportRow row in e.NewItems) row.PropertyChanged += Row_PropertyChanged;
            if (e.OldItems is not null)
                foreach (TeacherWorkImportRow row in e.OldItems) row.PropertyChanged -= Row_PropertyChanged;
            RefreshDraftSummary();
            OnPropertyChanged(nameof(CanWrite));
        };
    }

    public TeacherWorkImportRow AddManualRow(
        string maKH,
        Teacher? teacher,
        DateTime? start,
        DateTime? end,
        string subjectsCsv,
        string ghiChu)
    {
        var nextNumber = Rows.Count == 0 ? 1 : Rows.Max(r => r.RowNumber) + 1;
        var row = new TeacherWorkImportRow
        {
            RowNumber = nextNumber,
            MaKH = maKH,
            MaGV = teacher?.MaGV ?? string.Empty,
            TenGV = teacher?.DisplayName ?? string.Empty,
            LoaiGV = teacher?.LoaiHinhDaoTao ?? string.Empty,
            NgayBD = start,
            NgayKT = end,
            TenMonHoc = subjectsCsv,
            GhiChu = ghiChu
        };
        Rows.Add(row);
        RefreshDraftSummary();
        StatusMessage = $"Đã thêm dòng lịch làm việc #{nextNumber}. Hãy bấm Kiểm tra trước khi ghi.";
        return row;
    }

    public (int Added, int SkippedBusy) PopulateAllFreeCourseTeachers(
        Course course,
        IReadOnlyList<Teacher> courseTeachers,
        IReadOnlyList<TeacherWorkScheduleRow> allRawWorkSchedules,
        DateTime start,
        DateTime end,
        string subjectsCsv,
        string ghiChu)
    {
        if (start >= end) throw new InvalidOperationException("Ngày bắt đầu phải nhỏ hơn ngày kết thúc.");

        var busyTeachers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var existing in allRawWorkSchedules)
        {
            if (ScheduleConflictEngine.Overlaps(start, end, existing.NgayBD, existing.NgayKT))
                busyTeachers.Add(existing.MaGV);
        }
        foreach (var draft in Rows)
        {
            if (draft.NgayBD is DateTime ds && draft.NgayKT is DateTime de && ds < de &&
                ScheduleConflictEngine.Overlaps(start, end, ds, de) &&
                !string.IsNullOrWhiteSpace(draft.MaGV))
            {
                busyTeachers.Add(draft.MaGV);
            }
        }

        var nextNumber = Rows.Count == 0 ? 1 : Rows.Max(r => r.RowNumber) + 1;
        var added = 0;
        var skipped = 0;

        foreach (var t in courseTeachers.Where(t => t.TrangThai))
        {
            if (busyTeachers.Contains(t.MaGV))
            {
                skipped++;
                continue;
            }
            Rows.Add(new TeacherWorkImportRow
            {
                RowNumber = nextNumber++,
                MaKH = course.MaKH,
                MaGV = t.MaGV,
                TenGV = t.DisplayName,
                LoaiGV = t.LoaiHinhDaoTao ?? string.Empty,
                NgayBD = start,
                NgayKT = end,
                TenMonHoc = subjectsCsv,
                GhiChu = ghiChu
            });
            busyTeachers.Add(t.MaGV);
            added++;
        }

        RefreshDraftSummary();
        StatusMessage = added > 0
            ? $"Đã nạp {added} giáo viên rảnh của khóa (bỏ qua {skipped} GV đã có lịch LV trùng giờ). Hãy xem lại và bấm Kiểm tra Batch."
            : $"Không nạp thêm được giáo viên nào (đã có lịch hoặc đã nằm trong bảng nháp: {skipped}).";
        return (added, skipped);
    }

    public void ApplyBulkFields(DateTime? start, DateTime? end, string? subjectsCsv, string? ghiChu, string? maKH, IReadOnlyList<TeacherWorkImportRow>? targetRows = null)
    {
        var targets = targetRows is { Count: > 0 } ? targetRows : Rows;
        if (targets.Count == 0) return;

        foreach (var row in targets)
        {
            if (!string.IsNullOrWhiteSpace(maKH)) row.MaKH = maKH;
            if (start is not null) row.NgayBD = start;
            if (end is not null) row.NgayKT = end;
            if (!string.IsNullOrWhiteSpace(subjectsCsv)) row.TenMonHoc = subjectsCsv;
            if (ghiChu is not null) row.GhiChu = ghiChu;
        }
        RefreshDraftSummary();
        StatusMessage = $"Đã áp dụng khung giờ & môn học cho {targets.Count} dòng. Hãy bấm Kiểm tra Batch.";
    }

    public TeacherWorkImportRow DuplicateRow(TeacherWorkImportRow source)
    {
        var nextNumber = Rows.Count == 0 ? 1 : Rows.Max(r => r.RowNumber) + 1;
        var clone = new TeacherWorkImportRow
        {
            RowNumber = nextNumber,
            MaKH = source.MaKH,
            MaGV = source.MaGV,
            TenGV = source.TenGV,
            LoaiGV = source.LoaiGV,
            NgayBD = source.NgayBD,
            NgayKT = source.NgayKT,
            TenMonHoc = source.TenMonHoc,
            GhiChu = source.GhiChu
        };
        var idx = Rows.IndexOf(source);
        if (idx >= 0 && idx < Rows.Count - 1) Rows.Insert(idx + 1, clone);
        else Rows.Add(clone);
        RefreshDraftSummary();
        StatusMessage = $"Đã nhân bản dòng #{source.RowNumber} → dòng #{nextNumber}.";
        return clone;
    }

    public void RemoveRows(IReadOnlyList<TeacherWorkImportRow> toRemove)
    {
        if (toRemove.Count == 0) return;
        foreach (var r in toRemove) Rows.Remove(r);
        foreach (var r in Rows)
        {
            if (r.Status is RowValidationStatus.Valid or RowValidationStatus.Warning)
                r.ResetValidation();
        }
        RefreshDraftSummary();
        StatusMessage = $"Đã xóa {toRemove.Count} dòng. Hãy bấm Kiểm tra lại nếu còn dòng trong bảng.";
        OnPropertyChanged(nameof(CanWrite));
    }

    public void ClearRows()
    {
        Rows.Clear();
        Summary = new ValidationSummary(0, 0, 0, 0);
        StatusMessage = "Đã xóa danh sách nháp lịch giáo viên.";
    }

    public async Task<TeacherWorkExcelImportResult> ImportAsync(string path, string? selectedCourseId, bool fillMissingCourseIds, string defaultSubjectsCsv, CancellationToken cancellationToken = default)
    {
        if (IsBusy) throw new InvalidOperationException("Đang có thao tác khác chạy.");
        IsBusy = true;
        try
        {
            var result = await Task.Run(() => _excel.ReadTeacherWork(path, selectedCourseId, fillMissingCourseIds, defaultSubjectsCsv), cancellationToken);
            Rows.Clear();
            foreach (var row in result.Rows) Rows.Add(row);
            RefreshDraftSummary();
            StatusMessage = result.FilledCourseIds > 0
                ? $"Đã nhập {Rows.Count} dòng từ Excel và tự điền MaKH={selectedCourseId} cho {result.FilledCourseIds} dòng. Hãy bấm Kiểm tra Batch."
                : $"Đã nhập {Rows.Count} dòng lịch giáo viên từ Excel. Hãy bấm Kiểm tra Batch.";
            return result;
        }
        finally { IsBusy = false; }
    }

    public async Task ExportWorkbookAsync(
        string path,
        Course? selectedCourse,
        IReadOnlyList<Teacher> teachers,
        IReadOnlyList<TrainingSubject> subjects,
        string defaultSubjectsCsv,
        CancellationToken cancellationToken = default)
    {
        if (IsBusy) throw new InvalidOperationException("Đang có thao tác khác chạy.");
        IsBusy = true;
        try
        {
            var snapshot = Rows.ToList();
            await Task.Run(() => _excel.ExportTeacherWorkWorkbook(path, selectedCourse, teachers, subjects, defaultSubjectsCsv, snapshot), cancellationToken);
            StatusMessage = snapshot.Count > 0
                ? $"Đã xuất {snapshot.Count} dòng nháp lịch giáo viên ra Excel."
                : "Đã xuất file Excel mẫu phân lịch giáo viên kèm danh mục môn học.";
        }
        finally { IsBusy = false; }
    }

    public async Task<ValidationSummary> ValidateAsync(SqlConnectionSettings settings, CancellationToken cancellationToken = default)
    {
        IsBusy = true;
        try
        {
            Summary = await _validation.ValidateAsync(settings, Rows.ToList(), cancellationToken);
            StatusMessage = $"Kiểm tra hoàn tất: {Summary.Valid} hợp lệ, {Summary.Errors} lỗi.";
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
        if (!CanWrite) throw new InvalidOperationException("Batch lịch giáo viên chưa hợp lệ hoàn toàn. Hãy bấm Kiểm tra lại trước khi ghi.");
        IsBusy = true;
        try
        {
            StatusMessage = $"Đang ghi {Rows.Count} lịch làm việc giáo viên trong một transaction…";
            var count = await _repository.WriteTeacherWorkBatchAsync(settings, Rows.ToList(), Environment.UserName, cancellationToken);
            Rows.Clear();
            Summary = new ValidationSummary(0, 0, 0, 0);
            StatusMessage = $"Đã tạo thành công {count} lịch làm việc giáo viên.";
            OnPropertyChanged(nameof(CanWrite));
            return count;
        }
        catch
        {
            StatusMessage = "Ghi lịch giáo viên thất bại. Không tự động retry; hãy xem chi tiết lỗi kỹ thuật.";
            throw;
        }
        finally
        {
            IsBusy = false;
            OnPropertyChanged(nameof(CanWrite));
        }
    }

    public async Task ReloadCourseWorkSchedulesAsync(SqlConnectionSettings settings, string courseId, bool includeSubjectCols, CancellationToken cancellationToken = default)
    {
        var list = await _repository.LoadCourseTeacherWorkSchedulesAsync(settings, courseId, includeSubjectCols, cancellationToken);
        ExistingCourseWorkSchedules.Clear();
        foreach (var item in list) ExistingCourseWorkSchedules.Add(item);
    }

    private void RefreshDraftSummary()
    {
        Summary = new ValidationSummary(
            Rows.Count,
            Rows.Count(r => r.Status == RowValidationStatus.Valid),
            Rows.Count(r => r.Status == RowValidationStatus.Error),
            Rows.Count(r => r.Status == RowValidationStatus.Warning));
    }

    private void Row_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TeacherWorkImportRow.Status))
        {
            RefreshDraftSummary();
            OnPropertyChanged(nameof(CanWrite));
        }
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
