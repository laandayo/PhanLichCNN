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

public sealed class TheoryTimetablePreviewRow : INotifyPropertyChanged
{
    private string _teacherName = string.Empty;
    private string _session = "Sáng";
    private DateTime? _date;
    private string _dateInput = string.Empty;

    public int TableRowIndex { get; init; }
    public int SubjectNumber { get; init; }
    public string SubjectName { get; init; } = string.Empty;
    public bool IsSubjectStartRow { get; init; }
    public bool IsStaticExamRow { get; init; }
    public int DayGroupIndex { get; init; }
    public string DurationText { get; init; } = string.Empty;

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

public sealed record TheoryTimetableExportOptions(
    string HangClassesText,
    IReadOnlyDictionary<int, string> TeacherBySubject,
    IReadOnlyList<TheoryTimetablePreviewRow> Rows,
    DateTime AppliedStartDate,
    DateTime AppliedEndDate);
