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

    public static int GetSessionSortOrder(string? session) => (session?.Trim().ToLowerInvariant()) switch
    {
        "sáng" or "sang" => 0,
        "chiều" or "chieu" => 1,
        "tối" or "toi" => 2,
        _ => 3
    };

    public static List<TheoryTimetablePreviewRow> BuildScheduleRows(
        DateTime startDate,
        IReadOnlySet<DayOfWeek> allowedWeekdays,
        IReadOnlySet<DateTime> skippedDates,
        IReadOnlyDictionary<int, string> teacherBySubject,
        IReadOnlyList<CustomTeachingSlotItem>? customSlots = null)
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

        var rows = new List<TheoryTimetablePreviewRow>(DefaultSlotTemplates.Count + (customSlots?.Count ?? 0) + 1);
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

        if (customSlots is { Count: > 0 })
        {
            foreach (var item in customSlots)
            {
                var subjectInfo = Subjects.FirstOrDefault(s => s.SubjectNumber == item.SubjectNumber);
                if (subjectInfo.SubjectNumber == 0)
                    continue;

                var teacher = teacherBySubject.TryGetValue(item.SubjectNumber, out var t) ? t : string.Empty;
                rows.Add(new TheoryTimetablePreviewRow
                {
                    TableRowIndex = 0,
                    SubjectNumber = subjectInfo.SubjectNumber,
                    SubjectName = subjectInfo.SubjectName,
                    IsSubjectStartRow = false,
                    IsStaticExamRow = false,
                    IsCustomSlot = true,
                    CustomSlotId = item.Id,
                    DayGroupIndex = -1,
                    Session = string.IsNullOrWhiteSpace(item.Session) ? "Sáng" : item.Session.Trim(),
                    Date = item.Date.Date,
                    TeacherName = teacher,
                    DurationText = string.IsNullOrWhiteSpace(item.DurationText) ? "4 tiết" : item.DurationText.Trim()
                });
            }
        }

        // Static row: Kiểm tra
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

        return SortAndReindexRows(rows);
    }

    public static List<TheoryTimetablePreviewRow> SortAndReindexRows(IEnumerable<TheoryTimetablePreviewRow> sourceRows)
    {
        var list = sourceRows.ToList();
        var nonExam = list
            .Select((row, idx) => (row, idx))
            .Where(x => !x.row.IsStaticExamRow)
            .OrderBy(x => x.row.SubjectNumber)
            .ThenBy(x => x.row.Date?.Date ?? DateTime.MaxValue)
            .ThenBy(x => GetSessionSortOrder(x.row.Session))
            .ThenBy(x => x.idx)
            .Select(x => x.row)
            .ToList();

        var examRows = list.Where(r => r.IsStaticExamRow).ToList();

        // Fill teacher across each subject block so whichever row sorts first shows the teacher
        var teacherBySubj = new Dictionary<int, string>();
        foreach (var r in nonExam)
        {
            if (!string.IsNullOrWhiteSpace(r.TeacherName) && !teacherBySubj.ContainsKey(r.SubjectNumber))
                teacherBySubj[r.SubjectNumber] = r.TeacherName.Trim();
        }

        var result = new List<TheoryTimetablePreviewRow>(nonExam.Count + examRows.Count);
        int? prevSubject = null;
        var tableRowIdx = 1;

        foreach (var r in nonExam)
        {
            if (string.IsNullOrWhiteSpace(r.TeacherName) && teacherBySubj.TryGetValue(r.SubjectNumber, out var subjTeacher))
                r.TeacherName = subjTeacher;

            r.TableRowIndex = tableRowIdx++;
            r.IsSubjectStartRow = prevSubject != r.SubjectNumber;
            prevSubject = r.SubjectNumber;
            result.Add(r);
        }

        foreach (var ex in examRows)
        {
            ex.TableRowIndex = tableRowIdx++;
            ex.IsSubjectStartRow = false;
            result.Add(ex);
        }

        return result;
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

            var setup = options.PageSetup ?? new TheoryTimetablePageSetup();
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

                // Remove asymmetric negative indents so title lines are truly horizontally centered
                if (setup.HorizontalCenter)
                {
                    for (var i = 4; i <= 7; i++)
                        EnforceParagraphHorizontalCenter(bodyParagraphs[i]);
                }
            }

            var table = body.Elements(W + "tbl").FirstOrDefault()
                ?? throw new InvalidDataException("File mẫu Word không có bảng thời khóa biểu.");
            var origRows = table.Elements(W + "tr").ToList();
            if (origRows.Count < 40)
                throw new InvalidDataException("Bảng trong file mẫu Word không đủ 40 dòng chuẩn.");

            // Capture prototype XML rows from the original template before rebuilding dynamically
            var startProtoBySubject = new Dictionary<int, XElement>
            {
                [1] = new(origRows[1]),
                [2] = new(origRows[6]),
                [3] = new(origRows[30]),
                [4] = new(origRows[31]),
                [5] = new(origRows[36])
            };
            var middleContProto = new XElement(origRows[2]);
            var endContProto = new XElement(origRows[5]);
            var examProto = new XElement(origRows[39]);

            // Remove old data rows (keep header row origRows[0])
            foreach (var oldRow in origRows.Skip(1))
                oldRow.Remove();

            var orderedRows = SortAndReindexRows(options.Rows);
            var nonExamRows = orderedRows.Where(r => !r.IsStaticExamRow).ToList();
            var examRows = orderedRows.Where(r => r.IsStaticExamRow).ToList();

            var idx = 0;
            while (idx < nonExamRows.Count)
            {
                var subjNum = nonExamRows[idx].SubjectNumber;
                var block = new List<TheoryTimetablePreviewRow>();
                while (idx < nonExamRows.Count && nonExamRows[idx].SubjectNumber == subjNum)
                {
                    block.Add(nonExamRows[idx]);
                    idx++;
                }

                var teacherText = block.Select(r => r.TeacherName).FirstOrDefault(t => !string.IsNullOrWhiteSpace(t))?.Trim()
                                  ?? (options.TeacherBySubject.TryGetValue(subjNum, out var mapped) ? mapped.Trim() : string.Empty);

                var isMultiRow = block.Count > 1;
                for (var k = 0; k < block.Count; k++)
                {
                    var row = block[k];
                    XElement tr;
                    if (k == 0)
                    {
                        var proto = startProtoBySubject.TryGetValue(subjNum, out var sp) ? sp : origRows[1];
                        tr = new XElement(proto);
                        var startCells = tr.Elements(W + "tc").ToList();
                        if (startCells.Count >= 3)
                        {
                            SetCellFirstParagraphText(startCells[0], subjNum.ToString(System.Globalization.CultureInfo.InvariantCulture));
                            SetCellFirstParagraphText(startCells[1], row.SubjectName);
                            SetCellFirstParagraphText(startCells[2], teacherText);

                            ConfigureSubjectStartMergedCell(startCells[0], isMultiRow);
                            ConfigureSubjectStartMergedCell(startCells[1], isMultiRow);
                            ConfigureSubjectStartMergedCell(startCells[2], isMultiRow);
                        }
                    }
                    else if (k < block.Count - 1)
                    {
                        tr = new XElement(middleContProto);
                    }
                    else
                    {
                        tr = new XElement(endContProto);
                    }

                    var cells = tr.Elements(W + "tc").ToList();
                    if (cells.Count >= 5)
                    {
                        SetCellFirstParagraphText(cells[3], row.FormattedDateColumn);
                        SetCellFirstParagraphText(cells[4], row.DurationText?.Trim() ?? string.Empty);
                    }

                    table.Add(tr);
                }
            }

            foreach (var ex in examRows)
            {
                var tr = new XElement(examProto);
                var cells = tr.Elements(W + "tc").ToList();
                if (cells.Count >= 5)
                {
                    SetCellFirstParagraphText(cells[3], ex.FormattedDateColumn);
                    SetCellFirstParagraphText(cells[4], ex.DurationText?.Trim() ?? string.Empty);
                }
                table.Add(tr);
            }

            ApplyPageSetupAndTableCentering(body, table, setup);

            using var entryWrite = docEntry.Open();
            entryWrite.SetLength(0);
            doc.Save(entryWrite, SaveOptions.DisableFormatting);
        }

        return ms.ToArray();
    }

    private static void SetCellFirstParagraphText(XElement tc, string text)
    {
        var p = tc.Elements(W + "p").FirstOrDefault();
        if (p is not null)
            SetParagraphTextPreservingFormat(p, text);
    }

    /// <summary>
    /// Ensures OpenXML element order inside w:tcPr: tcW -> vMerge -> tcBorders -> ... -> vAlign.
    /// </summary>
    private static void ConfigureSubjectStartMergedCell(XElement tc, bool isMultiRow)
    {
        var tcPr = tc.Element(W + "tcPr");
        if (tcPr is null)
        {
            tcPr = new XElement(W + "tcPr");
            tc.AddFirst(tcPr);
        }

        var vMerge = tcPr.Element(W + "vMerge");
        var tcBorders = tcPr.Element(W + "tcBorders");

        if (isMultiRow)
        {
            if (vMerge is null)
            {
                vMerge = new XElement(W + "vMerge");
                var tcW = tcPr.Element(W + "tcW");
                if (tcW is not null)
                    tcW.AddAfterSelf(vMerge);
                else
                    tcPr.AddFirst(vMerge);
            }
            vMerge.SetAttributeValue(W + "val", "restart");

            tcBorders?.Element(W + "bottom")?.Remove();
        }
        else
        {
            vMerge?.Remove();

            if (tcBorders is null)
            {
                tcBorders = new XElement(W + "tcBorders");
                var tcW = tcPr.Element(W + "tcW");
                if (tcW is not null)
                    tcW.AddAfterSelf(tcBorders);
                else
                    tcPr.AddFirst(tcBorders);
            }

            var bottom = tcBorders.Element(W + "bottom");
            if (bottom is null)
            {
                bottom = new XElement(W + "bottom");
                tcBorders.Add(bottom);
            }
            bottom.SetAttributeValue(W + "val", "single");
            bottom.SetAttributeValue(W + "sz", "4");
            bottom.SetAttributeValue(W + "space", "0");
            bottom.SetAttributeValue(W + "color", "auto");
        }
    }

    private static int CmToTwips(double cm) => (int)Math.Round(cm * 566.929133858);

    private static void EnforceParagraphHorizontalCenter(XElement paragraph)
    {
        var pPr = paragraph.Element(W + "pPr");
        if (pPr is null)
        {
            pPr = new XElement(W + "pPr");
            paragraph.AddFirst(pPr);
        }

        var ind = pPr.Element(W + "ind");
        if (ind is null)
        {
            ind = new XElement(W + "ind");
            pPr.AddFirst(ind);
        }
        ind.SetAttributeValue(W + "left", "0");
        ind.SetAttributeValue(W + "right", "0");
        ind.Attribute(W + "hanging")?.Remove();
        ind.Attribute(W + "firstLine")?.Remove();

        var jc = pPr.Element(W + "jc");
        if (jc is null)
        {
            jc = new XElement(W + "jc");
            ind.AddAfterSelf(jc);
        }
        jc.SetAttributeValue(W + "val", "center");
    }

    private static void ApplyPageSetupAndTableCentering(XElement body, XElement table, TheoryTimetablePageSetup setup)
    {
        var sectPr = body.Element(W + "sectPr");
        if (sectPr is null)
        {
            sectPr = new XElement(W + "sectPr");
            body.Add(sectPr);
        }

        // Standard A4 size in twips: 210mm x 297mm = 11906 x 16838
        var pageWidthTwips = setup.IsLandscape ? 16838 : 11906;
        var pageHeightTwips = setup.IsLandscape ? 11906 : 16838;

        var pgSz = sectPr.Element(W + "pgSz");
        if (pgSz is null)
        {
            pgSz = new XElement(W + "pgSz");
            sectPr.AddFirst(pgSz);
        }
        pgSz.SetAttributeValue(W + "w", pageWidthTwips);
        pgSz.SetAttributeValue(W + "h", pageHeightTwips);
        if (setup.IsLandscape)
            pgSz.SetAttributeValue(W + "orient", "landscape");
        else
            pgSz.Attribute(W + "orient")?.Remove();

        var topTwips = CmToTwips(Math.Clamp(setup.MarginTopCm, 0.5, 5.0));
        var bottomTwips = CmToTwips(Math.Clamp(setup.MarginBottomCm, 0.5, 5.0));
        var leftTwips = CmToTwips(Math.Clamp(setup.MarginLeftCm, 0.5, 5.0));
        var rightTwips = CmToTwips(Math.Clamp(setup.MarginRightCm, 0.5, 5.0));

        if (setup.HorizontalCenter)
        {
            var avg = (int)Math.Round((leftTwips + rightTwips) / 2.0);
            leftTwips = avg;
            rightTwips = avg;
        }

        var pgMar = sectPr.Element(W + "pgMar");
        if (pgMar is null)
        {
            pgMar = new XElement(W + "pgMar");
            pgSz.AddAfterSelf(pgMar);
        }
        pgMar.SetAttributeValue(W + "top", topTwips);
        pgMar.SetAttributeValue(W + "bottom", bottomTwips);
        pgMar.SetAttributeValue(W + "left", leftTwips);
        pgMar.SetAttributeValue(W + "right", rightTwips);

        var printableTwips = Math.Max(4000, pageWidthTwips - leftTwips - rightTwips);
        var widthFactor = Math.Clamp(setup.TableWidthPercent, 60.0, 100.0) / 100.0;
        var targetTableTwips = (int)Math.Round(printableTwips * widthFactor);

        var tblPr = table.Element(W + "tblPr");
        if (tblPr is null)
        {
            tblPr = new XElement(W + "tblPr");
            table.AddFirst(tblPr);
        }

        var tblW = tblPr.Element(W + "tblW");
        if (tblW is null)
        {
            tblW = new XElement(W + "tblW");
            tblPr.AddFirst(tblW);
        }
        tblW.SetAttributeValue(W + "w", targetTableTwips);
        tblW.SetAttributeValue(W + "type", "dxa");

        if (setup.HorizontalCenter)
        {
            var tblJc = tblPr.Element(W + "jc");
            if (tblJc is null)
            {
                tblJc = new XElement(W + "jc");
                tblW.AddAfterSelf(tblJc);
            }
            tblJc.SetAttributeValue(W + "val", "center");

            var tblInd = tblPr.Element(W + "tblInd");
            if (tblInd is not null)
            {
                tblInd.SetAttributeValue(W + "w", "0");
                tblInd.SetAttributeValue(W + "type", "dxa");
            }
        }

        var fractions = setup.GetNormalizedColumnFractions();
        var colWidths = new int[5];
        var assigned = 0;
        for (var i = 0; i < 4; i++)
        {
            colWidths[i] = Math.Max(360, (int)Math.Round(targetTableTwips * fractions[i]));
            assigned += colWidths[i];
        }
        colWidths[4] = Math.Max(480, targetTableTwips - assigned);

        // Keep tblGrid in exact sync with tblW
        var tblGrid = table.Element(W + "tblGrid");
        if (tblGrid is not null)
        {
            var gridCols = tblGrid.Elements(W + "gridCol").ToList();
            for (var i = 0; i < Math.Min(5, gridCols.Count); i++)
                gridCols[i].SetAttributeValue(W + "w", colWidths[i]);
        }

        // Update cell widths and optional custom font size
        var applyCustomFont = Math.Abs(setup.BaseFontSizePt - 11.0) > 0.05;
        var halfPts = Math.Clamp((int)Math.Round(setup.BaseFontSizePt * 2.0), 14, 30);

        foreach (var tr in table.Elements(W + "tr"))
        {
            var cells = tr.Elements(W + "tc").ToList();
            for (var i = 0; i < Math.Min(5, cells.Count); i++)
            {
                var tcPr = cells[i].Element(W + "tcPr");
                if (tcPr is null)
                {
                    tcPr = new XElement(W + "tcPr");
                    cells[i].AddFirst(tcPr);
                }

                var tcW = tcPr.Element(W + "tcW");
                if (tcW is null)
                {
                    tcW = new XElement(W + "tcW");
                    tcPr.AddFirst(tcW);
                }
                tcW.SetAttributeValue(W + "w", colWidths[i]);
                tcW.SetAttributeValue(W + "type", "dxa");

                if (applyCustomFont)
                {
                    foreach (var rPr in cells[i].Descendants(W + "rPr"))
                    {
                        var sz = rPr.Element(W + "sz");
                        if (sz is null)
                        {
                            sz = new XElement(W + "sz");
                            rPr.Add(sz);
                        }
                        sz.SetAttributeValue(W + "val", halfPts);

                        var szCs = rPr.Element(W + "szCs");
                        if (szCs is null)
                        {
                            szCs = new XElement(W + "szCs");
                            rPr.Add(szCs);
                        }
                        szCs.SetAttributeValue(W + "val", halfPts);
                    }
                }
            }
        }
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
