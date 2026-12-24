using System.IO;
using ClosedXML.Excel;
using PhanLich.Database;
using PhanLich.Excel;
using PhanLich.Models;
using PhanLich.ViewModels;
using Xunit;

namespace PhanLich.Tests;

public sealed class StudentExamResultsTests
{
    private readonly StudentExamExcelService _excel = new();

    [Theory]
    [InlineData(837.13, "837.1", 837.1)]
    [InlineData(837.76, "837.8", 837.8)]
    [InlineData(24.05, "24.1", 24.1)]
    [InlineData(834.43, "834.4", 834.4)]
    [InlineData(28.0, "28", 28.0)]
    public void OneDecimalRounding_MatchesOriginalSoftwareConvention(double input, string expectedDisplay, double expectedValue)
    {
        var rounded = StudentIdentityNormalizer.RoundOneDecimal(input);
        Assert.Equal(expectedValue, rounded);
        Assert.Equal(expectedDisplay, StudentExamPreviewRow.FormatNumber(input, roundToOneDecimal: true));
    }

    [Fact]
    public void ReadFiveScoresWorkbook_ParsesMergedMultiRowHeadersAndSkipsCourseBanners()
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("Sheet1");

        ws.Cell(1, 2).Value = "ỦY BAN NHÂN DÂN TỈNH QUẢNG TRỊ";
        ws.Cell(4, 3).Value = "DANH SÁCH HỌC VIÊN HOÀN THÀNH KHÓA ĐÀO TẠO";

        ws.Range("B9:B11").Merge().FirstCell().Value = "Mã học viên";
        ws.Range("C9:C11").Merge().FirstCell().Value = "Họ và tên";
        ws.Range("D9:D11").Merge().FirstCell().Value = "Sinh ngày";
        ws.Range("E9:E11").Merge().FirstCell().Value = "Số CCCD";
        ws.Range("F9:F11").Merge().FirstCell().Value = "Nơi cư trú";

        ws.Range("G9:H9").Merge().FirstCell().Value = "Môn lý thuyết";
        ws.Range("G10:G11").Merge().FirstCell().Value = "Lý thuyết\n(Luật, Đạo đức, VHGT & PCTHBR, Cấu tạo, KTLX)";
        ws.Range("H10:H11").Merge().FirstCell().Value = "Mô phỏng\ncác THGT";

        ws.Range("I9:K9").Merge().FirstCell().Value = "Môn thực hành";
        ws.Range("I10:I11").Merge().FirstCell().Value = "Hình\nliên\nhoàn";
        ws.Range("J10:J11").Merge().FirstCell().Value = "Chữ\nchi";
        // Test unmerged two-line "Lái xe trên" + "đường" as well
        ws.Cell(10, 11).Value = "Lái xe trên";
        ws.Cell(11, 11).Value = "đường";
        ws.Range("L9:L11").Merge().FirstCell().Value = "Kết quả toàn khóa";

        ws.Range("B12:L12").Merge().FirstCell().Value = "KHÓA HỌC LÁI XE Ô TÔ HẠNG B01K122D (TỪ NGÀY 23/7/2026 ĐẾN 28/09/2026)";

        ws.Cell(13, 2).Value = "44001-20260721-000017";
        ws.Cell(13, 3).Value = "Lê Tuấn Anh";
        ws.Cell(13, 4).Value = "27/04/2006";
        ws.Cell(13, 5).Value = "042206003121";
        ws.Cell(13, 7).Value = 28;
        ws.Cell(13, 8).Value = 8;
        ws.Cell(13, 9).Value = 84;
        ws.Cell(13, 10).Value = 8;
        ws.Cell(13, 11).Value = 90;

        ws.Cell(14, 2).Value = "44001-20260720-000020";
        ws.Cell(14, 3).Value = "Nguyễn Văn Đông";
        ws.Cell(14, 4).Value = "21/12/1978";
        ws.Cell(14, 5).Value = "044078000647";
        ws.Cell(14, 7).Value = 30;
        ws.Cell(14, 8).Value = 5.25;
        ws.Cell(14, 9).Value = 100;
        ws.Cell(14, 10).Value = 7;
        ws.Cell(14, 11).Value = 85;

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        ms.Position = 0;

        var rows = _excel.ReadFiveScoresWorkbook(ms);
        Assert.Equal(2, rows.Count);
        Assert.Equal("Lê Tuấn Anh", rows[0].HoVaTen);
        Assert.Equal(28, rows[0].DiemLyThuyet);
        Assert.Equal(8, rows[0].DiemMoPhong);
        Assert.Equal(84, rows[0].DiemHinh);
        Assert.Equal(8, rows[0].DiemChuChi);
        Assert.Equal(90, rows[0].DiemDuong);
        Assert.Equal(85, rows[1].DiemDuong);
    }

    [Fact]
    public void MultiSheetWorkbook_InspectsSheetsAndReadsOnlySelectedSheet()
    {
        using var wb = new XLWorkbook();

        var ws1 = wb.Worksheets.Add("in cc");
        ws1.Cell(1, 1).Value = "Họ và tên";
        ws1.Cell(1, 2).Value = "Sinh ngày";
        ws1.Cell(1, 3).Value = "Số CCCD";
        ws1.Cell(1, 4).Value = "Lý thuyết";
        ws1.Cell(1, 5).Value = "Mô phỏng";
        ws1.Cell(1, 6).Value = "Hình liên hoàn";
        ws1.Cell(1, 7).Value = "Chữ chi";
        ws1.Cell(1, 8).Value = "Lái xe trên đường";
        ws1.Cell(2, 1).Value = "Nguyễn Văn Đảm";
        ws1.Cell(2, 2).Value = "24/01/2005";
        ws1.Cell(2, 3).Value = "044205003921";
        ws1.Cell(2, 4).Value = 29;
        ws1.Cell(2, 5).Value = 8;
        ws1.Cell(2, 6).Value = 90;
        ws1.Cell(2, 7).Value = 8;
        ws1.Cell(2, 8).Value = 95;

        var ws2 = wb.Worksheets.Add("Vắng");
        ws2.Cell(1, 1).Value = "Ghi chú danh sách vắng";

        var ws3 = wb.Worksheets.Add("TN");
        ws3.Cell(1, 1).Value = "Họ và tên";
        ws3.Cell(1, 2).Value = "Sinh ngày";
        ws3.Cell(1, 3).Value = "Số CCCD";
        ws3.Cell(1, 4).Value = "Lý thuyết";
        ws3.Cell(1, 5).Value = "Mô phỏng";
        ws3.Cell(1, 6).Value = "Hình liên hoàn";
        ws3.Cell(1, 7).Value = "Chữ chi";
        ws3.Cell(1, 8).Value = "Lái xe trên đường";
        ws3.Cell(2, 1).Value = "Học Viên Sheet TN";
        ws3.Cell(2, 2).Value = "01/01/2000";
        ws3.Cell(2, 3).Value = "044200999999";
        ws3.Cell(2, 4).Value = 30;
        ws3.Cell(2, 5).Value = 9;
        ws3.Cell(2, 6).Value = 95;
        ws3.Cell(2, 7).Value = 9;
        ws3.Cell(2, 8).Value = 100;

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        ms.Position = 0;

        var inspections = _excel.InspectWorkbookSheets(ms, ExamExcelKind.FiveScores);
        Assert.Equal(3, inspections.Count);
        Assert.True(inspections[0].IsMatchingFormat);
        Assert.False(inspections[1].IsMatchingFormat);
        Assert.True(inspections[2].IsMatchingFormat);

        ms.Position = 0;
        var selectedRows = _excel.ReadFiveScoresWorkbook(ms, ["in cc"]);
        Assert.Single(selectedRows);
        Assert.Equal("Nguyễn Văn Đảm", selectedRows[0].HoVaTen);
        Assert.Equal(95, selectedRows[0].DiemDuong);
    }

    [Fact]
    public void ReadDatDistanceWorkbook_ParsesMergedDatGroupHeaders()
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("DAT");

        ws.Range("A1:A2").Merge().FirstCell().Value = "Số TT";
        ws.Range("B1:B2").Merge().FirstCell().Value = "Mã HV";
        ws.Range("C1:C2").Merge().FirstCell().Value = "Tên học sinh";
        ws.Range("D1:D2").Merge().FirstCell().Value = "Ngày sinh";
        ws.Range("E1:E2").Merge().FirstCell().Value = "Số CMND";
        ws.Range("F1:F2").Merge().FirstCell().Value = "Khóa học";
        ws.Range("G1:H1").Merge().FirstCell().Value = "DAT";
        ws.Cell(2, 7).Value = "TỔNG GIỜ";
        ws.Cell(2, 8).Value = "TỔNG KM";
        ws.Range("I1:I2").Merge().FirstCell().Value = "KẾT LUẬN";

        ws.Cell(3, 1).Value = 1;
        ws.Cell(3, 2).Value = "44001-20260630-000048";
        ws.Cell(3, 3).Value = "NGUYỄN TUẤN ANH";
        ws.Cell(3, 4).Value = "26/12/1992";
        ws.Cell(3, 5).Value = "044092014304";
        ws.Cell(3, 6).Value = "C1K157E";
        ws.Cell(3, 7).Value = 24.05;
        ws.Cell(3, 8).Value = 837.76;
        ws.Cell(3, 9).Value = "Đạt";

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        ms.Position = 0;

        var rows = _excel.ReadDatDistanceWorkbook(ms);
        Assert.Single(rows);
        Assert.Equal("NGUYỄN TUẤN ANH", rows[0].HoVaTen);
        Assert.Equal(24.05, rows[0].TongGioDuong);
        Assert.Equal(837.76, rows[0].TongKmDuong);
    }

    [Fact]
    public async Task PreviewReconciliation_AppliesRounding_RequiresBothFiles_AndWritesOnlyValidSubset()
    {
        var fakeRepo = new FakeStudentResultRepository();
        var vm = new StudentExamWorkspaceViewModel(fakeRepo)
        {
            GioHinhText = "15",
            KmHinhText = "290",
            TgBatDauText = "30/11/2026",
            TgKetThucText = "28/02/2027",
            NgayCapGiayText = "28/02/2027"
        };

        var dbStudents = new[]
        {
            new CourseStudentRecord("44001-20261201-000001", "44001K261045", "Nguyễn Tuấn Anh", new DateTime(1992, 12, 26), "26/12/1992", "044092014304", "B"),
            new CourseStudentRecord("44001-20261201-000002", "44001K261045", "Lê Văn Thiếu DAT", new DateTime(2000, 5, 10), "10/05/2000", "044200001111", "B"),
            new CourseStudentRecord("44001-20261201-000003", "44001K261045", "Trần Thị Thiếu Điểm", new DateTime(2001, 6, 12), "12/06/2001", "044201002222", "B"),
            new CourseStudentRecord("44001-20261201-000004", "44001K261045", "Phạm Văn Vắng Mặt", new DateTime(1999, 1, 1), "01/01/1999", "044199003333", "B"),
            new CourseStudentRecord("44001-20261201-000005", "44001K261045", "Hoàng Lệch Ngày Sinh", new DateTime(2004, 10, 5), "05/10/2004", "044204003590", "B")
        };

        var scoreExcel = new[]
        {
            new ExcelFiveScoresRow("S1", 13, "", "", "NGUYỄN TUẤN ANH", new DateTime(1992, 12, 26), "26/12/1992", "44092014304", 29, 8.25, 90, 8, 95),
            new ExcelFiveScoresRow("S1", 14, "", "", "Lê Văn Thiếu DAT", new DateTime(2000, 5, 10), "10/05/2000", "044200001111", 28, 7, 85, 7, 85),
            new ExcelFiveScoresRow("S1", 15, "", "", "Hoàng Lệch Ngày Sinh", new DateTime(2004, 10, 6), "06/10/2004", "044204003590", 30, 9, 95, 9, 90),
            new ExcelFiveScoresRow("S1", 16, "C1K157E", "44001-OTHER", "Người Khóa Khác", new DateTime(1995, 3, 3), "03/03/1995", "044095999999", 30, 8, 90, 8, 90)
        };

        var datExcel = new[]
        {
            new ExcelDatDistanceRow("DAT", 3, "", "Nguyễn Tuấn Anh", new DateTime(1992, 12, 26), "26/12/1992", "044092014304", "BK337", 24.05, 837.13, "Đạt"),
            new ExcelDatDistanceRow("DAT", 4, "", "Trần Thị Thiếu Điểm", new DateTime(2001, 6, 12), "12/06/2001", "044201002222", "BK337", 24.10, 815.0, "Đạt"),
            new ExcelDatDistanceRow("DAT", 5, "", "Hoàng Lệch Ngày Sinh", new DateTime(2004, 10, 5), "05/10/2004", "044204003590", "BK337", 25.0, 830.0, "Đạt")
        };

        vm.LoadParsedExcelDataForTesting(dbStudents, scoreExcel, datExcel);

        Assert.Equal(1, vm.Summary.ValidBothFilesCount);
        Assert.Equal("24.1", vm.PreviewRows[0].GioDuongInput);
        Assert.Equal("837.1", vm.PreviewRows[0].KmDuongInput);
        Assert.Equal(24.1, vm.PreviewRows[0].GioDuong);
        Assert.Equal(837.1, vm.PreviewRows[0].KmDuong);
        Assert.Equal(95, vm.PreviewRows[0].DiemDuong);

        var written = await vm.WriteValidRowsAsync(
            new SqlConnectionSettings("localhost", "GPLX", true, null, null),
            new Course("44001K261045", "BK337", new DateTime(2026, 11, 30), new DateTime(2027, 2, 28)));

        Assert.Equal(1, written);
        Assert.Single(fakeRepo.WrittenMaDks);
    }

    [Fact]
    public void ReadFiveScoresWorkbook_RedetectsMidSheetCeHeaderWithoutChuChiAndValidatesPreviewRow()
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("TN");

        // Top section (5 score columns)
        ws.Range("A8:A10").Merge().FirstCell().Value = "TT";
        ws.Range("B8:B10").Merge().FirstCell().Value = "Mã học viên";
        ws.Range("C8:C10").Merge().FirstCell().Value = "Họ và tên";
        ws.Range("D8:D10").Merge().FirstCell().Value = "Sinh ngày";
        ws.Range("E8:E10").Merge().FirstCell().Value = "Số CCCD";
        ws.Range("G8:H8").Merge().FirstCell().Value = "Môn lý thuyết";
        ws.Range("G9:G10").Merge().FirstCell().Value = "Lý thuyết";
        ws.Range("H9:H10").Merge().FirstCell().Value = "Mô phỏng các THGT";
        ws.Range("I8:K8").Merge().FirstCell().Value = "Môn thực hành";
        ws.Range("I9:I10").Merge().FirstCell().Value = "Hình liên hoàn";
        ws.Range("J9:J10").Merge().FirstCell().Value = "Chữ chi";
        ws.Range("K9:K10").Merge().FirstCell().Value = "Lái xe trên đường";

        ws.Range("A11:K11").Merge().FirstCell().Value = "KHÓA HỌC LÁI XE Ô TÔ HẠNG B01K125";
        ws.Cell(12, 1).Value = 1;
        ws.Cell(12, 2).Value = "44001-20261007-000013";
        ws.Cell(12, 3).Value = "Lê Văn Anh";
        ws.Cell(12, 4).Value = "20/09/1996";
        ws.Cell(12, 5).Value = "042096000506";
        ws.Cell(12, 7).Value = 29;
        ws.Cell(12, 8).Value = 8.5;
        ws.Cell(12, 9).Value = 95;
        ws.Cell(12, 10).Value = 6;
        ws.Cell(12, 11).Value = 100;

        // Mid-sheet CEK18 section (4 score columns — NO Chữ chi, J:K merged for Lái xe trên đường)
        ws.Range("A15:K15").Merge().FirstCell().Value = "KHÓA HỌC LÁI XE Ô TÔ NÂNG HẠNG C LÊN CEK18";
        ws.Range("A16:A18").Merge().FirstCell().Value = "TT";
        ws.Range("B16:B18").Merge().FirstCell().Value = "Mã học viên";
        ws.Range("C16:C18").Merge().FirstCell().Value = "Họ và tên";
        ws.Range("D16:D18").Merge().FirstCell().Value = "Sinh ngày";
        ws.Range("E16:E18").Merge().FirstCell().Value = "Số CCCD";
        ws.Range("G16:H16").Merge().FirstCell().Value = "Môn lý thuyết";
        ws.Range("G17:G18").Merge().FirstCell().Value = "Lý thuyết";
        ws.Range("H17:H18").Merge().FirstCell().Value = "Mô phỏng các THGT";
        ws.Range("I16:K16").Merge().FirstCell().Value = "Môn thực hành";
        ws.Range("I17:I18").Merge().FirstCell().Value = "Hình liên hoàn";
        ws.Range("J17:K18").Merge().FirstCell().Value = "Lái xe trên đường";

        ws.Cell(19, 1).Value = 1;
        ws.Cell(19, 2).Value = "44001-20261113-000015";
        ws.Cell(19, 3).Value = "Tưởng Văn Diên";
        ws.Cell(19, 4).Value = "01/01/1987";
        ws.Cell(19, 5).Value = "044087009322";
        ws.Cell(19, 7).Value = 45;
        ws.Cell(19, 8).Value = 9.75;
        ws.Cell(19, 9).Value = 100;
        ws.Range("J19:K19").Merge().FirstCell().Value = 18;

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        ms.Position = 0;

        var rows = _excel.ReadFiveScoresWorkbook(ms);
        Assert.Equal(2, rows.Count);

        Assert.True(rows[0].HasChuChiColumn);
        Assert.Equal(6, rows[0].DiemChuChi);
        Assert.Equal(100, rows[0].DiemDuong);

        Assert.False(rows[1].HasChuChiColumn);
        Assert.Null(rows[1].DiemChuChi);
        Assert.Equal(18, rows[1].DiemDuong);

        // Verify StudentExamPreviewRow marks CE student ValidReady with null DiemChuChi
        var ceStudent = new CourseStudentRecord("44001-20261113-000015", "44001K261067", "Tưởng Văn Diên", new DateTime(1987, 1, 1), "01/01/1987", "044087009322", "CE");
        var preview = new StudentExamPreviewRow { Stt = 1, Student = ceStudent };
        preview.BeginBatchUpdate();
        preview.SoGiayCNTN = "44001-20261113-000015-CE";
        preview.SetScoresFromExcel(rows[1], "✓", roundToOneDecimal: true);
        preview.SetDatFromExcel(new ExcelDatDistanceRow("DAT", 2, "", "Tưởng Văn Diên", new DateTime(1987, 1, 1), "01/01/1987", "044087009322", "CEK18", 12.0, 210.0, "Đạt"), "✓", roundToOneDecimal: true);
        preview.EndBatchUpdate(autoCheckWhenValid: true);

        Assert.True(preview.IsChuChiOptional);
        Assert.Null(preview.DiemChuChi);
        Assert.Equal(18, preview.DiemDuong);
        Assert.Equal(StudentResultPreviewStatus.ValidReady, preview.Status);
        Assert.True(preview.IsSelectedToWrite);
    }

    [Fact]
    public void InspectWorkbookSheets_AcceptsStandaloneFourScoreCeSheet()
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("CEK18");
        ws.Cell(1, 1).Value = "Họ và tên";
        ws.Cell(1, 2).Value = "Sinh ngày";
        ws.Cell(1, 3).Value = "Số CCCD";
        ws.Cell(1, 4).Value = "Lý thuyết";
        ws.Cell(1, 5).Value = "Mô phỏng";
        ws.Cell(1, 6).Value = "Hình liên hoàn";
        ws.Cell(1, 7).Value = "Lái xe trên đường";
        ws.Cell(2, 1).Value = "Đoàn Thanh Lâm";
        ws.Cell(2, 2).Value = "20/10/1987";
        ws.Cell(2, 3).Value = "044087001988";
        ws.Cell(2, 4).Value = 45;
        ws.Cell(2, 5).Value = 9.5;
        ws.Cell(2, 6).Value = 100;
        ws.Cell(2, 7).Value = 18;

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        ms.Position = 0;

        var inspections = _excel.InspectWorkbookSheets(ms, ExamExcelKind.FiveScores);
        Assert.Single(inspections);
        Assert.True(inspections[0].IsMatchingFormat);
        Assert.Contains("4 cột", inspections[0].StatusNote);
    }

    private sealed class FakeStudentResultRepository : IStudentResultRepository
    {
        public List<string> WrittenMaDks { get; } = [];

        public Task<IReadOnlyList<CourseStudentRecord>> LoadCourseStudentsAsync(SqlConnectionSettings settings, string courseId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<CourseStudentRecord>>([]);

        public Task<int> WriteStudentResultsBatchAsync(SqlConnectionSettings settings, string courseId, CourseExamBatchParameters commonParameters, IReadOnlyList<StudentExamPreviewRow> selectedValidRows, CancellationToken cancellationToken = default)
        {
            WrittenMaDks.AddRange(selectedValidRows.Select(r => r.MaDK));
            return Task.FromResult(selectedValidRows.Count);
        }
    }
}
