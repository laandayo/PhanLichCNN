using PhanLich.Database;
using PhanLich.Models;
using PhanLich.Services;
using PhanLich.Settings;
using PhanLich.Validation;
using PhanLich.ViewModels;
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
    public void SameTeacherDifferentVehicle_WhenBlockingDisabled_ReportsWarningNotError()
    {
        var rows = new[] { Row(2, "GV1", "XE1", 8, 10), Row(3, "GV1", "XE2", 9, 11) };
        _engine.ApplyBatchConflicts(rows, blockTeacherConflicts: false);
        Assert.All(rows, row =>
        {
            Assert.Empty(row.ValidationErrors);
            Assert.Contains(row.ValidationWarnings, w => w.Contains("Giáo viên", StringComparison.Ordinal));
            Assert.Equal(RowValidationStatus.Warning, row.Status);
        });
    }

    [Fact]
    public void SameVehicleDifferentTeacher_ReportsVehicleConflictEvenWhenTeacherBlockingDisabled()
    {
        var rows = new[] { Row(2, "GV1", "XE1", 8, 10), Row(3, "GV2", "XE1", 9, 11) };
        _engine.ApplyBatchConflicts(rows, blockTeacherConflicts: false);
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

    [Fact]
    public void CourseDateRules_MatchLiveStoredProcedureBoundaries()
    {
        var ngayKG = new DateTime(2026, 9, 23, 0, 0, 0);
        var ngayBG = new DateTime(2026, 11, 22, 0, 0, 0);

        // Exact midnight on NgayKG is rejected by (@NgayBD <= @NgayKhaiGiang)
        Assert.False(CourseDateRules.IsStartWithinCourse(ngayKG, ngayKG));
        Assert.True(CourseDateRules.IsStartWithinCourse(ngayKG.AddSeconds(1), ngayKG));

        // Up to 23:59:58 on NgayBG is allowed; 23:59:59 is rejected by (@NgayKT >= DATEADD(SECOND, -1, DATEADD(DAY, 1, @NgayBeGiang)))
        Assert.True(CourseDateRules.IsEndWithinCourse(new DateTime(2026, 11, 22, 23, 59, 58), ngayBG));
        Assert.False(CourseDateRules.IsEndWithinCourse(new DateTime(2026, 11, 22, 23, 59, 59), ngayBG));

        var course = new Course("44001K261040", "BK337", ngayKG, ngayBG);
        var (suggestedStart, suggestedEnd) = CourseDateRules.SuggestDefaultWindow(course);
        Assert.True(CourseDateRules.IsWithinCourse(suggestedStart, suggestedEnd, ngayKG, ngayBG));
    }

    [Theory]
    [InlineData("1", true)]
    [InlineData(" 1 ", true)]
    [InlineData("OK", true)]
    [InlineData("VALID", true)]
    [InlineData("Xe tập đã có lịch sử dụng trùng thời gian ở khóa học \"44001K261029\"!", false)]
    [InlineData("Giáo viên đã có lịch làm việc trùng thời gian ở khóa học \"44001K261029\"!", false)]
    [InlineData("Ngày bắt đầu và kết thúc phải nằm trong phạm vi của khóa học!", false)]
    public void IsSuccessWarningCode_RecognizesLiveReturnCodeOneAndRejectsWarnings(string output, bool expectedSuccess)
    {
        Assert.Equal(expectedSuccess, GplxScheduleRepository.IsSuccessWarningCode(output));
    }

    [Fact]
    public void HasExpectedNestedTransaction_AcceptsLiveInsertProcedureDefinition()
    {
        const string liveDefinition = """
            CREATE PROCEDURE [dbo].[LichSD_KhoaHoc_XeTap_Insert]
              @MaKH varchar(13), @MaGV varchar(8), @TenGV nvarchar(50), @BienSoXe varchar(10)
            AS
            BEGIN
              --SET NOCOUNT ON
              BEGIN TRANSACTION
              SELECT @TenGV = gv.HoTenDem + ' ' + gv.TenGV FROM GiaoVien gv WHERE MaGV = @MaGV;
              INSERT INTO [dbo].[KhoaHoc_XeTap]
              (
                [MaKH], [MaGV], [TenGV], [BienSoXe],
                --[NgayHetHL],
                [TrangThai], [IsKhoaHocXeTap]
              ) VALUES (
                @MaKH, @MaGV, @TenGV, @BienSoXe, 1, 0
              )
              -- ERROR CHECK
              IF @@ERROR <> 0
                ROLLBACK TRANSACTION
              ELSE
                COMMIT TRANSACTION
            END
            """;

        var map = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["LichSD_KhoaHoc_XeTap_Insert"] = liveDefinition
        };
        Assert.True(DatabaseDiscoveryService.HasExpectedNestedTransaction(map, "LichSD_KhoaHoc_XeTap_Insert"));
    }

    [Fact]
    public void HasExpectedTeacherWorkNestedTransaction_AcceptsLiveTeacherWorkProcedureDefinition()
    {
        const string liveTeacherWorkDefinition = """
            CREATE PROCEDURE [dbo].[usp_LichLV_KhoaHoc_GiaoVien_Insert]
              @MaKH varchar(13), @MaGV varchar(8), @MaMonHoc varchar(255), @TenMonHoc nvarchar(255)
            AS
            BEGIN
              BEGIN TRANSACTION
              INSERT INTO [dbo].[KhoaHoc_GiaoVien]
              (
                [MaKH], [MaGV], [BienSoXe], [TrangThai], [IsKhoaHocGiaoVien], [MaMonHoc], [TenMonHoc]
              ) VALUES (
                @MaKH, @MaGV, '', 1, 0, @MaMonHoc, @TenMonHoc
              )
              IF @@ERROR <> 0
                ROLLBACK TRANSACTION
              ELSE
                COMMIT TRANSACTION
            END
            """;

        var map = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["usp_LichLV_KhoaHoc_GiaoVien_Insert"] = liveTeacherWorkDefinition
        };
        Assert.True(DatabaseDiscoveryService.HasExpectedTeacherWorkNestedTransaction(map, "usp_LichLV_KhoaHoc_GiaoVien_Insert"));
    }

    [Fact]
    public async Task EditingValidatedRow_ImmediatelyInvalidatesCanWriteUntilRevalidated()
    {
        var fakeRepo = new InMemoryFakeScheduleRepository();
        var validation = new ScheduleValidationService(fakeRepo, new ScheduleConflictEngine());
        var vm = new ScheduleWorkspaceViewModel(fakeRepo, validation);

        var row = vm.AddManualRow(
            "44001K261045",
            new Teacher("44001006", "Đỗ Mạnh Cường"),
            new TrainingVehicle("73A05515"),
            new DateTime(2026, 11, 30, 8, 0, 0),
            new DateTime(2026, 12, 30, 17, 0, 0),
            "Sân tập lái",
            string.Empty);

        Assert.False(vm.CanWrite);

        var settings = new SqlConnectionSettings("localhost", "GPLX", true, null, null);
        await vm.ValidateAsync(settings);
        Assert.True(vm.CanWrite);
        Assert.Equal(RowValidationStatus.Valid, row.Status);

        // User edits vehicle plate inline in grid -> must immediately revert to Pending and disable Write
        row.BienSoXe = "73A08725";
        Assert.Equal(RowValidationStatus.Pending, row.Status);
        Assert.False(vm.CanWrite);
    }

    [Fact]
    public async Task TeacherWorkValidation_DoesNotConflictWithVehicleSchedule_AndRequiresSubjects()
    {
        var fakeRepo = new InMemoryFakeScheduleRepository();
        // Add an existing VEHICLE schedule for teacher 44001006 -> must NOT block Teacher Work Schedule in Step 3!
        fakeRepo.ExistingVehicleOverlaps.Add(new ExistingSchedule("73A05515", new DateTime(2026, 11, 30, 8, 0, 0), new DateTime(2026, 12, 30, 17, 0, 0), "44001K261045"));

        var validation = new TeacherWorkValidationService(fakeRepo);
        var vm = new TeacherWorkWorkspaceViewModel(fakeRepo, validation);

        var row = vm.AddManualRow(
            "44001K261045",
            new Teacher("44001006", "Đỗ Mạnh Cường"),
            new DateTime(2026, 11, 30, 8, 0, 0),
            new DateTime(2026, 12, 30, 17, 0, 0),
            "1,2,3,4,5,6,7,8,9",
            string.Empty);

        var settings = new SqlConnectionSettings("localhost", "GPLX", true, null, null);
        await vm.ValidateAsync(settings);
        Assert.True(vm.CanWrite);
        Assert.Equal(RowValidationStatus.Valid, row.Status);

        // Editing TenMonHoc inline resets status to Pending and disables CanWrite; clearing TenMonHoc produces validation error
        row.TenMonHoc = string.Empty;
        Assert.Equal(RowValidationStatus.Pending, row.Status);
        Assert.False(vm.CanWrite);

        await vm.ValidateAsync(settings);
        Assert.Equal(RowValidationStatus.Error, row.Status);
        Assert.Contains(row.ValidationErrors, e => e.Contains("môn học", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void PopulateAllFreeCourseTeachers_SkipsOnlyTeachersBusyWithWorkSchedules()
    {
        var fakeRepo = new InMemoryFakeScheduleRepository();
        var vm = new TeacherWorkWorkspaceViewModel(fakeRepo, new TeacherWorkValidationService(fakeRepo));
        var course = new Course("44001K261045", "BK337", new DateTime(2026, 11, 30), new DateTime(2027, 2, 28));
        var courseTeachers = new[]
        {
            new Teacher("44001001", "Hoàng Hải Anh"),
            new Teacher("44001004", "Ngô Đức Chiến"),
            new Teacher("44001006", "Đỗ Mạnh Cường")
        };
        var existingWorkSchedules = new[]
        {
            new TeacherWorkScheduleRow(10, "44001K261029", "BK336", "44001004", "Ngô Đức Chiến",
                new DateTime(2026, 11, 25, 8, 0, 0), new DateTime(2026, 12, 15, 17, 0, 0), true, "1,2,3")
        };

        var (added, skipped) = vm.PopulateAllFreeCourseTeachers(
            course,
            courseTeachers,
            existingWorkSchedules,
            new DateTime(2026, 12, 1, 8, 0, 0),
            new DateTime(2026, 12, 20, 17, 0, 0),
            "1,2,3,4,5,6,7,8,9",
            string.Empty);

        Assert.Equal(2, added);
        Assert.Equal(1, skipped);
        Assert.DoesNotContain(vm.Rows, r => r.MaGV == "44001004");
        Assert.All(vm.Rows, r => Assert.Equal("1,2,3,4,5,6,7,8,9", r.TenMonHoc));
    }

    [Fact]
    public void ScheduleDateParser_ParsesVietnameseDateTimes()
    {
        Assert.True(ScheduleDateParser.TryParse("30/11/2026 08:30", out var dt));
        Assert.Equal(new DateTime(2026, 11, 30, 8, 30, 0), dt);
    }

    [Fact]
    public async Task DuplicateRow_ClonesValuesAndRequiresRevalidation()
    {
        var fakeRepo = new InMemoryFakeScheduleRepository();
        var validation = new ScheduleValidationService(fakeRepo, new ScheduleConflictEngine());
        var vm = new ScheduleWorkspaceViewModel(fakeRepo, validation);

        var original = vm.AddManualRow(
            "44001K261045",
            new Teacher("44001006", "Đỗ Mạnh Cường"),
            new TrainingVehicle("73A05515"),
            new DateTime(2026, 11, 30, 8, 0, 0),
            new DateTime(2026, 12, 30, 17, 0, 0),
            "Sân tập lái",
            "Ca sáng");

        var settings = new SqlConnectionSettings("localhost", "GPLX", true, null, null);
        await vm.ValidateAsync(settings);
        Assert.True(vm.CanWrite);

        var clone = vm.DuplicateRow(original);
        Assert.Equal(2, vm.Rows.Count);
        Assert.Equal(RowValidationStatus.Pending, clone.Status);
        Assert.False(vm.CanWrite);
    }

    [Fact]
    public void AppSettings_Sanitize_NormalizesThemeAndTimeBounds()
    {
        var settings = new AppSettings
        {
            Theme = "dark",
            DefaultStartHour = 99,
            DefaultEndMinute = -5,
            BaseFontSize = 30,
            DefaultLocation = "   "
        }.Sanitize();

        Assert.True(settings.IsDarkTheme);
        Assert.Equal("Dark", settings.Theme);
        Assert.Equal(23, settings.DefaultStartHour);
        Assert.Equal(0, settings.DefaultEndMinute);
        Assert.Equal(16.0, settings.BaseFontSize);
        Assert.Equal("Sân tập lái", settings.DefaultLocation);
    }

    [Fact]
    public async Task TeacherFinishingCourseAAtNoon_CanTeachCourseBStartingSameDayAfternoonOrExactNoon()
    {
        var courseAEnd = new DateTime(2026, 11, 30, 12, 0, 0);
        var courseAStart = new DateTime(2026, 11, 25, 8, 0, 0);
        var courseBAfternoon = new DateTime(2026, 11, 30, 13, 0, 0);
        var courseBEnd = new DateTime(2026, 12, 25, 17, 0, 0);

        Assert.False(ScheduleConflictEngine.Overlaps(courseAStart, courseAEnd, courseBAfternoon, courseBEnd));
        Assert.False(ScheduleConflictEngine.Overlaps(courseAStart, courseAEnd, courseAEnd, courseBEnd));

        var fakeRepo = new InMemoryFakeScheduleRepository();
        fakeRepo.ExistingTeacherWorkOverlaps.Add(new ExistingSchedule("44001006", courseAStart, courseAEnd, "44001K261029"));

        var workValidation = new TeacherWorkValidationService(fakeRepo);
        var workVm = new TeacherWorkWorkspaceViewModel(fakeRepo, workValidation);
        var workRow = workVm.AddManualRow(
            "44001K261045",
            new Teacher("44001006", "Đỗ Mạnh Cường"),
            courseBAfternoon,
            courseBEnd,
            "1,2,3",
            string.Empty);

        var settings = new SqlConnectionSettings("localhost", "GPLX", true, null, null);
        await workVm.ValidateAsync(settings);
        Assert.True(workVm.CanWrite);
        Assert.Equal(RowValidationStatus.Valid, workRow.Status);
        Assert.Empty(workRow.ValidationErrors);

        // Also verify exact boundary handoff (12:00 -> 12:00) on Vehicle schedule conflict engine
        var vehRows = new[]
        {
            new ScheduleImportRow { RowNumber = 1, MaKH = "44001K261029", MaGV = "44001006", BienSoXe = "73A05515", NgayBD = courseAStart, NgayKT = courseAEnd },
            new ScheduleImportRow { RowNumber = 2, MaKH = "44001K261045", MaGV = "44001006", BienSoXe = "73A08725", NgayBD = courseAEnd, NgayKT = courseBEnd }
        };
        _engine.ApplyBatchConflicts(vehRows, blockTeacherConflicts: true);
        Assert.All(vehRows, r => Assert.Empty(r.ValidationErrors));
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

    private sealed class InMemoryFakeScheduleRepository : IScheduleRepository
    {
        public List<ExistingSchedule> ExistingVehicleOverlaps { get; } = [];
        public List<ExistingSchedule> ExistingTeacherWorkOverlaps { get; } = [];

        public Task<ValidationSnapshot> LoadValidationSnapshotAsync(SqlConnectionSettings settings, IReadOnlyList<ScheduleImportRow> rows, CancellationToken cancellationToken = default)
        {
            var snap = CreateBaseSnapshot();
            snap.VehicleSchedules.AddRange(ExistingVehicleOverlaps);
            return Task.FromResult(snap);
        }

        public Task<ValidationSnapshot> LoadTeacherWorkValidationSnapshotAsync(SqlConnectionSettings settings, IReadOnlyList<TeacherWorkImportRow> rows, CancellationToken cancellationToken = default)
        {
            var snap = CreateBaseSnapshot();
            snap.TeacherSchedules.AddRange(ExistingTeacherWorkOverlaps);
            return Task.FromResult(snap);
        }

        private static ValidationSnapshot CreateBaseSnapshot()
        {
            var snap = new ValidationSnapshot();
            snap.Courses["44001K261045"] = new Course("44001K261045", "BK337", new DateTime(2026, 11, 30, 0, 0, 0), new DateTime(2027, 2, 28, 0, 0, 0));
            snap.Teachers["44001006"] = new Teacher("44001006", "Đỗ Mạnh Cường", "B", true);
            snap.Vehicles["73A05515"] = new TrainingVehicle("73A05515", "Vios", "Con", "B", "Trắng", true);
            snap.Vehicles["73A08725"] = new TrainingVehicle("73A08725", "Vios", "Con", "B", "Bạc", true);
            snap.TeacherMemberships.Add(("44001K261045", "44001006"));
            snap.VehicleMemberships.Add(("44001K261045", "73A05515"));
            snap.VehicleMemberships.Add(("44001K261045", "73A08725"));
            return snap;
        }

        public Task<IReadOnlyList<ScheduledVehicleRow>> LoadCourseSchedulesAsync(SqlConnectionSettings settings, string courseId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ScheduledVehicleRow>>([]);

        public Task<IReadOnlyList<TeacherWorkScheduleRow>> LoadCourseTeacherWorkSchedulesAsync(SqlConnectionSettings settings, string courseId, bool includeSubjectCols = false, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<TeacherWorkScheduleRow>>([]);

        public Task<ScheduleExplorerSnapshot> LoadScheduleExplorerAsync(SqlConnectionSettings settings, DateTime? fromDate, DateTime? toDate, bool includeTeacherWorkSchedules = true, bool includeSubjectCols = false, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ScheduleExplorerSnapshot([], []));

        public Task<(int AddedTeachers, int AddedVehicles)> WriteCourseMembershipsAsync(SqlConnectionSettings settings, string courseId, IReadOnlyList<Teacher> newTeachers, IReadOnlyList<TrainingVehicle> newVehicles, string actor, CancellationToken cancellationToken = default) =>
            Task.FromResult((newTeachers.Count, newVehicles.Count));

        public Task<int> WriteBatchAsync(SqlConnectionSettings settings, IReadOnlyList<ScheduleImportRow> rows, string actor, bool blockTeacherVehicleConflict = true, CancellationToken cancellationToken = default) =>
            Task.FromResult(rows.Count);

        public Task<int> WriteTeacherWorkBatchAsync(SqlConnectionSettings settings, IReadOnlyList<TeacherWorkImportRow> rows, string actor, CancellationToken cancellationToken = default) =>
            Task.FromResult(rows.Count);
    }
}
