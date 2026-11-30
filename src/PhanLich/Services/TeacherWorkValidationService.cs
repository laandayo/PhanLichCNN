using PhanLich.Database;
using PhanLich.Models;
using PhanLich.Validation;

namespace PhanLich.Services;

public interface ITeacherWorkValidationService
{
    Task<ValidationSummary> ValidateAsync(
        SqlConnectionSettings settings,
        IReadOnlyList<TeacherWorkImportRow> rows,
        CancellationToken cancellationToken = default);
}

public sealed class TeacherWorkValidationService(IScheduleRepository repository) : ITeacherWorkValidationService
{
    public async Task<ValidationSummary> ValidateAsync(
        SqlConnectionSettings settings,
        IReadOnlyList<TeacherWorkImportRow> rows,
        CancellationToken cancellationToken = default)
    {
        foreach (var row in rows) row.ResetValidation();

        foreach (var row in rows)
        {
            if (string.IsNullOrWhiteSpace(row.MaKH)) row.AddError("Thiếu MaKH.");
            else if (row.MaKH.Length > 13) row.AddError("MaKH vượt quá 13 ký tự.");

            if (string.IsNullOrWhiteSpace(row.MaGV)) row.AddError("Thiếu MaGV.");
            else if (row.MaGV.Length > 8) row.AddError("MaGV vượt quá 8 ký tự.");

            if (string.IsNullOrWhiteSpace(row.TenMonHoc))
                row.AddError("Chưa chọn môn học giảng dạy (ví dụ: 1,2,3,4,5,6,7,8,9).");
            else if (row.TenMonHoc.Length > 255)
                row.AddError("Danh sách mã môn học vượt quá 255 ký tự.");

            if (row.GhiChu.Length > 255) row.AddError("GhiChu vượt quá 255 ký tự.");

            if (row.NgayBD is null && row.ValidationErrors.All(e => !e.Contains("NgayBD", StringComparison.OrdinalIgnoreCase)))
                row.AddError("NgayBD không hợp lệ hoặc đang trống.");
            if (row.NgayKT is null && row.ValidationErrors.All(e => !e.Contains("NgayKT", StringComparison.OrdinalIgnoreCase)))
                row.AddError("NgayKT không hợp lệ hoặc đang trống.");

            if (row.NgayBD is DateTime start && row.NgayKT is DateTime end && start >= end)
                row.AddError("NgayBD phải nhỏ hơn NgayKT.");
        }

        var databaseRows = rows
            .Where(r => !string.IsNullOrWhiteSpace(r.MaKH) && r.MaKH.Length <= 13 &&
                        !string.IsNullOrWhiteSpace(r.MaGV) && r.MaGV.Length <= 8)
            .ToList();

        var snapshot = databaseRows.Count == 0
            ? new ValidationSnapshot()
            : await repository.LoadTeacherWorkValidationSnapshotAsync(settings, databaseRows, cancellationToken);

        foreach (var row in databaseRows)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!snapshot.Courses.TryGetValue(row.MaKH, out var course))
            {
                row.AddError("Mã khóa học không tồn tại.");
            }
            else if (course.NgayKG is not DateTime courseStart || course.NgayBG is not DateTime courseEnd)
            {
                row.AddError("Không thể kiểm tra phạm vi lịch vì khóa học thiếu ngày khai giảng hoặc bế giảng.");
            }
            else if (row.NgayBD is DateTime start && row.NgayKT is DateTime end && start < end)
            {
                if (!CourseDateRules.IsStartWithinCourse(start, courseStart))
                    row.AddError($"NgayBD phải lớn hơn thời điểm khai giảng ({courseStart:dd/MM/yyyy HH:mm:ss}) — hãy kèm giờ > 00:00 (ví dụ 08:00).");
                if (!CourseDateRules.IsEndWithinCourse(end, courseEnd))
                    row.AddError($"NgayKT phải nhỏ hơn {CourseDateRules.GetExclusiveMaxEnd(courseEnd):dd/MM/yyyy HH:mm:ss} (cuối ngày bế giảng).");
            }

            if (!snapshot.Teachers.TryGetValue(row.MaGV, out var teacher))
            {
                row.AddError("Giáo viên không tồn tại.");
            }
            else
            {
                row.TenGV = teacher.DisplayName;
                row.LoaiGV = teacher.LoaiHinhDaoTao ?? string.Empty;
                if (!teacher.TrangThai) row.AddError("Giáo viên đang không hoạt động.");
                if (!snapshot.TeacherMemberships.Contains((row.MaKH, row.MaGV)))
                    row.AddError("Giáo viên chưa được gán vào khóa học này (hãy gán ở mục Quản lý khóa học trước).");
            }
        }

        // 1. Database conflict check against existing KhoaHoc_GiaoVien (IsKhoaHocGiaoVien=0) across ALL courses
        var existingByTeacher = snapshot.TeacherSchedules
            .GroupBy(s => s.ResourceKey, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToArray(), StringComparer.OrdinalIgnoreCase);

        foreach (var row in rows)
        {
            if (row.NgayBD is not DateTime start || row.NgayKT is not DateTime end || start >= end) continue;
            if (!existingByTeacher.TryGetValue(row.MaGV, out var existingList)) continue;
            var match = existingList.FirstOrDefault(s => ScheduleConflictEngine.Overlaps(start, end, s.Start, s.End));
            if (match is not null)
            {
                var courseDetail = string.IsNullOrWhiteSpace(match.CourseId) ? "" : $" ở khóa {match.CourseId}";
                row.AddError($"Giáo viên đã có lịch làm việc trùng thời gian{courseDetail} ({ScheduleDateParser.Format(match.Start)} – {ScheduleDateParser.Format(match.End)}).");
            }
        }

        // 2. Intra-batch conflict check for same MaGV
        var groups = rows
            .Where(r => !string.IsNullOrWhiteSpace(r.MaGV) && r.NgayBD is DateTime s && r.NgayKT is DateTime e && s < e)
            .GroupBy(r => r.MaGV, StringComparer.OrdinalIgnoreCase);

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
                    if (!ScheduleConflictEngine.Overlaps(aStart, aEnd, bStart, b.NgayKT!.Value)) continue;
                    a.AddError($"Giáo viên bị trùng lịch làm việc với dòng #{b.RowNumber}.");
                    b.AddError($"Giáo viên bị trùng lịch làm việc với dòng #{a.RowNumber}.");
                }
            }
        }

        foreach (var row in rows)
        {
            if (row.ValidationErrors.Count > 0) row.Status = RowValidationStatus.Error;
            else if (row.ValidationWarnings.Count > 0) row.Status = RowValidationStatus.Warning;
            else row.Status = RowValidationStatus.Valid;
        }

        return new ValidationSummary(
            rows.Count,
            rows.Count(r => r.Status == RowValidationStatus.Valid),
            rows.Count(r => r.Status == RowValidationStatus.Error),
            rows.Count(r => r.Status == RowValidationStatus.Warning));
    }
}
