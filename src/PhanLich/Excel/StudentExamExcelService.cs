using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using ClosedXML.Excel;
using PhanLich.Models;

namespace PhanLich.Excel;

public sealed class StudentExamExcelService
{
    public IReadOnlyList<ExcelSheetInspection> InspectWorkbookSheets(string path, ExamExcelKind kind)
    {
        EnsureSupportedExtension(path);
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        return InspectWorkbookSheets(stream, kind);
    }

    public IReadOnlyList<ExcelSheetInspection> InspectWorkbookSheets(Stream stream, ExamExcelKind kind)
    {
        using var workbook = new XLWorkbook(stream);
        var list = new List<ExcelSheetInspection>();

        foreach (var sheet in workbook.Worksheets)
        {
            var lastRow = sheet.LastRowUsed()?.RowNumber() ?? 0;
            var lastCol = Math.Min(sheet.LastColumnUsed()?.ColumnNumber() ?? 0, 40);
            var visible = sheet.Visibility == XLWorksheetVisibility.Visible;

            if (lastRow < 2 || lastCol < 4)
            {
                list.Add(new ExcelSheetInspection(sheet.Name, lastRow, visible, false, "Sheet trống hoặc quá ít cột"));
                continue;
            }

            var band = FindHeaderBand(sheet, lastRow, lastCol);
            if (band is null)
            {
                list.Add(new ExcelSheetInspection(sheet.Name, lastRow, visible, false, "Không tìm thấy dòng tiêu đề học viên"));
                continue;
            }

            if (kind == ExamExcelKind.FiveScores)
            {
                var map = TryMapFiveScoresColumns(band.Value.LeafHeaders);
                list.Add(map is not null
                    ? new ExcelSheetInspection(
                        sheet.Name,
                        lastRow,
                        visible,
                        true,
                        map.Value.ColChuChi > 0
                            ? "Đủ 5 cột điểm (Lý thuyết, Mô phỏng, Hình liên hoàn, Chữ chi, Lái xe trên đường)"
                            : "Đủ 4 cột điểm (không có Chữ chi — VD hạng CE)")
                    : new ExcelSheetInspection(sheet.Name, lastRow, visible, false, "Chưa thấy đủ 4 hoặc 5 cột điểm đào tạo"));
            }
            else
            {
                var map = TryMapDatColumns(band.Value.LeafHeaders);
                list.Add(map is not null
                    ? new ExcelSheetInspection(sheet.Name, lastRow, visible, true, "Đủ cột DAT (Tổng giờ & Tổng km)")
                    : new ExcelSheetInspection(sheet.Name, lastRow, visible, false, "Chưa thấy đủ cột Tổng giờ / Tổng km DAT"));
            }
        }

        return list;
    }

    public IReadOnlyList<ExcelFiveScoresRow> ReadFiveScoresWorkbook(string path, IReadOnlyCollection<string>? selectedSheetNames = null)
    {
        EnsureSupportedExtension(path);
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        return ReadFiveScoresWorkbook(stream, selectedSheetNames);
    }

    public IReadOnlyList<ExcelFiveScoresRow> ReadFiveScoresWorkbook(Stream stream, IReadOnlyCollection<string>? selectedSheetNames = null)
    {
        using var workbook = new XLWorkbook(stream);
        var results = new List<ExcelFiveScoresRow>();
        var filterSet = selectedSheetNames is { Count: > 0 }
            ? new HashSet<string>(selectedSheetNames, StringComparer.OrdinalIgnoreCase)
            : null;

        foreach (var sheet in workbook.Worksheets)
        {
            if (filterSet is not null && !filterSet.Contains(sheet.Name)) continue;
            if (filterSet is null && sheet.Visibility != XLWorksheetVisibility.Visible) continue;

            var lastRow = sheet.LastRowUsed()?.RowNumber() ?? 0;
            var lastCol = Math.Min(sheet.LastColumnUsed()?.ColumnNumber() ?? 0, 40);
            if (lastRow < 2 || lastCol < 5) continue;

            var band = FindHeaderBand(sheet, lastRow, lastCol);
            if (band is null) continue;

            var (_, bandEnd, leafHeaders, _) = band.Value;
            var cols = TryMapFiveScoresColumns(leafHeaders);
            if (cols is null) continue;

            var (colName, colDob, colIdCard, colMaHv, colLyThuyet, colMoPhong, colHinh, colChuChi, colDuong) = cols.Value;

            var currentSection = string.Empty;
            for (var r = bandEnd + 1; r <= lastRow; r++)
            {
                if (IsHeaderAnchorRow(sheet, r, lastCol))
                {
                    var subBand = FindHeaderBandFromRow(sheet, r, r, lastRow, lastCol);
                    if (subBand is not null)
                    {
                        var subCols = TryMapFiveScoresColumns(subBand.Value.LeafHeaders);
                        if (subCols is not null)
                        {
                            (colName, colDob, colIdCard, colMaHv, colLyThuyet, colMoPhong, colHinh, colChuChi, colDuong) = subCols.Value;
                            r = subBand.Value.BandEnd;
                            continue;
                        }
                    }
                }

                var nameCell = sheet.Cell(r, colName);
                var merged = nameCell.MergedRange();
                if (merged is not null && merged.ColumnCount() > 1)
                {
                    var bannerText = GetCleanText(merged.FirstCell());
                    if (!string.IsNullOrWhiteSpace(bannerText))
                        currentSection = bannerText;
                    continue;
                }

                var firstMerged = sheet.Cell(r, 1).MergedRange() ?? (colMaHv > 0 ? sheet.Cell(r, colMaHv).MergedRange() : null);
                if (firstMerged is not null && firstMerged.ColumnCount() >= 4)
                {
                    var bannerText = GetCleanText(firstMerged.FirstCell());
                    if (!string.IsNullOrWhiteSpace(bannerText))
                        currentSection = bannerText;
                    continue;
                }

                var fullName = GetCleanText(nameCell);
                if (string.IsNullOrWhiteSpace(fullName) || IsFooterOrBannerText(fullName))
                    continue;

                var maHv = colMaHv > 0 ? GetCleanText(EffectiveCell(sheet.Cell(r, colMaHv))) : string.Empty;
                var cccd = colIdCard > 0 ? GetCleanText(EffectiveCell(sheet.Cell(r, colIdCard))) : string.Empty;
                var (dob, dobRaw) = colDob > 0 ? ReadDateCell(EffectiveCell(sheet.Cell(r, colDob))) : (null, string.Empty);

                var errors = new List<string>();
                var dLyThuyet = ReadScoreCell(EffectiveCell(sheet.Cell(r, colLyThuyet)), "Lý thuyết", errors);
                var dMoPhong = ReadScoreCell(EffectiveCell(sheet.Cell(r, colMoPhong)), "Mô phỏng", errors);
                var dHinh = ReadScoreCell(EffectiveCell(sheet.Cell(r, colHinh)), "Hình liên hoàn", errors);
                var dChuChi = colChuChi > 0
                    ? ReadScoreCell(EffectiveCell(sheet.Cell(r, colChuChi)), "Chữ chi", errors)
                    : null;
                var dDuong = ReadScoreCell(EffectiveCell(sheet.Cell(r, colDuong)), "Lái xe trên đường", errors);

                if (dLyThuyet is null && dMoPhong is null && dHinh is null && dChuChi is null && dDuong is null &&
                    dob is null && string.IsNullOrWhiteSpace(cccd) && string.IsNullOrWhiteSpace(maHv))
                {
                    continue;
                }

                results.Add(new ExcelFiveScoresRow(
                    SheetName: sheet.Name,
                    RowNumber: r,
                    SectionCourseHint: currentSection,
                    MaHV: maHv,
                    HoVaTen: fullName,
                    NgaySinh: dob,
                    NgaySinhRaw: dobRaw,
                    SoCCCD: cccd,
                    DiemLyThuyet: dLyThuyet,
                    DiemMoPhong: dMoPhong,
                    DiemHinh: dHinh,
                    DiemChuChi: dChuChi,
                    DiemDuong: dDuong,
                    ParseError: errors.Count > 0 ? string.Join("; ", errors) : null,
                    HasChuChiColumn: colChuChi > 0));
            }
        }

        if (results.Count == 0)
        {
            var sheetHint = filterSet is not null ? $" trên sheet '{string.Join(", ", filterSet)}'" : string.Empty;
            throw new InvalidDataException(
                $"Không tìm thấy bảng điểm 4 hoặc 5 cột hợp lệ{sheetHint} (cần có cột Họ và tên cùng các cột: Lý thuyết, Mô phỏng, Hình liên hoàn, [Chữ chi nếu có], Lái xe trên đường).");
        }

        return results;
    }

    public IReadOnlyList<ExcelDatDistanceRow> ReadDatDistanceWorkbook(string path, IReadOnlyCollection<string>? selectedSheetNames = null)
    {
        EnsureSupportedExtension(path);
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        return ReadDatDistanceWorkbook(stream, selectedSheetNames);
    }

    public IReadOnlyList<ExcelDatDistanceRow> ReadDatDistanceWorkbook(Stream stream, IReadOnlyCollection<string>? selectedSheetNames = null)
    {
        using var workbook = new XLWorkbook(stream);
        var results = new List<ExcelDatDistanceRow>();
        var filterSet = selectedSheetNames is { Count: > 0 }
            ? new HashSet<string>(selectedSheetNames, StringComparer.OrdinalIgnoreCase)
            : null;

        foreach (var sheet in workbook.Worksheets)
        {
            if (filterSet is not null && !filterSet.Contains(sheet.Name)) continue;
            if (filterSet is null && sheet.Visibility != XLWorksheetVisibility.Visible) continue;

            var lastRow = sheet.LastRowUsed()?.RowNumber() ?? 0;
            var lastCol = Math.Min(sheet.LastColumnUsed()?.ColumnNumber() ?? 0, 40);
            if (lastRow < 2 || lastCol < 4) continue;

            var band = FindHeaderBand(sheet, lastRow, lastCol);
            if (band is null) continue;

            var (_, bandEnd, leafHeaders, _) = band.Value;
            var cols = TryMapDatColumns(leafHeaders);
            if (cols is null) continue;

            var (colName, colDob, colIdCard, colMaHv, colKhoa, colKetLuan, colGio, colKm) = cols.Value;

            for (var r = bandEnd + 1; r <= lastRow; r++)
            {
                var nameCell = sheet.Cell(r, colName);
                var merged = nameCell.MergedRange();
                if (merged is not null && merged.ColumnCount() > 1) continue;

                var fullName = GetCleanText(nameCell);
                if (string.IsNullOrWhiteSpace(fullName) || IsFooterOrBannerText(fullName))
                    continue;

                var maHv = colMaHv > 0 ? GetCleanText(sheet.Cell(r, colMaHv)) : string.Empty;
                var cccd = colIdCard > 0 ? GetCleanText(sheet.Cell(r, colIdCard)) : string.Empty;
                var (dob, dobRaw) = colDob > 0 ? ReadDateCell(sheet.Cell(r, colDob)) : (null, string.Empty);
                var khoaText = colKhoa > 0 ? GetCleanText(sheet.Cell(r, colKhoa)) : string.Empty;
                var ketLuanText = colKetLuan > 0 ? GetCleanText(sheet.Cell(r, colKetLuan)) : string.Empty;

                var errors = new List<string>();
                var gio = ReadScoreCell(sheet.Cell(r, colGio), "Tổng giờ DAT", errors);
                var km = ReadScoreCell(sheet.Cell(r, colKm), "Tổng km DAT", errors);

                if (gio is null && km is null && dob is null && string.IsNullOrWhiteSpace(cccd) && string.IsNullOrWhiteSpace(maHv))
                    continue;

                results.Add(new ExcelDatDistanceRow(
                    SheetName: sheet.Name,
                    RowNumber: r,
                    MaHV: maHv,
                    HoVaTen: fullName,
                    NgaySinh: dob,
                    NgaySinhRaw: dobRaw,
                    SoCCCD: cccd,
                    KhoaHocText: khoaText,
                    TongGioDuong: gio,
                    TongKmDuong: km,
                    KetLuanText: ketLuanText,
                    ParseError: errors.Count > 0 ? string.Join("; ", errors) : null));
            }
        }

        if (results.Count == 0)
        {
            var sheetHint = filterSet is not null ? $" trên sheet '{string.Join(", ", filterSet)}'" : string.Empty;
            throw new InvalidDataException(
                $"Không tìm thấy bảng dữ liệu DAT hợp lệ{sheetHint} (cần có cột Tên học sinh / Họ và tên cùng cột Tổng giờ và Tổng km).");
        }

        return results;
    }

    public void ExportPreviewReport(
        string path,
        Course? selectedCourse,
        CourseExamBatchParameters? commonParams,
        IReadOnlyList<StudentExamPreviewRow> previewRows,
        IReadOnlyList<UnmatchedExcelStudentRow> unmatchedRows)
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("DoiSoatKetQua");

        string[] headers =
        [
            "STT", "MaDK", "HoVaTen", "NgaySinh", "SoCCCD", "Hang",
            "KhopFileDiem", "KhopFileDAT",
            "LyThuyet", "MoPhong", "HinhLienHoan", "ChuChi", "LaiXeTrenDuong",
            "GioDuong_DAT", "KmDuong_DAT", "GioHinh_Khoa", "KmHinh_Khoa",
            "SoGiayCNTN", "TrangThai", "ChiTiet"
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
        foreach (var item in previewRows)
        {
            ws.Cell(r, 1).Value = item.Stt;
            ws.Cell(r, 2).Value = item.MaDK;
            ws.Cell(r, 3).Value = item.HoVaTen;
            ws.Cell(r, 4).Value = item.NgaySinhDisplay;
            ws.Cell(r, 5).Value = item.SoCCCD;
            ws.Cell(r, 6).Value = item.HangDaoTao;
            ws.Cell(r, 7).Value = item.ScoreMatchBadge;
            ws.Cell(r, 8).Value = item.DatMatchBadge;
            ws.Cell(r, 9).Value = item.DiemLyThuyetInput;
            ws.Cell(r, 10).Value = item.DiemMoPhongInput;
            ws.Cell(r, 11).Value = item.DiemHinhInput;
            ws.Cell(r, 12).Value = item.DiemChuChiInput;
            ws.Cell(r, 13).Value = item.DiemDuongInput;
            ws.Cell(r, 14).Value = item.GioDuongInput;
            ws.Cell(r, 15).Value = item.KmDuongInput;
            ws.Cell(r, 16).Value = commonParams is not null ? StudentExamPreviewRow.FormatNumber(commonParams.ThoiGianThucHanhHinhGio) : "";
            ws.Cell(r, 17).Value = commonParams is not null ? StudentExamPreviewRow.FormatNumber(commonParams.QuangDuongThucHanhHinhKm) : "";
            ws.Cell(r, 18).Value = item.SoGiayCNTN;
            ws.Cell(r, 19).Value = item.StatusBadge;
            ws.Cell(r, 20).Value = item.IssuesText;
            r++;
        }
        ws.Columns().AdjustToContents();

        if (unmatchedRows.Count > 0)
        {
            var wsUn = wb.Worksheets.Add("NgoaiKhoaHoacLech");
            string[] unHeaders = ["NguonFile", "ViTri", "MaHV", "HoVaTen", "NgaySinh", "SoCCCD", "KhoaTrongFile", "GhiChu"];
            for (var i = 0; i < unHeaders.Length; i++)
            {
                var c = wsUn.Cell(1, i + 1);
                c.Value = unHeaders[i];
                c.Style.Font.Bold = true;
            }
            var ur = 2;
            foreach (var u in unmatchedRows)
            {
                wsUn.Cell(ur, 1).Value = u.SourceFileLabel;
                wsUn.Cell(ur, 2).Value = u.SheetAndRow;
                wsUn.Cell(ur, 3).Value = u.MaHV;
                wsUn.Cell(ur, 4).Value = u.HoVaTen;
                wsUn.Cell(ur, 5).Value = u.NgaySinhText;
                wsUn.Cell(ur, 6).Value = u.SoCCCD;
                wsUn.Cell(ur, 7).Value = u.ExtraContext;
                wsUn.Cell(ur, 8).Value = u.Reason;
                ur++;
            }
            wsUn.Columns().AdjustToContents();
        }

        wb.SaveAs(path);
    }

    private static (int ColName, int ColDob, int ColIdCard, int ColMaHv, int ColLyThuyet, int ColMoPhong, int ColHinh, int ColChuChi, int ColDuong)?
        TryMapFiveScoresColumns(Dictionary<int, string> leafHeaders)
    {
        var used = new HashSet<int>();

        int Claim(Func<string, bool> pred)
        {
            var c = FindColumn(leafHeaders, pred, used);
            if (c > 0) used.Add(c);
            return c;
        }

        var colName = Claim(h => h.Contains("ho va ten") || h.Contains("ten hoc vien") || h.Contains("ten hoc sinh") || h == "ho ten");
        var colDob = Claim(h => h.Contains("sinh ngay") || h.Contains("ngay sinh") || h == "ntns");
        var colIdCard = Claim(h => h.Contains("cccd") || h.Contains("cmnd") || h.Contains("so cmt"));
        var colMaHv = Claim(h => h.Contains("ma hoc vien") || h.Contains("ma hv") || h.Contains("ma dk"));

        // Claim specific score columns (Screenshot 2: Lý thuyết | Mô phỏng các THGT | Hình liên hoàn | Chữ chi | Lái xe trên đường)
        var colMoPhong = Claim(h => h.Contains("mo phong"));
        var colLyThuyet = Claim(h => h.Contains("ly thuyet") && !h.Contains("mo phong"));
        var colHinh = Claim(h => h.Contains("hinh lien hoan") || (h.Contains("thuc hanh hinh") && !h.Contains("gio") && !h.Contains("km")) || h == "hinh" || h.Contains("trong hinh"));
        var colChuChi = Claim(h => h.Contains("chu chi") || h.Contains("tien lui"));
        var colDuong = Claim(h =>
            h.Contains("lai xe tren duong") ||
            h.Contains("tren duong") ||
            h.Contains("lai xe duong") ||
            h.Contains("duong truong") ||
            h.Contains("lai xe") ||
            h.Contains("thuc hanh duong") ||
            (h.Contains("duong") && !h.Contains("quang duong") && !h.Contains("ket qua")));

        if (colName == 0 || colLyThuyet == 0 || colMoPhong == 0 || colHinh == 0 || colDuong == 0)
            return null;

        return (colName, colDob, colIdCard, colMaHv, colLyThuyet, colMoPhong, colHinh, colChuChi, colDuong);
    }

    private static (int ColName, int ColDob, int ColIdCard, int ColMaHv, int ColKhoa, int ColKetLuan, int ColGio, int ColKm)?
        TryMapDatColumns(Dictionary<int, string> leafHeaders)
    {
        var used = new HashSet<int>();

        int Claim(Func<string, bool> pred)
        {
            var c = FindColumn(leafHeaders, pred, used);
            if (c > 0) used.Add(c);
            return c;
        }

        var colName = Claim(h => h.Contains("ten hoc sinh") || h.Contains("ho va ten") || h.Contains("ten hoc vien") || h == "ho ten");
        var colDob = Claim(h => h.Contains("ngay sinh") || h.Contains("sinh ngay") || h == "ntns");
        var colIdCard = Claim(h => h.Contains("cmnd") || h.Contains("cccd") || h.Contains("so cmt"));
        var colMaHv = Claim(h => h.Contains("ma hv") || h.Contains("ma hoc vien") || h.Contains("ma dk"));
        var colKhoa = Claim(h => h.Contains("khoa hoc") || h == "khoa" || h == "makh");
        var colKetLuan = Claim(h => h.Contains("ket luan") || h.Contains("ket qua"));

        var colGio = Claim(h => h.Contains("tong gio") || h.Contains("thoi gian") || h == "gio" || h.Contains("so gio"));
        var colKm = Claim(h => h.Contains("tong km") || h.Contains("quang duong") || h == "km" || h.Contains("so km"));

        if (colName == 0 || colGio == 0 || colKm == 0)
            return null;

        return (colName, colDob, colIdCard, colMaHv, colKhoa, colKetLuan, colGio, colKm);
    }

    private static void EnsureSupportedExtension(string path)
    {
        var ext = Path.GetExtension(path);
        if (string.Equals(ext, ".xls", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException(
                $"File '{Path.GetFileName(path)}' đang ở định dạng .xls cũ (Excel 97-2003). Hãy mở file trong Excel và chọn Save As -> Excel Workbook (*.xlsx) rồi nạp lại.");
        }
    }

    private static bool IsHeaderAnchorRow(IXLWorksheet sheet, int row, int lastCol)
    {
        var matchedHeaderTokens = 0;
        for (var c = 1; c <= lastCol; c++)
        {
            var rawCell = sheet.Cell(row, c);
            var merged = rawCell.MergedRange();
            if (merged is not null && merged.FirstRow().RowNumber() != row)
                continue;

            var cell = merged?.FirstCell() ?? rawCell;
            var norm = NormalizeHeaderKey(GetCleanText(cell));
            if (string.IsNullOrEmpty(norm) || norm.Length > 45)
                continue;

            if (norm.Contains("ho va ten") || norm.Contains("ten hoc sinh") || norm.Contains("ten hoc vien") ||
                norm.Contains("sinh ngay") || norm.Contains("ngay sinh") ||
                norm.Contains("so cccd") || norm.Contains("so cmnd") ||
                norm.Contains("ma hoc vien") || norm.Contains("ma hv"))
            {
                matchedHeaderTokens++;
            }
        }
        return matchedHeaderTokens >= 2;
    }

    private static (int BandStart, int BandEnd, Dictionary<int, string> LeafHeaders, Dictionary<int, string> GroupHeaders)? FindHeaderBand(
        IXLWorksheet sheet,
        int lastRow,
        int lastCol) =>
        FindHeaderBandFromRow(sheet, 1, Math.Min(lastRow, 35), lastRow, lastCol);

    private static (int BandStart, int BandEnd, Dictionary<int, string> LeafHeaders, Dictionary<int, string> GroupHeaders)? FindHeaderBandFromRow(
        IXLWorksheet sheet,
        int startRow,
        int maxScanRow,
        int lastRow,
        int lastCol)
    {
        var anchorRow = 0;
        var clampedMax = Math.Min(lastRow, maxScanRow);

        for (var r = startRow; r <= clampedMax; r++)
        {
            if (IsHeaderAnchorRow(sheet, r, lastCol))
            {
                anchorRow = r;
                break;
            }
        }

        if (anchorRow == 0) return null;

        var bandStart = startRow > 1 ? anchorRow : Math.Max(1, anchorRow - 1);
        var bandEnd = anchorRow;

        for (var c = 1; c <= lastCol; c++)
        {
            var merged = sheet.Cell(anchorRow, c).MergedRange();
            if (merged is not null && merged.RowCount() <= 5)
            {
                bandStart = Math.Min(bandStart, merged.FirstRow().RowNumber());
                bandEnd = Math.Max(bandEnd, merged.LastRow().RowNumber());
            }
        }

        // Scan up to 3 rows below anchorRow for multi-line / unmerged subheader rows (e.g. "Lái xe trên" + "đường", "TỔNG GIỜ", "KTLX)")
        var maxSubRow = Math.Min(lastRow, anchorRow + 3);
        for (var r = anchorRow + 1; r <= maxSubRow; r++)
        {
            var hasSubHeaderKeyword = false;
            var looksLikeStudentRow = false;

            for (var c = 1; c <= lastCol; c++)
            {
                var cell = sheet.Cell(r, c);
                if (cell.MergedRange() is { } mr && mr.ColumnCount() >= 4)
                {
                    // Course section banner like "KHÓA HỌC LÁI XE..." starts after header band
                    looksLikeStudentRow = true;
                    break;
                }

                var raw = GetCleanText(EffectiveCell(cell));
                if (string.IsNullOrWhiteSpace(raw)) continue;

                if (StudentIdentityNormalizer.TryParseDate(raw, out var dt) && dt.Year is >= 1940 and <= 2020)
                {
                    looksLikeStudentRow = true;
                    break;
                }

                var subNorm = NormalizeHeaderKey(raw);
                if (subNorm.Contains("tong gio") || subNorm.Contains("tong km") ||
                    subNorm.Contains("mo phong") || subNorm.Contains("chu chi") ||
                    subNorm.Contains("hinh lien hoan") || subNorm.Contains("lai xe") ||
                    subNorm.Contains("tren duong") || subNorm == "duong" || subNorm == "chi" || subNorm == "hoan" ||
                    subNorm.Contains("ktlx") || subNorm.Contains("thgt"))
                {
                    hasSubHeaderKeyword = true;
                }
            }

            if (looksLikeStudentRow) break;
            if (hasSubHeaderKeyword)
            {
                bandEnd = Math.Max(bandEnd, r);
                for (var c = 1; c <= lastCol; c++)
                {
                    var subMerge = sheet.Cell(r, c).MergedRange();
                    if (subMerge is not null && subMerge.RowCount() <= 4)
                        bandEnd = Math.Max(bandEnd, subMerge.LastRow().RowNumber());
                }
            }
        }

        var leafHeaders = new Dictionary<int, string>();
        var groupHeaders = new Dictionary<int, string>();

        for (var c = 1; c <= lastCol; c++)
        {
            var leafParts = new List<string>();
            var groupParts = new List<string>();

            for (var r = bandStart; r <= bandEnd; r++)
            {
                var rawCell = sheet.Cell(r, c);
                var merged = rawCell.MergedRange();
                var text = GetCleanText(merged?.FirstCell() ?? rawCell);
                if (string.IsNullOrWhiteSpace(text)) continue;

                var norm = NormalizeHeaderKey(text);
                if (merged is not null && merged.ColumnCount() > 1)
                {
                    if (!groupParts.Contains(norm)) groupParts.Add(norm);
                    // A horizontal merge that reaches the bottom of the header band (e.g. J383:K384 "Lái xe trên đường" on CEK18)
                    // represents a leaf score column spanning multiple physical columns.
                    if (merged.LastRow().RowNumber() == bandEnd && c == merged.FirstColumn().ColumnNumber())
                    {
                        if (!leafParts.Contains(norm)) leafParts.Add(norm);
                    }
                }
                else
                {
                    if (!leafParts.Contains(norm)) leafParts.Add(norm);
                }
            }

            leafHeaders[c] = string.Join(" ", leafParts);
            groupHeaders[c] = string.Join(" ", groupParts);
        }

        return (bandStart, bandEnd, leafHeaders, groupHeaders);
    }

    private static int FindColumn(Dictionary<int, string> headers, Func<string, bool> predicate, HashSet<int>? excludedCols = null)
    {
        foreach (var kvp in headers.OrderBy(k => k.Key))
        {
            if (excludedCols is not null && excludedCols.Contains(kvp.Key)) continue;
            if (!string.IsNullOrWhiteSpace(kvp.Value) && predicate(kvp.Value))
                return kvp.Key;
        }
        return 0;
    }

    private static IXLCell EffectiveCell(IXLCell cell) => cell.MergedRange()?.FirstCell() ?? cell;

    private static string GetCleanText(IXLCell cell)
    {
        if (cell.IsEmpty()) return string.Empty;
        var raw = cell.DataType == XLDataType.Text ? cell.GetString() : cell.GetFormattedString();
        return Regex.Replace(raw.Replace('\u00A0', ' ').Trim().TrimStart('\''), @"\s+", " ");
    }

    private static (DateTime? Date, string Raw) ReadDateCell(IXLCell cell)
    {
        if (cell.IsEmpty()) return (null, string.Empty);
        if (cell.DataType == XLDataType.DateTime)
        {
            var dt = cell.GetDateTime().Date;
            return (dt, dt.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture));
        }
        if (cell.DataType == XLDataType.Number && cell.TryGetValue<double>(out var serial) && serial > 1000 && serial < 2958466)
        {
            var dt = DateTime.FromOADate(serial).Date;
            return (dt, dt.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture));
        }
        var raw = GetCleanText(cell);
        if (StudentIdentityNormalizer.TryParseDate(raw, out var parsed))
            return (parsed, parsed.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture));
        return (null, raw);
    }

    private static double? ReadScoreCell(IXLCell cell, string label, List<string> errors)
    {
        if (cell.IsEmpty()) return null;
        if (cell.DataType == XLDataType.Number && cell.TryGetValue<double>(out var num))
            return Math.Round(num, 4);

        var text = GetCleanText(cell);
        if (string.IsNullOrWhiteSpace(text) || text == "-") return null;

        if (StudentIdentityNormalizer.TryParseDouble(text, out var parsed))
            return Math.Round(parsed, 4);

        errors.Add($"Ô {label} có giá trị không hợp lệ '{text}'");
        return null;
    }

    private static bool IsFooterOrBannerText(string nameText)
    {
        var norm = NormalizeHeaderKey(nameText);
        return norm.StartsWith("khoa hoc lai xe", StringComparison.Ordinal) ||
               norm.StartsWith("tong cong", StringComparison.Ordinal) ||
               norm.StartsWith("tong so", StringComparison.Ordinal) ||
               norm.StartsWith("nguoi lap", StringComparison.Ordinal) ||
               norm.StartsWith("hieu truong", StringComparison.Ordinal) ||
               norm.StartsWith("giam doc", StringComparison.Ordinal) ||
               norm == "ho va ten" || norm == "ten hoc sinh";
    }

    public static string NormalizeHeaderKey(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return string.Empty;
        var decomposed = input.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var ch in decomposed)
        {
            var cat = CharUnicodeInfo.GetUnicodeCategory(ch);
            if (cat == UnicodeCategory.NonSpacingMark) continue;
            var mapped = ch switch
            {
                'đ' or 'Đ' or 'ð' or 'Ð' => 'd',
                '\r' or '\n' or '\t' or '\u00A0' => ' ',
                _ => char.ToLowerInvariant(ch)
            };
            sb.Append(mapped);
        }
        return Regex.Replace(sb.ToString(), @"\s+", " ").Trim();
    }
}
