using PhanLich.Models;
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

        var vm = new PhotoAuditViewModel();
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
}
