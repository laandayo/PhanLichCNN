using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using PhanLich.Services;

namespace PhanLich.Models;

public sealed record TheorySubjectSlotTemplate(
    int TableRowIndex,
    int SubjectNumber,
    string SubjectName,
    bool IsSubjectStartRow,
    int DayGroupIndex,
    string DefaultSession,
    string DurationText);

public sealed record SkippedHolidayItem(DateTime Date, string Note = "")
{
    public string DisplayLabel =>
        $"{TheoryTimetableWordService.FormatVietnameseDayOfWeek(Date.DayOfWeek)}, {Date:dd/MM/yyyy}" +
        (string.IsNullOrWhiteSpace(Note) ? string.Empty : $" ({Note.Trim()})");
}

public sealed record TheorySubjectChoice(int SubjectNumber, string SubjectName)
{
    public string DisplayLabel => $"{SubjectNumber}. {SubjectName}";
}

public sealed record CustomTeachingSlotItem(
    Guid Id,
    DateTime Date,
    string Session,
    int SubjectNumber,
    string SubjectShortName,
    string DurationText)
{
    public string DisplayLabel =>
        $"Môn {SubjectNumber} · {Session} {TheoryTimetableWordService.FormatVietnameseDayOfWeek(Date.DayOfWeek)}, {Date:dd/MM/yyyy} ({DurationText})";
}

public sealed class TheoryTimetablePreviewRow : INotifyPropertyChanged
{
    private string _teacherName = string.Empty;
    private string _session = "Sáng";
    private DateTime? _date;
    private string _dateInput = string.Empty;
    private bool _isSubjectStartRow;
    private string _durationText = string.Empty;

    public int TableRowIndex { get; set; }
    public int SubjectNumber { get; init; }
    public string SubjectName { get; init; } = string.Empty;
    public bool IsStaticExamRow { get; init; }
    public int DayGroupIndex { get; init; }
    public bool IsCustomSlot { get; init; }
    public Guid? CustomSlotId { get; init; }

    public bool IsSubjectStartRow
    {
        get => _isSubjectStartRow;
        set
        {
            if (_isSubjectStartRow == value) return;
            _isSubjectStartRow = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(SubjectNumberDisplay));
            OnPropertyChanged(nameof(SubjectNameDisplay));
            OnPropertyChanged(nameof(TeacherNameDisplay));
        }
    }

    public string DurationText
    {
        get => _durationText;
        set
        {
            var cleaned = value ?? string.Empty;
            if (_durationText == cleaned) return;
            _durationText = cleaned;
            OnPropertyChanged();
        }
    }

    public static IReadOnlyList<string> SharedDurationSuggestions { get; } =
        ["4 tiết", "4 tiết (TH)", "3 tiết (TH)", "2 tiết (TH)", "2 tiết", "3 tiết"];

    public string SubjectNumberDisplay =>
        IsSubjectStartRow || IsStaticExamRow ? SubjectNumber.ToString(CultureInfo.InvariantCulture) : string.Empty;

    public string SubjectNameDisplay =>
        IsSubjectStartRow || IsStaticExamRow ? SubjectName : string.Empty;

    public string TeacherName
    {
        get => _teacherName;
        set
        {
            var cleaned = value?.Trim() ?? string.Empty;
            if (_teacherName == cleaned) return;
            _teacherName = cleaned;
            OnPropertyChanged();
            OnPropertyChanged(nameof(TeacherNameDisplay));
        }
    }

    public string TeacherNameDisplay =>
        IsSubjectStartRow ? _teacherName : string.Empty;

    public string Session
    {
        get => _session;
        set
        {
            var cleaned = value?.Trim() ?? string.Empty;
            if (_session == cleaned) return;
            _session = cleaned;
            OnPropertyChanged();
            OnPropertyChanged(nameof(FormattedDateColumn));
        }
    }

    public DateTime? Date
    {
        get => _date;
        set
        {
            if (_date == value) return;
            _date = value;
            _dateInput = value is DateTime d ? d.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) : string.Empty;
            OnPropertyChanged();
            OnPropertyChanged(nameof(DateInput));
            OnPropertyChanged(nameof(FormattedDateColumn));
        }
    }

    public string DateInput
    {
        get => _dateInput;
        set
        {
            var cleaned = value?.Trim() ?? string.Empty;
            if (_dateInput == cleaned) return;
            _dateInput = cleaned;
            if (!IsStaticExamRow && StudentIdentityNormalizer.TryParseDate(cleaned, out var parsed))
            {
                _date = parsed.Date;
                OnPropertyChanged(nameof(Date));
            }
            OnPropertyChanged();
            OnPropertyChanged(nameof(FormattedDateColumn));
        }
    }

    public static IReadOnlyList<string> SharedSessionOptions { get; } = ["Sáng", "Chiều", "Tối"];
    public IReadOnlyList<string> SessionOptions => SharedSessionOptions;
    public bool IsEditableRow => !IsStaticExamRow;

    public string FormattedDateColumn =>
        IsStaticExamRow
            ? "Bố trí kế hoạch sau"
            : (_date is DateTime d
                ? TheoryTimetableWordService.FormatDateCellText(_session, d)
                : string.Empty);

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}

public sealed class TheoryTimetablePageSetup
{
    public bool IsLandscape { get; set; }
    public bool HorizontalCenter { get; set; } = true;
    public double MarginTopCm { get; set; } = 1.5;
    public double MarginBottomCm { get; set; } = 1.5;
    public double MarginLeftCm { get; set; } = 1.8;
    public double MarginRightCm { get; set; } = 1.8;
    public double TableWidthPercent { get; set; } = 100.0;
    public double BaseFontSizePt { get; set; } = 11.0;
    public double CellPaddingPt { get; set; } = 2.5;
    // Relative column weights matching assets/tkb_template.docx (580, 2420, 2673, 2558, 1386 => 9617)
    public double ColTtWeight { get; set; } = 6.0;
    public double ColSubjectWeight { get; set; } = 25.2;
    public double ColTeacherWeight { get; set; } = 27.8;
    public double ColDateWeight { get; set; } = 26.6;
    public double ColDurationWeight { get; set; } = 14.4;

    public TheoryTimetablePageSetup Clone() => (TheoryTimetablePageSetup)MemberwiseClone();

    public double[] GetNormalizedColumnFractions()
    {
        var raw = new[]
        {
            Math.Max(2.0, ColTtWeight),
            Math.Max(5.0, ColSubjectWeight),
            Math.Max(5.0, ColTeacherWeight),
            Math.Max(5.0, ColDateWeight),
            Math.Max(4.0, ColDurationWeight)
        };
        var sum = raw.Sum();
        return raw.Select(v => v / sum).ToArray();
    }
}

public sealed record TheoryTimetableExportOptions(
    string HangClassesText,
    IReadOnlyDictionary<int, string> TeacherBySubject,
    IReadOnlyList<TheoryTimetablePreviewRow> Rows,
    DateTime AppliedStartDate,
    DateTime AppliedEndDate,
    TheoryTimetablePageSetup? PageSetup = null);
