using PhanLich.Models;

namespace PhanLich.Database;

public sealed class ScheduleWriteException(string message, Exception innerException, bool outcomeUnknown) : Exception(message, innerException)
{
    public bool OutcomeUnknown { get; } = outcomeUnknown;
}

public interface IScheduleRepository
{
    Task<ValidationSnapshot> LoadValidationSnapshotAsync(SqlConnectionSettings settings, IReadOnlyList<ScheduleImportRow> rows, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ScheduledVehicleRow>> LoadCourseSchedulesAsync(SqlConnectionSettings settings, string courseId, CancellationToken cancellationToken = default);
    Task<int> WriteBatchAsync(SqlConnectionSettings settings, IReadOnlyList<ScheduleImportRow> rows, string actor, CancellationToken cancellationToken = default);
}
