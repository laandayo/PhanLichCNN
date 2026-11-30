using PhanLich.Models;

namespace PhanLich.Validation;

public sealed class ScheduleConflictEngine
{
    public static bool Overlaps(DateTime start, DateTime end, DateTime otherStart, DateTime otherEnd) =>
        !(end <= otherStart || start >= otherEnd);

    public void ApplyBatchConflicts(IReadOnlyList<ScheduleImportRow> rows, bool blockTeacherConflicts = true)
    {
        ApplyGroupedBatchConflicts(rows, row => row.MaGV, "Giáo viên", isBlockingError: blockTeacherConflicts);
        ApplyGroupedBatchConflicts(rows, row => row.BienSoXe, "Xe", isBlockingError: true);
    }

    private static void ApplyGroupedBatchConflicts(
        IReadOnlyList<ScheduleImportRow> rows,
        Func<ScheduleImportRow, string> keySelector,
        string resourceName,
        bool isBlockingError)
    {
        var groups = rows
            .Where(r => !string.IsNullOrWhiteSpace(keySelector(r)) && r.NgayBD is DateTime start && r.NgayKT is DateTime end && start < end)
            .GroupBy(keySelector, StringComparer.OrdinalIgnoreCase);

        foreach (var group in groups)
        {
            var ordered = group.OrderBy(r => r.NgayBD).ToArray();
            for (var left = 0; left < ordered.Length; left++)
            {
                var a = ordered[left];
                var aStart = a.NgayBD!.Value;
                var aEnd = a.NgayKT!.Value;
                for (var right = left + 1; right < ordered.Length; right++)
                {
                    var b = ordered[right];
                    var bStart = b.NgayBD!.Value;
                    if (bStart >= aEnd) break;
                    if (!Overlaps(aStart, aEnd, bStart, b.NgayKT!.Value)) continue;

                    var msgForA = $"{resourceName} bị trùng lịch với dòng Excel {b.RowNumber} ({ScheduleDateParser.Format(b.NgayBD)} – {ScheduleDateParser.Format(b.NgayKT)}).";
                    var msgForB = $"{resourceName} bị trùng lịch với dòng Excel {a.RowNumber} ({ScheduleDateParser.Format(a.NgayBD)} – {ScheduleDateParser.Format(a.NgayKT)}).";
                    if (isBlockingError)
                    {
                        a.AddError(msgForA);
                        b.AddError(msgForB);
                    }
                    else
                    {
                        a.AddWarning(msgForA);
                        b.AddWarning(msgForB);
                    }
                }
            }
        }
    }

    public void ApplyDatabaseConflicts(
        IReadOnlyList<ScheduleImportRow> rows,
        ValidationSnapshot snapshot,
        bool blockTeacherConflicts = true)
    {
        var teachers = snapshot.TeacherSchedules
            .GroupBy(s => s.ResourceKey, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToArray(), StringComparer.OrdinalIgnoreCase);
        var vehicles = snapshot.VehicleSchedules
            .GroupBy(s => s.ResourceKey, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToArray(), StringComparer.OrdinalIgnoreCase);

        foreach (var row in rows)
        {
            if (row.NgayBD is not DateTime start || row.NgayKT is not DateTime end || start >= end) continue;

            if (teachers.TryGetValue(row.MaGV, out var teacherSchedules))
            {
                var match = teacherSchedules.FirstOrDefault(s => Overlaps(start, end, s.Start, s.End));
                if (match is not null)
                {
                    var message = "Giáo viên đã có lịch dạy xe trùng thời gian trong database" + FormatConflictDetail(match, "xe") + ".";
                    if (blockTeacherConflicts) row.AddError(message);
                    else row.AddWarning(message);
                }
            }

            if (vehicles.TryGetValue(row.BienSoXe, out var vehicleSchedules))
            {
                var match = vehicleSchedules.FirstOrDefault(s => Overlaps(start, end, s.Start, s.End));
                if (match is not null)
                {
                    var message = "Xe tập đã có lịch sử dụng trùng thời gian trong database" + FormatConflictDetail(match, "GV") + ".";
                    row.AddError(message);
                }
            }
        }
    }

    private static string FormatConflictDetail(ExistingSchedule match, string counterpartLabel)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(match.CourseId)) parts.Add($"khóa {match.CourseId}");
        if (!string.IsNullOrWhiteSpace(match.CounterpartKey)) parts.Add($"{counterpartLabel} {match.CounterpartKey}");
        parts.Add($"{ScheduleDateParser.Format(match.Start)} – {ScheduleDateParser.Format(match.End)}");
        return $" ({string.Join(", ", parts)})";
    }
}
