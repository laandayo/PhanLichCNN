using System.IO;
using ClosedXML.Excel;
using PhanLich.Models;
using PhanLich.Validation;

namespace PhanLich.Excel;

public sealed record ExcelImportResult(IReadOnlyList<ScheduleImportRow> Rows, bool CourseIdColumnMissing, int FilledCourseIds);
public sealed record TeacherWorkExcelImportResult(IReadOnlyList<TeacherWorkImportRow> Rows, bool CourseIdColumnMissing, int FilledCourseIds);

public sealed class ExcelImportService
{
    private static readonly string[] RequiredVehicleHeaders = ["MaGV", "BienSoXe", "NgayBD", "NgayKT", "DiaDiem"];
    private static readonly string[] RequiredTeacherWorkHeaders = ["MaGV", "NgayBD", "NgayKT"];

    public ExcelImportResult Read(string path, string? selectedCourseId, bool fillMissingCourseIds)
    {
        using var workbook = new XLWorkbook(path);
        var sheet = workbook.Worksheets.FirstOrDefault() ?? throw new InvalidDataException("File Excel không có worksheet.");
        var headerRow = sheet.FirstRowUsed() ?? throw new InvalidDataException("Worksheet không có dữ liệu.");
        var headerMap = ReadHeaders(headerRow);

        var missing = RequiredVehicleHeaders.Where(h => !headerMap.ContainsKey(h)).ToList();
        var hasCourseColumn = headerMap.ContainsKey("MaKH");
        if (missing.Count > 0) throw new InvalidDataException($"Thiếu cột bắt buộc: {string.Join(", ", missing)}.");
        if (!hasCourseColumn && !fillMissingCourseIds)
            throw new InvalidDataException("Thiếu cột MaKH. Chọn khóa học và xác nhận tự điền mã khóa để tiếp tục.");

        var rows = new List<ScheduleImportRow>();
        var filled = 0;
        foreach (var excelRow in sheet.RowsUsed().Where(r => r.RowNumber() > headerRow.RowNumber()))
        {
            if (!excelRow.CellsUsed().Any()) continue;
            var row = new ScheduleImportRow { RowNumber = excelRow.RowNumber() };
            row.MaKH = GetText(excelRow, headerMap, "MaKH");
            if (string.IsNullOrWhiteSpace(row.MaKH) && !hasCourseColumn && fillMissingCourseIds && !string.IsNullOrWhiteSpace(selectedCourseId))
            {
                row.MaKH = selectedCourseId;
                filled++;
            }
            row.MaGV = GetText(excelRow, headerMap, "MaGV");
            row.BienSoXe = GetText(excelRow, headerMap, "BienSoXe");
            row.DiaDiem = GetText(excelRow, headerMap, "DiaDiem");
            row.GhiChu = GetText(excelRow, headerMap, "GhiChu");
            ReadDateIntoCell(excelRow, headerMap["NgayBD"], dt => row.NgayBD = dt, (raw, msg) => row.SetRawInvalidDate("NgayBD", raw, msg), row.RowNumber, "NgayBD");
            ReadDateIntoCell(excelRow, headerMap["NgayKT"], dt => row.NgayKT = dt, (raw, msg) => row.SetRawInvalidDate("NgayKT", raw, msg), row.RowNumber, "NgayKT");
            rows.Add(row);
        }

        if (rows.Count == 0) throw new InvalidDataException("File Excel không có dòng lịch nào.");
        return new ExcelImportResult(rows, !hasCourseColumn, filled);
    }

    public TeacherWorkExcelImportResult ReadTeacherWork(string path, string? selectedCourseId, bool fillMissingCourseIds, string defaultSubjectsCsv)
    {
        using var workbook = new XLWorkbook(path);
        var sheet = workbook.Worksheets.FirstOrDefault() ?? throw new InvalidDataException("File Excel không có worksheet.");
        var headerRow = sheet.FirstRowUsed() ?? throw new InvalidDataException("Worksheet không có dữ liệu.");
        var headerMap = ReadHeaders(headerRow);

        var missing = RequiredTeacherWorkHeaders.Where(h => !headerMap.ContainsKey(h)).ToList();
        var hasCourseColumn = headerMap.ContainsKey("MaKH");
        if (missing.Count > 0) throw new InvalidDataException($"Thiếu cột bắt buộc: {string.Join(", ", missing)}.");
        if (!hasCourseColumn && !fillMissingCourseIds)
            throw new InvalidDataException("Thiếu cột MaKH. Chọn khóa học và xác nhận tự điền mã khóa để tiếp tục.");

        var rows = new List<TeacherWorkImportRow>();
        var filled = 0;
        foreach (var excelRow in sheet.RowsUsed().Where(r => r.RowNumber() > headerRow.RowNumber()))
        {
            if (!excelRow.CellsUsed().Any()) continue;
            var row = new TeacherWorkImportRow { RowNumber = excelRow.RowNumber() };
            row.MaKH = GetText(excelRow, headerMap, "MaKH");
            if (string.IsNullOrWhiteSpace(row.MaKH) && !hasCourseColumn && fillMissingCourseIds && !string.IsNullOrWhiteSpace(selectedCourseId))
            {
                row.MaKH = selectedCourseId;
                filled++;
            }
            row.MaGV = GetText(excelRow, headerMap, "MaGV");
            var monHoc = GetText(excelRow, headerMap, "TenMonHoc");
            if (string.IsNullOrWhiteSpace(monHoc)) monHoc = GetText(excelRow, headerMap, "MonHoc");
            row.TenMonHoc = string.IsNullOrWhiteSpace(monHoc) ? defaultSubjectsCsv : monHoc;
            row.GhiChu = GetText(excelRow, headerMap, "GhiChu");
            ReadDateIntoCell(excelRow, headerMap["NgayBD"], dt => row.NgayBD = dt, (raw, msg) => row.SetRawInvalidDate("NgayBD", raw, msg), row.RowNumber, "NgayBD");
            ReadDateIntoCell(excelRow, headerMap["NgayKT"], dt => row.NgayKT = dt, (raw, msg) => row.SetRawInvalidDate("NgayKT", raw, msg), row.RowNumber, "NgayKT");
            rows.Add(row);
        }

        if (rows.Count == 0) throw new InvalidDataException("File Excel không có dòng lịch giáo viên nào.");
        return new TeacherWorkExcelImportResult(rows, !hasCourseColumn, filled);
    }

    public void ExportWorkbook(
        string path,
        Course? selectedCourse,
        IReadOnlyList<Teacher> teachers,
        IReadOnlyList<TrainingVehicle> vehicles,
        IReadOnlyList<ScheduleImportRow> currentRows)
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add("PhanLichXe");

        var hasDraftRows = currentRows.Count > 0;
        string[] headers = hasDraftRows
            ? ["MaKH", "MaGV", "BienSoXe", "NgayBD", "NgayKT", "DiaDiem", "GhiChu", "TenGV_ThamKhao", "TrangThai_KiemTra", "ChiTiet_Loi_CanhBao"]
            : ["MaKH", "MaGV", "BienSoXe", "NgayBD", "NgayKT", "DiaDiem", "GhiChu"];

        StyleHeaders(sheet, headers);

        if (hasDraftRows)
        {
            var r = 2;
            foreach (var item in currentRows)
            {
                sheet.Cell(r, 1).Value = item.MaKH;
                sheet.Cell(r, 2).Value = item.MaGV;
                sheet.Cell(r, 3).Value = item.BienSoXe;
                WriteDateOrText(sheet.Cell(r, 4), item.NgayBD, item.NgayBDInput);
                WriteDateOrText(sheet.Cell(r, 5), item.NgayKT, item.NgayKTInput);
                sheet.Cell(r, 6).Value = item.DiaDiem;
                sheet.Cell(r, 7).Value = item.GhiChu;
                sheet.Cell(r, 8).Value = item.TenGV;
                sheet.Cell(r, 9).Value = item.StatusText;
                sheet.Cell(r, 10).Value = item.IssuesText;
                r++;
            }
        }
        else
        {
            var (suggestedStart, suggestedEnd) = CourseDateRules.SuggestDefaultWindow(selectedCourse);
            sheet.Cell(2, 1).Value = selectedCourse?.MaKH ?? string.Empty;
            sheet.Cell(2, 2).Value = teachers.FirstOrDefault()?.MaGV ?? string.Empty;
            sheet.Cell(2, 3).Value = vehicles.FirstOrDefault()?.BienSoXe ?? string.Empty;
            WriteDateOrText(sheet.Cell(2, 4), suggestedStart, string.Empty);
            WriteDateOrText(sheet.Cell(2, 5), suggestedEnd, string.Empty);
            sheet.Cell(2, 6).Value = "Sân tập lái";
            sheet.Cell(2, 7).Value = string.Empty;
        }

        sheet.Column(1).Width = 16;
        sheet.Column(2).Width = 13;
        sheet.Column(3).Width = 14;
        sheet.Column(4).Width = 20;
        sheet.Column(5).Width = 20;
        sheet.Column(6).Width = 26;
        sheet.Column(7).Width = 24;
        if (hasDraftRows)
        {
            sheet.Column(8).Width = 22;
            sheet.Column(9).Width = 16;
            sheet.Column(10).Width = 48;
        }

        var refSheet = workbook.Worksheets.Add("DanhMucKhoaHoc");
        WriteCourseHeaderInfo(refSheet, selectedCourse);

        refSheet.Cell(6, 1).Value = "MaGV";
        refSheet.Cell(6, 2).Value = "TenGV";
        refSheet.Cell(6, 3).Value = "LoaiHinh_DaoTao";
        refSheet.Cell(6, 5).Value = "BienSoXe";
        refSheet.Cell(6, 6).Value = "NhanHieu";
        refSheet.Cell(6, 7).Value = "HangXe";
        refSheet.Cell(6, 8).Value = "LoaiXe";
        for (var c = 1; c <= 8; c++)
        {
            if (c == 4) continue;
            refSheet.Cell(6, c).Style.Font.Bold = true;
            refSheet.Cell(6, c).Style.Fill.BackgroundColor = XLColor.FromHtml("#E8EEF5");
        }

        for (var i = 0; i < teachers.Count; i++)
        {
            refSheet.Cell(7 + i, 1).Value = teachers[i].MaGV;
            refSheet.Cell(7 + i, 2).Value = teachers[i].DisplayName;
            refSheet.Cell(7 + i, 3).Value = teachers[i].LoaiHinhDaoTao ?? string.Empty;
        }

        for (var i = 0; i < vehicles.Count; i++)
        {
            refSheet.Cell(7 + i, 5).Value = vehicles[i].BienSoXe;
            refSheet.Cell(7 + i, 6).Value = vehicles[i].NhanHieu ?? string.Empty;
            refSheet.Cell(7 + i, 7).Value = vehicles[i].HangXe ?? string.Empty;
            refSheet.Cell(7 + i, 8).Value = vehicles[i].LoaiXe ?? string.Empty;
        }

        refSheet.Column(1).Width = 14;
        refSheet.Column(2).Width = 26;
        refSheet.Column(3).Width = 18;
        refSheet.Column(4).Width = 4;
        refSheet.Column(5).Width = 14;
        refSheet.Column(6).Width = 16;
        refSheet.Column(7).Width = 12;
        refSheet.Column(8).Width = 14;

        workbook.SaveAs(path);
    }

    public void ExportTeacherWorkWorkbook(
        string path,
        Course? selectedCourse,
        IReadOnlyList<Teacher> teachers,
        IReadOnlyList<TrainingSubject> subjects,
        string defaultSubjectsCsv,
        IReadOnlyList<TeacherWorkImportRow> currentRows)
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add("PhanLichGiaoVien");

        var hasDraftRows = currentRows.Count > 0;
        string[] headers = hasDraftRows
            ? ["MaKH", "MaGV", "NgayBD", "NgayKT", "TenMonHoc", "GhiChu", "TenGV_ThamKhao", "TrangThai_KiemTra", "ChiTiet_Loi"]
            : ["MaKH", "MaGV", "NgayBD", "NgayKT", "TenMonHoc", "GhiChu"];

        StyleHeaders(sheet, headers);

        if (hasDraftRows)
        {
            var r = 2;
            foreach (var item in currentRows)
            {
                sheet.Cell(r, 1).Value = item.MaKH;
                sheet.Cell(r, 2).Value = item.MaGV;
                WriteDateOrText(sheet.Cell(r, 3), item.NgayBD, item.NgayBDInput);
                WriteDateOrText(sheet.Cell(r, 4), item.NgayKT, item.NgayKTInput);
                sheet.Cell(r, 5).Value = item.TenMonHoc;
                sheet.Cell(r, 6).Value = item.GhiChu;
                sheet.Cell(r, 7).Value = item.TenGV;
                sheet.Cell(r, 8).Value = item.StatusText;
                sheet.Cell(r, 9).Value = item.IssuesText;
                r++;
            }
        }
        else
        {
            var (suggestedStart, suggestedEnd) = CourseDateRules.SuggestDefaultWindow(selectedCourse);
            sheet.Cell(2, 1).Value = selectedCourse?.MaKH ?? string.Empty;
            sheet.Cell(2, 2).Value = teachers.FirstOrDefault()?.MaGV ?? string.Empty;
            WriteDateOrText(sheet.Cell(2, 3), suggestedStart, string.Empty);
            WriteDateOrText(sheet.Cell(2, 4), suggestedEnd, string.Empty);
            sheet.Cell(2, 5).Value = defaultSubjectsCsv;
            sheet.Cell(2, 6).Value = string.Empty;
        }

        sheet.Column(1).Width = 16;
        sheet.Column(2).Width = 14;
        sheet.Column(3).Width = 20;
        sheet.Column(4).Width = 20;
        sheet.Column(5).Width = 24;
        sheet.Column(6).Width = 24;
        if (hasDraftRows)
        {
            sheet.Column(7).Width = 24;
            sheet.Column(8).Width = 16;
            sheet.Column(9).Width = 48;
        }

        var refSheet = workbook.Worksheets.Add("DanhMucMonHoc_GV");
        WriteCourseHeaderInfo(refSheet, selectedCourse);

        refSheet.Cell(6, 1).Value = "MaGV";
        refSheet.Cell(6, 2).Value = "TenGV";
        refSheet.Cell(6, 3).Value = "LoaiHinh_DaoTao";
        refSheet.Cell(6, 5).Value = "MaMonHoc";
        refSheet.Cell(6, 6).Value = "TenMonHoc";
        for (var c = 1; c <= 6; c++)
        {
            if (c == 4) continue;
            refSheet.Cell(6, c).Style.Font.Bold = true;
            refSheet.Cell(6, c).Style.Fill.BackgroundColor = XLColor.FromHtml("#E8EEF5");
        }

        for (var i = 0; i < teachers.Count; i++)
        {
            refSheet.Cell(7 + i, 1).Value = teachers[i].MaGV;
            refSheet.Cell(7 + i, 2).Value = teachers[i].DisplayName;
            refSheet.Cell(7 + i, 3).Value = teachers[i].LoaiHinhDaoTao ?? string.Empty;
        }

        for (var i = 0; i < subjects.Count; i++)
        {
            refSheet.Cell(7 + i, 5).Value = subjects[i].Code;
            refSheet.Cell(7 + i, 6).Value = subjects[i].Name;
        }

        refSheet.Column(1).Width = 14;
        refSheet.Column(2).Width = 26;
        refSheet.Column(3).Width = 18;
        refSheet.Column(4).Width = 4;
        refSheet.Column(5).Width = 12;
        refSheet.Column(6).Width = 34;

        workbook.SaveAs(path);
    }

    private static Dictionary<string, int> ReadHeaders(IXLRow headerRow)
    {
        var headerMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var cell in headerRow.CellsUsed())
        {
            var headerText = cell.GetString().Trim();
            if (!string.IsNullOrWhiteSpace(headerText))
                headerMap[headerText] = cell.Address.ColumnNumber;
        }
        return headerMap;
    }

    private static void StyleHeaders(IXLWorksheet sheet, string[] headers)
    {
        for (var col = 0; col < headers.Length; col++)
        {
            var cell = sheet.Cell(1, col + 1);
            cell.Value = headers[col];
            cell.Style.Font.Bold = true;
            cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#E8EEF5");
        }
    }

    private static void WriteCourseHeaderInfo(IXLWorksheet refSheet, Course? selectedCourse)
    {
        refSheet.Cell(1, 1).Value = "THÔNG TIN KHÓA HỌC & DANH MỤC TRA CỨU";
        refSheet.Cell(1, 1).Style.Font.Bold = true;
        refSheet.Cell(2, 1).Value = "Mã khóa học:";
        refSheet.Cell(2, 2).Value = selectedCourse?.MaKH ?? "(Chưa chọn)";
        refSheet.Cell(3, 1).Value = "Tên khóa học:";
        refSheet.Cell(3, 2).Value = selectedCourse?.TenKH ?? string.Empty;
        if (selectedCourse?.NgayKG is DateTime kg && selectedCourse.NgayBG is DateTime bg)
        {
            refSheet.Cell(4, 1).Value = "Phạm vi hợp lệ:";
            refSheet.Cell(4, 2).Value = $"NgayBD > {kg:dd/MM/yyyy HH:mm:ss} và NgayKT < {CourseDateRules.GetExclusiveMaxEnd(bg):dd/MM/yyyy HH:mm:ss}";
        }
    }

    private static void WriteDateOrText(IXLCell cell, DateTime? value, string fallbackText)
    {
        if (value is DateTime dt)
        {
            cell.Value = dt;
            cell.Style.DateFormat.Format = ScheduleDateParser.DisplayFormat;
        }
        else
        {
            cell.Value = fallbackText;
        }
    }

    private static string GetText(IXLRow row, Dictionary<string, int> headers, string name) =>
        headers.TryGetValue(name, out var column) ? row.Cell(column).GetFormattedString().Trim() : string.Empty;

    private static void ReadDateIntoCell(
        IXLRow row,
        int column,
        Action<DateTime> onValid,
        Action<string, string> onInvalid,
        int rowNumber,
        string name)
    {
        var cell = row.Cell(column);
        if (cell.IsEmpty()) return;

        if (cell.DataType == XLDataType.DateTime)
        {
            onValid(cell.GetDateTime());
            return;
        }

        if (cell.DataType == XLDataType.Number && cell.TryGetValue<double>(out var serial) && serial > 0 && serial < 2958466)
        {
            try
            {
                onValid(DateTime.FromOADate(serial));
                return;
            }
            catch (ArgumentException) { }
        }

        var text = cell.GetFormattedString().Trim();
        if (string.IsNullOrWhiteSpace(text)) return;

        if (ScheduleDateParser.TryParse(text, out var parsed))
        {
            onValid(parsed);
            return;
        }

        onInvalid(text, $"Dòng {rowNumber}: giá trị {name} \"{text}\" không phải ngày giờ hợp lệ (dd/MM/yyyy HH:mm).");
    }
}
