using System.Globalization;
using ClosedXML.Excel;
using PhanLich.Models;

namespace PhanLich.Excel;

public sealed record ExcelImportResult(IReadOnlyList<ScheduleImportRow> Rows, bool CourseIdColumnMissing, int FilledCourseIds);

public sealed class ExcelImportService
{
    private static readonly string[] RequiredHeaders = ["MaGV", "BienSoXe", "NgayBD", "NgayKT", "DiaDiem"];

    public ExcelImportResult Read(string path, string? selectedCourseId, bool fillMissingCourseIds)
    {
        using var workbook = new XLWorkbook(path);
        var sheet = workbook.Worksheets.FirstOrDefault() ?? throw new InvalidDataException("File Excel không có worksheet.");
        var headerRow = sheet.FirstRowUsed() ?? throw new InvalidDataException("Worksheet không có dữ liệu.");
        var headerMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var cell in headerRow.CellsUsed())
            headerMap[cell.GetString().Trim()] = cell.Address.ColumnNumber;
        var missing = RequiredHeaders.Where(h => !headerMap.ContainsKey(h)).ToList();
        var hasCourseColumn = headerMap.ContainsKey("MaKH");
        if (missing.Count > 0) throw new InvalidDataException($"Thiếu cột bắt buộc: {string.Join(", ", missing)}.");
        if (!hasCourseColumn && !fillMissingCourseIds) throw new InvalidDataException("Thiếu cột MaKH. Chọn khóa học và xác nhận tự điền mã khóa để tiếp tục.");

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
            row.NgayBD = ReadDate(excelRow, headerMap["NgayBD"], row, "NgayBD");
            row.NgayKT = ReadDate(excelRow, headerMap["NgayKT"], row, "NgayKT");
            rows.Add(row);
        }
        if (rows.Count == 0) throw new InvalidDataException("File Excel không có dòng lịch nào.");
        return new ExcelImportResult(rows, !hasCourseColumn, filled);
    }

    private static string GetText(IXLRow row, Dictionary<string, int> headers, string name) =>
        headers.TryGetValue(name, out var column) ? row.Cell(column).GetFormattedString().Trim() : string.Empty;

    private static DateTime? ReadDate(IXLRow row, int column, ScheduleImportRow importRow, string name)
    {
        var cell = row.Cell(column);
        if (cell.IsEmpty()) return null;
        if (cell.DataType == XLDataType.DateTime) return cell.GetDateTime();
        if (cell.TryGetValue<double>(out var serial) && serial > 0 && serial < 2958466)
        {
            try { return DateTime.FromOADate(serial); }
            catch (ArgumentException) { }
        }
        var text = cell.GetFormattedString().Trim();
        var cultures = new[] { CultureInfo.CurrentCulture, CultureInfo.GetCultureInfo("vi-VN"), CultureInfo.GetCultureInfo("en-US") };
        foreach (var culture in cultures)
            if (DateTime.TryParse(text, culture, DateTimeStyles.AllowWhiteSpaces, out var parsed)) return parsed;
        importRow.AddImportError($"Dòng {importRow.RowNumber}: giá trị {name} không phải ngày giờ hợp lệ.");
        return null;
    }
}
