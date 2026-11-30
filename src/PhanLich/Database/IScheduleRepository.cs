using PhanLich.Models;

namespace PhanLich.Database;

public sealed class ScheduleWriteException(string message, Exception innerException, bool outcomeUnknown) : Exception(message, innerException)
{
    public bool OutcomeUnknown { get; } = outcomeUnknown;
}

public interface IScheduleRepository
{
    Task<ValidationSnapshot> LoadValidationSnapshotAsync(SqlConnectionSettings settings, IReadOnlyList<ScheduleImportRow> rows, CancellationToken cancellationToken = default);
    Task<ValidationSnapshot> LoadTeacherWorkValidationSnapshotAsync(SqlConnectionSettings settings, IReadOnlyList<TeacherWorkImportRow> rows, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ScheduledVehicleRow>> LoadCourseSchedulesAsync(SqlConnectionSettings settings, string courseId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<TeacherWorkScheduleRow>> LoadCourseTeacherWorkSchedulesAsync(SqlConnectionSettings settings, string courseId, bool includeSubjectCols = false, CancellationToken cancellationToken = default);
    Task<ScheduleExplorerSnapshot> LoadScheduleExplorerAsync(SqlConnectionSettings settings, DateTime? fromDate, DateTime? toDate, bool includeTeacherWorkSchedules = true, bool includeSubjectCols = false, CancellationToken cancellationToken = default);
    Task<(int AddedTeachers, int AddedVehicles)> WriteCourseMembershipsAsync(SqlConnectionSettings settings, string courseId, IReadOnlyList<Teacher> newTeachers, IReadOnlyList<TrainingVehicle> newVehicles, string actor, CancellationToken cancellationToken = default);
    Task<int> WriteBatchAsync(SqlConnectionSettings settings, IReadOnlyList<ScheduleImportRow> rows, string actor, bool blockTeacherVehicleConflict = true, CancellationToken cancellationToken = default);
    Task<int> WriteTeacherWorkBatchAsync(SqlConnectionSettings settings, IReadOnlyList<TeacherWorkImportRow> rows, string actor, CancellationToken cancellationToken = default);
}
