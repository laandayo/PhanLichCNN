using System.IO;
using System.IO.Compression;
using System.Xml.Linq;
using PhanLich.Models;
using PhanLich.Services;
using PhanLich.ViewModels;
using Xunit;

namespace PhanLich.Tests;

public sealed class TheoryTimetableWordTests
{
    [Fact]
    public void BuildScheduleRows_ReproducesExactSampleDatesAndWeekdaysWhenSkippingHolidays()
    {
        var startDate = new DateTime(2026, 12, 21);
        var weekdays = new HashSet<DayOfWeek>
        {
            DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday
        };
        var skipped = new HashSet<DateTime>
        {
            new(2026, 12, 22),
            new(2026, 12, 24),
            new(2026, 12, 31),
            new(2027, 1, 1),
            new(2027, 1, 7)
        };
        var teachers = new Dictionary<int, string>
        {
            [1] = "Nguyễn Thị Lý",
            [2] = "Nguyễn Thị Lý",
            [3] = "Nguyễn Thị Lý",
            [4] = "Nguyễn Thị Lý",
            [5] = "Nguyễn Thị Lý"
        };

        var rows = TheoryTimetableWordService.BuildScheduleRows(startDate, weekdays, skipped, teachers);
        Assert.Equal(39, rows.Count);

        Assert.Equal("Sáng T2, ngày 21/12", rows[0].FormattedDateColumn);
        Assert.Equal("Tối T2, ngày 21/12", rows[1].FormattedDateColumn);
        Assert.Equal("Sáng T4, ngày 23/12", rows[2].FormattedDateColumn);
        Assert.Equal("Sáng T6, ngày 25/12", rows[4].FormattedDateColumn);
        Assert.Equal("Sáng T2, ngày 04/01", rows[12].FormattedDateColumn);
        Assert.Equal("Tối T2, ngày 18/01", rows[29].FormattedDateColumn);
        Assert.Equal("Tối T6, ngày 22/01", rows[37].FormattedDateColumn);
        Assert.Equal(new DateTime(2027, 1, 22), rows[37].Date);

        // Static exam row 39
        Assert.True(rows[38].IsStaticExamRow);
        Assert.Equal("Bố trí kế hoạch sau", rows[38].FormattedDateColumn);
        Assert.Equal("2 tiết", rows[38].DurationText);
    }

    [Fact]
    public void BuildScheduleRows_ComputesRealWeekdayAcrossLeapYearBoundary()
    {
        var startDate = new DateTime(2028, 2, 28); // Monday in leap year 2028
        var weekdays = new HashSet<DayOfWeek>
        {
            DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday
        };
        var rows = TheoryTimetableWordService.BuildScheduleRows(startDate, weekdays, new HashSet<DateTime>(), new Dictionary<int, string>());

        Assert.Equal("Sáng T2, ngày 28/02", rows[0].FormattedDateColumn);
        Assert.Equal("Sáng T3, ngày 29/02", rows[2].FormattedDateColumn);
        Assert.Equal("Sáng T4, ngày 01/03", rows[4].FormattedDateColumn);
    }

    [Fact]
    public void GenerateWordBytes_PreservesTemplateFormattingAndUpdatesDynamicFields()
    {
        var templateCandidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "assets", "tkb_template.docx"),
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "assets", "tkb_template.docx"))
        };
        var templatePath = templateCandidates.FirstOrDefault(File.Exists);
        Assert.NotNull(templatePath);

        var startDate = new DateTime(2027, 1, 4); // Monday
        var weekdays = new HashSet<DayOfWeek>
        {
            DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday
        };
        var teachers = new Dictionary<int, string>
        {
            [1] = "Trần Văn Mẫu",
            [2] = "Trần Văn Mẫu",
            [3] = "Trần Văn Mẫu",
            [4] = "Trần Văn Mẫu",
            [5] = "Lê Thị Dạy"
        };

        var rows = TheoryTimetableWordService.BuildScheduleRows(startDate, weekdays, new HashSet<DateTime>(), teachers);
        var endDate = rows.Where(r => !r.IsStaticExamRow && r.Date is not null).Max(r => r.Date!.Value);

        using var tplStream = File.OpenRead(templatePath!);
        var outputBytes = TheoryTimetableWordService.GenerateWordBytes(
            new TheoryTimetableExportOptions("B01K999, C1K888", teachers, rows, startDate, endDate),
            tplStream);

        using var outMs = new MemoryStream(outputBytes);
        using var zip = new ZipArchive(outMs, ZipArchiveMode.Read);
        var entry = zip.GetEntry("word/document.xml");
        Assert.NotNull(entry);

        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        using var reader = entry!.Open();
        var doc = XDocument.Load(reader);
        var body = doc.Root!.Element(w + "body")!;
        var ps = body.Elements(w + "p").ToList();

        var p5Text = string.Concat(ps[5].Descendants(w + "t").Select(t => t.Value));
        var p7Text = string.Concat(ps[7].Descendants(w + "t").Select(t => t.Value));
        Assert.Equal("HẠNG B01K999, C1K888", p5Text);
        Assert.Equal($"Thời gian áp dụng: {startDate:dd/MM/yyyy} đến ngày {endDate:dd/MM/yyyy}", p7Text);

        var trs = body.Elements(w + "tbl").First().Elements(w + "tr").ToList();
        Assert.Equal(40, trs.Count);

        var row1Cells = trs[1].Elements(w + "tc").ToList();
        Assert.Equal("Trần Văn Mẫu", string.Concat(row1Cells[2].Descendants(w + "t").Select(t => t.Value)));
        Assert.Equal("Sáng T2, ngày 04/01", string.Concat(row1Cells[3].Descendants(w + "t").Select(t => t.Value)));
        Assert.Equal("3 tiết (TH)", string.Concat(row1Cells[4].Descendants(w + "t").Select(t => t.Value)).Trim());

        var row36Cells = trs[36].Elements(w + "tc").ToList();
        Assert.Equal("Lê Thị Dạy", string.Concat(row36Cells[2].Descendants(w + "t").Select(t => t.Value)));

        // Exam row remains untouched
        var row39Cells = trs[39].Elements(w + "tc").ToList();
        Assert.Equal("Bố trí kế hoạch sau", string.Concat(row39Cells[3].Descendants(w + "t").Select(t => t.Value)));
        Assert.Equal("2 tiết", string.Concat(row39Cells[4].Descendants(w + "t").Select(t => t.Value)).Trim());
    }

    [Fact]
    public void GenerateWordBytes_EnforcesHorizontalCenteringAndPageSetup()
    {
        var templateCandidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "assets", "tkb_template.docx"),
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "assets", "tkb_template.docx"))
        };
        var templatePath = templateCandidates.FirstOrDefault(File.Exists);
        Assert.NotNull(templatePath);

        var startDate = new DateTime(2027, 1, 4);
        var weekdays = new HashSet<DayOfWeek>
        {
            DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday
        };
        var teachers = new Dictionary<int, string> { [1] = "GV Test" };
        var rows = TheoryTimetableWordService.BuildScheduleRows(startDate, weekdays, new HashSet<DateTime>(), teachers);
        var endDate = rows.Where(r => !r.IsStaticExamRow && r.Date is not null).Max(r => r.Date!.Value);

        var pageSetup = new TheoryTimetablePageSetup
        {
            MarginLeftCm = 1.6,
            MarginRightCm = 2.4,
            TableWidthPercent = 95.0,
            HorizontalCenter = true
        };

        using var tplStream = File.OpenRead(templatePath!);
        var outputBytes = TheoryTimetableWordService.GenerateWordBytes(
            new TheoryTimetableExportOptions("B01K100", teachers, rows, startDate, endDate, pageSetup),
            tplStream);

        using var outMs = new MemoryStream(outputBytes);
        using var zip = new ZipArchive(outMs, ZipArchiveMode.Read);
        var entry = zip.GetEntry("word/document.xml");
        Assert.NotNull(entry);

        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        using var reader = entry!.Open();
        var doc = XDocument.Load(reader);
        var body = doc.Root!.Element(w + "body")!;
        var ps = body.Elements(w + "p").ToList();

        // Title paragraphs 4..7 must have zero indents and center justification
        for (var i = 4; i <= 7; i++)
        {
            var pPr = ps[i].Element(w + "pPr")!;
            Assert.Equal("center", pPr.Element(w + "jc")?.Attribute(w + "val")?.Value);
            Assert.Equal("0", pPr.Element(w + "ind")?.Attribute(w + "left")?.Value);
            Assert.Equal("0", pPr.Element(w + "ind")?.Attribute(w + "right")?.Value);
        }

        // Table must be horizontally centered and fit strictly inside printable page width
        var tbl = body.Elements(w + "tbl").First();
        var tblPr = tbl.Element(w + "tblPr")!;
        Assert.Equal("center", tblPr.Element(w + "jc")?.Attribute(w + "val")?.Value);

        var sectPr = body.Element(w + "sectPr")!;
        var pageW = int.Parse(sectPr.Element(w + "pgSz")!.Attribute(w + "w")!.Value);
        var leftMar = int.Parse(sectPr.Element(w + "pgMar")!.Attribute(w + "left")!.Value);
        var rightMar = int.Parse(sectPr.Element(w + "pgMar")!.Attribute(w + "right")!.Value);
        Assert.Equal(leftMar, rightMar); // Symmetric margins when HorizontalCenter = true
        Assert.Equal(1134, leftMar); // Avg(1.6, 2.4) = 2.0 cm = 1134 twips

        var tblW = int.Parse(tblPr.Element(w + "tblW")!.Attribute(w + "w")!.Value);
        var gridSum = tbl.Element(w + "tblGrid")!.Elements(w + "gridCol")
            .Sum(c => int.Parse(c.Attribute(w + "w")!.Value));
        Assert.Equal(tblW, gridSum);
        Assert.True(tblW <= pageW - leftMar - rightMar);
    }

    [Fact]
    public void AppShellController_DefaultsToBrowseOnlyModeAndLocksAllWrites()
    {
        var shell = new AppShellController();
        Assert.True(shell.IsBrowseOnlyMode);
        Assert.False(shell.CanWriteCourseMemberships);
        Assert.False(shell.CanWriteVehicleSchedules);
        Assert.False(shell.CanWriteTeacherWorkSchedules);
        Assert.False(shell.CanWriteStudentExamResults);
        Assert.False(shell.CanWriteStudentAdmissions);
        Assert.Throws<InvalidOperationException>(() => shell.EnsureEditableMode("ghi thử"));

        shell.ToggleBrowseOnlyMode();
        Assert.False(shell.IsBrowseOnlyMode);
        shell.EnsureEditableMode("ghi thử"); // Should not throw in Normal Mode

        shell.ToggleBrowseOnlyMode();
        Assert.True(shell.IsBrowseOnlyMode);
    }

    [Fact]
    public void BuildScheduleRows_InsertsMultipleCustomSlotsIntoChosenSubjectsInChronologicalOrder()
    {
        // Regular schedule: Mon/Wed/Fri starting Monday 2026-12-21
        var startDate = new DateTime(2026, 12, 21);
        var weekdays = new HashSet<DayOfWeek>
        {
            DayOfWeek.Monday, DayOfWeek.Wednesday, DayOfWeek.Friday
        };
        var teachers = new Dictionary<int, string>
        {
            [1] = "GV Môn 1",
            [2] = "GV Môn 2",
            [3] = "GV Môn 3"
        };

        var customSlots = new List<CustomTeachingSlotItem>
        {
            // Two mandatory sessions on Saturday 2026-12-26 (added out of order: Tối then Sáng) into Subject 2
            new(Guid.NewGuid(), new DateTime(2026, 12, 26), "Tối", 2, "Môn 2", "4 tiết"),
            new(Guid.NewGuid(), new DateTime(2026, 12, 26), "Sáng", 2, "Môn 2", "3 tiết (TH)"),
            // One mandatory Tuesday session inserted into Subject 1
            new(Guid.NewGuid(), new DateTime(2026, 12, 22), "Chiều", 1, "Môn 1", "5 tiết"),
            // One extra session into Subject 3 (turns 1-row subject into 2 merged rows)
            new(Guid.NewGuid(), new DateTime(2027, 2, 1), "Sáng", 3, "Môn 3", "2 tiết (TH)")
        };

        var rows = TheoryTimetableWordService.BuildScheduleRows(
            startDate,
            weekdays,
            new HashSet<DateTime>(),
            teachers,
            customSlots);

        Assert.Equal(43, rows.Count); // 38 standard + 4 custom + 1 exam

        // Subject 1 has 6 rows, with custom Tuesday 2026-12-22 placed chronologically right after Monday 21/12
        var s1 = rows.Where(r => r.SubjectNumber == 1).ToList();
        Assert.Equal(6, s1.Count);
        Assert.True(s1[0].IsSubjectStartRow);
        Assert.All(s1.Skip(1), r => Assert.False(r.IsSubjectStartRow));
        Assert.Equal("Chiều T3, ngày 22/12", s1[2].FormattedDateColumn);
        Assert.Equal("5 tiết", s1[2].DurationText);

        // Subject 2 has 26 rows; Saturday 2026-12-26 Sáng comes before Tối and is NOT repeated on next Saturday 2027-01-02
        var s2 = rows.Where(r => r.SubjectNumber == 2).ToList();
        Assert.Equal(26, s2.Count);
        Assert.True(s2[0].IsSubjectStartRow);
        var satIdx = s2.FindIndex(r => r.Date == new DateTime(2026, 12, 26));
        Assert.True(satIdx > 0);
        Assert.Equal("Sáng T7, ngày 26/12", s2[satIdx].FormattedDateColumn);
        Assert.Equal("3 tiết (TH)", s2[satIdx].DurationText);
        Assert.Equal("Tối T7, ngày 26/12", s2[satIdx + 1].FormattedDateColumn);
        Assert.Equal("4 tiết", s2[satIdx + 1].DurationText);
        Assert.DoesNotContain(s2, r => r.Date == new DateTime(2027, 1, 2));

        // Subject 3 has 2 rows; only the first has IsSubjectStartRow = true
        var s3 = rows.Where(r => r.SubjectNumber == 3).ToList();
        Assert.Equal(2, s3.Count);
        Assert.True(s3[0].IsSubjectStartRow);
        Assert.False(s3[1].IsSubjectStartRow);
        Assert.True(s3[0].Date <= s3[1].Date);
    }

    [Fact]
    public void GenerateWordBytes_WritesDynamicCustomRowsMergedSubjectsAndEditedDurations()
    {
        var templateCandidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "assets", "tkb_template.docx"),
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "assets", "tkb_template.docx"))
        };
        var templatePath = templateCandidates.FirstOrDefault(File.Exists);
        Assert.NotNull(templatePath);

        var startDate = new DateTime(2026, 12, 21);
        var weekdays = new HashSet<DayOfWeek>
        {
            DayOfWeek.Monday, DayOfWeek.Wednesday, DayOfWeek.Friday
        };
        var teachers = new Dictionary<int, string>
        {
            [1] = "GV 1",
            [2] = "GV 2",
            [3] = "GV 3",
            [4] = "GV 4",
            [5] = "GV 5"
        };
        var customSlots = new List<CustomTeachingSlotItem>
        {
            new(Guid.NewGuid(), new DateTime(2026, 12, 26), "Sáng", 2, "Môn 2", "5 tiết (Bù)"),
            new(Guid.NewGuid(), new DateTime(2027, 2, 1), "Sáng", 3, "Môn 3", "2 tiết (BS)"),
            new(Guid.NewGuid(), new DateTime(2027, 1, 30), "Chiều", 4, "Môn 4", "3 tiết")
        };

        var rows = TheoryTimetableWordService.BuildScheduleRows(
            startDate,
            weekdays,
            new HashSet<DateTime>(),
            teachers,
            customSlots);

        // Manually edit Số giờ on the very first standard row
        rows[0].DurationText = "6 tiết (Sửa tay)";
        var endDate = rows.Where(r => !r.IsStaticExamRow && r.Date is not null).Max(r => r.Date!.Value);

        using var tplStream = File.OpenRead(templatePath!);
        var outputBytes = TheoryTimetableWordService.GenerateWordBytes(
            new TheoryTimetableExportOptions("B01K999", teachers, rows, startDate, endDate),
            tplStream);

        using var outMs = new MemoryStream(outputBytes);
        using var zip = new ZipArchive(outMs, ZipArchiveMode.Read);
        var entry = zip.GetEntry("word/document.xml");
        Assert.NotNull(entry);

        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        using var reader = entry!.Open();
        var doc = XDocument.Load(reader);
        var trs = doc.Root!.Element(w + "body")!.Elements(w + "tbl").First().Elements(w + "tr").ToList();

        // 1 header + 38 standard + 3 custom + 1 exam = 43 rows
        Assert.Equal(43, trs.Count);

        // Verify edited Số giờ on row 1
        var r1c4 = string.Concat(trs[1].Elements(w + "tc").ElementAt(4).Descendants(w + "t").Select(t => t.Value));
        Assert.Equal("6 tiết (Sửa tay)", r1c4);

        // Verify custom Saturday slot written with exact text and custom Số giờ
        var satRow = trs.FirstOrDefault(tr =>
            string.Concat(tr.Elements(w + "tc").ElementAt(3).Descendants(w + "t").Select(t => t.Value)) == "Sáng T7, ngày 26/12");
        Assert.NotNull(satRow);
        var satDur = string.Concat(satRow!.Elements(w + "tc").ElementAt(4).Descendants(w + "t").Select(t => t.Value));
        Assert.Equal("5 tiết (Bù)", satDur);

        // Verify Subject 3 (now 2 rows) has vMerge="restart" on its first row and continuation vMerge on second row
        var s3StartRow = trs.FirstOrDefault(tr =>
            string.Concat(tr.Elements(w + "tc").ElementAt(0).Descendants(w + "t").Select(t => t.Value)) == "3");
        Assert.NotNull(s3StartRow);
        var s3StartIdx = trs.IndexOf(s3StartRow!);
        var s3MergeStart = s3StartRow!.Elements(w + "tc").ElementAt(0).Element(w + "tcPr")?.Element(w + "vMerge");
        Assert.Equal("restart", s3MergeStart?.Attribute(w + "val")?.Value);
        var s3MergeCont = trs[s3StartIdx + 1].Elements(w + "tc").ElementAt(0).Element(w + "tcPr")?.Element(w + "vMerge");
        Assert.NotNull(s3MergeCont);
        Assert.Null(s3MergeCont!.Attribute(w + "val")); // OpenXML continuation cell

        // Exam row stays at the very bottom
        var lastRowText = string.Concat(trs[^1].Elements(w + "tc").ElementAt(3).Descendants(w + "t").Select(t => t.Value));
        Assert.Equal("Bố trí kế hoạch sau", lastRowText);
    }
}
