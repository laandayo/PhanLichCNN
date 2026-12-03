using PhanLich.Models;

namespace PhanLich.Database;

public sealed record StudentAdmissionCatalogBundle(
    IReadOnlyList<DvhcItem> DvhcItems,
    IReadOnlyList<ProvinceOption> Provinces,
    IReadOnlyList<LicenseClassOption> LicenseClasses,
    IReadOnlyList<LicenseClassOption> TrainingClasses);

public interface IStudentAdmissionRepository
{
    Task<StudentAdmissionCatalogBundle> LoadCatalogBundleAsync(
        SqlConnectionSettings settings,
        CancellationToken cancellationToken = default);

    Task<AdmissionCourseMetadata> LoadCourseAdmissionMetadataAsync(
        SqlConnectionSettings settings,
        string courseId,
        CancellationToken cancellationToken = default);

    Task<int> WriteStudentAdmissionsBatchAsync(
        SqlConnectionSettings settings,
        StudentAdmissionBatchOptions options,
        IReadOnlyList<StudentAdmissionPreviewRow> selectedRows,
        bool uppercaseNames = true,
        IProgress<(int Completed, int Total, string CurrentStudent)>? progress = null,
        CancellationToken cancellationToken = default);
}
