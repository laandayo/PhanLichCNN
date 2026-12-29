using System.Globalization;
using System.IO;
using ClosedXML.Excel;
using PhanLich.Database;
using PhanLich.Excel;
using PhanLich.Models;
using PhanLich.Services;
using PhanLich.ViewModels;
using Xunit;

namespace PhanLich.Tests;

public sealed class StudentAdmissionTests
{
    private readonly StudentAdmissionExcelService _excel = new();

    private static List<DvhcItem> CreateSampleDvhcCatalog() =>
    [
        new("18880", "44", "Phường Đồng Hới", "Phường Đồng Hới, Tỉnh Quảng Trị", "Quảng Trị"),
        new("18881", "44", "Phường Đồng Thuận", "Phường Đồng Thuận, Tỉnh Quảng Trị", "Quảng Trị"),
        new("18890", "44", "Xã Trường Ninh", "Xã Trường Ninh, Tỉnh Quảng Trị", "Quảng Trị"),
        new("18895", "44", "Xã Lệ Thủy", "Xã Lệ Thủy, Tỉnh Quảng Trị", "Quảng Trị"),
        new("18781", "42", "Phường Vũng Áng", "Phường Vũng Áng, Tỉnh Hà Tĩnh", "Hà Tĩnh"),
        new("16010", "38", "Xã Triệu Lộc", "Xã Triệu Lộc, Tỉnh Thanh Hóa", "Thanh Hóa"),
        new("15200", "37", "Xã Hải Xuân", "Xã Hải Xuân, Tỉnh Ninh Bình", "Ninh Bình")
    ];

    private static List<ProvinceOption> CreateSampleProvinces() =>
    [
        new("44", "Quảng Trị"),
        new("42", "Hà Tĩnh"),
        new("38", "Thanh Hóa"),
        new("37", "Ninh Bình")
    ];

    [Theory]
    [InlineData("036093010560", "Nam", 1993)]
    [InlineData("038308015613", "Nữ", 2008)]
    [InlineData("040308022415", "Nữ", 2008)]
    [InlineData("044166007499", "Nữ", 1966)]
    [InlineData("044204003529", "Nam", 2004)]
    public void TryDetectGenderFromCccd_Decodes4thDigitAndBirthCenturyProperly(
        string cccd,
        string expectedGender,
        int expectedYear)
    {
        var ok = VietnameseCccdHelper.TryDetectGenderFromCccd(cccd, out var gender, out var fullYear);
        Assert.True(ok);
        Assert.Equal(expectedGender, gender);
        Assert.Equal(expectedYear, fullYear);
    }

    [Theory]
    [InlineData("Phường Đồng Hới, Tỉnh Quảng Trị", "18880", DvhcMatchKind.Exact)]
    [InlineData("Phường Đồng Hới, Quảng Trị", "18880", DvhcMatchKind.Exact)]
    [InlineData("Trường Ninh, Xã Trường Ninh, Quảng Trị", "18890", DvhcMatchKind.Exact)]
    [InlineData("Hoàng Đạo Thúy, Phường Đồng Hới, Quảng Trị", "18880", DvhcMatchKind.Exact)]
    [InlineData("Đồng Hới, Quảng Trị", "18880", DvhcMatchKind.CoreName)]
    [InlineData("Xã Triệu Lộc, Thanh Hoá", "16010", DvhcMatchKind.Exact)]
    [InlineData("Xã Lê Thủy, Quảng Trị", "18895", DvhcMatchKind.UnsignedFallback)]
    public void DvhcMatcher_ResolvesTwoPartThreePartAndToneVariations(
        string excelAddress,
        string expectedMaDvhc,
        DvhcMatchKind expectedKind)
    {
        var matcher = new DvhcMatcher(CreateSampleDvhcCatalog());
        var res = matcher.Match(excelAddress);

        Assert.NotNull(res.Item);
        Assert.Equal(expectedMaDvhc, res.Item!.MaDvhc);
        Assert.Equal(expectedKind, res.Kind);
    }

    [Fact]
    public void ReadProfilesWorkbook_HandlesMergedBannerHiddenColumnsAndNumericCccd()
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("HoSoDot1");

        // Row 1: Merged banners exactly like Ảnh 3
        ws.Range("C1:F1").Merge().Value = "HỒ SƠ SINH VIÊN";
        ws.Range("H1:T1").Merge().Value = "THÔNG TIN SINH VIÊN";

        // Row 2: Column headers with sparse/hidden intermediate columns (including a dummy 'HKTT' checkbox column!)
        ws.Cell(2, 3).Value = "Họ đệm";
        ws.Cell(2, 4).Value = "Tên";
        ws.Cell(2, 5).Value = "Giới tính";
        ws.Cell(2, 6).Value = "Ngày sinh";
        ws.Cell(2, 8).Value = "CMND";
        ws.Cell(2, 12).Value = "HKTT"; // Boolean document tick — must NOT be mistaken for address!
        ws.Cell(2, 20).Value = "Hộ khẩu thường trú";

        // Row 3: Male student
        ws.Cell(3, 3).Value = "ĐẶNG VĂN";
        ws.Cell(3, 4).Value = "PHỤNG";
        ws.Cell(3, 5).Value = "Nam";
        ws.Cell(3, 6).Value = "10/01/1993";
        ws.Cell(3, 8).Value = 36093010560L; // Numeric cell missing leading zero
        ws.Cell(3, 12).Value = "Checked";
        ws.Cell(3, 20).Value = "Xã Hải Xuân, Ninh Bình";

        // Row 4: Female student wrongly marked 'Nam' in Excel (like Ảnh 3)
        ws.Cell(4, 3).Value = "Phan Thị Lê";
        ws.Cell(4, 4).Value = "Thủy";
        ws.Cell(4, 5).Value = "Nam";
        ws.Cell(4, 6).Value = new DateTime(2008, 4, 22);
        ws.Cell(4, 8).Value = "038308015613";
        ws.Cell(4, 12).Value = "Checked";
        ws.Cell(4, 20).Value = "Xã Triệu Lộc, Thanh Hóa";

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        ms.Position = 0;

        var rows = _excel.ReadProfilesWorkbook(ms);
        Assert.Equal(2, rows.Count);

        Assert.Equal("ĐẶNG VĂN PHỤNG", rows[0].HoVaTen);
        Assert.Equal("036093010560", rows[0].SoCCCD);
        Assert.Equal("Xã Hải Xuân, Ninh Bình", rows[0].HoKhauThuongTru);

        Assert.Equal("Phan Thị Lê Thủy", rows[1].HoVaTen);
        Assert.Equal("038308015613", rows[1].SoCCCD);
        Assert.Equal(new DateTime(2008, 4, 22), rows[1].NgaySinh);
        Assert.Equal("Xã Triệu Lộc, Thanh Hóa", rows[1].HoKhauThuongTru);
    }

    [Fact]
    public void WorkspaceViewModel_SortsByVietnameseGivenNameReallocatesSoHoSoAndFixesGender()
    {
        var vm = new StudentAdmissionWorkspaceViewModel(new FakeAdmissionRepository());
        var course = new Course("44001K261071", "C1K161B", new DateTime(2026, 12, 16), new DateTime(2027, 2, 24));
        var meta = new AdmissionCourseMetadata(
            MaKH: "44001K261071",
            MaHangGPLX: "C1",
            HangDaoTao: "C1",
            MinAge: 18,
            MaxStudents: 50,
            ExistingStudentCount: 2,
            NextSoHoSoInt: 2,
            ExistingNormalizedCccds: new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "044204003529" },
            UsedSoHoSoInts: new HashSet<int> { 1, 3 },
            UsedSoHoSoRaw: new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "001", "003" });

        vm.SetCatalogAndCourseForTest(CreateSampleDvhcCatalog(), CreateSampleProvinces(), course, meta);

        var raw = new List<ExcelStudentAdmissionRawRow>
        {
            new("Sheet1", 3, "Phan Thị Lê Thủy", "Nam", new DateTime(2008, 4, 22), "22/04/2008", "038308015613", "Xã Triệu Lộc, Thanh Hóa"),
            new("Sheet1", 4, "Nguyễn Văn Cường", "Nam", new DateTime(1994, 5, 2), "02/05/1994", "044094003536", "Phường Đồng Hới, Quảng Trị"),
            new("Sheet1", 5, "Nguyễn Đại Nhật Tân", "Nam", new DateTime(1991, 5, 16), "16/05/1991", "044091013198", "Trường Ninh, Xã Trường Ninh, Quảng Trị")
        };

        vm.LoadRawRowsForTest(raw);

        Assert.Equal(3, vm.PreviewRows.Count);
        // Female student 038308015613 auto-corrected from Nam -> Nữ
        Assert.Equal("Nữ", vm.PreviewRows[0].GioiTinhDisplay);
        Assert.Equal("F", vm.PreviewRows[0].GioiTinhSqlCode);
        // Default NgayCap = computer's DateTime.Today
        Assert.Equal(DateTime.Today.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture), vm.PreviewRows[0].NgayCapInput);
        // Used SoHoSo {1, 3} skipped -> allocates 002, 004, 005
        Assert.Equal("002", vm.PreviewRows[0].SoHoSo);
        Assert.Equal("004", vm.PreviewRows[1].SoHoSo);
        Assert.Equal("005", vm.PreviewRows[2].SoHoSo);

        // Sort A -> Z by Vietnamese given name: CƯỜNG -> TÂN -> THỦY, and re-number SoHoSo in sorted order!
        vm.ApplySort(AdmissionSortMode.VietnameseNameAsc);
        Assert.Equal("NGUYỄN VĂN CƯỜNG", vm.PreviewRows[0].HoVaTen);
        Assert.Equal("002", vm.PreviewRows[0].SoHoSo);
        Assert.Equal("18880", vm.PreviewRows[0].MaDvhcCode);
        Assert.Equal("44", vm.PreviewRows[0].NoiCapCode);

        Assert.Equal("NGUYỄN ĐẠI NHẬT TÂN", vm.PreviewRows[1].HoVaTen);
        Assert.Equal("004", vm.PreviewRows[1].SoHoSo);
        Assert.Equal("18890", vm.PreviewRows[1].MaDvhcCode);

        Assert.Equal("PHAN THỊ LÊ THỦY", vm.PreviewRows[2].HoVaTen);
        Assert.Equal("005", vm.PreviewRows[2].SoHoSo);
        Assert.Equal("16010", vm.PreviewRows[2].MaDvhcCode);
        Assert.Equal("38", vm.PreviewRows[2].NoiCapCode);

        Assert.Equal(3, vm.Summary.SelectedCount);
        Assert.Equal(0, vm.Summary.ErrorCount);
    }

    [Fact]
    public void DatabaseDiscovery_VerifiesSafeStudentAdmissionProcedure()
    {
        var safeDefs = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["usp_QuangLA_PM4_ThuNhanHS_ThemMoiCapNhat"] = """
                CREATE PROC dbo.usp_QuangLA_PM4_ThuNhanHS_ThemMoiCapNhat @p_out INT OUTPUT, @p_MaKH NVARCHAR(50)
                AS
                BEGIN
                    BEGIN TRAN;
                    INSERT INTO dbo.NguoiLX(MaDK) VALUES (@p_MaKH);
                    INSERT INTO dbo.NguoiLX_HoSo(MaDK, MaKhoaHoc) VALUES (@p_MaKH, @p_MaKH);
                    IF @@ERROR <> 0 BEGIN ROLLBACK TRAN; RETURN; END
                    COMMIT TRAN;
                END
                """
        };

        Assert.True(DatabaseDiscoveryService.HasSafeStudentAdmissionBehavior(
            safeDefs,
            "usp_QuangLA_PM4_ThuNhanHS_ThemMoiCapNhat"));
    }

    [Fact]
    public void ExistingCourseStudentAudit_DetectsMissingPhotoAndPlaceholderNgayCapEqualImportDate()
    {
        var complete = new CourseStudentRecord(
            MaDK: "44001-20261204-000001",
            MaKH: "44001K261071",
            HoVaTen: "NGUYỄN VĂN A",
            NgaySinh: new DateTime(1995, 5, 10),
            NgaySinhDisplay: "10/05/1995",
            SoCCCD: "044095000111",
            HangDaoTao: "C1",
            SoHoSo: "001",
            DuongDanAnh: @"\\192.168.1.100\gplx\CSDT\001.jpg",
            NgayCapCccd: new DateTime(2022, 10, 14),
            NgayCapCccdDisplay: "14/10/2022",
            NgayNhanHoSo: new DateTime(2026, 12, 4),
            NgayNhanHoSoDisplay: "04/12/2026");

        var missingPhoto = complete with
        {
            MaDK = "44001-20261204-000002",
            DuongDanAnh = ""
        };

        var uneditedNgayCap = complete with
        {
            MaDK = "44001-20261204-000003",
            NgayCapCccd = new DateTime(2026, 12, 4),
            NgayCapCccdDisplay = "04/12/2026"
        };

        var bothIssues = complete with
        {
            MaDK = "44001-20261204-000004",
            DuongDanAnh = "",
            NgayCapCccd = new DateTime(2026, 12, 4),
            NgayCapCccdDisplay = "04/12/2026"
        };

        Assert.Equal("COMPLETE", complete.AdmissionAuditCode);
        Assert.False(complete.HasAdmissionProfileIssue);

        Assert.Equal("NO_PHOTO", missingPhoto.AdmissionAuditCode);
        Assert.True(missingPhoto.HasAdmissionProfileIssue);

        Assert.Equal("BAD_NGAYCAP", uneditedNgayCap.AdmissionAuditCode);
        Assert.True(uneditedNgayCap.IsCccdDateEqualImportDate);

        Assert.Equal("BOTH_ERR", bothIssues.AdmissionAuditCode);

        var vm = new StudentAdmissionWorkspaceViewModel(new FakeAdmissionRepository());
        vm.UpdateExistingCourseStudentsSnapshot([complete, missingPhoto, uneditedNgayCap, bothIssues]);

        Assert.Equal(4, vm.ExistingAuditSummary.TotalStudents);
        Assert.Equal(2, vm.ExistingAuditSummary.MissingPhotoCount);
        Assert.Equal(2, vm.ExistingAuditSummary.BadNgayCapCount);
        Assert.Equal(3, vm.ExistingAuditSummary.AnyIssueCount);
        Assert.Equal(1, vm.ExistingAuditSummary.CompleteCount);
    }

    [Fact]
    public async Task UnderAgeOrRedErrorRow_DefaultsUntickedButCanBeForceSelectedByUser()
    {
        var repo = new FakeAdmissionRepository();
        var vm = new StudentAdmissionWorkspaceViewModel(repo);
        var course = new Course("44001K261071", "C1K161B", new DateTime(2026, 12, 16), new DateTime(2027, 2, 24));
        var meta = new AdmissionCourseMetadata(
            MaKH: "44001K261071",
            MaHangGPLX: "C1",
            HangDaoTao: "C1",
            MinAge: 18,
            MaxStudents: 50,
            ExistingStudentCount: 0,
            NextSoHoSoInt: 1,
            ExistingNormalizedCccds: new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            UsedSoHoSoInts: new HashSet<int>(),
            UsedSoHoSoRaw: new HashSet<string>(StringComparer.OrdinalIgnoreCase));

        vm.SetCatalogAndCourseForTest(CreateSampleDvhcCatalog(), CreateSampleProvinces(), course, meta);

        // 1 valid adult + 1 under-18 student (17 years old on NgayKG 16/12/2026)
        vm.LoadRawRowsForTest(
        [
            new("Sheet1", 3, "Trần Văn Đủ Tuổi", "Nam", new DateTime(2000, 1, 1), "01/01/2000", "044200001234", "Phường Đồng Hới, Quảng Trị"),
            new("Sheet1", 4, "Lê Văn Chưa Đủ Tuổi", "Nam", new DateTime(2009, 5, 1), "01/05/2009", "044209005678", "Phường Đồng Hới, Quảng Trị")
        ]);

        Assert.Equal(StudentAdmissionRowStatus.ValidReady, vm.PreviewRows[0].Status);
        Assert.True(vm.PreviewRows[0].IsSelectedToImport);

        // Under-18 row is flagged red InvalidError and unticked by default
        Assert.Equal(StudentAdmissionRowStatus.InvalidError, vm.PreviewRows[1].Status);
        Assert.False(vm.PreviewRows[1].IsSelectedToImport);
        Assert.Equal(1, vm.Summary.SelectedCount);

        // User explicitly ticks the red under-18 row to force-import together
        vm.PreviewRows[1].IsSelectedToImport = true;
        Assert.True(vm.PreviewRows[1].IsSelectedToImport);
        Assert.True(vm.PreviewRows[1].IsForceSelectedByUser);

        // Reevaluating rows keeps the user's manual force-selection intact
        vm.ReevaluateAllRows(autoSelectValid: false);
        Assert.True(vm.PreviewRows[1].IsSelectedToImport);
        Assert.Equal(2, vm.Summary.SelectedCount);
        Assert.Equal(1, vm.Summary.ForceSelectedErrorCount);

        var written = await vm.WriteSelectedToDatabaseAsync(new SqlConnectionSettings(".", "GPLX", true, null, null));
        Assert.Equal(2, written);
        Assert.Equal(2, repo.LastWrittenCount);
    }

    [Fact]
    public void SystemClockDriftService_FlagsShiftedSystemClockAndPassesAccurateClock()
    {
        var realUtc = new DateTime(2026, 4, 3, 9, 30, 0, DateTimeKind.Utc);
        var accurateLocalUtc = new DateTime(2026, 4, 3, 9, 31, 0, DateTimeKind.Utc);
        var okSnap = SystemClockDriftService.EvaluateDrift(accurateLocalUtc, realUtc, "NTP");
        Assert.True(okSnap.IsVerified);
        Assert.False(okSnap.IsDrifted);

        var shiftedDecUtc = new DateTime(2026, 12, 3, 9, 30, 0, DateTimeKind.Utc);
        var driftSnap = SystemClockDriftService.EvaluateDrift(shiftedDecUtc, realUtc, "NTP");
        Assert.True(driftSnap.IsVerified);
        Assert.True(driftSnap.IsDrifted);
        Assert.Contains("CẢNH BÁO", driftSnap.ShortBannerText);
    }

    [Fact]
    public void ReimportExcel_DetectsAlreadyInCourseByNameAndBirthYearWhenCccdWasEditedInSoftware()
    {
        var vm = new StudentAdmissionWorkspaceViewModel(new FakeAdmissionRepository());
        var course = new Course("44001K26C1006", "C1K006", new DateTime(2026, 12, 16), new DateTime(2027, 2, 24));

        // Student #012 was already imported earlier, and the operator fixed their CCCD in FPT software to 044095001234
        var existingIds = new List<ExistingStudentIdentity>
        {
            new("44001-20261204-000012", "012", "NGUYỄN VĂN MINH", 1995, "044095001234")
        };

        var meta = new AdmissionCourseMetadata(
            MaKH: "44001K26C1006",
            MaHangGPLX: "C1",
            HangDaoTao: "C1",
            MinAge: 18,
            MaxStudents: 50,
            ExistingStudentCount: 1,
            NextSoHoSoInt: 1,
            ExistingNormalizedCccds: new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "044095001234" },
            UsedSoHoSoInts: new HashSet<int> { 12 },
            UsedSoHoSoRaw: new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "012" },
            ExistingIdentities: existingIds);

        vm.SetCatalogAndCourseForTest(CreateSampleDvhcCatalog(), CreateSampleProvinces(), course, meta);

        // Excel still has the OLD wrong CCCD 044095099999 for Nguyễn Văn Minh (1995), plus 1 genuinely new student
        vm.LoadRawRowsForTest(
        [
            new("Sheet1", 3, "Nguyễn Văn Minh", "Nam", new DateTime(1995, 8, 15), "15/08/1995", "044095099999", "Phường Đồng Hới, Quảng Trị"),
            new("Sheet1", 4, "Trần Thị Hương", "Nữ", new DateTime(2001, 3, 20), "20/03/2001", "044301005555", "Phường Đồng Hới, Quảng Trị")
        ]);

        // Row 0 (Nguyễn Văn Minh) MUST be caught by 3-field (Họ tên + Năm sinh) check, unticked, and NOT steal SoHoSo 001!
        Assert.True(vm.PreviewRows[0].IsAlreadyInCourse);
        Assert.Equal(StudentAdmissionRowStatus.InvalidError, vm.PreviewRows[0].Status);
        Assert.False(vm.PreviewRows[0].IsSelectedToImport);
        Assert.Contains("044095001234", vm.PreviewRows[0].IssuesText);
        Assert.Equal(string.Empty, vm.PreviewRows[0].SoHoSo);

        // Row 1 (Trần Thị Hương) gets SoHoSo 001 cleanly and is selected to import
        Assert.False(vm.PreviewRows[1].IsAlreadyInCourse);
        Assert.Equal(StudentAdmissionRowStatus.ValidReady, vm.PreviewRows[1].Status);
        Assert.True(vm.PreviewRows[1].IsSelectedToImport);
        Assert.Equal("001", vm.PreviewRows[1].SoHoSo);
    }

    [Fact]
    public void ExistingCourseStudent_CountsAndFormatsOtherDrivingLicensesProperly()
    {
        Assert.Equal("A1 (440199001234)", GplxStudentResultRepository.FormatExistingLicensePair("A1,", "440199001234,"));
        Assert.Equal("A1 (111); B1 (222)", GplxStudentResultRepository.FormatExistingLicensePair("A1,B1", "111,222"));

        var withOtherLicense = new CourseStudentRecord(
            MaDK: "44001-20260622-140812",
            MaKH: "44001K26C1006",
            HoVaTen: "LÊ VĂN BẰNG",
            NgaySinh: new DateTime(1992, 2, 2),
            NgaySinhDisplay: "02/02/1992",
            SoCCCD: "044092001122",
            HangDaoTao: "C1",
            DuongDanAnh: @"\\192.168.1.100\gplx\140812.jpg",
            NgayCapCccd: new DateTime(2021, 5, 10),
            NgayNhanHoSo: new DateTime(2026, 6, 22),
            GplxDaCoSummary: "A1 (440199001234)");

        var withoutOtherLicense = withOtherLicense with
        {
            MaDK = "44001-20260622-140813",
            GplxDaCoSummary = ""
        };

        Assert.True(withOtherLicense.HasOtherDrivingLicense);
        Assert.False(withoutOtherLicense.HasOtherDrivingLicense);

        var vm = new StudentAdmissionWorkspaceViewModel(new FakeAdmissionRepository());
        vm.UpdateExistingCourseStudentsSnapshot([withOtherLicense, withoutOtherLicense]);
        Assert.Equal(1, vm.ExistingAuditSummary.HasOtherLicenseCount);
    }

    [Fact]
    public void UpgradeCourseHelper_DetectsUpgradeExtractsSourceClassAndBuildsValidPlaceholders()
    {
        Assert.True(UpgradeCourseHelper.IsUpgradeCourse("Cm-Dm"));
        Assert.True(UpgradeCourseHelper.IsUpgradeCourse("C-CE"));
        Assert.False(UpgradeCourseHelper.IsUpgradeCourse("C1"));
        Assert.False(UpgradeCourseHelper.IsUpgradeCourse(""));

        Assert.Equal("Cm", UpgradeCourseHelper.ExtractSourceLicenseClass("Cm-Dm"));
        Assert.Equal("C", UpgradeCourseHelper.ExtractSourceLicenseClass("C-CE"));
        Assert.Equal(string.Empty, UpgradeCourseHelper.ExtractSourceLicenseClass("B01"));

        var gplxNo = UpgradeCourseHelper.BuildPlaceholderGplxNumber("044204003520", "44");
        Assert.Equal(12, gplxNo.Length);
        Assert.Equal("440204003520", gplxNo);

        var (ngayTt, ngayCap, ngayHh) = UpgradeCourseHelper.BuildPlaceholderGplxDates(new DateTime(2026, 12, 24), 5);
        Assert.Equal("20211223", ngayTt);
        Assert.Equal("20211224", ngayCap);
        Assert.Equal("20311224", ngayHh);
        Assert.True(string.CompareOrdinal(ngayTt, ngayCap) < 0);
        Assert.True(string.CompareOrdinal(ngayCap, ngayHh) < 0);
    }

    [Fact]
    public void ReadProfilesWorkbook_ParsesExistingGplxColumnsAndIgnoresNoiCapGplx()
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("Sheet1");

        ws.Cell(1, 1).Value = "Họ và tên";
        ws.Cell(1, 2).Value = "Giới tính";
        ws.Cell(1, 3).Value = "Ngày sinh";
        ws.Cell(1, 4).Value = "CCCD";
        ws.Cell(1, 5).Value = "Hộ khẩu thường trú";
        // Match BA..BD layout
        ws.Cell(1, 53).Value = "Số GPLX";
        ws.Cell(1, 54).Value = "Ngày cấp GPLX";
        ws.Cell(1, 55).Value = "Nơi cấp GPLX";
        ws.Cell(1, 56).Value = "Hạng";

        ws.Cell(2, 1).Value = "NGUYỄN VĂN CŨ";
        ws.Cell(2, 2).Value = "Nam";
        ws.Cell(2, 3).Value = "10/05/1990";
        ws.Cell(2, 4).Value = "044090001111";
        ws.Cell(2, 5).Value = "Phường Đồng Hới, Tỉnh Quảng Trị";
        ws.Cell(2, 53).Value = "AT 241065";
        ws.Cell(2, 54).Value = "5/23/2006"; // US text date
        ws.Cell(2, 55).Value = "Sở GTVT Hà Tĩnh"; // Must be ignored
        ws.Cell(2, 56).Value = "A1";

        ws.Cell(3, 1).Value = "TRẦN THỊ MỚI";
        ws.Cell(3, 2).Value = "Nữ";
        ws.Cell(3, 3).Value = "12/08/1998";
        ws.Cell(3, 4).Value = "044198002222";
        ws.Cell(3, 5).Value = "Xã Lệ Thủy, Tỉnh Quảng Trị";
        ws.Cell(3, 53).Value = 40025512353L; // Numeric GPLX number
        ws.Cell(3, 54).Value = new DateTime(2025, 9, 20);
        ws.Cell(3, 55).Value = "Cục CSGT";
        ws.Cell(3, 56).Value = "A";

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        ms.Position = 0;

        var rows = _excel.ReadProfilesWorkbook(ms);
        Assert.Equal(2, rows.Count);

        Assert.Equal("AT241065", rows[0].GplxSo);
        Assert.Equal(new DateTime(2006, 5, 23), rows[0].GplxNgayCap);
        Assert.Equal("A1", rows[0].GplxHangRaw);

        Assert.Equal("40025512353", rows[1].GplxSo);
        Assert.Equal(new DateTime(2025, 9, 20), rows[1].GplxNgayCap);
        Assert.Equal("A", rows[1].GplxHangRaw);
    }

    [Fact]
    public void GplxRules_MapOldVsNewByIssueYear_AndLeaveMotorcycleExpiryBlank()
    {
        Assert.Equal("A1", UpgradeCourseHelper.ResolveGplxClassForIssueDate("A1", new DateTime(2019, 9, 11)));
        Assert.Equal("A1m", UpgradeCourseHelper.ResolveGplxClassForIssueDate("A1", new DateTime(2025, 9, 20)));
        Assert.Equal("Am", UpgradeCourseHelper.ResolveGplxClassForIssueDate("A", new DateTime(2026, 9, 21)));
        Assert.Equal("Cm", UpgradeCourseHelper.ResolveGplxClassForIssueDate("C", new DateTime(2025, 3, 1)));
        Assert.Equal("C", UpgradeCourseHelper.ResolveGplxClassForIssueDate("C", new DateTime(2024, 12, 31)));

        Assert.Equal(string.Empty, UpgradeCourseHelper.BuildExistingGplxExpirySql("A1", new DateTime(2019, 9, 11)));
        Assert.Equal(string.Empty, UpgradeCourseHelper.BuildExistingGplxExpirySql("A1m", new DateTime(2025, 9, 20)));
        Assert.Equal(string.Empty, UpgradeCourseHelper.BuildExistingGplxExpirySql("Am", new DateTime(2026, 9, 21)));
        Assert.Equal("20350301", UpgradeCourseHelper.BuildExistingGplxExpirySql("Cm", new DateTime(2025, 3, 1)));
        Assert.Equal("20341231", UpgradeCourseHelper.BuildExistingGplxExpirySql("B", new DateTime(2024, 12, 31)));
    }

    [Fact]
    public void UpgradeCourse_MarksOnlyRowsMissingExcelGplxAsPlaceholderWithNotification()
    {
        var vm = new StudentAdmissionWorkspaceViewModel(new FakeAdmissionRepository());
        var course = new Course("44001K261085", "DmK01", new DateTime(2026, 12, 16), new DateTime(2027, 2, 24));
        var meta = new AdmissionCourseMetadata(
            MaKH: "44001K261085",
            MaHangGPLX: "E",
            HangDaoTao: "Cm-Dm",
            MinAge: 24,
            MaxStudents: 50,
            ExistingStudentCount: 0,
            NextSoHoSoInt: 1,
            ExistingNormalizedCccds: new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            UsedSoHoSoInts: new HashSet<int>(),
            UsedSoHoSoRaw: new HashSet<string>(StringComparer.OrdinalIgnoreCase));

        vm.SetCatalogAndCourseForTest(CreateSampleDvhcCatalog(), CreateSampleProvinces(), course, meta);

        vm.LoadRawRowsForTest(
        [
            new("Sheet1", 2, "Trần Có Bằng", "Nam", new DateTime(1988, 4, 14), "14/04/1988", "044088001111", "Phường Đồng Hới, Quảng Trị",
                GplxSo: "440088001111", GplxNgayCap: new DateTime(2021, 5, 10), GplxHangRaw: "C"),
            new("Sheet1", 3, "Lê Thiếu Bằng", "Nam", new DateTime(1987, 6, 20), "20/06/1987", "044087002222", "Phường Đồng Hới, Quảng Trị")
        ]);

        Assert.True(vm.IsUpgradeCourse);

        Assert.True(vm.PreviewRows[0].HasExcelGplx);
        Assert.False(vm.PreviewRows[0].UsesUpgradeGplxPlaceholder);
        Assert.Contains("C [Cũ]", vm.PreviewRows[0].GplxPreviewDisplay);

        Assert.False(vm.PreviewRows[1].HasExcelGplx);
        Assert.True(vm.PreviewRows[1].UsesUpgradeGplxPlaceholder);
        Assert.Equal(StudentAdmissionRowStatus.ValidWithNote, vm.PreviewRows[1].Status);
        Assert.Contains("placeholder", vm.PreviewRows[1].IssuesText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("1 HV nâng hạng trống GPLX", vm.StatusMessage);
    }

    [Fact]
    public void AllocateEffectiveSoHoSo_SkipsAlreadyTakenNumbers()
    {
        var usedInts = new HashSet<int> { 161, 162 };
        var usedRaw = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "161", "162" };
        var nextCandidate = 161;

        var first = GplxStudentAdmissionRepository.AllocateEffectiveSoHoSo("161", usedInts, usedRaw, ref nextCandidate);
        var second = GplxStudentAdmissionRepository.AllocateEffectiveSoHoSo("162", usedInts, usedRaw, ref nextCandidate);
        var third = GplxStudentAdmissionRepository.AllocateEffectiveSoHoSo("165", usedInts, usedRaw, ref nextCandidate);

        Assert.Equal("163", first);
        Assert.Equal("164", second);
        Assert.Equal("165", third);
        Assert.Contains(163, usedInts);
        Assert.Contains(164, usedInts);
        Assert.Contains(165, usedInts);
    }

    [Fact]
    public async Task RefreshCourseMetadataBeforeWriteAsync_ReassignsTakenSoHoSoAndUnchecksExisting()
    {
        var repo = new FakeAdmissionRepository();
        var vm = new StudentAdmissionWorkspaceViewModel(repo);
        var course = new Course("44001K261099", "B01K01", new DateTime(2026, 12, 16), new DateTime(2027, 2, 24));
        var staleMeta = new AdmissionCourseMetadata(
            MaKH: "44001K261099",
            MaHangGPLX: "B.01",
            HangDaoTao: "B.01",
            MinAge: 18,
            MaxStudents: 200,
            ExistingStudentCount: 160,
            NextSoHoSoInt: 161,
            ExistingNormalizedCccds: new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            UsedSoHoSoInts: new HashSet<int>(Enumerable.Range(1, 160)),
            UsedSoHoSoRaw: new HashSet<string>(Enumerable.Range(1, 160).Select(VietnameseCccdHelper.FormatSoHoSo), StringComparer.OrdinalIgnoreCase));

        vm.SetCatalogAndCourseForTest(CreateSampleDvhcCatalog(), CreateSampleProvinces(), course, staleMeta);
        vm.LoadRawRowsForTest(
        [
            new("Sheet1", 2, "Phạm Thị Hà", "Nữ", new DateTime(1998, 5, 10), "10/05/1998", "044198005343", "Phường Đồng Hới, Quảng Trị"),
            new("Sheet1", 3, "Nguyễn Văn Mới", "Nam", new DateTime(1995, 3, 15), "15/03/1995", "044095009999", "Phường Đồng Hới, Quảng Trị")
        ]);

        Assert.Equal("161", vm.PreviewRows[0].SoHoSo);
        Assert.Equal("162", vm.PreviewRows[1].SoHoSo);

        // Simulate PM4 / another PC adding student #161 (Phạm Thị Hà) and #162 on SQL Server before we press Save
        repo.NextMetadata = new AdmissionCourseMetadata(
            MaKH: "44001K261099",
            MaHangGPLX: "B.01",
            HangDaoTao: "B.01",
            MinAge: 18,
            MaxStudents: 200,
            ExistingStudentCount: 162,
            NextSoHoSoInt: 163,
            ExistingNormalizedCccds: new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "044198005343" },
            UsedSoHoSoInts: new HashSet<int>(Enumerable.Range(1, 162)),
            UsedSoHoSoRaw: new HashSet<string>(Enumerable.Range(1, 162).Select(VietnameseCccdHelper.FormatSoHoSo), StringComparer.OrdinalIgnoreCase),
            ExistingIdentities: [new ExistingStudentIdentity("44001-20261229-000161", "161", "PHẠM THỊ HÀ", 1998, "044198005343")]);

        var settings = new SqlConnectionSettings("localhost", "GPLX", false, "sa", "pwd");
        var refresh = await vm.RefreshCourseMetadataBeforeWriteAsync(settings);

        Assert.Equal(1, refresh.NewlyDetectedAlreadyInCourseCount);
        Assert.Equal(1, refresh.ReassignedSoHoSoCount);
        Assert.Equal(161, refresh.PreviousNextSoHoSo);
        Assert.Equal(163, refresh.LatestNextSoHoSo);

        Assert.False(vm.PreviewRows[0].IsSelectedToImport);
        Assert.True(vm.PreviewRows[0].IsAlreadyInCourse);

        Assert.True(vm.PreviewRows[1].IsSelectedToImport);
        Assert.Equal("163", vm.PreviewRows[1].SoHoSo);
    }

    [Fact]
    public void ReadProfilesWorkbook_ExtractsCanBoTuyenSinhIntoPreviewAndRawSnapshot()
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("Sheet1");
        string[] headers = ["Họ và tên", "Giới tính", "Ngày sinh", "Số CCCD", "Hộ khẩu thường trú", "Cán bộ tuyển sinh"];
        for (var i = 0; i < headers.Length; i++)
            ws.Cell(1, i + 1).Value = headers[i];

        ws.Cell(2, 1).Value = "Lê Minh Quân";
        ws.Cell(2, 2).Value = "Nam";
        ws.Cell(2, 3).Value = "12/04/1995";
        ws.Cell(2, 4).Value = "044095001234";
        ws.Cell(2, 5).Value = "Phường Đồng Hới, Quảng Trị";
        ws.Cell(2, 6).Value = "Lê Tiến Dũng";

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        ms.Position = 0;

        var rows = _excel.ReadProfilesWorkbook(ms);
        Assert.Single(rows);
        Assert.Equal("Lê Tiến Dũng", rows[0].CanBoTuyenSinh);

        var vm = new StudentAdmissionWorkspaceViewModel(new FakeAdmissionRepository());
        var course = new Course("44001K261099", "B01K01", new DateTime(2026, 12, 16), new DateTime(2027, 2, 24));
        var meta = new AdmissionCourseMetadata(
            "44001K261099", "B.01", "B.01", 18, 200, 0, 1,
            new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            new HashSet<int>(),
            new HashSet<string>(StringComparer.OrdinalIgnoreCase));

        vm.SetCatalogAndCourseForTest(CreateSampleDvhcCatalog(), CreateSampleProvinces(), course, meta);
        vm.LoadRawRowsForTest(rows);

        Assert.Single(vm.LastImportedRawRows);
        Assert.Equal("Lê Tiến Dũng", vm.LastImportedRawRows[0].CanBoTuyenSinh);
        Assert.Equal("Lê Tiến Dũng", vm.PreviewRows[0].CanBoTuyenSinh);
    }

    private sealed class FakeAdmissionRepository : IStudentAdmissionRepository
    {
        public int LastWrittenCount { get; private set; }
        public AdmissionCourseMetadata? NextMetadata { get; set; }

        public Task<StudentAdmissionCatalogBundle> LoadCatalogBundleAsync(SqlConnectionSettings settings, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<AdmissionCourseMetadata> LoadCourseAdmissionMetadataAsync(SqlConnectionSettings settings, string courseId, CancellationToken cancellationToken = default) =>
            Task.FromResult(NextMetadata ?? new AdmissionCourseMetadata(
                courseId, "C1", "C1", 18, 50, LastWrittenCount, LastWrittenCount + 1,
                new HashSet<string>(StringComparer.OrdinalIgnoreCase),
                new HashSet<int>(),
                new HashSet<string>(StringComparer.OrdinalIgnoreCase)));

        public Task<int> WriteStudentAdmissionsBatchAsync(
            SqlConnectionSettings settings,
            StudentAdmissionBatchOptions options,
            IReadOnlyList<StudentAdmissionPreviewRow> selectedRows,
            bool uppercaseNames = true,
            IProgress<(int Completed, int Total, string CurrentStudent)>? progress = null,
            CancellationToken cancellationToken = default)
        {
            LastWrittenCount = selectedRows.Count;
            return Task.FromResult(selectedRows.Count);
        }
    }
}
