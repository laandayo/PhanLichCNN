using PhanLich.Models;
using PhanLich.Settings;

namespace PhanLich.Validation;

/// <summary>
/// Mirrors the exact date-boundary logic verified from dbo.usp_CheckWarningLichLSDXeTap
/// and dbo.usp_CheckWarningLichLVGiaoVien:
///   INVALID when @NgayBD &lt;= @NgayKhaiGiang OR @NgayKT &gt;= DATEADD(SECOND, -1, DATEADD(DAY, 1, @NgayBeGiang))
/// </summary>
public static class CourseDateRules
{
    public static DateTime GetExclusiveMaxEnd(DateTime courseEnd) =>
        courseEnd.AddDays(1).AddSeconds(-1);

    public static bool IsStartWithinCourse(DateTime start, DateTime courseStart) =>
        start > courseStart;

    public static bool IsEndWithinCourse(DateTime end, DateTime courseEnd) =>
        end < GetExclusiveMaxEnd(courseEnd);

    public static bool IsWithinCourse(DateTime start, DateTime end, DateTime courseStart, DateTime courseEnd) =>
        start < end && IsStartWithinCourse(start, courseStart) && IsEndWithinCourse(end, courseEnd);

    public static (DateTime Start, DateTime End) SuggestDefaultWindow(Course? course, AppSettings? settings = null)
    {
        var startHour = settings?.DefaultStartHour ?? 8;
        var startMin = settings?.DefaultStartMinute ?? 0;
        var endHour = settings?.DefaultEndHour ?? 17;
        var endMin = settings?.DefaultEndMinute ?? 0;

        if (course?.NgayKG is DateTime kg && course.NgayBG is DateTime bg)
        {
            var start = kg.Date.AddHours(startHour).AddMinutes(startMin);
            if (start <= kg) start = kg.AddMinutes(5);

            var maxExclusive = GetExclusiveMaxEnd(bg);
            var end = bg.Date.AddHours(endHour).AddMinutes(endMin);
            if (end >= maxExclusive) end = maxExclusive.AddMinutes(-5);
            if (end <= start) end = start.AddHours(1);
            return (start, end);
        }

        var fallbackStart = DateTime.Today.AddHours(startHour).AddMinutes(startMin);
        var fallbackEnd = DateTime.Today.AddDays(30).AddHours(endHour).AddMinutes(endMin);
        if (fallbackEnd <= fallbackStart) fallbackEnd = fallbackStart.AddHours(1);
        return (fallbackStart, fallbackEnd);
    }
}
