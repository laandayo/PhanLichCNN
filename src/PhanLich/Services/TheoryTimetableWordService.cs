using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Xml.Linq;
using PhanLich.Models;

namespace PhanLich.Services;

public static class TheoryTimetableWordService
{
    public const string EmbeddedTemplateName = "PhanLich.Assets.tkb_template.docx";
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace XmlNs = "http://www.w3.org/XML/1998/namespace";

    public static readonly IReadOnlyList<(int SubjectNumber, string SubjectName)> Subjects =
    [
        (1, "Kỹ thuật lái xe"),
        (2, "Pháp Luật Giao thông đường bộ"),
        (3, "Phần mềm mô phỏng các tình huống giao thông"),
        (4, "Đạo đức, văn hóa giao thông và phòng, chống tác hại của rượu, bia khi tham gia giao thông; Kỹ năng phòng cháy, chữa cháy và cứu nạn, cứu hộ"),
        (5, "Cấu tạo và SC thông thường")
    ];

    /// <summary>
    /// Exact 38 dated rows (TableRowIndex 1..38) across 20 teaching days (DayGroupIndex 0..19)
    /// mirroring assets/tkb_template.docx row-for-row.
    /// </summary>
    public static readonly IReadOnlyList<TheorySubjectSlotTemplate> DefaultSlotTemplates =
    [
        // Môn 1: Kỹ thuật lái xe (5 buổi, ngày 0..2)
        new(1, 1, Subjects[0].SubjectName, true, 0, "Sáng", "3 tiết (TH)"),
        new(2, 1, Subjects[0].SubjectName, false, 0, "Tối", "4 tiết"),
        new(3, 1, Subjects[0].SubjectName, false, 1, "Sáng", "3 tiết (TH)"),
        new(4, 1, Subjects[0].SubjectName, false, 1, "Tối", "4 tiết"),
        new(5, 1, Subjects[0].SubjectName, false, 2, "Sáng", "3 tiết (TH)"),

        // Môn 2: Pháp Luật Giao thông đường bộ (24 buổi, ngày 2..14)
        new(6, 2, Subjects[1].SubjectName, true, 2, "Tối", "4 tiết"),
        new(7, 2, Subjects[1].SubjectName, false, 3, "Sáng", "3 tiết (TH)"),
        new(8, 2, Subjects[1].SubjectName, false, 3, "Chiều", "4 tiết"),
        new(9, 2, Subjects[1].SubjectName, false, 4, "Sáng", "3 tiết (TH)"),
        new(10, 2, Subjects[1].SubjectName, false, 4, "Tối", "4 tiết (TH)"),
        new(11, 2, Subjects[1].SubjectName, false, 5, "Sáng", "4 tiết (TH)"),
        new(12, 2, Subjects[1].SubjectName, false, 5, "Tối", "4 tiết"),
        new(13, 2, Subjects[1].SubjectName, false, 6, "Sáng", "4 tiết (TH)"),
        new(14, 2, Subjects[1].SubjectName, false, 6, "Tối", "4 tiết"),
        new(15, 2, Subjects[1].SubjectName, false, 7, "Sáng", "4 tiết (TH)"),
        new(16, 2, Subjects[1].SubjectName, false, 7, "Tối", "4 tiết (TH)"),
        new(17, 2, Subjects[1].SubjectName, false, 8, "Sáng", "4 tiết (TH)"),
        new(18, 2, Subjects[1].SubjectName, false, 8, "Tối", "4 tiết"),
        new(19, 2, Subjects[1].SubjectName, false, 9, "Sáng", "4 tiết (TH)"),
        new(20, 2, Subjects[1].SubjectName, false, 9, "Tối", "4 tiết"),
        new(21, 2, Subjects[1].SubjectName, false, 10, "Sáng", "4 tiết (TH)"),
        new(22, 2, Subjects[1].SubjectName, false, 10, "Chiều", "4 tiết"),
        new(23, 2, Subjects[1].SubjectName, false, 11, "Sáng", "4 tiết (TH)"),
        new(24, 2, Subjects[1].SubjectName, false, 11, "Tối", "4 tiết (TH)"),
        new(25, 2, Subjects[1].SubjectName, false, 12, "Sáng", "4 tiết (TH)"),
        new(26, 2, Subjects[1].SubjectName, false, 12, "Tối", "4 tiết"),
        new(27, 2, Subjects[1].SubjectName, false, 13, "Tối", "4 tiết (TH)"),
        new(28, 2, Subjects[1].SubjectName, false, 14, "Sáng", "4 tiết(TH)"),
        new(29, 2, Subjects[1].SubjectName, false, 14, "Tối", "4 tiết"),

        // Môn 3: Phần mềm mô phỏng các tình huống giao thông (1 buổi, ngày 15)
        new(30, 3, Subjects[2].SubjectName, true, 15, "Tối", "4 tiết"),

        // Môn 4: Đạo đức, văn hóa giao thông... (5 buổi, ngày 16..18)
        new(31, 4, Subjects[3].SubjectName, true, 16, "Sáng", "2 tiết (TH)"),
        new(32, 4, Subjects[3].SubjectName, false, 16, "Tối", "2 tiết (TH)"),
        new(33, 4, Subjects[3].SubjectName, false, 17, "Sáng", "4 tiết (TH)"),
        new(34, 4, Subjects[3].SubjectName, false, 17, "Tối", "4 tiết"),
        new(35, 4, Subjects[3].SubjectName, false, 18, "Sáng", "2 tiết (TH)"),

        // Môn 5: Cấu tạo và SC thông thường (3 buổi, ngày 18..19)
        new(36, 5, Subjects[4].SubjectName, true, 18, "Tối", "2 tiết (TH)"),
        new(37, 5, Subjects[4].SubjectName, false, 19, "Sáng", "2 tiết (TH)"),
        new(38, 5, Subjects[4].SubjectName, false, 19, "Tối", "4 tiết")
    ];

    public const int RequiredTeachingDays = 20;

    public static string FormatVietnameseDayOfWeek(DayOfWeek dow) => dow switch
    {
        DayOfWeek.Monday => "T2",
        DayOfWeek.Tuesday => "T3",
        DayOfWeek.Wednesday => "T4",
        DayOfWeek.Thursday => "T5",
        DayOfWeek.Friday => "T6",
        DayOfWeek.Saturday => "T7",
        _ => "CN"
    };

    public static string FormatDateCellText(string session, DateTime date)
    {
        var sess = string.IsNullOrWhiteSpace(session) ? "Sáng" : session.Trim();
        return $"{sess} {FormatVietnameseDayOfWeek(date.DayOfWeek)}, ngày {date:dd/MM}";
    }

    public static IReadOnlyList<SkippedHolidayItem> SuggestSolarHolidays(int year)
    {
        var list = new List<SkippedHolidayItem>();
        foreach (var y in new[] { year, year + 1 })
        {
            list.Add(new SkippedHolidayItem(new DateTime(y, 1, 1), "Tết Dương lịch"));
            list.Add(new SkippedHolidayItem(new DateTime(y, 4, 30), "Giải phóng miền Nam"));
            list.Add(new SkippedHolidayItem(new DateTime(y, 5, 1), "Quốc tế Lao động"));
            list.Add(new SkippedHolidayItem(new DateTime(y, 9, 2), "Quốc khánh"));
        }
        return list;
    }

    public static List<TheoryTimetablePreviewRow> BuildScheduleRows(
        DateTime startDate,
        IReadOnlySet<DayOfWeek> allowedWeekdays,
        IReadOnlySet<DateTime> skippedDates,
        IReadOnlyDictionary<int, string> teacherBySubject)
    {
        if (allowedWeekdays.Count == 0)
            throw new InvalidOperationException("Phải chọn ít nhất 1 thứ học trong tuần.");

        var normalizedSkips = skippedDates.Select(d => d.Date).ToHashSet();
        var teachingDates = new List<DateTime>(RequiredTeachingDays);

        var cursor = startDate.Date;
        var guard = 0;
        while (teachingDates.Count < RequiredTeachingDays && guard < 1500)
        {
            if (allowedWeekdays.Contains(cursor.DayOfWeek) && !normalizedSkips.Contains(cursor))
                teachingDates.Add(cursor);
            cursor = cursor.AddDays(1);
            guard++;
        }

        if (teachingDates.Count < RequiredTeachingDays)
            throw new InvalidOperationException("Không tìm đủ 20 ngày học hợp lệ trong phạm vi 4 năm kể từ ngày bắt đầu.");

        var rows = new List<TheoryTimetablePreviewRow>(DefaultSlotTemplates.Count + 1);
        foreach (var slot in DefaultSlotTemplates)
        {
            var teacher = teacherBySubject.TryGetValue(slot.SubjectNumber, out var t) ? t : string.Empty;
            rows.Add(new TheoryTimetablePreviewRow
            {
                TableRowIndex = slot.TableRowIndex,
                SubjectNumber = slot.SubjectNumber,
                SubjectName = slot.SubjectName,
                IsSubjectStartRow = slot.IsSubjectStartRow,
                IsStaticExamRow = false,
                DayGroupIndex = slot.DayGroupIndex,
                Session = slot.DefaultSession,
                Date = teachingDates[slot.DayGroupIndex],
                TeacherName = teacher,
                DurationText = slot.DurationText
            });
        }

        // Static row 39: Kiểm tra
        rows.Add(new TheoryTimetablePreviewRow
        {
            TableRowIndex = 39,
            SubjectNumber = 6,
            SubjectName = "Kiểm tra",
            IsSubjectStartRow = false,
            IsStaticExamRow = true,
            DayGroupIndex = RequiredTeachingDays,
            Session = string.Empty,
            Date = null,
            TeacherName = string.Empty,
            DurationText = "2 tiết"
        });

        return rows;
    }

    public static void ExportToFile(string outputPath, TheoryTimetableExportOptions options)
    {
        var bytes = GenerateWordBytes(options);
        var dir = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrWhiteSpace(dir))
            Directory.CreateDirectory(dir);
        File.WriteAllBytes(outputPath, bytes);
    }

    public static byte[] GenerateWordBytes(
        TheoryTimetableExportOptions options,
        Stream? templateStreamOverride = null)
    {
        using var ms = new MemoryStream();
        if (templateStreamOverride is not null)
        {
            templateStreamOverride.CopyTo(ms);
        }
        else
        {
            using var templateStream = OpenDefaultTemplateStream();
            templateStream.CopyTo(ms);
        }

        ms.Position = 0;
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Update, leaveOpen: true))
        {
            var docEntry = archive.GetEntry("word/document.xml")
                ?? throw new InvalidDataException("File mẫu Word không hợp lệ (thiếu word/document.xml).");

            XDocument doc;
            using (var entryRead = docEntry.Open())
            {
                doc = XDocument.Load(entryRead, LoadOptions.PreserveWhitespace);
            }

            var body = doc.Root?.Element(W + "body")
                ?? throw new InvalidDataException("File mẫu Word không hợp lệ (thiếu w:body).");

            var bodyParagraphs = body.Elements(W + "p").ToList();
            if (bodyParagraphs.Count > 7)
            {
                var cleanHang = options.HangClassesText?.Trim() ?? string.Empty;
                var hangLine = string.IsNullOrWhiteSpace(cleanHang)
                    ? "HẠNG"
                    : (cleanHang.StartsWith("HẠNG", StringComparison.OrdinalIgnoreCase)
                        ? cleanHang
                        : $"HẠNG {cleanHang}");

                SetParagraphTextPreservingFormat(bodyParagraphs[5], hangLine);

                var appliedLine =
                    $"Thời gian áp dụng: {options.AppliedStartDate:dd/MM/yyyy} đến ngày {options.AppliedEndDate:dd/MM/yyyy}";
                SetParagraphTextPreservingFormat(bodyParagraphs[7], appliedLine);
            }

            var table = body.Elements(W + "tbl").FirstOrDefault()
                ?? throw new InvalidDataException("File mẫu Word không có bảng thời khóa biểu.");
            var tableRows = table.Elements(W + "tr").ToList();

            foreach (var row in options.Rows)
            {
                if (row.IsStaticExamRow || row.TableRowIndex <= 0 || row.TableRowIndex >= tableRows.Count)
                    continue;

                var tr = tableRows[row.TableRowIndex];
                var cells = tr.Elements(W + "tc").ToList();
                if (cells.Count < 5)
                    continue;

                // Only update Teacher cell on the start row of each vertically merged subject block
                if (row.IsSubjectStartRow)
                {
                    var teacherCellP = cells[2].Elements(W + "p").FirstOrDefault();
                    if (teacherCellP is not null)
                    {
                        var teacherText = !string.IsNullOrWhiteSpace(row.TeacherName)
                            ? row.TeacherName.Trim()
                            : (options.TeacherBySubject.TryGetValue(row.SubjectNumber, out var mapped)
                                ? mapped.Trim()
                                : string.Empty);
                        SetParagraphTextPreservingFormat(teacherCellP, teacherText);
                    }
                }

                // Update Date/Session cell (column 3); leave TT (0), Subject (1), and Duration (4) untouched!
                var dateCellP = cells[3].Elements(W + "p").FirstOrDefault();
                if (dateCellP is not null)
                    SetParagraphTextPreservingFormat(dateCellP, row.FormattedDateColumn);
            }

            using var entryWrite = docEntry.Open();
            entryWrite.SetLength(0);
            doc.Save(entryWrite, SaveOptions.DisableFormatting);
        }

        return ms.ToArray();
    }

    private static void SetParagraphTextPreservingFormat(XElement paragraph, string text)
    {
        var pPr = paragraph.Element(W + "pPr");
        var firstRun = paragraph.Elements(W + "r").FirstOrDefault();
        var rPrTemplate = firstRun?.Element(W + "rPr") is XElement rPr
            ? new XElement(rPr)
            : (pPr?.Element(W + "rPr") is XElement pRPr ? new XElement(pRPr) : null);

        foreach (var child in paragraph.Elements().Where(e => e.Name != W + "pPr").ToList())
            child.Remove();

        if (string.IsNullOrEmpty(text))
            return;

        var newRun = new XElement(W + "r");
        if (rPrTemplate is not null)
            newRun.Add(rPrTemplate);

        var tElem = new XElement(W + "t", text);
        tElem.SetAttributeValue(XmlNs + "space", "preserve");
        newRun.Add(tElem);

        paragraph.Add(newRun);
    }

    private static Stream OpenDefaultTemplateStream()
    {
        var asm = Assembly.GetExecutingAssembly();
        var embedded = asm.GetManifestResourceStream(EmbeddedTemplateName);
        if (embedded is not null)
            return embedded;

        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "assets", "tkb_template.docx"),
            Path.Combine(Directory.GetCurrentDirectory(), "assets", "tkb_template.docx")
        };

        foreach (var path in candidates)
        {
            if (File.Exists(path))
                return File.OpenRead(path);
        }

        throw new FileNotFoundException(
            "Không tìm thấy file mẫu Word tkb_template.docx (embedded resource 'PhanLich.Assets.tkb_template.docx').");
    }
}
