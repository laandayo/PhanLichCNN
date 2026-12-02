using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using ClosedXML.Excel;
using PhanLich.Models;

namespace PhanLich.Excel;

public sealed class TuitionExcelService
{
    public IReadOnlyList<ExcelSheetInspection> InspectWorkbookSheets(string path)
    {
        EnsureSupportedExtension(path);
        var ext = Path.GetExtension(path);
        if (string.Equals(ext, ".csv", StringComparison.OrdinalIgnoreCase))
        {
            var lines = File.ReadAllLines(path, Encoding.UTF8);
            return [new ExcelSheetInspection("CSV", lines.Length, true, true, "File CSV danh sách nộp học phí")];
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
            var lastCol = Math.Min(sheet.LastColumnUsed()?.ColumnNumber() ?? 0, 80);
            var visible = sheet.Visibility == XLWorksheetVisibility.Visible;

            if (lastRow < 2 || lastCol < 3)
            {
                list.Add(new ExcelSheetInspection(sheet.Name, lastRow, visible, false, "Sheet trống hoặc quá ít cột"));
                continue;
            }

            var headerInfo = FindHeaderRow(sheet, lastRow, lastCol);
            if (headerInfo is null)
            {
                list.Add(new ExcelSheetInspection(sheet.Name, lastRow, visible, false, "Không thấy dòng tiêu đề học viên / nộp tiền"));
                continue;
            }

            var map = TryMapColumns(headerInfo.Value.Headers);
            if (map is not null)
            {
                var hasLop = map.Value.ColLopHoc > 0 ? "có cột Lớp học" : "không có cột Lớp";
                list.Add(new ExcelSheetInspection(sheet.Name, lastRow, visible, true, $"Bảng danh sách nộp tiền hợp lệ ({hasLop})"));
            }
            else
            {
                list.Add(new ExcelSheetInspection(sheet.Name, lastRow, visible, false, "Thiếu cột Họ tên hoặc CMND/Ngày sinh"));
            }
        }

        return list;
    }

    public IReadOnlyList<TuitionPaidExcelRow> ReadPaidStudentsFile(string path, IReadOnlyCollection<string>? selectedSheetNames = null)
    {
        EnsureSupportedExtension(path);
        var ext = Path.GetExtension(path);
        if (string.Equals(ext, ".csv", StringComparison.OrdinalIgnoreCase))
        {
            using var reader = new StreamReader(path, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            return ReadPaidStudentsCsv(reader, Path.GetFileNameWithoutExtension(path));
        }

        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        return ReadPaidStudentsWorkbook(stream, selectedSheetNames);
    }

    public IReadOnlyList<TuitionPaidExcelRow> ReadPaidStudentsWorkbook(Stream stream, IReadOnlyCollection<string>? selectedSheetNames = null)
    {
        using var workbook = new XLWorkbook(stream);
        var results = new List<TuitionPaidExcelRow>();
        var filterSet = selectedSheetNames is { Count: > 0 }
            ? new HashSet<string>(selectedSheetNames, StringComparer.OrdinalIgnoreCase)
            : null;

        foreach (var sheet in workbook.Worksheets)
        {
            if (filterSet is not null && !filterSet.Contains(sheet.Name)) continue;
            if (filterSet is null && sheet.Visibility != XLWorksheetVisibility.Visible) continue;

            var lastRow = sheet.LastRowUsed()?.RowNumber() ?? 0;
            var lastCol = Math.Min(sheet.LastColumnUsed()?.ColumnNumber() ?? 0, 80);
            if (lastRow < 2 || lastCol < 3) continue;

            var headerInfo = FindHeaderRow(sheet, lastRow, lastCol);
            if (headerInfo is null) continue;

            var (headerRow, headers) = headerInfo.Value;
            var cols = TryMapColumns(headers);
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

                var maSv = c.ColMaSv > 0 ? GetCleanText(sheet.Cell(r, c.ColMaSv)) : string.Empty;
                var cccd = c.ColIdCard > 0 ? GetCleanText(sheet.Cell(r, c.ColIdCard)) : string.Empty;
                if (string.IsNullOrWhiteSpace(cccd) && !string.IsNullOrWhiteSpace(maSv))
                {
                    var baseMaSv = maSv.Split('-')[0].Trim();
                    if (baseMaSv.Length is >= 9 and <= 12 && baseMaSv.All(char.IsDigit))
                        cccd = baseMaSv;
                }

                var (dob, dobRaw, birthYear) = c.ColDob > 0
                    ? ReadDateOrYearCell(sheet.Cell(r, c.ColDob))
                    : (null, string.Empty, null);

                if (string.IsNullOrWhiteSpace(cccd) && birthYear is null && string.IsNullOrWhiteSpace(maSv))
                    continue;

                var lopRaw = c.ColLopHoc > 0 ? GetCleanText(sheet.Cell(r, c.ColLopHoc)) : string.Empty;
                var shortClass = TuitionClassCodeParser.ExtractShortClassCode(lopRaw);
                var phone = c.ColPhone > 0 ? StudentIdentityNormalizer.CleanPhoneNumber(GetCleanText(sheet.Cell(r, c.ColPhone))) : string.Empty;
                var address = c.ColAddress > 0 ? GetCleanText(sheet.Cell(r, c.ColAddress)) : string.Empty;
                var cbts = c.ColCanBoTS > 0 ? GetCleanText(sheet.Cell(r, c.ColCanBoTS)) : string.Empty;
                var ghiChu = c.ColGhiChu > 0 ? GetCleanText(sheet.Cell(r, c.ColGhiChu)) : string.Empty;
                var hocPhi = c.ColHocPhi > 0 ? GetCleanText(sheet.Cell(r, c.ColHocPhi)) : string.Empty;

                results.Add(new TuitionPaidExcelRow(
                    SheetName: sheet.Name,
                    RowNumber: r,
                    MaSV: maSv,
                    HoVaTen: fullName,
                    NgaySinh: dob,
                    NgaySinhRaw: dobRaw,
                    NamSinh: birthYear,
                    SoCCCD: StudentIdentityNormalizer.NormalizeIdCard(cccd),
                    LopHocRaw: lopRaw,
                    ShortClassCode: shortClass,
                    SoDienThoai: phone,
                    HoKhauThuongTru: address,
                    CanBoTuyenSinh: cbts,
                    GhiChuFileNopTien: ghiChu,
                    HocPhiDot1: hocPhi));
            }
        }

        if (results.Count == 0)
        {
            var sheetHint = filterSet is not null ? $" trên sheet '{string.Join(", ", filterSet)}'" : string.Empty;
            throw new InvalidDataException(
                $"Không tìm thấy danh sách học viên nộp tiền hợp lệ{sheetHint} (cần có cột 'Họ đệm' + 'Tên' hoặc 'Họ và tên', kèm 'CMND/CCCD' hoặc 'Ngày sinh').");
        }

        return results;
    }

    public IReadOnlyList<TuitionPaidExcelRow> ReadPaidStudentsCsv(TextReader reader, string sourceLabel = "CSV")
    {
        var allRows = ParseCsvRows(reader);
        if (allRows.Count < 2)
            throw new InvalidDataException("File CSV trống hoặc không đủ dòng dữ liệu.");

        var headerRowIdx = -1;
        Dictionary<int, string>? headers = null;
        var maxScan = Math.Min(allRows.Count, 25);

        for (var r = 0; r < maxScan; r++)
        {
            var candidate = new Dictionary<int, string>();
            var row = allRows[r];
            for (var c = 0; c < row.Length; c++)
                candidate[c + 1] = StudentExamExcelService.NormalizeHeaderKey(row[c]);

            if (TryMapColumns(candidate) is not null)
            {
                headerRowIdx = r;
                headers = candidate;
                break;
            }
        }

        if (headerRowIdx < 0 || headers is null)
        {
            throw new InvalidDataException(
                "Không nhận diện được dòng tiêu đề trong file CSV (cần có cột 'Họ đệm' + 'Tên' hoặc 'Họ và tên', kèm 'CMND/CCCD' và 'Ngày sinh').");
        }

        var cols = TryMapColumns(headers)!.Value;
        var results = new List<TuitionPaidExcelRow>();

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

            var maSv = CellAt(row, cols.ColMaSv);
            var cccd = CellAt(row, cols.ColIdCard);
            if (string.IsNullOrWhiteSpace(cccd) && !string.IsNullOrWhiteSpace(maSv))
            {
                var baseMaSv = maSv.Split('-')[0].Trim();
                if (baseMaSv.Length is >= 9 and <= 12 && baseMaSv.All(char.IsDigit))
                    cccd = baseMaSv;
            }

            var dobRaw = CellAt(row, cols.ColDob);
            DateTime? dob = StudentIdentityNormalizer.TryParseDate(dobRaw, out var parsedDt) ? parsedDt : null;
            int? birthYear = StudentIdentityNormalizer.TryExtractBirthYear(dobRaw, dob, out var yr) ? yr : null;

            if (string.IsNullOrWhiteSpace(cccd) && birthYear is null && string.IsNullOrWhiteSpace(maSv))
                continue;

            var lopRaw = CellAt(row, cols.ColLopHoc);
            results.Add(new TuitionPaidExcelRow(
                SheetName: sourceLabel,
                RowNumber: r + 1,
                MaSV: maSv,
                HoVaTen: fullName,
                NgaySinh: dob,
                NgaySinhRaw: dob is not null ? dob.Value.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) : dobRaw,
                NamSinh: birthYear,
                SoCCCD: StudentIdentityNormalizer.NormalizeIdCard(cccd),
                LopHocRaw: lopRaw,
                ShortClassCode: TuitionClassCodeParser.ExtractShortClassCode(lopRaw),
                SoDienThoai: StudentIdentityNormalizer.CleanPhoneNumber(CellAt(row, cols.ColPhone)),
                HoKhauThuongTru: CellAt(row, cols.ColAddress),
                CanBoTuyenSinh: CellAt(row, cols.ColCanBoTS),
                GhiChuFileNopTien: CellAt(row, cols.ColGhiChu),
                HocPhiDot1: CellAt(row, cols.ColHocPhi)));
        }

        if (results.Count == 0)
            throw new InvalidDataException("File CSV không có dòng học viên hợp lệ nào dưới dòng tiêu đề.");

        return results;
    }

    /// <summary>
    /// Exports the standard student class workbook matching File 2 / Ảnh 4:
    /// [STT] | Họ và tên | Ngày sinh | Giới tính | Số CMND/ HC | Địa chỉ thường trú | SĐT | Ghi Chú | Mã đăng ký
    /// </summary>
    public void ExportStandardClassWorkbook(
        string path,
        IReadOnlyList<TuitionReconciliationPreviewRow> rowsToExport,
        bool includeSttColumn = true,
        bool includeReconciliationDetailSheet = false,
        IReadOnlyList<TuitionReconciliationPreviewRow>? allCourseRows = null)
    {
        using var wb = new XLWorkbook();
        WriteStandardClassSheet(wb, "DanhSachHocVien", rowsToExport, includeSttColumn);

        if (includeReconciliationDetailSheet && allCourseRows is { Count: > 0 })
        {
            WriteReconciliationDetailSheet(wb, allCourseRows);
        }

        wb.SaveAs(path);
    }

    public static void WriteStandardClassSheet(
        XLWorkbook wb,
        string sheetName,
        IReadOnlyList<TuitionReconciliationPreviewRow> rowsToExport,
        bool includeSttColumn = true)
    {
        var ws = wb.Worksheets.Add(sheetName);
        string[] headers = includeSttColumn
            ? ["STT", "Họ và tên", "Ngày sinh", "Giới tính", "Số CMND/ HC", "Địa chỉ thường trú", "SĐT", "Ghi Chú", "Mã đăng ký"]
            : ["Họ và tên", "Ngày sinh", "Giới tính", "Số CMND/ HC", "Địa chỉ thường trú", "SĐT", "Ghi Chú", "Mã đăng ký"];

        for (var i = 0; i < headers.Length; i++)
        {
            var cell = ws.Cell(1, i + 1);
            cell.Value = headers[i];
            cell.Style.Font.Bold = true;
            cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
            cell.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
            cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#E2E8F0");
            cell.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
        }

        var r = 2;
        var stt = 1;
        foreach (var item in rowsToExport)
        {
            var col = 1;
            if (includeSttColumn)
            {
                var sttCell = ws.Cell(r, col++);
                sttCell.Value = stt++;
                sttCell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
            }

            ws.Cell(r, col++).SetValue(item.HoVaTen ?? string.Empty);

            var dobCell = ws.Cell(r, col++);
            dobCell.Style.NumberFormat.Format = "@";
            dobCell.SetValue(item.NgaySinhDisplay ?? string.Empty);
            dobCell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

            var genderCell = ws.Cell(r, col++);
            genderCell.SetValue(item.GioiTinh ?? string.Empty);
            genderCell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

            var idCell = ws.Cell(r, col++);
            idCell.Style.NumberFormat.Format = "@";
            idCell.SetValue(item.SoCCCD ?? string.Empty);

            ws.Cell(r, col++).SetValue(item.DiaChiThuongTru ?? string.Empty);

            var phoneCell = ws.Cell(r, col++);
            phoneCell.Style.NumberFormat.Format = "@";
            phoneCell.SetValue(item.SoDienThoaiExport ?? string.Empty);

            var noteCell = ws.Cell(r, col++);
            noteCell.Style.NumberFormat.Format = "@";
            noteCell.SetValue(item.GhiChuExport ?? string.Empty);
            noteCell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

            var maDkCell = ws.Cell(r, col);
            maDkCell.Style.NumberFormat.Format = "@";
            maDkCell.SetValue(item.MaDK ?? string.Empty);

            for (var c = 1; c <= headers.Length; c++)
                ws.Cell(r, c).Style.Border.OutsideBorder = XLBorderStyleValues.Thin;

            r++;
        }

        ws.Columns().AdjustToContents();
    }

    private static void WriteReconciliationDetailSheet(XLWorkbook wb, IReadOnlyList<TuitionReconciliationPreviewRow> allCourseRows)
    {
        var ws = wb.Worksheets.Add("DoiSoatHocPhi");
        string[] headers =
        [
            "STT", "TrangThaiHocPhi", "HoVaTen", "NgaySinh", "GioiTinh", "SoCMND_HC",
            "DiaChiThuongTru", "SDT", "GhiChu_Lop", "MaDangKy", "LopGocFileNopTien", "ChiTietDoiSoat"
        ];
        for (var i = 0; i < headers.Length; i++)
        {
            var c = ws.Cell(1, i + 1);
            c.Value = headers[i];
            c.Style.Font.Bold = true;
            c.Style.Fill.BackgroundColor = XLColor.FromHtml("#1E3A8A");
            c.Style.Font.FontColor = XLColor.White;
        }

        var r = 2;
        foreach (var row in allCourseRows)
        {
            ws.Cell(r, 1).Value = row.Stt;
            ws.Cell(r, 2).SetValue(row.StatusBadge);
            ws.Cell(r, 3).SetValue(row.HoVaTen);
            ws.Cell(r, 4).Style.NumberFormat.Format = "@";
            ws.Cell(r, 4).SetValue(row.NgaySinhDisplay);
            ws.Cell(r, 5).SetValue(row.GioiTinh);
            ws.Cell(r, 6).Style.NumberFormat.Format = "@";
            ws.Cell(r, 6).SetValue(row.SoCCCD);
            ws.Cell(r, 7).SetValue(row.DiaChiThuongTru);
            ws.Cell(r, 8).Style.NumberFormat.Format = "@";
            ws.Cell(r, 8).SetValue(row.SoDienThoaiExport);
            ws.Cell(r, 9).SetValue(row.GhiChuExport);
            ws.Cell(r, 10).Style.NumberFormat.Format = "@";
            ws.Cell(r, 10).SetValue(row.MaDK);
            ws.Cell(r, 11).SetValue(row.LopGocTrongFile);
            ws.Cell(r, 12).SetValue(row.MatchDetail);
            r++;
        }
        ws.Columns().AdjustToContents();
    }

    private readonly record struct ColumnMapping(
        int ColHoDem,
        int ColTen,
        int ColFullName,
        int ColDob,
        int ColIdCard,
        int ColMaSv,
        int ColLopHoc,
        int ColPhone,
        int ColAddress,
        int ColCanBoTS,
        int ColGhiChu,
        int ColHocPhi);

    private static ColumnMapping? TryMapColumns(Dictionary<int, string> headers)
    {
        var used = new HashSet<int>();
        int Claim(Func<string, bool> pred)
        {
            foreach (var kvp in headers.OrderBy(k => k.Key))
            {
                if (used.Contains(kvp.Key)) continue;
                if (!string.IsNullOrWhiteSpace(kvp.Value) && pred(kvp.Value))
                {
                    used.Add(kvp.Key);
                    return kvp.Key;
                }
            }
            return 0;
        }

        var colHoDem = Claim(h => h is "ho dem" or "ho va ten dem" or "ho ten dem" or "ho lot");
        var colTen = colHoDem > 0 ? Claim(h => h is "ten" or "ten sv" or "ten hv") : 0;
        var colFullName = (colHoDem > 0 && colTen > 0)
            ? 0
            : Claim(h =>
                h.Contains("ho va ten") || h == "ho ten" ||
                h.Contains("ten sinh vien") || h.Contains("ten hoc vien") || h.Contains("ten hoc sinh"));

        var hasName = (colHoDem > 0 && colTen > 0) || colFullName > 0;
        if (!hasName) return null;

        var colIdCard = Claim(h =>
            h is "cmnd" or "cccd" ||
            h.Contains("so cmnd") || h.Contains("so cccd") ||
            h.Contains("cmnd/hc") || h.Contains("cmnd/ hc") ||
            h.Contains("cccd/cmnd") || h.Contains("so cmt"));

        var colDob = Claim(h =>
            h.Contains("ngay sinh") || h.Contains("sinh ngay") ||
            h == "nam sinh" || h == "ntns");

        var colMaSv = Claim(h =>
            h is "ma sv" or "masv" or "ma hv" or "mahv" ||
            h.Contains("ma sinh vien") || h.Contains("ma hoc vien") || h.Contains("ma dang ky") || h == "ma dk");

        if (colIdCard == 0 && colDob == 0 && colMaSv == 0)
            return null;

        // Important: avoid "nhom lop" (col 7) and "lop vh" (col 14) in File 1 so we accurately claim "lop hoc" (col 12)!
        var colLopHoc = Claim(h => h is "lop hoc" or "lop" or "ma lop" or "ten lop" or "khoa lop");
        if (colLopHoc == 0)
        {
            colLopHoc = Claim(h => h.Contains("lop") && !h.Contains("nhom") && !h.Contains("vh") && !h.Contains("van hoa") && !h.Contains("xep"));
        }

        var colPhone = Claim(h =>
            (h is "so dien thoai" or "sdt" or "dien thoai" or "di dong" or "so dt") &&
            !h.Contains("me") && !h.Contains("cha") && !h.Contains("phu huynh"));
        if (colPhone == 0)
        {
            colPhone = Claim(h => h.Contains("dien thoai") && !h.Contains("me") && !h.Contains("cha") && !h.Contains("phu huynh"));
        }

        var colAddress = Claim(h =>
            h.Contains("ho khau thuong tru") || h.Contains("dia chi thuong tru") ||
            h.Contains("noi thuong tru") || h.Contains("dia chi lien lac") || h == "dia chi");

        var colCanBoTS = Claim(h => h.Contains("can bo tuyen sinh") || h == "cbts" || h.Contains("nguoi tuyen"));
        var colGhiChu = Claim(h => h is "ghi chu" or "ghichu" or "note");
        var colHocPhi = Claim(h => h.Contains("hoc phi dot 1") || h == "hoc phi" || h.Contains("da nop"));

        return new ColumnMapping(
            colHoDem, colTen, colFullName, colDob, colIdCard, colMaSv,
            colLopHoc, colPhone, colAddress, colCanBoTS, colGhiChu, colHocPhi);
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
                var effective = cell.MergedRange()?.FirstCell() ?? cell;
                dict[c] = StudentExamExcelService.NormalizeHeaderKey(GetCleanText(effective));
            }
            if (TryMapColumns(dict) is not null)
                return (r, dict);
        }
        return null;
    }

    private static string GetCleanText(IXLCell cell)
    {
        if (cell.IsEmpty()) return string.Empty;
        var raw = cell.DataType == XLDataType.Text ? cell.GetString() : cell.GetFormattedString();
        return Regex.Replace(raw.Replace('\u00A0', ' ').Trim().TrimStart('\''), @"\s+", " ");
    }

    private static (DateTime? Date, string Raw, int? Year) ReadDateOrYearCell(IXLCell cell)
    {
        if (cell.IsEmpty()) return (null, string.Empty, null);
        if (cell.DataType == XLDataType.DateTime)
        {
            var dt = cell.GetDateTime().Date;
            return (dt, dt.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture), dt.Year);
        }
        if (cell.DataType == XLDataType.Number && cell.TryGetValue<double>(out var num))
        {
            if (num is >= 1920 and <= 2030 && Math.Abs(num - Math.Round(num)) < 1e-6)
            {
                var yrInt = (int)Math.Round(num);
                return (null, yrInt.ToString(CultureInfo.InvariantCulture), yrInt);
            }
            if (num is > 2500 and < 2958466)
            {
                var dt = DateTime.FromOADate(num).Date;
                return (dt, dt.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture), dt.Year);
            }
        }

        var raw = GetCleanText(cell);
        if (StudentIdentityNormalizer.TryParseDate(raw, out var parsed))
            return (parsed, parsed.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture), parsed.Year);
        if (StudentIdentityNormalizer.TryExtractBirthYear(raw, null, out var year))
            return (null, raw, year);
        return (null, raw, null);
    }

    private static bool IsBannerOrSummaryRow(string text)
    {
        var norm = StudentExamExcelService.NormalizeHeaderKey(text);
        return norm.StartsWith("ho so sinh vien", StringComparison.Ordinal) ||
               norm.StartsWith("danh sach", StringComparison.Ordinal) ||
               norm.StartsWith("tong cong", StringComparison.Ordinal) ||
               norm.StartsWith("tong so", StringComparison.Ordinal) ||
               norm is "ho va ten" or "ho dem ten" or "chon";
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
