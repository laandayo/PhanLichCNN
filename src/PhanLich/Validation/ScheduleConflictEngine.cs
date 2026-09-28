using PhanLich.Models;

namespace PhanLich.Validation;

public sealed class ScheduleConflictEngine
{
    public static bool Overlaps(DateTime start, DateTime end, DateTime otherStart, DateTime otherEnd) =>
        !(end <= otherStart || start >= otherEnd);

    public void ApplyBatchConflicts(IReadOnlyList<ScheduleImportRow> rows)
    {
        ApplyGroupedBatchConflicts(rows, row => row.MaGV, "Giáo viên");
        ApplyGroupedBatchConflicts(rows, row => row.BienSoXe, "Xe");
    }

    private static void ApplyGroupedBatchConflicts(IReadOnlyList<ScheduleImportRow> rows, Func<ScheduleImportRow, string> keySelector, string resourceName)
    {
        var groups = rows.Where(r => !string.IsNullOrWhiteSpace(keySelector(r)) && r.NgayBD is DateTime start && r.NgayKT is DateTime end && start < end)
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
                    a.AddError($"{resourceName} bị trùng lịch với dòng Excel {b.RowNumber}.");
                    b.AddError($"{resourceName} bị trùng lịch với dòng Excel {a.RowNumber}.");
                }
            }
        }
    }

    public void ApplyDatabaseConflicts(IReadOnlyList<ScheduleImportRow> rows, ValidationSnapshot snapshot)
    {
        var teachers = snapshot.TeacherSchedules.GroupBy(s => s.ResourceKey, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToArray(), StringComparer.OrdinalIgnoreCase);
        var vehicles = snapshot.VehicleSchedules.GroupBy(s => s.ResourceKey, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToArray(), StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows)
        {
            if (row.NgayBD is not DateTime start || row.NgayKT is not DateTime end || start >= end) continue;
            if (teachers.TryGetValue(row.MaGV, out var teacherSchedules) && teacherSchedules.Any(s => Overlaps(start, end, s.Start, s.End)))
                row.AddError("Giáo viên đã có lịch làm việc trùng thời gian trong database.");
            if (vehicles.TryGetValue(row.BienSoXe, out var vehicleSchedules) && vehicleSchedules.Any(s => Overlaps(start, end, s.Start, s.End)))
                row.AddError("Xe tập đã có lịch sử dụng trùng thời gian trong database.");
        }
    }
}
