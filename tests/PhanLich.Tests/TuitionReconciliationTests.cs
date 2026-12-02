using System.IO;
using ClosedXML.Excel;
using PhanLich.Database;
using PhanLich.Excel;
using PhanLich.Models;
using PhanLich.ViewModels;
using Xunit;

namespace PhanLich.Tests;

public sealed class TuitionReconciliationTests
{
    private readonly TuitionExcelService _excel = new();

    [Theory]
    [InlineData("B02K234C29", "C29")]
    [InlineData("B02K234CDV", "DV")]
    [InlineData("B02K234BDV", "DV")]
    [InlineData("B02K234DV", "DV")]
    [InlineData("B02K234C1", "C1")]
    [InlineData("B02K234B15", "B15")]
    [InlineData("C1K154A3", "A3")]
    [InlineData("B02K234CLK", "LK")]
    [InlineData("B02K234", "")]
    public void ExtractShortClassCode_ExtractsClassSuffixAndServiceClassProperly(string rawLop, string expectedShort)
    {
        Assert.Equal(expectedShort, TuitionClassCodeParser.ExtractShortClassCode(rawLop));
    }

    [Fact]
    public void ReadPaidStudentsCsv_ParsesFile1SampleColumnsAccurately()
    {
        const string sampleCsv = """
            HỒ SƠ SINH VIÊN,,,,,,THÔNG TIN SINH VIÊN,,,,,,,,,,,,,,,,,,,,,,
            Chọn,Mã SV,Họ đệm,Tên,Giới tính,Ngày sinh,Nhóm lớp,CMND,Nơi sinh,Dân tộc,Tôn giáo,Lớp học,Bậc đào tạo,Lớp VH,Số điện thoại,Cán bộ tuyển sinh,Hộ khẩu thường trú,Điện thoại mẹ,Điện thoại cha,Học phí đợt 1,Ghi chú
            Unchecked,036207005098,CAO ĐỨC,ANH,Nam,07/03/2007,0,036207005098,,Kinh,,B02K234C29,Đào tạo lái xe,,0394366402,Trần Thị phương Lan,"Phường Sông Trí, Hà Tĩnh",0900000001,0900000002,Checked,BK234C29
            Unchecked,033304007351,Nguyễn Phương,Anh,Nam,16/11/2004,0,033304007351,,Kinh,,B02K234CDV,Đào tạo lái xe,,0342793308,Bùi Nguyễn Hữu Thắng,"Hoàng đạo thuý , Phường Đồng Hới, Quảng Trị",,,Checked,lớp dịch vụ
            """;

        using var reader = new StringReader(sampleCsv);
        var rows = _excel.ReadPaidStudentsCsv(reader, "File1");

        Assert.Equal(2, rows.Count);

        Assert.Equal("CAO ĐỨC ANH", rows[0].HoVaTen);
        Assert.Equal(2007, rows[0].NamSinh);
        Assert.Equal("036207005098", rows[0].SoCCCD);
        Assert.Equal("B02K234C29", rows[0].LopHocRaw);
        Assert.Equal("C29", rows[0].ShortClassCode);
        Assert.Equal("0394366402", rows[0].SoDienThoai);

        Assert.Equal("Nguyễn Phương Anh", rows[1].HoVaTen);
        Assert.Equal(2004, rows[1].NamSinh);
        Assert.Equal("B02K234CDV", rows[1].LopHocRaw);
        Assert.Equal("DV", rows[1].ShortClassCode);
    }

    [Fact]
    public void MultiSheetWorkbook_InspectsAndReadsOnlySelectedSheet()
    {
        using var wb = new XLWorkbook();

        var ws1 = wb.Worksheets.Add("DS_NopTien_Dot1");
        ws1.Cell(1, 1).Value = "HỒ SƠ SINH VIÊN";
        ws1.Cell(2, 1).Value = "Họ đệm";
        ws1.Cell(2, 2).Value = "Tên";
        ws1.Cell(2, 3).Value = "Ngày sinh";
        ws1.Cell(2, 4).Value = "CMND";
        ws1.Cell(2, 5).Value = "Lớp học";
        ws1.Cell(2, 6).Value = "Số điện thoại";
        ws1.Cell(3, 1).Value = "Trần Văn";
        ws1.Cell(3, 2).Value = "Ba";
        ws1.Cell(3, 3).Value = "17/11/1990";
        ws1.Cell(3, 4).Value = "042090015711";
        ws1.Cell(3, 5).Value = "B02K234C29";
        ws1.Cell(3, 6).Value = "0869562602";

        var ws2 = wb.Worksheets.Add("TongHopThuChi");
        ws2.Cell(1, 1).Value = "Khoản mục";
        ws2.Cell(1, 2).Value = "Số tiền";
        ws2.Cell(2, 1).Value = "Thu đợt 1";
        ws2.Cell(2, 2).Value = 15000000;

        using var ms = new MemoryStream();
        wb.SaveAs(ms);

        ms.Position = 0;
        var sheets = _excel.InspectWorkbookSheets(ms);
        Assert.Equal(2, sheets.Count);
        Assert.True(sheets[0].IsMatchingFormat);
        Assert.False(sheets[1].IsMatchingFormat);

        ms.Position = 0;
        var paidRows = _excel.ReadPaidStudentsWorkbook(ms, ["DS_NopTien_Dot1"]);
        Assert.Single(paidRows);
        Assert.Equal("Trần Văn Ba", paidRows[0].HoVaTen);
        Assert.Equal("C29", paidRows[0].ShortClassCode);
    }

    [Fact]
    public async Task ReconciliationEngine_MatchesByNameIdCardAndBirthYearAndExportsFile2Format()
    {
        var course = new Course("44001K261045", "BK234", new DateTime(2026, 11, 30), new DateTime(2027, 2, 28));
        var dbStudents = new List<CourseStudentRecord>
        {
            // 1. Exact 3-field match (C29)
            new("44001-20261201-000087", course.MaKH, "CAO ĐỨC ANH", new DateTime(2007, 3, 7), "07/03/2007", "036207005098", "C",
                GioiTinh: "Nam", DiaChiThuongTru: "Phường Sông Trí, Tỉnh Hà Tĩnh", SoDienThoai: ""),
            // 2. Exact 3-field match even when day/month differs (05/10/2004 vs 15/11/2004, BirthYear 2004 matches!)
            new("44001-20261201-000011", course.MaKH, "LƯU NGUYỄN GIA BẢO", new DateTime(2004, 10, 5), "05/10/2004", "042204009179", "B",
                GioiTinh: "Nam", DiaChiThuongTru: "Phường Hoành Sơn, Tỉnh Hà Tĩnh", SoDienThoai: ""),
            // 3. Name + BirthYear match when CCCD has 1-digit typo (DV)
            new("44001-20261201-000003", course.MaKH, "NGUYỄN PHƯƠNG ANH", new DateTime(2004, 11, 16), "16/11/2004", "033304007351", "C",
                GioiTinh: "Nữ", DiaChiThuongTru: "Xã Quảng Tín, Tỉnh Lâm Đồng", SoDienThoai: "0816849893"),
            // 4. Unpaid student (not in paid file)
            new("44001-20261201-000130", course.MaKH, "LƯU THỊ HỒNG NGA", new DateTime(1998, 2, 15), "15/02/1998", "044198004641", "B",
                GioiTinh: "Nữ", DiaChiThuongTru: "Xã Hoàn Lão, Tỉnh Quảng Trị", SoDienThoai: "")
        };

        var vm = new TuitionReconciliationViewModel(new FakeStudentRepo(dbStudents));
        vm.SetCourseStudents(course, dbStudents);

        var tempCsv = Path.Combine(Path.GetTempPath(), $"paid-test-{Guid.NewGuid():N}.csv");
        var tempXlsx = Path.Combine(Path.GetTempPath(), $"export-file2-{Guid.NewGuid():N}.xlsx");
        try
        {
            await File.WriteAllTextAsync(tempCsv, """
                Chọn,Mã SV,Họ đệm,Tên,Giới tính,Ngày sinh,CMND,Lớp học,Số điện thoại
                Unchecked,036207005098,CAO ĐỨC,ANH,Nam,07/03/2007,036207005098,B02K234C29,0394366402
                Unchecked,042204009179,LƯU NGUYỄN GIA,BẢO,Nam,15/11/2004,042204009179,B02K234B15,0898638562
                Unchecked,033304007359,Nguyễn Phương,Anh,Nam,16/11/2004,033304007359,B02K234CDV,0342793308
                """);

            await vm.ImportPaidFileAsync(tempCsv);

            Assert.Equal(4, vm.Summary.TotalCourseStudents);
            Assert.Equal(2, vm.Summary.PaidExactCount);
            Assert.Equal(1, vm.Summary.PaidPartialCount);
            Assert.Equal(1, vm.Summary.UnpaidCount);
            Assert.Equal(3, vm.Summary.SelectedForExportCount);

            // Row 0: Phone filled from paid file since DB phone was empty; class extracted as C29
            Assert.Equal("0394366402", vm.PreviewRows[0].SoDienThoaiExport);
            Assert.Equal("C29", vm.PreviewRows[0].GhiChuExport);

            // Row 2: Gender "Nữ" & Phone "0816849893" preserved from DB; class extracted as DV
            Assert.Equal("Nữ", vm.PreviewRows[2].GioiTinh);
            Assert.Equal("0816849893", vm.PreviewRows[2].SoDienThoaiExport);
            Assert.Equal("DV", vm.PreviewRows[2].GhiChuExport);

            var selected = vm.PreviewRows.Where(r => r.IsSelectedForExport).ToList();
            vm.ExportStandardExcel(tempXlsx, selected, includeSttColumn: true, includeDetailSheet: true);

            using var outWb = new XLWorkbook(tempXlsx);
            var ws = outWb.Worksheet("DanhSachHocVien");
            Assert.Equal("STT", ws.Cell(1, 1).GetString());
            Assert.Equal("Họ và tên", ws.Cell(1, 2).GetString());
            Assert.Equal("Ngày sinh", ws.Cell(1, 3).GetString());
            Assert.Equal("Giới tính", ws.Cell(1, 4).GetString());
            Assert.Equal("Số CMND/ HC", ws.Cell(1, 5).GetString());
            Assert.Equal("Địa chỉ thường trú", ws.Cell(1, 6).GetString());
            Assert.Equal("SĐT", ws.Cell(1, 7).GetString());
            Assert.Equal("Ghi Chú", ws.Cell(1, 8).GetString());
            Assert.Equal("Mã đăng ký", ws.Cell(1, 9).GetString());

            // Leading zero preserved on CCCD & Phone
            Assert.Equal("036207005098", ws.Cell(2, 5).GetString());
            Assert.Equal("0394366402", ws.Cell(2, 7).GetString());
            Assert.Equal("C29", ws.Cell(2, 8).GetString());
            Assert.Equal("44001-20261201-000087", ws.Cell(2, 9).GetString());
            Assert.Equal("DV", ws.Cell(4, 8).GetString());
        }
        finally
        {
            if (File.Exists(tempCsv)) File.Delete(tempCsv);
            if (File.Exists(tempXlsx)) File.Delete(tempXlsx);
        }
    }

    private sealed class FakeStudentRepo(IReadOnlyList<CourseStudentRecord> rows) : IStudentResultRepository
    {
        public Task<IReadOnlyList<CourseStudentRecord>> LoadCourseStudentsAsync(SqlConnectionSettings settings, string courseId, CancellationToken cancellationToken = default) =>
            Task.FromResult(rows);

        public Task<int> WriteStudentResultsBatchAsync(SqlConnectionSettings settings, string courseId, CourseExamBatchParameters commonParameters, IReadOnlyList<StudentExamPreviewRow> selectedValidRows, CancellationToken cancellationToken = default) =>
            Task.FromResult(selectedValidRows.Count);
    }
}
