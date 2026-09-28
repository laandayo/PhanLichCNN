using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using PhanLich.Database;
using PhanLich.Excel;
using PhanLich.Models;
using PhanLich.Services;

namespace PhanLich.ViewModels;

public sealed class ScheduleWorkspaceViewModel : INotifyPropertyChanged
{
    private readonly ExcelImportService _excel = new();
    private readonly IScheduleValidationService _validation;
    private readonly IScheduleRepository _repository;
    private ValidationSummary _summary = new(0, 0, 0, 0);
    private string _statusMessage = "Chế độ kiểm tra — chưa có lịch được nhập.";
    private bool _isBusy;

    public ObservableCollection<ScheduleImportRow> Rows { get; } = [];
    public ObservableCollection<ScheduledVehicleRow> ExistingSchedules { get; } = [];
    public ValidationSummary Summary { get => _summary; private set { _summary = value; OnPropertyChanged(); OnPropertyChanged(nameof(CanWrite)); } }
    public string StatusMessage { get => _statusMessage; private set { _statusMessage = value; OnPropertyChanged(); } }
    public bool IsBusy { get => _isBusy; private set { _isBusy = value; OnPropertyChanged(); OnPropertyChanged(nameof(CanWrite)); } }
    public bool CanWrite => !IsBusy && Rows.Count > 0 && Summary.Valid == Rows.Count && Summary.Errors == 0 && Rows.All(r => r.Status == RowValidationStatus.Valid);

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
            Summary = new ValidationSummary(Rows.Count, 0, result.Rows.Count(r => r.Status == RowValidationStatus.Error), 0);
            StatusMessage = result.FilledCourseIds > 0
                ? $"Đã tự điền MaKH={selectedCourseId} cho {result.FilledCourseIds} dòng theo xác nhận của bạn. Hãy chạy Kiểm tra trước khi ghi."
                : $"Đã nhập {Rows.Count} dòng từ Excel. Chưa kiểm tra, chưa thể ghi.";
            return result;
        }
        finally { IsBusy = false; }
    }

    public async Task<ValidationSummary> ValidateAsync(SqlConnectionSettings settings, CancellationToken cancellationToken = default)
    {
        IsBusy = true;
        try
        {
            Summary = await _validation.ValidateAsync(settings, Rows.ToList(), cancellationToken);
            StatusMessage = $"Kiểm tra hoàn tất: {Summary.Valid} hợp lệ, {Summary.Errors} lỗi, {Summary.Warnings} cảnh báo.";
            return Summary;
        }
        finally { IsBusy = false; OnPropertyChanged(nameof(CanWrite)); }
    }

    public async Task<int> WriteAsync(SqlConnectionSettings settings, CancellationToken cancellationToken = default)
    {
        if (!CanWrite) throw new InvalidOperationException("Batch chưa hợp lệ hoàn toàn. Hãy chạy kiểm tra lại trước khi ghi.");
        IsBusy = true;
        try
        {
            StatusMessage = $"Đang ghi {Rows.Count} lịch trong một transaction…";
            var count = await _repository.WriteBatchAsync(settings, Rows.ToList(), Environment.UserName, cancellationToken);
            Rows.Clear();
            Summary = new ValidationSummary(0, 0, 0, 0);
            StatusMessage = $"Đã tạo {count} lịch.";
            OnPropertyChanged(nameof(CanWrite));
            return count;
        }
        catch
        {
            StatusMessage = "Ghi thất bại. Không tự động retry để tránh tạo lịch trùng; đọc lỗi kỹ thuật để biết trạng thái transaction.";
            throw;
        }
        finally { IsBusy = false; OnPropertyChanged(nameof(CanWrite)); }
    }

    public async Task ReloadSchedulesAsync(SqlConnectionSettings settings, string courseId, CancellationToken cancellationToken = default)
    {
        var schedules = await _repository.LoadCourseSchedulesAsync(settings, courseId, cancellationToken);
        ExistingSchedules.Clear();
        foreach (var schedule in schedules) ExistingSchedules.Add(schedule);
    }

    public void ClearRows()
    {
        Rows.Clear();
        Summary = new ValidationSummary(0, 0, 0, 0);
        StatusMessage = "Đã xóa danh sách nhập.";
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

    private void Row_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ScheduleImportRow.Status)) OnPropertyChanged(nameof(CanWrite));
    }
}
