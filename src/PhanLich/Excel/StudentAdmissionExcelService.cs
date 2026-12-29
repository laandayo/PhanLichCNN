using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using ClosedXML.Excel;
using PhanLich.Models;

namespace PhanLich.Excel;

public sealed class StudentAdmissionExcelService
{
    private readonly record struct ColumnMapping(
        int ColHoDem,
        int ColTen,
        int ColFullName,
        int ColGender,
        int ColDob,
        int ColIdCard,
        int ColMaSv,
        int ColAddress,
        int ColNgayCap,
        int ColPhone,
        int ColSoHoSo,
        int ColGplxNumber,
        int ColGplxIssueDate,
        int ColGplxClass,
        int ColCanBoTS);

    public IReadOnlyList<ExcelSheetInspection> InspectWorkbookSheets(string path)
    {
        EnsureSupportedExtension(path);
        var ext = Path.GetExtension(path);
        if (string.Equals(ext, ".csv", StringComparison.OrdinalIgnoreCase))
        {
            var lines = File.ReadAllLines(path, Encoding.UTF8);
            return [new ExcelSheetInspection("CSV", lines.Length, true, true, "File CSV danh sách hồ sơ học viên")];
        }

        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        return InspectWorkbookSheets(stream);
    }

    public IReadOnlyList<ExcelSheetInspection> InspectWorkbookSheets(Stream stream)
    {
        using var workbook = new XLWorkbook(stream);
        var list = new List<ExcelSheetInspection>();

        foreach (var sheet in workbook.Worksheets)
        {
            var lastRow = sheet.LastRowUsed()?.RowNumber() ?? 0;
            var lastCol = Math.Min(sheet.LastColumnUsed()?.ColumnNumber() ?? 0, 100);
            var visible = sheet.Visibility == XLWorksheetVisibility.Visible;

            if (lastRow < 2 || lastCol < 3)
            {
                list.Add(new ExcelSheetInspection(sheet.Name, lastRow, visible, false, "Sheet trống hoặc quá ít cột"));
                continue;
            }

            var headerInfo = FindHeaderRow(sheet, lastRow, lastCol);
            if (headerInfo is null)
            {
                list.Add(new ExcelSheetInspection(sheet.Name, lastRow, visible, false, "Không thấy tiêu đề Hồ sơ (Họ tên, Ngày sinh, CMND/CCCD)"));
                continue;
            }

            var map = TryMapColumns(headerInfo.Value.Headers, sheet, headerInfo.Value.HeaderRow, lastRow);
            if (map is not null)
            {
                var addrStatus = map.Value.ColAddress > 0 ? "có cột Hộ khẩu thường trú" : "chưa thấy cột Hộ khẩu";
                list.Add(new ExcelSheetInspection(sheet.Name, lastRow, visible, true, $"Bảng hồ sơ hợp lệ ({addrStatus})"));
            }
            else
            {
                list.Add(new ExcelSheetInspection(sheet.Name, lastRow, visible, false, "Thiếu cột Họ tên hoặc CMND/CCCD"));
            }
        }

        return list;
    }

    public IReadOnlyList<ExcelStudentAdmissionRawRow> ReadProfilesFile(
        string path,
        IReadOnlyCollection<string>? selectedSheetNames = null)
    {
        EnsureSupportedExtension(path);
        var ext = Path.GetExtension(path);
        if (string.Equals(ext, ".csv", StringComparison.OrdinalIgnoreCase))
        {
            using var reader = new StreamReader(path, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            return ReadProfilesCsv(reader, Path.GetFileNameWithoutExtension(path));
        }

        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        return ReadProfilesWorkbook(stream, selectedSheetNames);
    }

    public IReadOnlyList<ExcelStudentAdmissionRawRow> ReadProfilesWorkbook(
        Stream stream,
        IReadOnlyCollection<string>? selectedSheetNames = null)
    {
        using var workbook = new XLWorkbook(stream);
        var results = new List<ExcelStudentAdmissionRawRow>();
        var filterSet = selectedSheetNames is { Count: > 0 }
            ? new HashSet<string>(selectedSheetNames, StringComparer.OrdinalIgnoreCase)
            : null;

        foreach (var sheet in workbook.Worksheets)
        {
            if (filterSet is not null && !filterSet.Contains(sheet.Name)) continue;
            if (filterSet is null && sheet.Visibility != XLWorksheetVisibility.Visible) continue;

            var lastRow = sheet.LastRowUsed()?.RowNumber() ?? 0;
            var lastCol = Math.Min(sheet.LastColumnUsed()?.ColumnNumber() ?? 0, 100);
            if (lastRow < 2 || lastCol < 3) continue;

            var headerInfo = FindHeaderRow(sheet, lastRow, lastCol);
            if (headerInfo is null) continue;

            var (headerRow, headers) = headerInfo.Value;
            var cols = TryMapColumns(headers, sheet, headerRow, lastRow);
            if (cols is null) continue;

            var c = cols.Value;

            for (var r = headerRow + 1; r <= lastRow; r++)
            {
                var fullName = c.ColHoDem > 0 && c.ColTen > 0
                    ? $"{GetCleanText(sheet.Cell(r, c.ColHoDem))} {GetCleanText(sheet.Cell(r, c.ColTen))}".Trim()
                    : GetCleanText(sheet.Cell(r, c.ColFullName));

                fullName = Regex.Replace(fullName, @"\s+", " ").Trim();
                if (string.IsNullOrWhiteSpace(fullName) || IsBannerOrSummaryRow(fullName))
                    continue;

                var cccd = c.ColIdCard > 0 ? ReadIdCardCell(sheet.Cell(r, c.ColIdCard)) : string.Empty;
                if (string.IsNullOrWhiteSpace(cccd) && c.ColMaSv > 0)
                {
                    var maSv = GetCleanText(sheet.Cell(r, c.ColMaSv));
                    var baseMaSv = maSv.Split('-')[0].Trim();
                    if (baseMaSv.Length is >= 9 and <= 12 && baseMaSv.All(char.IsDigit))
                        cccd = StudentIdentityNormalizer.NormalizeIdCard(baseMaSv);
                }

                var (dob, dobRaw) = c.ColDob > 0
                    ? ReadDateCell(sheet.Cell(r, c.ColDob))
                    : (null, string.Empty);

                if (string.IsNullOrWhiteSpace(cccd) && dob is null && string.IsNullOrWhiteSpace(dobRaw))
                    continue;

                var genderRaw = c.ColGender > 0 ? GetCleanText(sheet.Cell(r, c.ColGender)) : string.Empty;
                var address = c.ColAddress > 0 ? GetCleanText(sheet.Cell(r, c.ColAddress)) : string.Empty;
                var (ngayCap, ngayCapRaw) = c.ColNgayCap > 0
                    ? ReadDateCell(sheet.Cell(r, c.ColNgayCap))
                    : (null, string.Empty);
                var phone = c.ColPhone > 0
                    ? StudentIdentityNormalizer.CleanPhoneNumber(GetCleanText(sheet.Cell(r, c.ColPhone)))
                    : string.Empty;
                var soHoSo = c.ColSoHoSo > 0 ? GetCleanText(sheet.Cell(r, c.ColSoHoSo)) : string.Empty;
                var gplxSo = c.ColGplxNumber > 0 ? ReadGplxNumberCell(sheet.Cell(r, c.ColGplxNumber)) : string.Empty;
                var (gplxNgayCap, gplxNgayCapRaw) = c.ColGplxIssueDate > 0
                    ? ReadDateCell(sheet.Cell(r, c.ColGplxIssueDate))
                    : (null, string.Empty);
                var gplxHangRaw = c.ColGplxClass > 0 ? GetCleanText(sheet.Cell(r, c.ColGplxClass)) : string.Empty;
                var canBoTuyenSinh = c.ColCanBoTS > 0 ? GetCleanText(sheet.Cell(r, c.ColCanBoTS)) : string.Empty;

                results.Add(new ExcelStudentAdmissionRawRow(
                    SheetName: sheet.Name,
                    RowNumber: r,
                    HoVaTen: fullName,
                    GioiTinhRaw: genderRaw,
                    NgaySinh: dob,
                    NgaySinhRaw: dobRaw,
                    SoCCCD: cccd,
                    HoKhauThuongTru: address,
                    NgayCap: ngayCap,
                    NgayCapRaw: ngayCapRaw,
                    SoDienThoai: phone,
                    SoHoSoRaw: soHoSo,
                    GplxSo: gplxSo,
                    GplxNgayCap: gplxNgayCap,
                    GplxNgayCapRaw: gplxNgayCapRaw,
                    GplxHangRaw: gplxHangRaw,
                    CanBoTuyenSinh: canBoTuyenSinh));
            }
        }

        if (results.Count == 0)
        {
            var sheetHint = filterSet is not null ? $" trên sheet '{string.Join(", ", filterSet)}'" : string.Empty;
            throw new InvalidDataException(
                $"Không tìm thấy dòng hồ sơ học viên hợp lệ nào{sheetHint} (cần có cột 'Họ đệm' + 'Tên' hoặc 'Họ và tên', kèm 'Ngày sinh', 'CMND/CCCD', 'Hộ khẩu thường trú').");
        }

        return results;
    }

    public IReadOnlyList<ExcelStudentAdmissionRawRow> ReadProfilesCsv(TextReader reader, string sourceLabel = "CSV")
    {
        var allRows = ParseCsvRows(reader);
        if (allRows.Count < 2)
            throw new InvalidDataException("File CSV trống hoặc không đủ dòng dữ liệu.");

        var headerRowIdx = -1;
        Dictionary<int, string>? headers = null;
        var maxScan = Math.Min(allRows.Count, 30);

        for (var r = 0; r < maxScan; r++)
        {
            var candidate = new Dictionary<int, string>();
            var row = allRows[r];
            for (var c = 0; c < row.Length; c++)
                candidate[c + 1] = StudentExamExcelService.NormalizeHeaderKey(row[c]);

            if (TryMapColumns(candidate, null, 0, 0) is not null)
            {
                headerRowIdx = r;
                headers = candidate;
                break;
            }
        }

        if (headerRowIdx < 0 || headers is null)
        {
            throw new InvalidDataException(
                "Không nhận diện được dòng tiêu đề trong file CSV (cần có cột 'Họ đệm' + 'Tên' hoặc 'Họ và tên', kèm 'Ngày sinh' và 'CMND/CCCD').");
        }

        var cols = TryMapColumns(headers, null, 0, 0)!.Value;
        var results = new List<ExcelStudentAdmissionRawRow>();

        string CellAt(string[] arr, int oneBasedCol) =>
            oneBasedCol > 0 && oneBasedCol <= arr.Length
                ? Regex.Replace(arr[oneBasedCol - 1].Replace('\u00A0', ' ').Trim().TrimStart('\''), @"\s+", " ")
                : string.Empty;

        for (var r = headerRowIdx + 1; r < allRows.Count; r++)
        {
            var row = allRows[r];
            var fullName = cols.ColHoDem > 0 && cols.ColTen > 0
                ? $"{CellAt(row, cols.ColHoDem)} {CellAt(row, cols.ColTen)}".Trim()
                : CellAt(row, cols.ColFullName);

            fullName = Regex.Replace(fullName, @"\s+", " ").Trim();
            if (string.IsNullOrWhiteSpace(fullName) || IsBannerOrSummaryRow(fullName))
                continue;

            var cccd = StudentIdentityNormalizer.NormalizeIdCard(CellAt(row, cols.ColIdCard));
            if (string.IsNullOrWhiteSpace(cccd) && cols.ColMaSv > 0)
            {
                var baseMaSv = CellAt(row, cols.ColMaSv).Split('-')[0].Trim();
                if (baseMaSv.Length is >= 9 and <= 12 && baseMaSv.All(char.IsDigit))
                    cccd = StudentIdentityNormalizer.NormalizeIdCard(baseMaSv);
            }

            var dobRaw = CellAt(row, cols.ColDob);
            DateTime? dob = StudentIdentityNormalizer.TryParseDate(dobRaw, out var parsedDob) ? parsedDob : null;

            if (string.IsNullOrWhiteSpace(cccd) && dob is null && string.IsNullOrWhiteSpace(dobRaw))
                continue;

            var ngayCapRaw = CellAt(row, cols.ColNgayCap);
            DateTime? ngayCap = StudentIdentityNormalizer.TryParseDate(ngayCapRaw, out var parsedCap) ? parsedCap : null;

            var gplxSo = Regex.Replace(CellAt(row, cols.ColGplxNumber), @"\s+", string.Empty).ToUpperInvariant();
            var gplxNgayCapRaw = CellAt(row, cols.ColGplxIssueDate);
            DateTime? gplxNgayCap = StudentIdentityNormalizer.TryParseDate(gplxNgayCapRaw, out var parsedGplxCap) ? parsedGplxCap : null;
            var gplxHangRaw = CellAt(row, cols.ColGplxClass);

            results.Add(new ExcelStudentAdmissionRawRow(
                SheetName: sourceLabel,
                RowNumber: r + 1,
                HoVaTen: fullName,
                GioiTinhRaw: CellAt(row, cols.ColGender),
                NgaySinh: dob,
                NgaySinhRaw: dob is not null ? dob.Value.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) : dobRaw,
                SoCCCD: cccd,
                HoKhauThuongTru: CellAt(row, cols.ColAddress),
                NgayCap: ngayCap,
                NgayCapRaw: ngayCap is not null ? ngayCap.Value.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) : ngayCapRaw,
                SoDienThoai: StudentIdentityNormalizer.CleanPhoneNumber(CellAt(row, cols.ColPhone)),
                SoHoSoRaw: CellAt(row, cols.ColSoHoSo),
                GplxSo: gplxSo,
                GplxNgayCap: gplxNgayCap,
                GplxNgayCapRaw: gplxNgayCap is not null ? gplxNgayCap.Value.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) : gplxNgayCapRaw,
                GplxHangRaw: gplxHangRaw,
                CanBoTuyenSinh: CellAt(row, cols.ColCanBoTS)));
        }

        if (results.Count == 0)
            throw new InvalidDataException("File CSV không có dòng hồ sơ học viên hợp lệ nào dưới dòng tiêu đề.");

        return results;
    }

    private static (int HeaderRow, Dictionary<int, string> Headers)? FindHeaderRow(IXLWorksheet sheet, int lastRow, int lastCol)
    {
        var maxScan = Math.Min(lastRow, 30);
        for (var r = 1; r <= maxScan; r++)
        {
            var dict = new Dictionary<int, string>();
            for (var c = 1; c <= lastCol; c++)
            {
                var cell = sheet.Cell(r, c);
                var merged = cell.MergedRange();
                // Ignore horizontal banner merges (like "HỒ SƠ SINH VIÊN | THÔNG TIN SINH VIÊN") so they don't pollute column headers
                if (merged is not null && merged.ColumnCount() > 1 && merged.FirstCell().Address.RowNumber == r)
                {
                    dict[c] = string.Empty;
                    continue;
                }

                var effective = merged?.FirstCell() ?? cell;
                dict[c] = StudentExamExcelService.NormalizeHeaderKey(GetCleanText(effective));
            }

            if (TryMapColumns(dict, sheet, r, lastRow) is not null)
                return (r, dict);
        }

        return null;
    }

    private static ColumnMapping? TryMapColumns(
        Dictionary<int, string> headers,
        IXLWorksheet? sheet,
        int headerRow,
        int lastRow)
    {
        var used = new HashSet<int>();

        int Claim(Func<string, bool> predicate)
        {
            foreach (var kv in headers.OrderBy(k => k.Key))
            {
                if (used.Contains(kv.Key) || string.IsNullOrWhiteSpace(kv.Value)) continue;
                if (predicate(kv.Value))
                {
                    used.Add(kv.Key);
                    return kv.Key;
                }
            }
            return 0;
        }

        var colHoDem = Claim(h => h is "ho dem" or "ho va ten dem" or "ho lot" or "ho ten dem");
        var colTen = colHoDem > 0
            ? Claim(h => h is "ten" or "ten goi" or "ten hoc vien" or "ten sinh vien")
            : 0;

        var colFullName = (colHoDem > 0 && colTen > 0)
            ? 0
            : Claim(h => h is "ho va ten" or "ho ten" or "ten hoc vien" or "ten sinh vien" or "ho ten hoc vien" or "ten nguoi hoc" ||
                         h.Contains("ho va ten"));

        if (colFullName == 0 && (colHoDem == 0 || colTen == 0))
            return null;

        var colGender = Claim(h => h is "gioi tinh" or "phai" or "gt" || h.Contains("gioi tinh"));

        var colDob = Claim(h =>
            h is "ngay sinh" or "ngay thang nam sinh" or "nam sinh" or "ns" ||
            h.Contains("ngay sinh"));

        var colIdCard = Claim(h =>
            (h is "cmnd" or "cccd" or "so cmnd" or "so cccd" or "so cmt" or "cmt" or
                  "cmnd cccd" or "cccd cmnd" or "cccd hc" or "so cmnd hc" or "so cccd hc" or "so dinh danh") ||
            ((h.Contains("cmnd") || h.Contains("cccd") || h.Contains("can cuoc") || h.Contains("dinh danh")) &&
             !h.Contains("ngay cap") && !h.Contains("noi cap") && !h.Contains("cu") && !h.Contains("ban sao")));

        var colMaSv = Claim(h => h is "ma sinh vien" or "ma sv" or "mssv" or "ma hoc vien" or "ma hv" or "ma dk" or "ma dang ky");

        if (colIdCard == 0 && colDob == 0 && colMaSv == 0)
            return null;

        // Priority 1: Explicit permanent/residence address columns (avoids bare "hktt" document-checkbox column!)
        var colAddress = Claim(h =>
            h is "ho khau thuong tru" or "noi thuong tru" or "dia chi thuong tru" or
                 "noi cu tru" or "dia chi dvhc 2 cap" or "noi dang ky khai sinh" or "noi dk khai sinh" ||
            h.Contains("ho khau thuong tru") || h.Contains("noi thuong tru") ||
            h.Contains("dia chi thuong tru") || h.Contains("noi cu tru") || h.Contains("dvhc"));

        if (colAddress == 0)
        {
            colAddress = Claim(h =>
                h is "dia chi" or "dia chi lien lac" or "cho o hien nay" or "que quan" ||
                (h.Contains("ho khau") && h != "hktt"));
        }

        // Only accept "hktt" if no other address column exists AND sample cells look like text addresses (contain letters/commas)
        if (colAddress == 0)
        {
            var candidateHktt = headers.OrderBy(k => k.Key)
                .FirstOrDefault(kv => !used.Contains(kv.Key) && kv.Value == "hktt").Key;
            if (candidateHktt > 0 && (sheet is null || ColumnLooksLikeAddress(sheet, candidateHktt, headerRow, lastRow)))
            {
                used.Add(candidateHktt);
                colAddress = candidateHktt;
            }
        }

        var colNgayCap = Claim(h =>
            h is "ngay cap" or "ngay cap cccd" or "ngay cap cmnd" ||
            (h.Contains("ngay cap") && !h.Contains("gplx")));

        var colPhone = Claim(h =>
            (h is "so dien thoai" or "sdt" or "dien thoai" or "di dong" or "so dt") &&
            !h.Contains("me") && !h.Contains("cha") && !h.Contains("phu huynh"));

        var colSoHoSo = Claim(h => h is "so ho so" or "ma ho so" or "shs");

        // Existing GPLX columns (e.g. BA: Số GPLX, BB: Ngày cấp GPLX, BC: Nơi cấp GPLX [IGNORED], BD: Hạng)
        var colGplxNumber = Claim(h =>
            h is "so gplx" or "so giay phep lai xe" or "gplx" ||
            ((h.Contains("so gplx") || h.Contains("so giay phep")) &&
             !h.Contains("ngay cap") && !h.Contains("noi cap") && !h.Contains("hang")));

        var colGplxIssueDate = Claim(h =>
            h is "ngay cap gplx" or "ngay cap giay phep" ||
            (h.Contains("ngay cap") && (h.Contains("gplx") || h.Contains("giay phep"))));

        var colGplxClass = Claim(h =>
            h is "hang gplx" or "hang bang" or "hang da co" or "hang gplx da co");

        if (colGplxClass == 0 && (colGplxNumber > 0 || colGplxIssueDate > 0))
        {
            var anchorCol = Math.Max(colGplxNumber, colGplxIssueDate);
            var rightMatch = headers.OrderBy(k => k.Key)
                .FirstOrDefault(kv => !used.Contains(kv.Key) && kv.Key > anchorCol && kv.Value == "hang").Key;
            if (rightMatch > 0)
            {
                used.Add(rightMatch);
                colGplxClass = rightMatch;
            }
            else
            {
                colGplxClass = Claim(h => h == "hang");
            }
        }

        var colCanBoTS = Claim(h =>
            h is "can bo tuyen sinh" or "can bo ts" or "cbts" or "cb tuyen sinh" or
                 "nguoi tuyen sinh" or "nguoi gioi thieu" or "nguoi nhan ho so" or "nguoi nhan hs" ||
            h.Contains("can bo tuyen sinh") || h.Contains("can bo ts") || h.Contains("tuyen sinh"));

        return new ColumnMapping(
            colHoDem, colTen, colFullName, colGender, colDob,
            colIdCard, colMaSv, colAddress, colNgayCap, colPhone, colSoHoSo,
            colGplxNumber, colGplxIssueDate, colGplxClass, colCanBoTS);
    }

    private static bool ColumnLooksLikeAddress(IXLWorksheet sheet, int col, int headerRow, int lastRow)
    {
        var maxCheck = Math.Min(lastRow, headerRow + 10);
        for (var r = headerRow + 1; r <= maxCheck; r++)
        {
            var txt = GetCleanText(sheet.Cell(r, col));
            if (txt.Length >= 6 && txt.Contains(','))
                return true;
        }
        return false;
    }

    private static string GetCleanText(IXLCell cell)
    {
        if (cell.IsEmpty()) return string.Empty;
        var raw = cell.DataType == XLDataType.Text ? cell.GetString() : cell.GetFormattedString();
        return Regex.Replace(raw.Replace('\u00A0', ' ').Trim().TrimStart('\''), @"\s+", " ");
    }

    private static string ReadIdCardCell(IXLCell cell)
    {
        if (cell.IsEmpty()) return string.Empty;
        if (cell.DataType == XLDataType.Number && cell.TryGetValue<double>(out var num) && num > 0)
        {
            var asLong = (long)Math.Round(num);
            if (Math.Abs(num - asLong) < 1e-3)
                return StudentIdentityNormalizer.NormalizeIdCard(asLong.ToString(CultureInfo.InvariantCulture));
        }

        return StudentIdentityNormalizer.NormalizeIdCard(GetCleanText(cell));
    }

    private static string ReadGplxNumberCell(IXLCell cell)
    {
        if (cell.IsEmpty()) return string.Empty;
        if (cell.DataType == XLDataType.Number && cell.TryGetValue<double>(out var num) && num > 0)
        {
            var asLong = (long)Math.Round(num);
            if (Math.Abs(num - asLong) < 1e-3)
                return asLong.ToString(CultureInfo.InvariantCulture);
        }

        return Regex.Replace(GetCleanText(cell), @"\s+", string.Empty).ToUpperInvariant();
    }

    private static (DateTime? Date, string Raw) ReadDateCell(IXLCell cell)
    {
        if (cell.IsEmpty()) return (null, string.Empty);
        if (cell.DataType == XLDataType.DateTime)
        {
            var dt = cell.GetDateTime().Date;
            return (dt, dt.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture));
        }
        if (cell.DataType == XLDataType.Number && cell.TryGetValue<double>(out var num) && num is > 2500 and < 2958466)
        {
            var dt = DateTime.FromOADate(num).Date;
            return (dt, dt.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture));
        }

        var raw = GetCleanText(cell);
        if (StudentIdentityNormalizer.TryParseDate(raw, out var parsed))
            return (parsed, parsed.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture));

        return (null, raw);
    }

    private static bool IsBannerOrSummaryRow(string text)
    {
        var norm = StudentExamExcelService.NormalizeHeaderKey(text);
        return norm.StartsWith("ho so sinh vien", StringComparison.Ordinal) ||
               norm.StartsWith("thong tin sinh vien", StringComparison.Ordinal) ||
               norm.StartsWith("danh sach", StringComparison.Ordinal) ||
               norm.StartsWith("tong cong", StringComparison.Ordinal) ||
               norm.StartsWith("tong so", StringComparison.Ordinal) ||
               norm is "ho va ten" or "ho dem ten" or "chon" or "stt";
    }

    private static List<string[]> ParseCsvRows(TextReader reader)
    {
        var rows = new List<string[]>();
        var currentRow = new List<string>();
        var field = new StringBuilder();
        var inQuotes = false;

        int chInt;
        while ((chInt = reader.Read()) != -1)
        {
            var ch = (char)chInt;
            if (inQuotes)
            {
                if (ch == '"')
                {
                    if (reader.Peek() == '"')
                    {
                        reader.Read();
                        field.Append('"');
                    }
                    else
                    {
                        inQuotes = false;
                    }
                }
                else
                {
                    field.Append(ch);
                }
            }
            else
            {
                if (ch == '"')
                {
                    inQuotes = true;
                }
                else if (ch == ',')
                {
                    currentRow.Add(field.ToString());
                    field.Clear();
                }
                else if (ch == '\r')
                {
                    if (reader.Peek() == '\n') reader.Read();
                    currentRow.Add(field.ToString());
                    field.Clear();
                    if (currentRow.Any(s => !string.IsNullOrWhiteSpace(s)))
                        rows.Add(currentRow.ToArray());
                    currentRow.Clear();
                }
                else if (ch == '\n')
                {
                    currentRow.Add(field.ToString());
                    field.Clear();
                    if (currentRow.Any(s => !string.IsNullOrWhiteSpace(s)))
                        rows.Add(currentRow.ToArray());
                    currentRow.Clear();
                }
                else
                {
                    field.Append(ch);
                }
            }
        }

        if (field.Length > 0 || currentRow.Count > 0)
        {
            currentRow.Add(field.ToString());
            if (currentRow.Any(s => !string.IsNullOrWhiteSpace(s)))
                rows.Add(currentRow.ToArray());
        }

        return rows;
    }

    private static void EnsureSupportedExtension(string path)
    {
        var ext = Path.GetExtension(path);
        if (string.Equals(ext, ".xls", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException(
                $"File '{Path.GetFileName(path)}' đang ở định dạng .xls cũ (Excel 97-2003). Hãy mở file trong Excel và chọn Save As -> Excel Workbook (*.xlsx) hoặc CSV UTF-8 rồi nạp lại.");
        }
    }
}
