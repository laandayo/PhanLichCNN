using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;

namespace PhanLich.Models;

public sealed record CourseStudentRecord(
    string MaDK,
    string MaKH,
    string HoVaTen,
    DateTime? NgaySinh,
    string NgaySinhDisplay,
    string SoCCCD,
    string HangDaoTao,
    string? ExistingSoGiayCNTN = null,
    double? ExistingDiemLyThuyet = null,
    double? ExistingDiemMoPhong = null,
    double? ExistingDiemHinh = null,
    double? ExistingDiemChuChi = null,
    double? ExistingDiemDuong = null,
    double? ExistingGioDuong = null,
    double? ExistingKmDuong = null,
    double? ExistingGioHinh = null,
    double? ExistingKmHinh = null,
    string? ExistingKetLuan = null,
    string GioiTinh = "",
    string DiaChiThuongTru = "",
    string SoDienThoai = "",
    string GhiChu = "",
    string SoHoSo = "",
    string DuongDanAnh = "",
    DateTime? NgayCapCccd = null,
    string NgayCapCccdDisplay = "",
    DateTime? NgayNhanHoSo = null,
    string NgayNhanHoSoDisplay = "",
    string GplxDaCoSummary = "",
    string CanBoTuyenSinh = "")
{
    public int? BirthYear => NgaySinh?.Year
        ?? (StudentIdentityNormalizer.TryExtractBirthYear(NgaySinhDisplay, null, out var y) ? y : null);

    public bool HasExistingSavedResult =>
        ExistingDiemLyThuyet is not null ||
        ExistingDiemDuong is not null ||
        ExistingGioDuong is not null;

    public bool HasPortraitPhoto => !string.IsNullOrWhiteSpace(DuongDanAnh);

    public string PhotoStatusBadge => HasPortraitPhoto ? "✔ Đã có ảnh" : "✖ Thiếu ảnh";

    public bool HasOtherDrivingLicense => !string.IsNullOrWhiteSpace(GplxDaCoSummary);

    public string OtherLicenseBadge => HasOtherDrivingLicense ? $"🏍️ {GplxDaCoSummary}" : "—";

    public bool IsCccdDateEqualImportDate =>
        NgayCapCccd is DateTime cap &&
        ((NgayNhanHoSo is DateTime nhan && cap.Date == nhan.Date) ||
         (TryExtractDateFromMaDk(MaDK) is DateTime dkDate && cap.Date == dkDate.Date));

    public bool IsCccdDateMissingOrSameAsImport =>
        NgayCapCccd is null || IsCccdDateEqualImportDate;

    public string CccdDateCheckBadge =>
        IsCccdDateEqualImportDate
            ? "⚠ Trùng ngày nhập"
            : NgayCapCccd is null
                ? "⚠ Trống ngày cấp"
                : "✔ Đã nhập chuẩn";

    public bool HasAdmissionProfileIssue => !HasPortraitPhoto || IsCccdDateMissingOrSameAsImport;

    public string AdmissionAuditCode =>
        !HasPortraitPhoto && IsCccdDateMissingOrSameAsImport ? "BOTH_ERR" :
        !HasPortraitPhoto ? "NO_PHOTO" :
        IsCccdDateMissingOrSameAsImport ? "BAD_NGAYCAP" : "COMPLETE";

    public string AdmissionAuditSummary => AdmissionAuditCode switch
    {
        "BOTH_ERR" => IsCccdDateEqualImportDate
            ? "✖ Thiếu ảnh · ⚠ Ngày cấp CCCD = Ngày nhập (chưa sửa)"
            : "✖ Thiếu ảnh · ⚠ Chưa có Ngày cấp CCCD",
        "NO_PHOTO" => "✖ Còn thiếu ảnh chân dung (Đường dẫn ảnh trống)",
        "BAD_NGAYCAP" => IsCccdDateEqualImportDate
            ? "⚠ Ngày cấp CCCD đang bằng Ngày nhập (cần sửa lại)"
            : "⚠ Chưa có Ngày cấp CCCD",
        _ => "✔ Đã có ảnh & Ngày cấp CCCD hợp lệ"
    };

    public static DateTime? TryExtractDateFromMaDk(string? maDk)
    {
        if (string.IsNullOrWhiteSpace(maDk)) return null;
        var m = Regex.Match(maDk.Trim(), @"(?:^|-)((?:19|20)\d{6})(?:-|$)");
        if (m.Success && DateTime.TryParseExact(m.Groups[1].Value, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt))
            return dt.Date;
        return null;
    }
}

public sealed record ExcelFiveScoresRow(
    string SheetName,
    int RowNumber,
    string SectionCourseHint,
    string MaHV,
    string HoVaTen,
    DateTime? NgaySinh,
    string NgaySinhRaw,
    string SoCCCD,
    double? DiemLyThuyet,
    double? DiemMoPhong,
    double? DiemHinh,
    double? DiemChuChi,
    double? DiemDuong,
    string? ParseError = null,
    bool HasChuChiColumn = true);

public sealed record ExcelDatDistanceRow(
    string SheetName,
    int RowNumber,
    string MaHV,
    string HoVaTen,
    DateTime? NgaySinh,
    string NgaySinhRaw,
    string SoCCCD,
    string KhoaHocText,
    double? TongGioDuong,
    double? TongKmDuong,
    string KetLuanText,
    string? ParseError = null);

public sealed record UnmatchedExcelStudentRow(
    string SourceFileLabel,
    string SheetAndRow,
    string MaHV,
    string HoVaTen,
    string NgaySinhText,
    string SoCCCD,
    string ExtraContext,
    string Reason);

public sealed record CourseExamBatchParameters(
    DateTime ThoiGianBatDauThucTe,
    DateTime ThoiGianKetThucThucTe,
    double ThoiGianThucHanhHinhGio,
    double QuangDuongThucHanhHinhKm,
    DateTime NgayCapGiayHtkh,
    string KetLuanCsdtCode);

public enum ExamExcelKind
{
    FiveScores,
    DatDistance
}

public sealed record ExcelSheetInspection(
    string SheetName,
    int LastRowUsed,
    bool IsVisible,
    bool IsMatchingFormat,
    string StatusNote)
{
    public string DisplaySummary => IsMatchingFormat
        ? $"✓ {StatusNote} (~{LastRowUsed} dòng)"
        : $"— {StatusNote} ({LastRowUsed} dòng)";
}

public enum StudentResultPreviewStatus
{
    MissingBothFiles,
    MissingScoreFile,
    MissingDatFile,
    IdentityOrValueError,
    ValidReady
}

public sealed class StudentExamPreviewRow : INotifyPropertyChanged
{
    private bool _isSelectedToWrite;
    private string _diemLyThuyetInput = string.Empty;
    private string _diemMoPhongInput = string.Empty;
    private string _diemHinhInput = string.Empty;
    private string _diemChuChiInput = string.Empty;
    private string _diemDuongInput = string.Empty;
    private string _gioDuongInput = string.Empty;
    private string _kmDuongInput = string.Empty;
    private string _soGiayCntn = string.Empty;
    private StudentResultPreviewStatus _status = StudentResultPreviewStatus.MissingBothFiles;
    private string _scoreMatchBadge = "—";
    private string _datMatchBadge = "—";
    private string _issuesText = "Chưa nạp 2 file Excel.";
    private bool _suppressAutoReevaluate;
    private bool _isChuChiOptional;

    public int Stt { get; init; }
    public CourseStudentRecord Student { get; init; } = null!;
    public bool IsChuChiOptional => _isChuChiOptional || IsChuChiNotApplicable(HangDaoTao);

    public static bool IsChuChiNotApplicable(string? hangDaoTao)
    {
        if (string.IsNullOrWhiteSpace(hangDaoTao)) return false;
        var norm = hangDaoTao.Trim().ToUpperInvariant();
        if (norm is "CE" or "C1E" or "BE" or "D1E" or "D2E" or "DE") return true;
        if (norm.EndsWith("-CE", StringComparison.Ordinal) ||
            norm.EndsWith("-C1E", StringComparison.Ordinal) ||
            norm.EndsWith("-BE", StringComparison.Ordinal) ||
            norm.EndsWith("-D1E", StringComparison.Ordinal) ||
            norm.EndsWith("-D2E", StringComparison.Ordinal) ||
            norm.EndsWith("-DE", StringComparison.Ordinal))
        {
            return true;
        }
        return Regex.IsMatch(norm, @"(^|[^A-Z0-9])(CE|C1E|BE|D1E|D2E|DE)(K\d+.*|[^A-Z0-9]|$)");
    }
    public string MaDK => Student.MaDK;
    public string HoVaTen => Student.HoVaTen;
    public string NgaySinhDisplay => Student.NgaySinhDisplay;
    public string SoCCCD => Student.SoCCCD;
    public string HangDaoTao => Student.HangDaoTao;
    public string SavedInDbBadge => Student.HasExistingSavedResult ? "Đã có điểm" : "Chưa nhập";

    public bool HasScoreFileMatch { get; set; }
    public bool HasDatFileMatch { get; set; }
    public List<string> IdentityWarnings { get; } = [];

    public bool IsSelectedToWrite
    {
        get => _isSelectedToWrite;
        set
        {
            var allowed = value && Status == StudentResultPreviewStatus.ValidReady;
            if (_isSelectedToWrite == allowed) return;
            _isSelectedToWrite = allowed;
            OnPropertyChanged();
        }
    }

    public string ScoreMatchBadge
    {
        get => _scoreMatchBadge;
        set { if (_scoreMatchBadge == value) return; _scoreMatchBadge = value; OnPropertyChanged(); }
    }

    public string DatMatchBadge
    {
        get => _datMatchBadge;
        set { if (_datMatchBadge == value) return; _datMatchBadge = value; OnPropertyChanged(); }
    }

    public double? DiemLyThuyet { get; private set; }
    public double? DiemMoPhong { get; private set; }
    public double? DiemHinh { get; private set; }
    public double? DiemChuChi { get; private set; }
    public double? DiemDuong { get; private set; }
    public double? GioDuong { get; private set; }
    public double? KmDuong { get; private set; }

    public string DiemLyThuyetInput
    {
        get => _diemLyThuyetInput;
        set => SetNumericInput(ref _diemLyThuyetInput, value, v => DiemLyThuyet = v);
    }

    public string DiemMoPhongInput
    {
        get => _diemMoPhongInput;
        set => SetNumericInput(ref _diemMoPhongInput, value, v => DiemMoPhong = v);
    }

    public string DiemHinhInput
    {
        get => _diemHinhInput;
        set => SetNumericInput(ref _diemHinhInput, value, v => DiemHinh = v);
    }

    public string DiemChuChiInput
    {
        get => _diemChuChiInput;
        set => SetNumericInput(ref _diemChuChiInput, value, v => DiemChuChi = v);
    }

    public string DiemDuongInput
    {
        get => _diemDuongInput;
        set => SetNumericInput(ref _diemDuongInput, value, v => DiemDuong = v);
    }

    public string GioDuongInput
    {
        get => _gioDuongInput;
        set => SetNumericInput(ref _gioDuongInput, value, v => GioDuong = v);
    }

    public string KmDuongInput
    {
        get => _kmDuongInput;
        set => SetNumericInput(ref _kmDuongInput, value, v => KmDuong = v);
    }

    public string SoGiayCNTN
    {
        get => _soGiayCntn;
        set
        {
            var trimmed = value?.Trim() ?? string.Empty;
            if (_soGiayCntn == trimmed) return;
            _soGiayCntn = trimmed;
            OnPropertyChanged();
            if (!_suppressAutoReevaluate) ReevaluateRowStatus(autoCheckWhenValid: false);
        }
    }

    public StudentResultPreviewStatus Status
    {
        get => _status;
        private set
        {
            if (_status == value) return;
            _status = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(StatusCode));
            OnPropertyChanged(nameof(StatusBadge));
        }
    }

    public string StatusCode => Status switch
    {
        StudentResultPreviewStatus.ValidReady => "VALID",
        StudentResultPreviewStatus.IdentityOrValueError => "ERROR",
        StudentResultPreviewStatus.MissingScoreFile => "MISSING_SCORE",
        StudentResultPreviewStatus.MissingDatFile => "MISSING_DAT",
        _ => "MISSING_BOTH"
    };

    public string StatusBadge => Status switch
    {
        StudentResultPreviewStatus.ValidReady => "✔ HỢP LỆ (Đủ 2 file)",
        StudentResultPreviewStatus.IdentityOrValueError => "✖ LỖI / LỆCH THÔNG TIN",
        StudentResultPreviewStatus.MissingScoreFile => "⚠ Thiếu File Điểm",
        StudentResultPreviewStatus.MissingDatFile => "⚠ Thiếu File DAT",
        _ => "⏳ Chưa có trong 2 file"
    };

    public string IssuesText
    {
        get => _issuesText;
        private set { if (_issuesText == value) return; _issuesText = value; OnPropertyChanged(); }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public void BeginBatchUpdate() => _suppressAutoReevaluate = true;

    public void EndBatchUpdate(bool autoCheckWhenValid)
    {
        _suppressAutoReevaluate = false;
        ReevaluateRowStatus(autoCheckWhenValid);
    }

    public void SetScoresFromExcel(ExcelFiveScoresRow? scoreRow, string matchBadge, bool roundToOneDecimal = true)
    {
        if (scoreRow is null)
        {
            HasScoreFileMatch = false;
            ScoreMatchBadge = "✗ Thiếu";
            DiemLyThuyetInput = string.Empty;
            DiemMoPhongInput = string.Empty;
            DiemHinhInput = string.Empty;
            DiemChuChiInput = string.Empty;
            DiemDuongInput = string.Empty;
            return;
        }

        HasScoreFileMatch = true;
        ScoreMatchBadge = matchBadge;
        _isChuChiOptional = IsChuChiNotApplicable(Student.HangDaoTao) || !scoreRow.HasChuChiColumn;
        DiemLyThuyetInput = FormatNumber(scoreRow.DiemLyThuyet, roundToOneDecimal);
        DiemMoPhongInput = FormatNumber(scoreRow.DiemMoPhong, roundToOneDecimal);
        DiemHinhInput = FormatNumber(scoreRow.DiemHinh, roundToOneDecimal);
        DiemChuChiInput = FormatNumber(scoreRow.DiemChuChi, roundToOneDecimal);
        DiemDuongInput = FormatNumber(scoreRow.DiemDuong, roundToOneDecimal);
        if (!string.IsNullOrWhiteSpace(scoreRow.ParseError))
            IdentityWarnings.Add($"File Điểm (dòng {scoreRow.RowNumber}): {scoreRow.ParseError}");
    }

    public void SetDatFromExcel(ExcelDatDistanceRow? datRow, string matchBadge, bool roundToOneDecimal = true)
    {
        if (datRow is null)
        {
            HasDatFileMatch = false;
            DatMatchBadge = "✗ Thiếu";
            GioDuongInput = string.Empty;
            KmDuongInput = string.Empty;
            return;
        }

        HasDatFileMatch = true;
        DatMatchBadge = matchBadge;
        GioDuongInput = FormatNumber(datRow.TongGioDuong, roundToOneDecimal);
        KmDuongInput = FormatNumber(datRow.TongKmDuong, roundToOneDecimal);
        if (!string.IsNullOrWhiteSpace(datRow.ParseError))
            IdentityWarnings.Add($"File DAT (dòng {datRow.RowNumber}): {datRow.ParseError}");
    }

    public void ReevaluateRowStatus(bool autoCheckWhenValid)
    {
        if (IdentityWarnings.Count > 0)
        {
            Status = StudentResultPreviewStatus.IdentityOrValueError;
            IsSelectedToWrite = false;
            IssuesText = string.Join(" | ", IdentityWarnings);
            return;
        }

        if (!HasScoreFileMatch && !HasDatFileMatch)
        {
            Status = StudentResultPreviewStatus.MissingBothFiles;
            IsSelectedToWrite = false;
            IssuesText = "Học viên chưa có mặt trong cả 2 file Excel (sẽ bỏ qua khi lưu).";
            return;
        }

        if (!HasScoreFileMatch)
        {
            Status = StudentResultPreviewStatus.MissingScoreFile;
            IsSelectedToWrite = false;
            IssuesText = "Có mặt bên File DAT nhưng THIẾU mặt bên File Điểm 5 môn (bắt buộc đủ cả 2 file).";
            return;
        }

        if (!HasDatFileMatch)
        {
            Status = StudentResultPreviewStatus.MissingDatFile;
            IsSelectedToWrite = false;
            IssuesText = "Có mặt bên File Điểm 5 môn nhưng THIẾU mặt bên File DAT Giờ/Km (bắt buộc đủ cả 2 file).";
            return;
        }

        var valueErrors = new List<string>();
        CheckNonNegative(DiemLyThuyet, _diemLyThuyetInput, "Điểm Lý thuyết", valueErrors);
        CheckNonNegative(DiemMoPhong, _diemMoPhongInput, "Điểm Mô phỏng", valueErrors);
        CheckNonNegative(DiemHinh, _diemHinhInput, "Điểm Hình liên hoàn", valueErrors);
        if (IsChuChiOptional)
        {
            if (!string.IsNullOrWhiteSpace(_diemChuChiInput))
                CheckNonNegative(DiemChuChi, _diemChuChiInput, "Điểm Chữ chi", valueErrors);
        }
        else
        {
            CheckNonNegative(DiemChuChi, _diemChuChiInput, "Điểm Chữ chi", valueErrors);
        }
        CheckNonNegative(DiemDuong, _diemDuongInput, "Điểm Lái xe trên đường", valueErrors);
        CheckNonNegative(GioDuong, _gioDuongInput, "Giờ thực hành đường (DAT)", valueErrors);
        CheckNonNegative(KmDuong, _kmDuongInput, "Km thực hành đường (DAT)", valueErrors);

        if (string.IsNullOrWhiteSpace(_soGiayCntn))
            valueErrors.Add("Thiếu Số giấy HTKH.");

        if (valueErrors.Count > 0)
        {
            Status = StudentResultPreviewStatus.IdentityOrValueError;
            IsSelectedToWrite = false;
            IssuesText = string.Join(" · ", valueErrors);
            return;
        }

        Status = StudentResultPreviewStatus.ValidReady;
        if (autoCheckWhenValid)
            IsSelectedToWrite = true;
        IssuesText = $"Khớp đủ cả 2 file Excel ({ScoreMatchBadge} · {DatMatchBadge}) — Sẵn sàng cập nhật vào CSDL.";
    }

    private static void CheckNonNegative(double? parsed, string raw, string fieldName, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(raw))
            errors.Add($"Thiếu {fieldName}");
        else if (parsed is null || double.IsNaN(parsed.Value) || double.IsInfinity(parsed.Value))
            errors.Add($"{fieldName} ('{raw}') không phải số hợp lệ");
        else if (parsed.Value < 0)
            errors.Add($"{fieldName} không được âm");
    }

    private void SetNumericInput(ref string backing, string? rawValue, Action<double?> assignParsed, [CallerMemberName] string? propName = null)
    {
        var trimmed = rawValue?.Trim() ?? string.Empty;
        if (backing == trimmed) return;
        backing = trimmed;
        assignParsed(StudentIdentityNormalizer.TryParseDouble(trimmed, out var d) ? d : null);
        OnPropertyChanged(propName);
        if (!_suppressAutoReevaluate) ReevaluateRowStatus(autoCheckWhenValid: false);
    }

    public static string FormatNumber(double? val, bool roundToOneDecimal = true)
    {
        if (val is null) return string.Empty;
        if (roundToOneDecimal)
        {
            var rounded = StudentIdentityNormalizer.RoundOneDecimal(val.Value);
            return rounded.ToString("0.#", CultureInfo.InvariantCulture);
        }
        return val.Value.ToString("0.##", CultureInfo.InvariantCulture);
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}

public static class StudentIdentityNormalizer
{
    private static readonly string[] SupportedBirthDateFormats =
    [
        "dd/MM/yyyy", "d/M/yyyy", "dd/M/yyyy", "d/MM/yyyy",
        "dd-MM-yyyy", "d-M-yyyy", "yyyyMMdd", "yyyy-MM-dd", "yyyy/MM/dd",
        "dd.MM.yyyy", "d.M.yyyy"
    ];

    private static readonly string[] UsFallbackDateFormats =
    [
        "M/d/yyyy", "MM/dd/yyyy", "M/dd/yyyy", "MM/d/yyyy",
        "M-d-yyyy", "MM-dd-yyyy"
    ];

    public static string NormalizeName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return string.Empty;
        var nfc = name.Trim().Normalize(NormalizationForm.FormC);
        var collapsed = Regex.Replace(nfc, @"\s+", " ");
        return collapsed.ToUpper(CultureInfo.GetCultureInfo("vi-VN"));
    }

    public static string NormalizeUnsignedName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return string.Empty;
        var decomposed = name.Trim().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var ch in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
            sb.Append(ch switch
            {
                'đ' or 'Đ' or 'ð' or 'Ð' => 'D',
                '\r' or '\n' or '\t' or '\u00A0' => ' ',
                _ => char.ToUpperInvariant(ch)
            });
        }
        return Regex.Replace(sb.ToString(), @"\s+", " ").Trim();
    }

    public static bool TryExtractBirthYear(string? raw, DateTime? parsedDate, out int year)
    {
        if (parsedDate is DateTime dt && dt.Year is >= 1920 and <= 2030)
        {
            year = dt.Year;
            return true;
        }
        year = 0;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        if (TryParseDate(raw, out var d) && d.Year is >= 1920 and <= 2030)
        {
            year = d.Year;
            return true;
        }
        var trimmed = raw.Trim().TrimStart('\'');
        if (trimmed.Length == 4 && int.TryParse(trimmed, NumberStyles.None, CultureInfo.InvariantCulture, out var exactYr) && exactYr is >= 1920 and <= 2030)
        {
            year = exactYr;
            return true;
        }
        var m = Regex.Match(trimmed, @"\b(19\d{2}|20[0-2]\d)\b");
        if (m.Success && int.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var regexYr))
        {
            year = regexYr;
            return true;
        }
        return false;
    }

    public static string NormalizeGender(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        var t = raw.Trim();
        if (t.Equals("M", StringComparison.OrdinalIgnoreCase) ||
            t.Equals("Nam", StringComparison.OrdinalIgnoreCase) ||
            t.Equals("1", StringComparison.OrdinalIgnoreCase) ||
            t.Equals("True", StringComparison.OrdinalIgnoreCase))
            return "Nam";

        if (t.Equals("F", StringComparison.OrdinalIgnoreCase) ||
            t.Equals("Nữ", StringComparison.OrdinalIgnoreCase) ||
            t.Equals("Nu", StringComparison.OrdinalIgnoreCase) ||
            t.Equals("0", StringComparison.OrdinalIgnoreCase) ||
            t.Equals("2", StringComparison.OrdinalIgnoreCase) ||
            t.Equals("False", StringComparison.OrdinalIgnoreCase))
            return "Nữ";

        return t;
    }

    public static string CleanPhoneNumber(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        var cleaned = Regex.Replace(raw.Trim().TrimStart('\''), @"[\s.\-]+", "");
        if (cleaned.Length == 9 && cleaned.All(char.IsDigit) && cleaned[0] is >= '3' and <= '9')
            return "0" + cleaned; // Recover leading zero stripped by numeric Excel cell on 10-digit VN mobile
        return cleaned;
    }

    public static string NormalizeIdCard(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        var cleaned = raw.Trim().TrimStart('\'').Replace(" ", "").Replace(".", "").Replace("-", "");
        if (cleaned.Length == 11 && cleaned.All(char.IsDigit))
            return "0" + cleaned; // Recover leading zero stripped by numeric Excel cell on 12-digit CCCD
        return cleaned.ToUpperInvariant();
    }

    public static bool SameIdCard(string? first, string? second)
    {
        var a = NormalizeIdCard(first);
        var b = NormalizeIdCard(second);
        if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
        if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase)) return true;
        if (a.All(char.IsDigit) && b.All(char.IsDigit))
            return string.Equals(a.TrimStart('0'), b.TrimStart('0'), StringComparison.Ordinal) && a.TrimStart('0').Length >= 8;
        return false;
    }

    public static bool TryParseDate(string? raw, out DateTime date)
    {
        date = default;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        var text = raw.Trim().TrimStart('\'');
        var spaceIdx = text.IndexOf(' ');
        if (spaceIdx > 0 && text.Length > 10 && DateTime.TryParseExact(text[..spaceIdx], SupportedBirthDateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var datePartOnly))
        {
            date = datePartOnly.Date;
            return true;
        }
        if (DateTime.TryParseExact(text, SupportedBirthDateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
        {
            date = parsed.Date;
            return true;
        }
        if (DateTime.TryParse(text, CultureInfo.GetCultureInfo("vi-VN"), DateTimeStyles.None, out parsed))
        {
            date = parsed.Date;
            return true;
        }
        if (DateTime.TryParseExact(text, UsFallbackDateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out parsed))
        {
            date = parsed.Date;
            return true;
        }
        return false;
    }

    public static double RoundOneDecimal(double value) =>
        (double)decimal.Round((decimal)value, 1, MidpointRounding.AwayFromZero);

    public static bool TryParseDouble(string? raw, out double value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        var normalized = raw.Trim().Replace(" ", "");
        if (normalized.Contains(',') && !normalized.Contains('.'))
            normalized = normalized.Replace(',', '.');
        else if (normalized.Contains(',') && normalized.Contains('.'))
            normalized = normalized.Replace(",", "");
        return double.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }
}
