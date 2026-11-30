using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace PhanLich.Models;

public sealed class TeacherWorkImportRow : INotifyPropertyChanged
{
    private string _maKH = string.Empty;
    private string _maGV = string.Empty;
    private string _tenGV = string.Empty;
    private string _loaiGV = string.Empty;
    private DateTime? _ngayBD;
    private DateTime? _ngayKT;
    private string _ngayBDInput = string.Empty;
    private string _ngayKTInput = string.Empty;
    private string? _ngayBDParseError;
    private string? _ngayKTParseError;
    private string _tenMonHoc = string.Empty;
    private string _ghiChu = string.Empty;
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

    public string TenGV { get => _tenGV; set => Set(ref _tenGV, value); }
    public string LoaiGV { get => _loaiGV; set => Set(ref _loaiGV, value); }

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

    public string TenMonHoc
    {
        get => _tenMonHoc;
        set
        {
            var normalized = value?.Trim() ?? string.Empty;
            if (Set(ref _tenMonHoc, normalized)) MarkDirtyFromEdit();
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

    public ObservableCollection<string> ValidationErrors { get; } = [];
    public ObservableCollection<string> ValidationWarnings { get; } = [];
    public List<string> ImportErrors { get; } = [];
    public RowValidationStatus Status { get => _status; set => Set(ref _status, value); }

    public string ErrorsText => string.Join("; ", ValidationErrors);
    public string IssuesText => string.Join("; ", ValidationErrors.Concat(ValidationWarnings.Select(w => "[Cảnh báo] " + w)));
    public string StatusText => Status switch
    {
        RowValidationStatus.Valid => "VALID",
        RowValidationStatus.Error => "ERROR",
        RowValidationStatus.Warning => "WARNING",
        _ => "PENDING"
    };

    public event PropertyChangedEventHandler? PropertyChanged;

    public TeacherWorkImportRow()
    {
        ValidationErrors.CollectionChanged += (_, _) =>
        {
            RaisePropertyChanged(nameof(ErrorsText));
            RaisePropertyChanged(nameof(IssuesText));
        };
        ValidationWarnings.CollectionChanged += (_, _) => RaisePropertyChanged(nameof(IssuesText));
    }

    private void RaisePropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

    private bool Set<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        RaisePropertyChanged(propertyName);
        if (propertyName == nameof(Status)) RaisePropertyChanged(nameof(StatusText));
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
