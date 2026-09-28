namespace PhanLich.Models;

public sealed record Course(string MaKH, string TenKH, DateTime? NgayKG, DateTime? NgayBG)
{
    public string DisplayName => $"{MaKH} - {TenKH}";
}

public sealed record Teacher(string MaGV, string DisplayName, string? LoaiHinhDaoTao = null, bool TrangThai = true);
public sealed record TrainingVehicle(string BienSoXe, string? NhanHieu = null, string? LoaiXe = null, string? HangXe = null, string? MauXe = null, bool TrangThai = true);

public sealed class DatabaseCapabilities
{
    public bool HasKhoaHoc { get; init; }
    public bool HasGiaoVien { get; init; }
    public bool HasXeTap { get; init; }
    public bool HasKhoaHocGiaoVien { get; init; }
    public bool HasKhoaHocXeTap { get; init; }
    public bool HasTeacherMembershipForeignKeys { get; init; }
    public bool HasVehicleMembershipForeignKeys { get; init; }
    public bool HasTeacherScheduleIdentity { get; init; }
    public bool HasVehicleScheduleIdentity { get; init; }
    public bool HasTeacherScheduleValidation { get; init; }
    public bool HasVehicleScheduleValidation { get; init; }
    public bool HasVehicleScheduleInsert { get; init; }
    public bool HasVerifiedInsertTransactionBehavior { get; init; }
    public bool CanLoadCourses => HasKhoaHoc;
    public bool CanLoadTeachers => HasKhoaHoc && HasGiaoVien && HasKhoaHocGiaoVien && HasTeacherMembershipForeignKeys;
    public bool CanLoadVehicles => HasKhoaHoc && HasXeTap && HasKhoaHocXeTap && HasVehicleMembershipForeignKeys;
    public bool CanEnterScheduling => CanLoadCourses && CanLoadTeachers && CanLoadVehicles;
    public List<string> Issues { get; } = [];
}

public sealed record DiscoveryReport(string ServerVersion, string DatabaseName, DatabaseCapabilities Capabilities);
