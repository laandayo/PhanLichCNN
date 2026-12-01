using PhanLich.Models;

namespace PhanLich.Database;

public interface IStudentResultRepository
{
    Task<IReadOnlyList<CourseStudentRecord>> LoadCourseStudentsAsync(
        SqlConnectionSettings settings,
        string courseId,
        CancellationToken cancellationToken = default);

    Task<int> WriteStudentResultsBatchAsync(
        SqlConnectionSettings settings,
        string courseId,
        CourseExamBatchParameters commonParameters,
        IReadOnlyList<StudentExamPreviewRow> selectedValidRows,
        CancellationToken cancellationToken = default);
}
