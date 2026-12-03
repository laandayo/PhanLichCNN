namespace PhanLich.Models;

public sealed record Course(string MaKH, string TenKH, DateTime? NgayKG, DateTime? NgayBG)
{
    public string DisplayName => string.IsNullOrWhiteSpace(TenKH) ? MaKH : $"{MaKH} - {TenKH}";
}

public sealed record Teacher(string MaGV, string DisplayName, string? LoaiHinhDaoTao = null, bool TrangThai = true)
{
    public string DisplayLabel => string.IsNullOrWhiteSpace(DisplayName) ? MaGV : $"{MaGV} - {DisplayName}";
}

public sealed record TrainingVehicle(
    string BienSoXe,
    string? NhanHieu = null,
    string? LoaiXe = null,
    string? HangXe = null,
    string? MauXe = null,
    bool TrangThai = true,
    string? HangXeGoc = null)
{
    public string DisplayLabel
    {
        get
        {
            var meta = string.Join(" · ", new[] { NhanHieu, HangXe, LoaiXe }.Where(s => !string.IsNullOrWhiteSpace(s)));
            return string.IsNullOrWhiteSpace(meta) ? BienSoXe : $"{BienSoXe} ({meta})";
        }
    }
}

public sealed record TrainingSubject(string Code, string Name)
{
    public string DisplayLabel => string.IsNullOrWhiteSpace(Name) ? Code : $"{Code}. {Name}";
}

public sealed class DatabaseCapabilities
{
    public bool HasKhoaHoc { get; init; }
    public bool HasGiaoVien { get; init; }
    public bool HasXeTap { get; init; }
    public bool HasKhoaHocGiaoVien { get; init; }
    public bool HasKhoaHocXeTap { get; init; }
    public bool HasKhoaHocGiaoVienSubjectColumns { get; init; }
    public bool HasTeacherMembershipForeignKeys { get; init; }
    public bool HasVehicleMembershipForeignKeys { get; init; }
    public bool HasTeacherScheduleIdentity { get; init; }
    public bool HasVehicleScheduleIdentity { get; init; }
    public bool HasTeacherScheduleValidation { get; init; }
    public bool HasVehicleScheduleValidation { get; init; }
    public bool HasVehicleScheduleInsert { get; init; }
    public bool HasVerifiedInsertTransactionBehavior { get; init; }
    public bool HasTeacherMembershipInsert { get; init; }
    public bool HasVehicleMembershipInsert { get; init; }
    public bool HasVerifiedMembershipInsertBehavior { get; init; }
    public bool HasTeacherWorkScheduleInsert { get; init; }
    public bool HasVerifiedTeacherWorkTransactionBehavior { get; init; }
    public bool HasSubjectsProcedure { get; init; }
    public bool HasNguoiLX { get; init; }
    public bool HasStudentResultUpdateProc { get; init; }
    public bool HasVerifiedStudentResultTxBehavior { get; init; }
    public bool HasDmDvhc { get; init; }
    public bool HasStudentAdmissionProc { get; init; }
    public bool HasVerifiedStudentAdmissionTxBehavior { get; init; }

    public bool CanLoadCourses => HasKhoaHoc;
    public bool CanLoadTeachers => HasKhoaHoc && HasGiaoVien && HasKhoaHocGiaoVien;
    public bool CanLoadVehicles => HasKhoaHoc && HasXeTap && HasKhoaHocXeTap;
    public bool CanEnterScheduling => CanLoadCourses && CanLoadTeachers && CanLoadVehicles;
    public bool CanLoadCourseStudents => CanLoadCourses && HasNguoiLX;

    public bool CanWriteCourseMemberships =>
        CanEnterScheduling &&
        HasTeacherMembershipInsert &&
        HasVehicleMembershipInsert &&
        HasVerifiedMembershipInsertBehavior;

    public bool CanWriteVehicleSchedules =>
        CanEnterScheduling &&
        HasVehicleScheduleInsert &&
        HasVehicleScheduleValidation &&
        HasVehicleScheduleIdentity &&
        HasVerifiedInsertTransactionBehavior;

    public bool CanWriteTeacherWorkSchedules =>
        CanEnterScheduling &&
        HasTeacherWorkScheduleInsert &&
        HasTeacherScheduleValidation &&
        HasTeacherScheduleIdentity &&
        HasVerifiedTeacherWorkTransactionBehavior;

    public bool CanWriteStudentExamResults =>
        CanLoadCourseStudents &&
        HasStudentResultUpdateProc &&
        HasVerifiedStudentResultTxBehavior;

    public bool CanWriteStudentAdmissions =>
        CanLoadCourseStudents &&
        HasDmDvhc &&
        HasStudentAdmissionProc &&
        HasVerifiedStudentAdmissionTxBehavior;

    public List<string> Issues { get; } = [];
}

public sealed record DiscoveryReport(string ServerVersion, string DatabaseName, DatabaseCapabilities Capabilities);

public sealed record CrossCourseVehicleScheduleRow(
    int MaLichSD,
    string MaKH,
    string TenKH,
    string BienSoXe,
    string? MaGV,
    string? TenGV,
    DateTime NgayBD,
    DateTime NgayKT,
    string? DiaDiem,
    string? GhiChu,
    bool TrangThai)
{
    public string CourseDisplay => string.IsNullOrWhiteSpace(TenKH) ? MaKH : $"{MaKH} - {TenKH}";
}

public sealed record TeacherWorkScheduleRow(
    int MaLichLV,
    string MaKH,
    string TenKH,
    string MaGV,
    string? TenGV,
    DateTime NgayBD,
    DateTime NgayKT,
    bool TrangThai,
    string? TenMonHoc = null,
    string? GhiChu = null)
{
    public string CourseDisplay => string.IsNullOrWhiteSpace(TenKH) ? MaKH : $"{MaKH} - {TenKH}";
}

public sealed record TeacherAvailabilityRow(
    string MaGV,
    string TenGV,
    string? LoaiHinhDaoTao,
    bool IsInSelectedCourse,
    int ActiveVehicleScheduleCount,
    int ActiveWorkScheduleCount,
    bool IsBusyInWindow,
    string WindowStatusText,
    string ConflictDetail,
    bool IsBusyWorkInWindow = false,
    string WorkWindowStatusText = "RẢNH LỊCH LV",
    string WorkConflictDetail = "")
{
    public bool HasAnyConflictInWindow => IsBusyInWindow || IsBusyWorkInWindow;
}

public sealed record VehicleAvailabilityRow(
    string BienSoXe,
    string? NhanHieu,
    string? HangXe,
    string? LoaiXe,
    bool IsInSelectedCourse,
    int ActiveScheduleCount,
    bool IsBusyInWindow,
    string WindowStatusText,
    string ConflictDetail);

public sealed record ScheduleExplorerSnapshot(
    IReadOnlyList<CrossCourseVehicleScheduleRow> VehicleSchedules,
    IReadOnlyList<TeacherWorkScheduleRow> TeacherWorkSchedules);
