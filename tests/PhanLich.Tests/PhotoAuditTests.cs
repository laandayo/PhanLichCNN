using System.IO;
using PhanLich.Models;
using PhanLich.Services;
using PhanLich.Settings;
using PhanLich.ViewModels;
using Xunit;

namespace PhanLich.Tests;

public sealed class PhotoAuditTests
{
    [Fact]
    public void PathMatchesMaDk_MatchesExactUncJp2PathAndRejectsMismatchOrBlank()
    {
        const string uncPath = @"\\192.168.1.100\CSDT\44001K261083\44001-20261221-000062.jp2";

        Assert.Equal("44001-20261221-000062.jp2", PhotoAuditHelper.ExtractFileName(uncPath));
        Assert.True(PhotoAuditHelper.PathMatchesMaDk(uncPath, "44001-20261221-000062"));
        Assert.True(PhotoAuditHelper.PathMatchesMaDk(uncPath, "44001-20261221-000062".ToUpperInvariant()));
        Assert.False(PhotoAuditHelper.PathMatchesMaDk(uncPath, "44001-20261221-000041"));
        Assert.False(PhotoAuditHelper.PathMatchesMaDk("", "44001-20261221-000062"));
        Assert.False(PhotoAuditHelper.PathMatchesMaDk(null, "44001-20261221-000062"));
    }

    [Fact]
    public void PhotoAuditViewModel_DetectsMissingAndMismatchAndResolvesRecruiterFromDbOrTuition()
    {
        var course = new Course("44001K261083", "BK234", new DateTime(2026, 12, 21), new DateTime(2027, 3, 1));
        var validStudent = new CourseStudentRecord(
            MaDK: "44001-20261221-000062",
            MaKH: course.MaKH,
            HoVaTen: "NGUYỄN VĂN A",
            NgaySinh: new DateTime(1995, 5, 10),
            NgaySinhDisplay: "10/05/1995",
            SoCCCD: "044095000111",
            HangDaoTao: "B",
            SoHoSo: "001",
            DuongDanAnh: @"\\192.168.1.100\CSDT\44001K261083\44001-20261221-000062.jp2",
            CanBoTuyenSinh: "Trần Đức Văn");

        var missingStudent = new CourseStudentRecord(
            MaDK: "44001-20261221-000041",
            MaKH: course.MaKH,
            HoVaTen: "LÊ THỊ B",
            NgaySinh: new DateTime(1998, 8, 20),
            NgaySinhDisplay: "20/08/1998",
            SoCCCD: "044198000222",
            HangDaoTao: "B",
            SoHoSo: "002",
            DuongDanAnh: "");

        var mismatchStudent = new CourseStudentRecord(
            MaDK: "44001-20261221-000014",
            MaKH: course.MaKH,
            HoVaTen: "PHẠM VĂN C",
            NgaySinh: new DateTime(1992, 1, 1),
            NgaySinhDisplay: "01/01/1992",
            SoCCCD: "044092000333",
            HangDaoTao: "B",
            SoHoSo: "003",
            DuongDanAnh: @"\\192.168.1.100\CSDT\44001K261083\44001-20261221-999999.jp2",
            CanBoTuyenSinh: "Nguyễn Song Hào");

        var tuitionRow = new TuitionReconciliationPreviewRow
        {
            Stt = 2,
            Student = missingStudent
        };
        tuitionRow.ApplyMatchResult(
            new TuitionPaidExcelRow(
                "Sheet1", 5, "", "LÊ THỊ B", new DateTime(1998, 8, 20), "20/08/1998", 1998,
                "044198000222", "BK234A1", "A1", "0912345678", "", "Dương Văn Thành", "", ""),
            TuitionMatchStatus.PaidExactMatch,
            "Khớp",
            fillPhoneFromExcelWhenDbEmpty: true,
            extractShortClassIntoNote: true,
            autoSelectForExport: true);

        var tempCache = Path.Combine(Path.GetTempPath(), $"phanlich-cbts-test-{Guid.NewGuid():N}.json");
        try
        {
            var vm = new PhotoAuditViewModel(new RecruiterCacheService(tempCache));
            vm.SetCourseStudents(course, [validStudent, missingStudent, mismatchStudent], [tuitionRow]);

            Assert.Equal(3, vm.Summary.TotalStudents);
            Assert.Equal(1, vm.Summary.HasPhotoCount);
            Assert.Equal(1, vm.Summary.MissingPhotoCount);
            Assert.Equal(1, vm.Summary.MismatchCount);
            Assert.Equal(0, vm.Summary.DiskMissingCount);

            Assert.Equal(PhotoAuditStatus.HasValidPhoto, vm.Rows[0].Status);
            Assert.Equal("Trần Đức Văn", vm.Rows[0].CanBoTuyenSinh);

            Assert.Equal(PhotoAuditStatus.MissingPhotoPath, vm.Rows[1].Status);
            Assert.Equal("Dương Văn Thành", vm.Rows[1].CanBoTuyenSinh);

            Assert.Equal(PhotoAuditStatus.PathMaDkMismatch, vm.Rows[2].Status);
            Assert.Equal("Nguyễn Song Hào", vm.Rows[2].CanBoTuyenSinh);

            // Verify disk-missing flag updates summary cleanly
            vm.Rows[0].SetDiskExists(false);
            Assert.Equal(PhotoAuditStatus.FileMissingOnDisk, vm.Rows[0].Status);
            Assert.Equal(1, vm.Summary.DiskMissingCount);
        }
        finally
        {
            if (File.Exists(tempCache)) File.Delete(tempCache);
        }
    }

    [Fact]
    public void PhotoAuditViewModel_ResolvesAndPersistsRecruiterFromAdmissionSnapshot()
    {
        var tempCache = Path.Combine(Path.GetTempPath(), $"phanlich-cbts-persist-{Guid.NewGuid():N}.json");
        try
        {
            var course = new Course("44001K261099", "BK235", new DateTime(2026, 12, 21), new DateTime(2027, 3, 1));
            var student = new CourseStudentRecord(
                MaDK: "44001-20261221-000101",
                MaKH: course.MaKH,
                HoVaTen: "TRẦN THỊ HẢI YẾN",
                NgaySinh: new DateTime(1996, 3, 12),
                NgaySinhDisplay: "12/03/1996",
                SoCCCD: "044196005555",
                HangDaoTao: "B",
                SoHoSo: "001",
                DuongDanAnh: "",
                CanBoTuyenSinh: "");

            var vm1 = new PhotoAuditViewModel(new RecruiterCacheService(tempCache));
            vm1.SetCourseStudents(course, [student]);
            Assert.Equal(string.Empty, vm1.Rows[0].CanBoTuyenSinh);

            vm1.UpdateAdmissionRecruitersSnapshot(
            [
                new ExcelStudentAdmissionRawRow(
                    SheetName: "Sheet1",
                    RowNumber: 2,
                    HoVaTen: "Trần Thị Hải Yến",
                    GioiTinhRaw: "Nữ",
                    NgaySinh: new DateTime(1996, 3, 12),
                    NgaySinhRaw: "12/03/1996",
                    SoCCCD: "044196005555",
                    HoKhauThuongTru: "Phường Đồng Hới, Quảng Trị",
                    CanBoTuyenSinh: "Phan Thị Cẩm")
            ]);

            Assert.Equal("Phan Thị Cẩm", vm1.Rows[0].CanBoTuyenSinh);

            // Fresh ViewModel simulates app restart using only the local JSON cache
            var vm2 = new PhotoAuditViewModel(new RecruiterCacheService(tempCache));
            vm2.SetCourseStudents(course, [student]);
            Assert.Equal("Phan Thị Cẩm", vm2.Rows[0].CanBoTuyenSinh);
        }
        finally
        {
            if (File.Exists(tempCache)) File.Delete(tempCache);
        }
    }

    [Fact]
    public void PhotoAuditViewModel_ResolvesRecruiterFromCompanionDbEntriesAndSettingsSanitize()
    {
        var tempCache = Path.Combine(Path.GetTempPath(), $"phanlich-cbts-comp-{Guid.NewGuid():N}.json");
        try
        {
            var settings = new AppSettings { CompanionDatabase = "  " }.Sanitize();
            Assert.Equal("PhanLich_Support", settings.CompanionDatabase);

            var course = new Course("44001K261100", "BK236", new DateTime(2026, 12, 22), new DateTime(2027, 3, 2));
            var byCccd = new CourseStudentRecord(
                MaDK: "44001-20261222-000001",
                MaKH: course.MaKH,
                HoVaTen: "LÊ MINH A",
                NgaySinh: new DateTime(1994, 4, 1),
                NgaySinhDisplay: "01/04/1994",
                SoCCCD: "044094001122",
                HangDaoTao: "B",
                SoHoSo: "001",
                DuongDanAnh: "");
            var byNameYear = new CourseStudentRecord(
                MaDK: "44001-20261222-000002",
                MaKH: course.MaKH,
                HoVaTen: "ĐOÀN THỊ ĐÓA",
                NgaySinh: new DateTime(1997, 9, 15),
                NgaySinhDisplay: "15/09/1997",
                SoCCCD: "044197009999",
                HangDaoTao: "B",
                SoHoSo: "002",
                DuongDanAnh: "");

            var vm = new PhotoAuditViewModel(new RecruiterCacheService(tempCache));
            vm.SetCourseStudents(course, [byCccd, byNameYear]);
            vm.UpdateCompanionDbRecruiters(
            [
                new RecruiterCompanionEntry(course.MaKH, "044094001122", "Lê Minh A", 1994, "Lê Tiến Dũng"),
                new RecruiterCompanionEntry(course.MaKH, "044197008888", "Đoàn Thị Đóa", 1997, "Phan Hồ Bắc")
            ]);

            Assert.Equal("Lê Tiến Dũng", vm.Rows[0].CanBoTuyenSinh);
            Assert.Equal("Phan Hồ Bắc", vm.Rows[1].CanBoTuyenSinh);
        }
        finally
        {
            if (File.Exists(tempCache)) File.Delete(tempCache);
        }
    }
}
