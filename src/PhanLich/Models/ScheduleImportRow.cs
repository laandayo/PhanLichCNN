using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace PhanLich.Models;

public static class ScheduleDateParser
{
    public const string DisplayFormat = "dd/MM/yyyy HH:mm";

    private static readonly string[] ExactFormats =
    [
        "dd/MM/yyyy HH:mm",
        "d/M/yyyy HH:mm",
        "dd/MM/yyyy H:mm",
        "d/M/yyyy H:mm",
        "dd/MM/yyyy HH:mm:ss",
        "d/M/yyyy HH:mm:ss",
        "dd/MM/yyyy",
        "d/M/yyyy",
        "dd-MM-yyyy HH:mm",
        "d-M-yyyy HH:mm",
        "dd-MM-yyyy",
        "yyyy-MM-dd HH:mm",
        "yyyy-MM-dd HH:mm:ss",
        "yyyy-MM-ddTHH:mm",
        "yyyy-MM-ddTHH:mm:ss",
        "yyyy-MM-dd"
    ];

    public static bool TryParse(string? text, out DateTime result)
    {
        result = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var trimmed = text.Trim();
        var viCulture = CultureInfo.GetCultureInfo("vi-VN");
        if (DateTime.TryParseExact(trimmed, ExactFormats, viCulture, DateTimeStyles.AllowWhiteSpaces, out result))
            return true;
        if (DateTime.TryParseExact(trimmed, ExactFormats, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out result))
            return true;

        var cultures = new[] { viCulture, CultureInfo.CurrentCulture, CultureInfo.GetCultureInfo("en-US") };
        foreach (var culture in cultures)
        {
            if (DateTime.TryParse(trimmed, culture, DateTimeStyles.AllowWhiteSpaces, out result))
                return true;
        }
        return false;
    }

    public static string Format(DateTime? value) =>
        value?.ToString(DisplayFormat, CultureInfo.InvariantCulture) ?? string.Empty;
}

public enum RowValidationStatus { Pending, Valid, Error, Warning }

public sealed class ScheduleImportRow : INotifyPropertyChanged
{
    private string _maKH = string.Empty;
    private string _maGV = string.Empty;
    private string _bienSoXe = string.Empty;
    private DateTime? _ngayBD;
    private DateTime? _ngayKT;
    private string _ngayBDInput = string.Empty;
    private string _ngayKTInput = string.Empty;
    private string? _ngayBDParseError;
    private string? _ngayKTParseError;
    private string _diaDiem = string.Empty;
    private string _ghiChu = string.Empty;
    private string _tenGV = string.Empty;
    private RowValidationStatus _status;

    public int RowNumber { get; set; }

    public string MaKH
    {
        get => _maKH;
        set
        {
            var normalized = value?.Trim() ?? string.Empty;
            if (Set(ref _maKH, normalized)) MarkDirtyFromEdit();
        }
    }

    public string MaGV
    {
        get => _maGV;
        set
        {
            var normalized = value?.Trim() ?? string.Empty;
            if (Set(ref _maGV, normalized))
            {
                TenGV = string.Empty;
                MarkDirtyFromEdit();
            }
        }
    }

    public string BienSoXe
    {
        get => _bienSoXe;
        set
        {
            var normalized = value?.Trim() ?? string.Empty;
            if (Set(ref _bienSoXe, normalized)) MarkDirtyFromEdit();
        }
    }

    public DateTime? NgayBD
    {
        get => _ngayBD;
        set
        {
            var formatted = ScheduleDateParser.Format(value);
            var changed = Set(ref _ngayBD, value);
            _ngayBDParseError = null;
            if (!string.Equals(_ngayBDInput, formatted, StringComparison.Ordinal))
            {
                _ngayBDInput = formatted;
                RaisePropertyChanged(nameof(NgayBDInput));
            }
            if (changed) MarkDirtyFromEdit();
        }
    }

    public DateTime? NgayKT
    {
        get => _ngayKT;
        set
        {
            var formatted = ScheduleDateParser.Format(value);
            var changed = Set(ref _ngayKT, value);
            _ngayKTParseError = null;
            if (!string.Equals(_ngayKTInput, formatted, StringComparison.Ordinal))
            {
                _ngayKTInput = formatted;
                RaisePropertyChanged(nameof(NgayKTInput));
            }
            if (changed) MarkDirtyFromEdit();
        }
    }

    public string NgayBDInput
    {
        get => _ngayBDInput;
        set
        {
            var trimmed = value?.Trim() ?? string.Empty;
            if (string.Equals(_ngayBDInput, trimmed, StringComparison.Ordinal)) return;
            _ngayBDInput = trimmed;
            RaisePropertyChanged();
            if (string.IsNullOrWhiteSpace(trimmed))
            {
                _ngayBD = null;
                _ngayBDParseError = null;
            }
            else if (ScheduleDateParser.TryParse(trimmed, out var parsed))
            {
                _ngayBD = parsed;
                _ngayBDParseError = null;
                _ngayBDInput = ScheduleDateParser.Format(parsed);
                RaisePropertyChanged();
            }
            else
            {
                _ngayBD = null;
                _ngayBDParseError = $"Dòng {RowNumber}: giá trị NgayBD \"{trimmed}\" không phải ngày giờ hợp lệ (dd/MM/yyyy HH:mm).";
            }
            RaisePropertyChanged(nameof(NgayBD));
            MarkDirtyFromEdit();
        }
    }

    public string NgayKTInput
    {
        get => _ngayKTInput;
        set
        {
            var trimmed = value?.Trim() ?? string.Empty;
            if (string.Equals(_ngayKTInput, trimmed, StringComparison.Ordinal)) return;
            _ngayKTInput = trimmed;
            RaisePropertyChanged();
            if (string.IsNullOrWhiteSpace(trimmed))
            {
                _ngayKT = null;
                _ngayKTParseError = null;
            }
            else if (ScheduleDateParser.TryParse(trimmed, out var parsed))
            {
                _ngayKT = parsed;
                _ngayKTParseError = null;
                _ngayKTInput = ScheduleDateParser.Format(parsed);
                RaisePropertyChanged();
            }
            else
            {
                _ngayKT = null;
                _ngayKTParseError = $"Dòng {RowNumber}: giá trị NgayKT \"{trimmed}\" không phải ngày giờ hợp lệ (dd/MM/yyyy HH:mm).";
            }
            RaisePropertyChanged(nameof(NgayKT));
            MarkDirtyFromEdit();
        }
    }

    public string DiaDiem
    {
        get => _diaDiem;
        set
        {
            var normalized = value?.Trim() ?? string.Empty;
            if (Set(ref _diaDiem, normalized)) MarkDirtyFromEdit();
        }
    }

    public string GhiChu
    {
        get => _ghiChu;
        set
        {
            var normalized = value?.Trim() ?? string.Empty;
            if (Set(ref _ghiChu, normalized)) MarkDirtyFromEdit();
        }
    }

    public string TenGV { get => _tenGV; set => Set(ref _tenGV, value); }
    public ObservableCollection<string> ValidationErrors { get; } = [];
    public ObservableCollection<string> ValidationWarnings { get; } = [];
    public List<string> ImportErrors { get; } = [];
    public RowValidationStatus Status { get => _status; set => Set(ref _status, value); }
    public string ErrorsText => string.Join("; ", ValidationErrors);
    public string WarningsText => string.Join("; ", ValidationWarnings);
    public string IssuesText => string.Join("; ",
        ValidationErrors.Concat(ValidationWarnings.Select(w => "[Cảnh báo] " + w)));

    public string StatusText => Status switch
    {
        RowValidationStatus.Valid => "VALID",
        RowValidationStatus.Error => "ERROR",
        RowValidationStatus.Warning => "WARNING",
        _ => "PENDING"
    };

    public event PropertyChangedEventHandler? PropertyChanged;

    public ScheduleImportRow()
    {
        ValidationErrors.CollectionChanged += (_, _) =>
        {
            RaisePropertyChanged(nameof(ErrorsText));
            RaisePropertyChanged(nameof(IssuesText));
        };
        ValidationWarnings.CollectionChanged += (_, _) =>
        {
            RaisePropertyChanged(nameof(WarningsText));
            RaisePropertyChanged(nameof(IssuesText));
        };
    }

    private void RaisePropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

    private bool Set<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        RaisePropertyChanged(propertyName);
        if (propertyName == nameof(Status))
            RaisePropertyChanged(nameof(StatusText));
        return true;
    }

    private void MarkDirtyFromEdit()
    {
        ValidationErrors.Clear();
        ValidationWarnings.Clear();
        Status = RowValidationStatus.Pending;
        ReapplyParseAndImportErrors();
    }

    private void ReapplyParseAndImportErrors()
    {
        if (_ngayBDParseError is not null) AddError(_ngayBDParseError);
        if (_ngayKTParseError is not null) AddError(_ngayKTParseError);
        foreach (var error in ImportErrors) AddError(error);
    }

    public void SetRawInvalidDate(string columnName, string rawText, string message)
    {
        if (string.Equals(columnName, "NgayBD", StringComparison.OrdinalIgnoreCase))
        {
            _ngayBD = null;
            _ngayBDInput = rawText;
            _ngayBDParseError = message;
            RaisePropertyChanged(nameof(NgayBD));
            RaisePropertyChanged(nameof(NgayBDInput));
            AddError(message);
        }
        else if (string.Equals(columnName, "NgayKT", StringComparison.OrdinalIgnoreCase))
        {
            _ngayKT = null;
            _ngayKTInput = rawText;
            _ngayKTParseError = message;
            RaisePropertyChanged(nameof(NgayKT));
            RaisePropertyChanged(nameof(NgayKTInput));
            AddError(message);
        }
        else
        {
            AddImportError(message);
        }
    }

    public void AddError(string message)
    {
        if (!ValidationErrors.Contains(message)) ValidationErrors.Add(message);
        Status = RowValidationStatus.Error;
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
        ReapplyParseAndImportErrors();
    }

    public void AddImportError(string message)
    {
        if (!ImportErrors.Contains(message)) ImportErrors.Add(message);
        AddError(message);
    }
}

public sealed record ExistingSchedule(
    string ResourceKey,
    DateTime Start,
    DateTime End,
    string? CourseId = null,
    string? CounterpartKey = null);

public sealed record ScheduledVehicleRow(
    int MaLichSD,
    string? MaGV,
    string? TenGV,
    string BienSoXe,
    DateTime? NgayBD,
    DateTime? NgayKT,
    string? DiaDiem,
    string? GhiChu,
    bool TrangThai);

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
    public int GetHashCode((string CourseId, string TeacherId) obj) =>
        HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(obj.CourseId), StringComparer.OrdinalIgnoreCase.GetHashCode(obj.TeacherId));
}

internal sealed class CourseVehicleComparer : IEqualityComparer<(string CourseId, string Plate)>
{
    public bool Equals((string CourseId, string Plate) x, (string CourseId, string Plate) y) =>
        StringComparer.OrdinalIgnoreCase.Equals(x.CourseId, y.CourseId) && StringComparer.OrdinalIgnoreCase.Equals(x.Plate, y.Plate);
    public int GetHashCode((string CourseId, string Plate) obj) =>
        HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(obj.CourseId), StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Plate));
}
