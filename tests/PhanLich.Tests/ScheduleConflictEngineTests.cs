using PhanLich.Models;
using PhanLich.Validation;
using Xunit;

namespace PhanLich.Tests;

public sealed class ScheduleConflictEngineTests
{
    private readonly ScheduleConflictEngine _engine = new();
    private static readonly DateTime Day = new(2026, 9, 28);

    [Theory]
    [InlineData(8, 9, 9, 10, false)] // adjacent
    [InlineData(8, 10, 9, 11, true)] // partial overlap
    [InlineData(8, 10, 8, 9, true)] // contained
    [InlineData(8, 12, 9, 10, true)] // strictly contained
    [InlineData(8, 9, 7, 11, true)] // enclosing
    [InlineData(8, 10, 8, 9, true)] // same start
    [InlineData(8, 10, 9, 10, true)] // same end
    public void Overlaps_FollowsHalfOpenRangeRule(int aStart, int aEnd, int bStart, int bEnd, bool expected)
    {
        Assert.Equal(expected, ScheduleConflictEngine.Overlaps(Day.AddHours(aStart), Day.AddHours(aEnd), Day.AddHours(bStart), Day.AddHours(bEnd)));
    }

    [Fact]
    public void DifferentTeacherAndVehicle_DoNotConflict()
    {
        var rows = new[] { Row(2, "GV1", "XE1", 8, 10), Row(3, "GV2", "XE2", 9, 11) };
        _engine.ApplyBatchConflicts(rows);
        Assert.All(rows, row => Assert.Empty(row.ValidationErrors));
    }

    [Fact]
    public void SameTeacherDifferentVehicle_ReportsTeacherConflict()
    {
        var rows = new[] { Row(2, "GV1", "XE1", 8, 10), Row(3, "GV1", "XE2", 9, 11) };
        _engine.ApplyBatchConflicts(rows);
        Assert.All(rows, row => Assert.Contains(row.ValidationErrors, e => e.Contains("Giáo viên", StringComparison.Ordinal)));
        Assert.DoesNotContain(rows[0].ValidationErrors, e => e.Contains("Xe bị", StringComparison.Ordinal));
    }

    [Fact]
    public void SameVehicleDifferentTeacher_ReportsVehicleConflict()
    {
        var rows = new[] { Row(2, "GV1", "XE1", 8, 10), Row(3, "GV2", "XE1", 9, 11) };
        _engine.ApplyBatchConflicts(rows);
        Assert.All(rows, row => Assert.Contains(row.ValidationErrors, e => e.Contains("Xe bị", StringComparison.Ordinal)));
        Assert.DoesNotContain(rows[0].ValidationErrors, e => e.Contains("Giáo viên", StringComparison.Ordinal));
    }

    [Fact]
    public void SameTeacherAndVehicle_ReportsBothConflicts()
    {
        var rows = new[] { Row(2, "GV1", "XE1", 8, 10), Row(3, "GV1", "XE1", 9, 11) };
        _engine.ApplyBatchConflicts(rows);
        Assert.All(rows, row =>
        {
            Assert.Contains(row.ValidationErrors, e => e.Contains("Giáo viên", StringComparison.Ordinal));
            Assert.Contains(row.ValidationErrors, e => e.Contains("Xe bị", StringComparison.Ordinal));
        });
    }

    private static ScheduleImportRow Row(int number, string teacher, string vehicle, int start, int end) => new()
    {
        RowNumber = number,
        MaKH = "COURSE",
        MaGV = teacher,
        BienSoXe = vehicle,
        NgayBD = Day.AddHours(start),
        NgayKT = Day.AddHours(end)
    };
}
