using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;

namespace PhanLich.Models;

public sealed record DvhcItem(
    string MaDvhc,
    string MaDVQL,
    string TenDvhc,
    string TenDayDu,
    string ProvinceName,
    string? TenNganGon = null,
    string? LoaiDvhc = null)
{
    public string CompositeKey => $"{MaDVQL}|{MaDvhc}";

    public string DisplayLabel =>
        !string.IsNullOrWhiteSpace(TenDayDu)
            ? TenDayDu
            : string.IsNullOrWhiteSpace(ProvinceName)
                ? TenDvhc
                : $"{TenDvhc}, Tỉnh {ProvinceName}";

    public string CodeBadge =>
        string.IsNullOrWhiteSpace(MaDVQL) ? MaDvhc : $"{MaDvhc} (Tỉnh {MaDVQL})";
}

public sealed record ProvinceOption(string MaDVQL, string ProvinceName)
{
    public string DisplayLabel =>
        string.IsNullOrWhiteSpace(ProvinceName) ? MaDVQL : $"{MaDVQL} - {ProvinceName}";
}

public sealed record LicenseClassOption(string Code, string Display)
{
    public string DisplayLabel =>
        string.IsNullOrWhiteSpace(Display) || string.Equals(Code, Display, StringComparison.OrdinalIgnoreCase)
            ? Code
            : $"{Code} ({Display})";
}

public sealed record ExistingStudentIdentity(
    string MaDK,
    string SoHoSo,
    string HoVaTen,
    int? BirthYear,
    string SoCCCD);

public sealed record AdmissionCourseMetadata(
    string MaKH,
    string MaHangGPLX,
    string HangDaoTao,
    int? MinAge,
    int? MaxStudents,
    int ExistingStudentCount,
    int NextSoHoSoInt,
    IReadOnlySet<string> ExistingNormalizedCccds,
    IReadOnlySet<int> UsedSoHoSoInts,
    IReadOnlySet<string> UsedSoHoSoRaw,
    IReadOnlyList<ExistingStudentIdentity>? ExistingIdentities = null);

public sealed record AdmissionPreWriteRefreshResult(
    int ReassignedSoHoSoCount,
    int NewlyDetectedAlreadyInCourseCount,
    int PreviousNextSoHoSo,
    int LatestNextSoHoSo);

public sealed record ExcelStudentAdmissionRawRow(
    string SheetName,
    int RowNumber,
    string HoVaTen,
    string GioiTinhRaw,
    DateTime? NgaySinh,
    string NgaySinhRaw,
    string SoCCCD,
    string HoKhauThuongTru,
    DateTime? NgayCap = null,
    string NgayCapRaw = "",
    string SoDienThoai = "",
    string SoHoSoRaw = "",
    string GhiChu = "",
    string GplxSo = "",
    DateTime? GplxNgayCap = null,
    string GplxNgayCapRaw = "",
    string GplxHangRaw = "",
    string CanBoTuyenSinh = "");

public enum DvhcMatchKind
{
    Unmatched,
    Exact,
    CoreName,
    UnsignedFallback,
    ManualOverride
}

public readonly record struct DvhcMatchResult(
    DvhcItem? Item,
    DvhcMatchKind Kind,
    string? Note);

public enum StudentAdmissionRowStatus
{
    ValidReady,
    ValidWithNote,
    InvalidError
}

public enum AdmissionSortMode
{
    ExcelOriginal,
    VietnameseNameAsc,
    VietnameseNameDesc,
    BirthDateAsc,
    StatusErrorsFirst,
    ProvinceAndWard
}

public static class UpgradeCourseHelper
{
    public static bool IsUpgradeCourse(string? hangDaoTao) =>
        !string.IsNullOrWhiteSpace(hangDaoTao) && hangDaoTao.Contains('-');

    public static string ExtractSourceLicenseClass(string? hangDaoTao)
    {
        if (!IsUpgradeCourse(hangDaoTao)) return string.Empty;
        var idx = hangDaoTao!.IndexOf('-');
        return idx > 0 ? hangDaoTao[..idx].Trim() : string.Empty;
    }

    public static string BuildPlaceholderGplxNumber(string? soCccd, string? dvCapCode = "44")
    {
        var prefixDigits = new string((dvCapCode ?? string.Empty).Where(char.IsDigit).ToArray());
        var prefix = prefixDigits.Length >= 2 ? prefixDigits[..2] : prefixDigits.PadLeft(2, '0');
        if (prefix == "00") prefix = "44";

        var cccdDigits = new string((soCccd ?? string.Empty).Where(char.IsDigit).ToArray());
        var last9 = cccdDigits.Length >= 9 ? cccdDigits[^9..] : cccdDigits.PadLeft(9, '0');
        return $"{prefix}0{last9}";
    }

    public static (string NgayTT, string NgayCap, string NgayHH) BuildPlaceholderGplxDates(DateTime referenceDate, int soNamLaiXe)
    {
        var years = Math.Max(soNamLaiXe, 5);
        var ngayCap = referenceDate.Date.AddYears(-years);
        var ngayTt = ngayCap.AddDays(-1);
        var ngayHh = ngayCap.AddYears(10);
        return (
            ngayTt.ToString("yyyyMMdd", CultureInfo.InvariantCulture),
            ngayCap.ToString("yyyyMMdd", CultureInfo.InvariantCulture),
            ngayHh.ToString("yyyyMMdd", CultureInfo.InvariantCulture));
    }

    public static bool IsMotorcycleLicenseClass(string? rawClass)
    {
        if (string.IsNullOrWhiteSpace(rawClass)) return false;
        var clean = rawClass.Trim().ToUpperInvariant().Replace(".", string.Empty);
        return clean is "A" or "A1" or "A2" or "A3" or "A4" or "A1M" or "AM" or "A01";
    }

    public static string ResolveGplxClassForIssueDate(string? rawClass, DateTime? issueDate)
    {
        if (string.IsNullOrWhiteSpace(rawClass)) return string.Empty;
        var clean = rawClass.Trim().ToUpperInvariant();
        var isNew2025 = issueDate is DateTime dt && dt.Year >= 2025;

        if (isNew2025)
        {
            return clean switch
            {
                "A1" or "A1M" => "A1m",
                "A" or "A2" or "AM" => "Am",
                "A.01" or "A01" => "A.01",
                "B01" or "B11" or "B.01" => "B.01",
                "C" or "CM" => "Cm",
                "D" or "DM" => "Dm",
                _ => clean
            };
        }

        return clean switch
        {
            "A1M" => "A1",
            "AM" or "A" => "A2",
            "CM" => "C",
            "DM" => "D",
            _ => clean
        };
    }

    public static string BuildExistingGplxExpirySql(string? resolvedClass, DateTime? issueDate)
    {
        if (issueDate is not DateTime dt || IsMotorcycleLicenseClass(resolvedClass))
            return string.Empty;

        return dt.AddYears(10).ToString("yyyyMMdd", CultureInfo.InvariantCulture);
    }
}

public sealed record StudentAdmissionBatchOptions(
    string MaKH,
    string MaHangGPLX,
    string HangDaoTao,
    string MaQuocTich = "VNM",
    string GiayTo = "1,2,3,",
    string ChonInGplx = "1",
    string NguoiNhanHoSo = "",
    bool AutoFillUpgradePlaceholders = false,
    int UpgradeSoNamLaiXe = 5,
    int UpgradeSoKmLaiXe = 50000,
    string UpgradeHangGplxDaCo = "",
    string UpgradeDvCapGplx = "44",
    int MinDailyMaDkSequence = 0);

public sealed record StudentAdmissionSummary(
    int TotalRows,
    int ValidCount,
    int NoteCount,
    int ErrorCount,
    int UnmatchedDvhcCount,
    int DuplicateCccdCount,
    int SelectedCount,
    int ForceSelectedErrorCount = 0);

public sealed record ExistingCourseAuditSummary(
    int TotalStudents,
    int MissingPhotoCount,
    int BadNgayCapCount,
    int AnyIssueCount,
    int CompleteCount,
    int HasOtherLicenseCount = 0);

public sealed class StudentAdmissionPreviewRow : INotifyPropertyChanged
{
    private bool _isSelectedToImport;
    private int _stt;
    private string _soHoSo = string.Empty;
    private bool _isManualSoHoSo;
    private string _hoVaTen = string.Empty;
    private string _ngaySinhInput = string.Empty;
    private string _gioiTinhDisplay = "Nam";
    private bool _isManualGender;
    private string _soCccd = string.Empty;
    private string _ngayCapInput = string.Empty;
    private bool _isManualNgayCap;
    private string _noiCapCode = string.Empty;
    private bool _isManualNoiCap;
    private string _noiCapDisplay = string.Empty;
    private string _excelAddressRaw = string.Empty;
    private DvhcItem? _matchedDvhc;
    private DvhcMatchKind _dvhcMatchKind = DvhcMatchKind.Unmatched;
    private string? _dvhcMatchNote;
    private string _ghiChu = string.Empty;
    private string _canBoTuyenSinh = string.Empty;
    private string _gplxSo = string.Empty;
    private string _gplxNgayCapInput = string.Empty;
    private string _gplxHangRaw = string.Empty;
    private bool _usesUpgradeGplxPlaceholder;
    private StudentAdmissionRowStatus _status = StudentAdmissionRowStatus.InvalidError;
    private string _issuesText = string.Empty;

    public int OriginalIndex { get; init; }
    public string SourceSheetAndRow { get; init; } = string.Empty;
    public string RawExcelGender { get; init; } = string.Empty;
    public string SoDienThoai { get; init; } = string.Empty;
    public bool GenderAutoCorrected { get; set; }

    public Action? RowEditedCallback { get; set; }
    public bool SuppressCallbacks { get; set; }

    public int Stt
    {
        get => _stt;
        set { if (_stt == value) return; _stt = value; OnPropertyChanged(); }
    }

    public bool CanImport => Status is StudentAdmissionRowStatus.ValidReady or StudentAdmissionRowStatus.ValidWithNote;
    public bool IsForceSelectedByUser { get; private set; }
    public bool IsAlreadyInCourse { get; set; }
    public string? ExistingMatchedSoHoSo { get; set; }

    public bool IsSelectedToImport
    {
        get => _isSelectedToImport;
        set
        {
            // During bulk auto-selection (SuppressCallbacks == true), red InvalidError rows stay unticked by default.
            // When the user explicitly clicks the checkbox (SuppressCallbacks == false), allow ticking even red/under-18 rows!
            var allowed = SuppressCallbacks ? (value && CanImport) : value;
            if (!SuppressCallbacks)
                IsForceSelectedByUser = allowed && !CanImport;
            else if (!allowed)
                IsForceSelectedByUser = false;

            if (_isSelectedToImport == allowed) return;
            _isSelectedToImport = allowed;
            OnPropertyChanged();
            if (!SuppressCallbacks) RowEditedCallback?.Invoke();
        }
    }

    public string SoHoSo
    {
        get => _soHoSo;
        set
        {
            var cleaned = value?.Trim() ?? string.Empty;
            if (_soHoSo == cleaned) return;
            _soHoSo = cleaned;
            if (!SuppressCallbacks) _isManualSoHoSo = !string.IsNullOrWhiteSpace(cleaned);
            OnPropertyChanged();
            if (!SuppressCallbacks) RowEditedCallback?.Invoke();
        }
    }

    public bool IsManualSoHoSo
    {
        get => _isManualSoHoSo;
        set => _isManualSoHoSo = value;
    }

    public string HoVaTen
    {
        get => _hoVaTen;
        set
        {
            var cleaned = Regex.Replace(value?.Trim() ?? string.Empty, @"\s+", " ");
            if (_hoVaTen == cleaned) return;
            _hoVaTen = cleaned;
            OnPropertyChanged();
            if (!SuppressCallbacks) RowEditedCallback?.Invoke();
        }
    }

    public DateTime? NgaySinh { get; private set; }

    public string NgaySinhInput
    {
        get => _ngaySinhInput;
        set
        {
            var cleaned = value?.Trim() ?? string.Empty;
            if (_ngaySinhInput == cleaned) return;
            _ngaySinhInput = cleaned;
            NgaySinh = StudentIdentityNormalizer.TryParseDate(cleaned, out var dt) ? dt : null;
            OnPropertyChanged();
            OnPropertyChanged(nameof(NgaySinh));
            if (!SuppressCallbacks) RowEditedCallback?.Invoke();
        }
    }

    public string GioiTinhDisplay
    {
        get => _gioiTinhDisplay;
        set
        {
            var norm = StudentIdentityNormalizer.NormalizeGender(value);
            if (_gioiTinhDisplay == norm) return;
            _gioiTinhDisplay = norm;
            if (!SuppressCallbacks)
            {
                _isManualGender = true;
                GenderAutoCorrected = false;
            }
            OnPropertyChanged();
            OnPropertyChanged(nameof(GioiTinhSqlCode));
            if (!SuppressCallbacks) RowEditedCallback?.Invoke();
        }
    }

    public bool IsManualGender
    {
        get => _isManualGender;
        set => _isManualGender = value;
    }

    public string GioiTinhSqlCode =>
        string.Equals(_gioiTinhDisplay, "Nữ", StringComparison.OrdinalIgnoreCase) ? "F" :
        string.Equals(_gioiTinhDisplay, "Nam", StringComparison.OrdinalIgnoreCase) ? "M" : string.Empty;

    public string SoCCCD
    {
        get => _soCccd;
        set
        {
            var cleaned = StudentIdentityNormalizer.NormalizeIdCard(value);
            if (_soCccd == cleaned) return;
            _soCccd = cleaned;
            OnPropertyChanged();
            if (!SuppressCallbacks) RowEditedCallback?.Invoke();
        }
    }

    public DateTime? NgayCap { get; private set; }

    public string NgayCapInput
    {
        get => _ngayCapInput;
        set
        {
            var cleaned = value?.Trim() ?? string.Empty;
            if (_ngayCapInput == cleaned) return;
            _ngayCapInput = cleaned;
            NgayCap = StudentIdentityNormalizer.TryParseDate(cleaned, out var dt) ? dt : null;
            if (!SuppressCallbacks) _isManualNgayCap = !string.IsNullOrWhiteSpace(cleaned);
            OnPropertyChanged();
            OnPropertyChanged(nameof(NgayCap));
            if (!SuppressCallbacks) RowEditedCallback?.Invoke();
        }
    }

    public bool IsManualNgayCap
    {
        get => _isManualNgayCap;
        set => _isManualNgayCap = value;
    }

    public string NoiCapCode
    {
        get => _noiCapCode;
        set
        {
            var cleaned = value?.Trim() ?? string.Empty;
            if (_noiCapCode == cleaned) return;
            _noiCapCode = cleaned;
            if (!SuppressCallbacks) _isManualNoiCap = !string.IsNullOrWhiteSpace(cleaned);
            OnPropertyChanged();
            if (!SuppressCallbacks) RowEditedCallback?.Invoke();
        }
    }

    public bool IsManualNoiCap
    {
        get => _isManualNoiCap;
        set => _isManualNoiCap = value;
    }

    public string NoiCapDisplay
    {
        get => _noiCapDisplay;
        set { if (_noiCapDisplay == value) return; _noiCapDisplay = value; OnPropertyChanged(); }
    }

    public string ExcelAddressRaw
    {
        get => _excelAddressRaw;
        set
        {
            var cleaned = Regex.Replace(value?.Trim() ?? string.Empty, @"\s+", " ");
            if (_excelAddressRaw == cleaned) return;
            _excelAddressRaw = cleaned;
            OnPropertyChanged();
            if (!SuppressCallbacks) RowEditedCallback?.Invoke();
        }
    }

    public DvhcItem? MatchedDvhc
    {
        get => _matchedDvhc;
        private set
        {
            if (ReferenceEquals(_matchedDvhc, value)) return;
            _matchedDvhc = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(DvhcDisplay));
            OnPropertyChanged(nameof(MaDvhcCode));
        }
    }

    public DvhcMatchKind DvhcMatchKind
    {
        get => _dvhcMatchKind;
        private set
        {
            if (_dvhcMatchKind == value) return;
            _dvhcMatchKind = value;
            OnPropertyChanged();
        }
    }

    public string? DvhcMatchNote => _dvhcMatchNote;

    public string DvhcDisplay =>
        _matchedDvhc is not null
            ? _matchedDvhc.DisplayLabel
            : "⚠ Chưa khớp ĐVHC — bấm '📍 Chọn…'";

    public string MaDvhcCode => _matchedDvhc?.MaDvhc ?? "—";

    public string GhiChu
    {
        get => _ghiChu;
        set
        {
            var cleaned = value?.Trim() ?? string.Empty;
            if (_ghiChu == cleaned) return;
            _ghiChu = cleaned;
            OnPropertyChanged();
        }
    }

    public string CanBoTuyenSinh
    {
        get => _canBoTuyenSinh;
        set
        {
            var cleaned = value?.Trim() ?? string.Empty;
            if (_canBoTuyenSinh == cleaned) return;
            _canBoTuyenSinh = cleaned;
            OnPropertyChanged();
        }
    }

    public string GplxSo
    {
        get => _gplxSo;
        set
        {
            var cleaned = value?.Trim() ?? string.Empty;
            if (_gplxSo == cleaned) return;
            _gplxSo = cleaned;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasExcelGplx));
            OnPropertyChanged(nameof(GplxPreviewDisplay));
        }
    }

    public DateTime? GplxNgayCap { get; private set; }

    public string GplxNgayCapInput
    {
        get => _gplxNgayCapInput;
        set
        {
            var cleaned = value?.Trim() ?? string.Empty;
            if (_gplxNgayCapInput == cleaned) return;
            _gplxNgayCapInput = cleaned;
            GplxNgayCap = StudentIdentityNormalizer.TryParseDate(cleaned, out var dt) ? dt : null;
            OnPropertyChanged();
            OnPropertyChanged(nameof(GplxNgayCap));
            OnPropertyChanged(nameof(GplxPreviewDisplay));
        }
    }

    public string GplxHangRaw
    {
        get => _gplxHangRaw;
        set
        {
            var cleaned = value?.Trim() ?? string.Empty;
            if (_gplxHangRaw == cleaned) return;
            _gplxHangRaw = cleaned;
            OnPropertyChanged();
            OnPropertyChanged(nameof(GplxPreviewDisplay));
        }
    }

    public bool HasExcelGplx => !string.IsNullOrWhiteSpace(_gplxSo);

    public bool UsesUpgradeGplxPlaceholder
    {
        get => _usesUpgradeGplxPlaceholder;
        set
        {
            if (_usesUpgradeGplxPlaceholder == value) return;
            _usesUpgradeGplxPlaceholder = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(GplxPreviewDisplay));
        }
    }

    public string GplxPreviewDisplay
    {
        get
        {
            if (HasExcelGplx)
            {
                var resolved = UpgradeCourseHelper.ResolveGplxClassForIssueDate(_gplxHangRaw, GplxNgayCap);
                var kindLabel = GplxNgayCap is DateTime d && d.Year >= 2025 ? "Mới" : "Cũ";
                var datePart = GplxNgayCap is DateTime dt ? $" · {dt:dd/MM/yyyy}" : string.Empty;
                var clsPart = string.IsNullOrWhiteSpace(resolved) ? string.Empty : $"{resolved} [{kindLabel}] · ";
                return $"{clsPart}{_gplxSo}{datePart}";
            }
            return _usesUpgradeGplxPlaceholder ? "⚠ Trống GPLX (Placeholder)" : "—";
        }
    }

    public void NotifyGplxDisplayChanged()
    {
        OnPropertyChanged(nameof(HasExcelGplx));
        OnPropertyChanged(nameof(GplxPreviewDisplay));
    }

    public StudentAdmissionRowStatus Status
    {
        get => _status;
        private set
        {
            if (_status == value) return;
            _status = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CanImport));
            OnPropertyChanged(nameof(StatusCode));
            OnPropertyChanged(nameof(StatusBadge));
        }
    }

    public string StatusCode => Status switch
    {
        StudentAdmissionRowStatus.ValidReady => "VALID",
        StudentAdmissionRowStatus.ValidWithNote => "NOTE",
        _ => "ERROR"
    };

    public string StatusBadge => Status switch
    {
        StudentAdmissionRowStatus.ValidReady => "✔ Sẵn sàng",
        StudentAdmissionRowStatus.ValidWithNote => "✔ Hợp lệ (Lưu ý)",
        _ => "✖ Cần kiểm tra"
    };

    public string IssuesText
    {
        get => _issuesText;
        private set { if (_issuesText == value) return; _issuesText = value; OnPropertyChanged(); }
    }

    public void ApplyDvhcMatch(DvhcMatchResult result)
    {
        MatchedDvhc = result.Item;
        DvhcMatchKind = result.Kind;
        _dvhcMatchNote = result.Note;
        OnPropertyChanged(nameof(DvhcMatchNote));
    }

    public void SetEvaluatedState(StudentAdmissionRowStatus status, string issuesText, bool autoSelectIfNewlyValid = false)
    {
        var wasInvalid = !CanImport;
        Status = status;
        IssuesText = issuesText;
        if (CanImport)
        {
            IsForceSelectedByUser = false;
            if (autoSelectIfNewlyValid && wasInvalid && !_isSelectedToImport)
            {
                _isSelectedToImport = true;
                OnPropertyChanged(nameof(IsSelectedToImport));
            }
        }
        else if (_isSelectedToImport && !IsForceSelectedByUser)
        {
            _isSelectedToImport = false;
            OnPropertyChanged(nameof(IsSelectedToImport));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}

public static class VietnameseCccdHelper
{
    public static bool TryDetectGenderFromCccd(string? rawCccd, out string genderDisplay, out int? expectedFullBirthYear)
    {
        genderDisplay = string.Empty;
        expectedFullBirthYear = null;

        var norm = StudentIdentityNormalizer.NormalizeIdCard(rawCccd);
        if (norm.Length != 12 || !norm.All(char.IsDigit))
            return false;

        var genderDigit = norm[3] - '0';
        genderDisplay = (genderDigit % 2 == 0) ? "Nam" : "Nữ";

        if (int.TryParse(norm.AsSpan(4, 2), NumberStyles.None, CultureInfo.InvariantCulture, out var yy))
        {
            var centuryBase = (genderDigit / 2) switch
            {
                0 => 1900,
                1 => 2000,
                2 => 2100,
                3 => 2200,
                _ => 2300
            };
            expectedFullBirthYear = centuryBase + yy;
        }

        return true;
    }

    public static string FormatSoHoSo(int number) =>
        number < 1000
            ? number.ToString("D3", CultureInfo.InvariantCulture)
            : number.ToString(CultureInfo.InvariantCulture);

    public static string NormalizeUpperFullName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return string.Empty;
        var collapsed = Regex.Replace(name.Normalize(NormalizationForm.FormC).Trim(), @"\s+", " ");
        return CultureInfo.GetCultureInfo("vi-VN").TextInfo.ToUpper(collapsed);
    }
}

public static class VietnameseNameSorter
{
    private static readonly CompareInfo ViCompare = CultureInfo.GetCultureInfo("vi-VN").CompareInfo;

    public static (string GivenName, string MiddleName, string FamilyName) SplitNameParts(string? fullName)
    {
        if (string.IsNullOrWhiteSpace(fullName))
            return (string.Empty, string.Empty, string.Empty);

        var parts = fullName.Normalize(NormalizationForm.FormC)
            .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        return parts.Length switch
        {
            0 => (string.Empty, string.Empty, string.Empty),
            1 => (parts[0], string.Empty, string.Empty),
            2 => (parts[1], string.Empty, parts[0]),
            _ => (parts[^1], string.Join(' ', parts[1..^1]), parts[0])
        };
    }

    public static int CompareVietnameseFullNames(string? first, string? second)
    {
        var a = SplitNameParts(first);
        var b = SplitNameParts(second);

        var cmpGiven = ViCompare.Compare(a.GivenName, b.GivenName, CompareOptions.IgnoreCase);
        if (cmpGiven != 0) return cmpGiven;

        var cmpMiddle = ViCompare.Compare(a.MiddleName, b.MiddleName, CompareOptions.IgnoreCase);
        if (cmpMiddle != 0) return cmpMiddle;

        return ViCompare.Compare(a.FamilyName, b.FamilyName, CompareOptions.IgnoreCase);
    }
}

public sealed class DvhcMatcher
{
    // Canonicalize old-style vs new-style Vietnamese tone placements so "Thanh Hoá" == "Thanh Hóa", "Lệ Thuỷ" == "Lệ Thủy"
    private static readonly (string Variant, string Canonical)[] TonePairs =
    [
        ("oà", "òa"), ("oá", "óa"), ("oả", "ỏa"), ("oã", "õa"), ("oạ", "ọa"),
        ("oè", "òe"), ("oé", "óe"), ("oẻ", "ỏe"), ("oẽ", "õe"), ("oẹ", "ọe"),
        ("uỳ", "ùy"), ("uý", "úy"), ("uỷ", "ủy"), ("uỹ", "ũy"), ("uỵ", "ụy")
    ];

    private static readonly string[] ProvincePrefixes =
    [
        "tỉnh ", "thành phố trực thuộc trung ương ", "thành phố ", "tp. ", "tp ",
        "tinh ", "thanh pho ", "t.p "
    ];

    private static readonly string[] WardPrefixes =
    [
        "phường ", "xã ", "thị trấn ", "đặc khu ", "tt. ", "tt ", "p. ", "x. ",
        "phuong ", "xa ", "thi tran ", "dac khu "
    ];

    private readonly IReadOnlyList<DvhcItem> _catalog;
    private readonly Dictionary<string, List<DvhcItem>> _byExactWardAndProvince = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<DvhcItem>> _byCoreWardAndProvince = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<DvhcItem>> _byUnsignedWardAndProvince = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<DvhcItem>> _byUnsignedCoreAndProvince = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DvhcItem> _byCompositeOrCode = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DvhcItem> _manualOverrides = new(StringComparer.Ordinal);

    public IReadOnlyList<DvhcItem> Catalog => _catalog;

    public DvhcMatcher(IEnumerable<DvhcItem> items)
    {
        _catalog = items.ToList();

        foreach (var item in _catalog)
        {
            _byCompositeOrCode.TryAdd(item.CompositeKey, item);
            _byCompositeOrCode.TryAdd(item.MaDvhc, item);

            var provToned = NormalizeProvinceToned(item.ProvinceName);
            var provUnsigned = StripAccents(provToned);
            if (string.IsNullOrWhiteSpace(provUnsigned) && !string.IsNullOrWhiteSpace(item.TenDayDu))
            {
                var idx = item.TenDayDu.LastIndexOf(',');
                if (idx >= 0 && idx + 1 < item.TenDayDu.Length)
                {
                    provToned = NormalizeProvinceToned(item.TenDayDu[(idx + 1)..]);
                    provUnsigned = StripAccents(provToned);
                }
            }

            var wardRaw = !string.IsNullOrWhiteSpace(item.TenDvhc)
                ? item.TenDvhc
                : ExtractWardFromTenDayDu(item.TenDayDu);

            var wardToned = NormalizeTonedLower(wardRaw);
            var wardCoreToned = StripWardPrefix(wardToned);
            var wardUnsigned = StripAccents(wardToned);
            var wardCoreUnsigned = StripWardPrefix(wardUnsigned);

            if (!string.IsNullOrWhiteSpace(wardToned) && !string.IsNullOrWhiteSpace(provToned))
            {
                AddIndex(_byExactWardAndProvince, $"{wardToned}|{provToned}", item);
                // Also index against unsigned province in case only province lacks accents
                AddIndex(_byExactWardAndProvince, $"{wardToned}|{provUnsigned}", item);
            }

            if (!string.IsNullOrWhiteSpace(wardCoreToned) && !string.IsNullOrWhiteSpace(provToned))
            {
                AddIndex(_byCoreWardAndProvince, $"{wardCoreToned}|{provToned}", item);
                AddIndex(_byCoreWardAndProvince, $"{wardCoreToned}|{provUnsigned}", item);
            }

            if (!string.IsNullOrWhiteSpace(wardUnsigned) && !string.IsNullOrWhiteSpace(provUnsigned))
            {
                AddIndex(_byUnsignedWardAndProvince, $"{wardUnsigned}|{provUnsigned}", item);
            }

            if (!string.IsNullOrWhiteSpace(wardCoreUnsigned) && !string.IsNullOrWhiteSpace(provUnsigned))
            {
                AddIndex(_byUnsignedCoreAndProvince, $"{wardCoreUnsigned}|{provUnsigned}", item);
            }
        }
    }

    public void SetManualOverride(string? rawAddress, DvhcItem chosen)
    {
        var key = NormalizeTonedLower(rawAddress);
        if (!string.IsNullOrWhiteSpace(key))
            _manualOverrides[key] = chosen;
    }

    public void ClearManualOverrides() => _manualOverrides.Clear();

    public DvhcMatchResult Match(string? rawAddress)
    {
        if (string.IsNullOrWhiteSpace(rawAddress))
            return new DvhcMatchResult(null, DvhcMatchKind.Unmatched, "Địa chỉ thường trú trong file Excel đang trống.");

        var trimmed = rawAddress.Trim();

        // Direct code lookup if user typed numeric MaDvhc directly (e.g. "18880" or "44|18880")
        if (_byCompositeOrCode.TryGetValue(trimmed, out var directCode))
            return new DvhcMatchResult(directCode, DvhcMatchKind.Exact, null);

        var normKey = NormalizeTonedLower(trimmed);
        if (_manualOverrides.TryGetValue(normKey, out var manual))
            return new DvhcMatchResult(manual, DvhcMatchKind.ManualOverride, null);

        var segments = trimmed
            .Split([',', ';', '-'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .ToArray();

        // Prefer comma-only split first if comma exists (so hyphenated names like "Phan Rang - Tháp Chàm" stay intact!)
        if (trimmed.Contains(','))
        {
            segments = trimmed
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .ToArray();
        }

        if (segments.Length < 2)
        {
            return new DvhcMatchResult(
                null,
                DvhcMatchKind.Unmatched,
                $"Địa chỉ '{trimmed}' thiếu tên Tỉnh/Thành (cần dạng 'Xã/Phường ..., Tỉnh ...'). Hãy bấm '📍 Chọn…'.");
        }

        var provinceSegment = segments[^1];
        var provToned = NormalizeProvinceToned(provinceSegment);
        var provUnsigned = StripAccents(provToned);

        // Candidate ward segments:
        // In 3-part addresses like "Trường Ninh, Xã Trường Ninh, Quảng Trị", check segments[^2] first,
        // and also any earlier segment that explicitly starts with Xã/Phường/Thị trấn.
        var candidateWards = new List<string> { segments[^2] };
        for (var i = segments.Length - 3; i >= 0; i--)
        {
            var segLower = NormalizeTonedLower(segments[i]);
            if (HasExplicitWardPrefix(segLower))
                candidateWards.Add(segments[i]);
        }

        // Tier 1: Exact Vietnamese tone match (with ward prefix preserved, e.g. "xã trường ninh|quảng trị")
        foreach (var cand in candidateWards)
        {
            var wardToned = NormalizeTonedLower(cand);
            if (TryUnique(_byExactWardAndProvince, $"{wardToned}|{provToned}", out var exact) ||
                TryUnique(_byExactWardAndProvince, $"{wardToned}|{provUnsigned}", out exact))
            {
                return new DvhcMatchResult(exact, DvhcMatchKind.Exact, null);
            }
        }

        // Tier 2: Core ward name with exact Vietnamese tones (e.g. "Đồng Hới, Quảng Trị" -> "Phường Đồng Hới, Tỉnh Quảng Trị")
        foreach (var cand in candidateWards)
        {
            var wardCoreToned = StripWardPrefix(NormalizeTonedLower(cand));
            if (TryUnique(_byCoreWardAndProvince, $"{wardCoreToned}|{provToned}", out var coreMatch) ||
                TryUnique(_byCoreWardAndProvince, $"{wardCoreToned}|{provUnsigned}", out coreMatch))
            {
                return new DvhcMatchResult(coreMatch, DvhcMatchKind.CoreName, null);
            }
        }

        // Tier 3: Unsigned / tone-insensitive unique fallback within the exact province
        // Handles real Excel typos like "Xã Lê Thủy, Quảng Trị" -> "Xã Lệ Thủy, Tỉnh Quảng Trị"!
        foreach (var cand in candidateWards)
        {
            var wardUnsigned = StripAccents(NormalizeTonedLower(cand));
            if (TryUnique(_byUnsignedWardAndProvince, $"{wardUnsigned}|{provUnsigned}", out var unsignedExact))
            {
                return new DvhcMatchResult(
                    unsignedExact,
                    DvhcMatchKind.UnsignedFallback,
                    $"Đã tự khớp dấu ĐVHC: '{cand}' → '{unsignedExact.DisplayLabel}'");
            }

            var wardCoreUnsigned = StripWardPrefix(wardUnsigned);
            if (TryUnique(_byUnsignedCoreAndProvince, $"{wardCoreUnsigned}|{provUnsigned}", out var unsignedCore))
            {
                return new DvhcMatchResult(
                    unsignedCore,
                    DvhcMatchKind.UnsignedFallback,
                    $"Đã tự khớp ĐVHC: '{cand}' → '{unsignedCore.DisplayLabel}'");
            }
        }

        return new DvhcMatchResult(
            null,
            DvhcMatchKind.Unmatched,
            $"Chưa tìm thấy '{trimmed}' trong bảng DM_DVHC. Hãy bấm '📍 Chọn…' để gán đơn vị hành chính.");
    }

    public static string ExtractCleanProvinceName(string? rawProvinceOrTenDayDu)
    {
        if (string.IsNullOrWhiteSpace(rawProvinceOrTenDayDu)) return string.Empty;
        var text = rawProvinceOrTenDayDu.Trim();
        var commaIdx = text.LastIndexOf(',');
        if (commaIdx >= 0 && commaIdx + 1 < text.Length)
            text = text[(commaIdx + 1)..].Trim();

        foreach (var prefix in new[] { "Tỉnh ", "Thành phố trực thuộc trung ương ", "Thành phố ", "TP. ", "TP " })
        {
            if (text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return text[prefix.Length..].Trim();
        }
        return text;
    }

    public static string NormalizeSearchText(string? input) => StripAccents(NormalizeTonedLower(input));

    internal static string NormalizeTonedLower(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return string.Empty;
        var s = input.Normalize(NormalizationForm.FormC).ToLowerInvariant();
        s = Regex.Replace(s, @"[,.;:()\[\]/\\\-]+", " ");
        s = Regex.Replace(s, @"\s+", " ").Trim();
        foreach (var (variant, canonical) in TonePairs)
        {
            if (s.Contains(variant, StringComparison.Ordinal))
                s = s.Replace(variant, canonical, StringComparison.Ordinal);
        }
        return s;
    }

    private static string NormalizeProvinceToned(string? rawProvince)
    {
        var s = NormalizeTonedLower(rawProvince);
        foreach (var p in ProvincePrefixes)
        {
            if (s.StartsWith(p, StringComparison.Ordinal))
            {
                s = s[p.Length..].Trim();
                break;
            }
        }
        // Handle common alias "tp hcm" / "hcm" -> "hồ chí minh"
        if (s is "hcm" or "tp hcm" or "tphcm") return "hồ chí minh";
        if (s is "brvt" or "ba ria vung tau") return "bà rịa vũng tàu";
        return s;
    }

    private static bool HasExplicitWardPrefix(string wardLower) =>
        WardPrefixes.Any(p => wardLower.StartsWith(p, StringComparison.Ordinal));

    private static string StripWardPrefix(string wardLower)
    {
        foreach (var p in WardPrefixes)
        {
            if (wardLower.StartsWith(p, StringComparison.Ordinal))
                return wardLower[p.Length..].Trim();
        }
        return wardLower;
    }

    private static string ExtractWardFromTenDayDu(string? tenDayDu)
    {
        if (string.IsNullOrWhiteSpace(tenDayDu)) return string.Empty;
        var idx = tenDayDu.IndexOf(',');
        return idx > 0 ? tenDayDu[..idx].Trim() : tenDayDu.Trim();
    }

    private static string StripAccents(string input)
    {
        if (string.IsNullOrWhiteSpace(input)) return string.Empty;
        var decomposed = input.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var ch in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark)
                continue;
            sb.Append(ch switch
            {
                'đ' => 'd',
                'Đ' => 'd',
                _ => ch
            });
        }
        return Regex.Replace(sb.ToString().Normalize(NormalizationForm.FormC), @"\s+", " ").Trim();
    }

    private static void AddIndex(Dictionary<string, List<DvhcItem>> index, string key, DvhcItem item)
    {
        if (!index.TryGetValue(key, out var list))
            index[key] = list = [];
        if (!list.Any(existing => existing.CompositeKey.Equals(item.CompositeKey, StringComparison.OrdinalIgnoreCase)))
            list.Add(item);
    }

    private static bool TryUnique(Dictionary<string, List<DvhcItem>> index, string key, [NotNullWhen(true)] out DvhcItem? match)
    {
        if (index.TryGetValue(key, out var list) && list.Count == 1)
        {
            match = list[0];
            return true;
        }
        match = null;
        return false;
    }
}
