using PhanLich.Database;
using PhanLich.Models;
using PhanLich.Validation;

namespace PhanLich.Services;

public interface IScheduleValidationService
{
    Task<ValidationSummary> ValidateAsync(SqlConnectionSettings settings, IReadOnlyList<ScheduleImportRow> rows, CancellationToken cancellationToken = default);
}

public sealed record ValidationSummary(int Total, int Valid, int Errors, int Warnings);

public sealed class ScheduleValidationService(IScheduleRepository repository, ScheduleConflictEngine conflictEngine) : IScheduleValidationService
{
    public async Task<ValidationSummary> ValidateAsync(SqlConnectionSettings settings, IReadOnlyList<ScheduleImportRow> rows, CancellationToken cancellationToken = default)
    {
        foreach (var row in rows) row.ResetValidation();
        foreach (var row in rows)
        {
            if (string.IsNullOrWhiteSpace(row.MaKH)) row.AddError("Thiếu MaKH.");
            else if (row.MaKH.Length > 13) row.AddError("MaKH vượt quá 13 ký tự.");
            if (string.IsNullOrWhiteSpace(row.MaGV)) row.AddError("Thiếu MaGV.");
            else if (row.MaGV.Length > 8) row.AddError("MaGV vượt quá 8 ký tự.");
            if (string.IsNullOrWhiteSpace(row.BienSoXe)) row.AddError("Thiếu BienSoXe.");
            else if (row.BienSoXe.Length > 10) row.AddError("BienSoXe vượt quá 10 ký tự.");
            if (string.IsNullOrWhiteSpace(row.DiaDiem)) row.AddError("Thiếu DiaDiem.");
            else if (row.DiaDiem.Length > 250) row.AddError("DiaDiem vượt quá 250 ký tự.");
            if (row.GhiChu.Length > 255) row.AddError("GhiChu vượt quá 255 ký tự.");
            if (row.NgayBD is null) row.AddError("NgayBD không hợp lệ hoặc đang trống.");
            if (row.NgayKT is null) row.AddError("NgayKT không hợp lệ hoặc đang trống.");
            if (row.NgayBD is DateTime start && row.NgayKT is DateTime end && start >= end) row.AddError("NgayBD phải nhỏ hơn NgayKT.");
        }
        var databaseRows = rows.Where(r => r.ValidationErrors.Count == 0).ToList();
        var snapshot = databaseRows.Count == 0
            ? new ValidationSnapshot()
            : await repository.LoadValidationSnapshotAsync(settings, databaseRows, cancellationToken);
        foreach (var row in databaseRows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (row.NgayBD is not DateTime start || row.NgayKT is not DateTime end) continue;

            if (!snapshot.Courses.TryGetValue(row.MaKH, out var course)) row.AddError("Mã khóa học không tồn tại.");
            else if (course.NgayKG is not DateTime courseStart || course.NgayBG is not DateTime courseEnd)
                row.AddError("Không thể kiểm tra phạm vi lịch vì khóa học thiếu ngày khai giảng hoặc bế giảng.");
            else if (start < courseStart || end > courseEnd) row.AddError("Thời gian lịch phải nằm trong phạm vi ngày khai giảng và bế giảng của khóa học.");

            if (!snapshot.Teachers.TryGetValue(row.MaGV, out var teacher)) row.AddError("Giáo viên không tồn tại.");
            else
            {
                row.TenGV = teacher.DisplayName;
                if (!teacher.TrangThai) row.AddError("Giáo viên đang không hoạt động.");
                if (!snapshot.TeacherMemberships.Contains((row.MaKH, row.MaGV))) row.AddError("Giáo viên chưa được thêm vào khóa học.");
            }

            if (!snapshot.Vehicles.TryGetValue(row.BienSoXe, out var vehicle)) row.AddError("Xe tập không tồn tại.");
            else
            {
                if (!vehicle.TrangThai) row.AddError("Xe tập đang không hoạt động.");
                if (!snapshot.VehicleMemberships.Contains((row.MaKH, row.BienSoXe))) row.AddError("Xe chưa được thêm vào khóa học.");
            }
        }
        conflictEngine.ApplyDatabaseConflicts(rows, snapshot);
        conflictEngine.ApplyBatchConflicts(rows);
        foreach (var row in rows)
            if (row.Status == RowValidationStatus.Pending) row.Status = row.ValidationWarnings.Count > 0 ? RowValidationStatus.Warning : RowValidationStatus.Valid;
        return new ValidationSummary(rows.Count, rows.Count(r => r.Status == RowValidationStatus.Valid), rows.Count(r => r.Status == RowValidationStatus.Error), rows.Count(r => r.Status == RowValidationStatus.Warning));
    }
}
