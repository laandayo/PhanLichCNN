using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace PhanLich.Models;

public enum RowValidationStatus { Pending, Valid, Error, Warning }

public sealed class ScheduleImportRow : INotifyPropertyChanged
{
    private string _maKH = string.Empty;
    private string _maGV = string.Empty;
    private string _bienSoXe = string.Empty;
    private DateTime? _ngayBD;
    private DateTime? _ngayKT;
    private string _diaDiem = string.Empty;
    private string _ghiChu = string.Empty;
    private string _tenGV = string.Empty;
    private RowValidationStatus _status;

    public int RowNumber { get; init; }
    public string MaKH { get => _maKH; set => Set(ref _maKH, value); }
    public string MaGV { get => _maGV; set => Set(ref _maGV, value); }
    public string BienSoXe { get => _bienSoXe; set => Set(ref _bienSoXe, value); }
    public DateTime? NgayBD { get => _ngayBD; set => Set(ref _ngayBD, value); }
    public DateTime? NgayKT { get => _ngayKT; set => Set(ref _ngayKT, value); }
    public string DiaDiem { get => _diaDiem; set => Set(ref _diaDiem, value); }
    public string GhiChu { get => _ghiChu; set => Set(ref _ghiChu, value); }
    public string TenGV { get => _tenGV; set => Set(ref _tenGV, value); }
    public ObservableCollection<string> ValidationErrors { get; } = [];
    public ObservableCollection<string> ValidationWarnings { get; } = [];
    public List<string> ImportErrors { get; } = [];
    public RowValidationStatus Status { get => _status; set => Set(ref _status, value); }
    public string ErrorsText => string.Join("; ", ValidationErrors);
    public string StatusText => Status switch { RowValidationStatus.Valid => "VALID", RowValidationStatus.Error => "ERROR", RowValidationStatus.Warning => "WARNING", _ => "PENDING" };

    public event PropertyChangedEventHandler? PropertyChanged;

    public ScheduleImportRow()
    {
        ValidationErrors.CollectionChanged += (_, _) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ErrorsText)));
    }
    private void Set<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        if (propertyName is nameof(Status) or nameof(MaGV) or nameof(MaKH) or nameof(BienSoXe) or nameof(NgayBD) or nameof(NgayKT))
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(StatusText)));
        if (propertyName is nameof(ValidationErrors)) PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ErrorsText)));
    }

    public void AddError(string message)
    {
        if (!ValidationErrors.Contains(message)) ValidationErrors.Add(message);
        Status = RowValidationStatus.Error;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ErrorsText)));
    }

    public void AddWarning(string message)
    {
        if (!ValidationWarnings.Contains(message)) ValidationWarnings.Add(message);
        if (Status != RowValidationStatus.Error) Status = RowValidationStatus.Warning;
    }

    public void ResetValidation()
    {
        ValidationErrors.Clear();
        ValidationWarnings.Clear();
        Status = RowValidationStatus.Pending;
        foreach (var error in ImportErrors) AddError(error);
    }

    public void AddImportError(string message)
    {
        ImportErrors.Add(message);
        AddError(message);
    }
}

public sealed record ExistingSchedule(string ResourceKey, DateTime Start, DateTime End, string? CourseId = null);
public sealed record ScheduledVehicleRow(int MaLichSD, string? MaGV, string? TenGV, string BienSoXe, DateTime? NgayBD, DateTime? NgayKT, string? DiaDiem, string? GhiChu, bool TrangThai);

public sealed class ValidationSnapshot
{
    public Dictionary<string, Course> Courses { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, Teacher> Teachers { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, TrainingVehicle> Vehicles { get; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<(string CourseId, string TeacherId)> TeacherMemberships { get; } = new(new CourseTeacherComparer());
    public HashSet<(string CourseId, string Plate)> VehicleMemberships { get; } = new(new CourseVehicleComparer());
    public List<ExistingSchedule> TeacherSchedules { get; } = [];
    public List<ExistingSchedule> VehicleSchedules { get; } = [];
}

internal sealed class CourseTeacherComparer : IEqualityComparer<(string CourseId, string TeacherId)>
{
    public bool Equals((string CourseId, string TeacherId) x, (string CourseId, string TeacherId) y) =>
        StringComparer.OrdinalIgnoreCase.Equals(x.CourseId, y.CourseId) && StringComparer.OrdinalIgnoreCase.Equals(x.TeacherId, y.TeacherId);
    public int GetHashCode((string CourseId, string TeacherId) obj) => HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(obj.CourseId), StringComparer.OrdinalIgnoreCase.GetHashCode(obj.TeacherId));
}

internal sealed class CourseVehicleComparer : IEqualityComparer<(string CourseId, string Plate)>
{
    public bool Equals((string CourseId, string Plate) x, (string CourseId, string Plate) y) =>
        StringComparer.OrdinalIgnoreCase.Equals(x.CourseId, y.CourseId) && StringComparer.OrdinalIgnoreCase.Equals(x.Plate, y.Plate);
    public int GetHashCode((string CourseId, string Plate) obj) => HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(obj.CourseId), StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Plate));
}
