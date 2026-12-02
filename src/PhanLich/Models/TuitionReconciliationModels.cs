using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace PhanLich.Models;

public sealed record TuitionPaidExcelRow(
    string SheetName,
    int RowNumber,
    string MaSV,
    string HoVaTen,
    DateTime? NgaySinh,
    string NgaySinhRaw,
    int? NamSinh,
    string SoCCCD,
    string LopHocRaw,
    string ShortClassCode,
    string SoDienThoai,
    string HoKhauThuongTru,
    string CanBoTuyenSinh,
    string GhiChuFileNopTien,
    string HocPhiDot1);

public sealed record UnmatchedTuitionExcelRow(
    string SheetAndRow,
    string HoVaTen,
    string NgaySinhRaw,
    string SoCCCD,
    string LopHocRaw,
    string ShortClassCode,
    string SoDienThoai,
    string CanBoTuyenSinh,
    string Reason);

public enum TuitionMatchStatus
{
    NotLoadedYet,
    UnpaidNotFound,
    PaidPartialMismatch,
    PaidExactMatch
}

public sealed record TuitionReconciliationSummary(
    int TotalCourseStudents,
    int PaidExactCount,
    int PaidPartialCount,
    int UnpaidCount,
    int SelectedForExportCount,
    int UnmatchedPaidFileRowsCount)
{
    public int TotalPaidCount => PaidExactCount + PaidPartialCount;
}

public static class TuitionClassCodeParser
{
    /// <summary>
    /// Extracts the short class code from a course-class string in the tuition file.
    /// Examples:
    /// - "B02K234C29" -> "C29"
    /// - "B02K234CDV" -> "DV"
    /// - "B02K234BDV" -> "DV"
    /// - "B02K234DV"  -> "DV"
    /// - "B02K234C1"  -> "C1"
    /// - "C1K154A3"   -> "A3"
    /// </summary>
    public static string ExtractShortClassCode(string? rawLopHoc)
    {
        if (string.IsNullOrWhiteSpace(rawLopHoc))
            return string.Empty;

        var trimmed = rawLopHoc.Trim();
        var compact = Regex.Replace(trimmed.ToUpperInvariant(), @"[\s._\-/]+", "");
        if (string.IsNullOrWhiteSpace(compact))
            return string.Empty;

        // Match standard Vietnamese driving school course-class code: <Hang>K<KhoaNumber><ClassSuffix>
        // e.g. B02K234C29, B02K234CDV, BK234B1, C1K154A3, B01K122D
        var courseMatch = Regex.Match(compact, @"^[A-Z0-9]*?K\d+(?<suffix>[A-Z0-9]*)$", RegexOptions.CultureInvariant);
        if (courseMatch.Success)
        {
            var suffix = courseMatch.Groups["suffix"].Value;
            if (string.IsNullOrWhiteSpace(suffix))
                return string.Empty;

            if (suffix.EndsWith("DV", StringComparison.OrdinalIgnoreCase))
                return "DV";

            if (suffix.EndsWith("LK", StringComparison.OrdinalIgnoreCase))
                return "LK";

            return suffix;
        }

        if (compact.EndsWith("DV", StringComparison.OrdinalIgnoreCase) ||
            StudentIdentityNormalizer.NormalizeUnsignedName(trimmed).Contains("DICH VU", StringComparison.Ordinal))
        {
            return "DV";
        }

        if (compact.EndsWith("LK", StringComparison.OrdinalIgnoreCase) ||
            StudentIdentityNormalizer.NormalizeUnsignedName(trimmed).Contains("LIEN KET", StringComparison.Ordinal))
        {
            return "LK";
        }

        return trimmed.ToUpperInvariant();
    }
}

public sealed class TuitionReconciliationPreviewRow : INotifyPropertyChanged
{
    private bool _isSelectedForExport;
    private string _diaChiThuongTru = string.Empty;
    private string _soDienThoaiExport = string.Empty;
    private string _ghiChuExport = string.Empty;
    private TuitionMatchStatus _status = TuitionMatchStatus.NotLoadedYet;
    private string _matchDetail = "Chưa nạp file danh sách đã nộp tiền.";

    public int Stt { get; init; }
    public CourseStudentRecord Student { get; init; } = null!;
    public TuitionPaidExcelRow? MatchedExcelRow { get; private set; }

    // Columns derived from software DB (matching File 2 layout)
    public string HoVaTen => Student.HoVaTen;
    public string NgaySinhDisplay => Student.NgaySinhDisplay;
    public int? NamSinh => Student.BirthYear;
    public string GioiTinh => Student.GioiTinh;
    public string SoCCCD => Student.SoCCCD;
    public string MaDK => Student.MaDK;
    public string HangDaoTao => Student.HangDaoTao;

    public string DiaChiThuongTru
    {
        get => _diaChiThuongTru;
        set
        {
            var trimmed = value?.Trim() ?? string.Empty;
            if (_diaChiThuongTru == trimmed) return;
            _diaChiThuongTru = trimmed;
            OnPropertyChanged();
        }
    }

    public string LopGocTrongFile => MatchedExcelRow?.LopHocRaw ?? "—";
    public string CanBoTuyenSinh => MatchedExcelRow?.CanBoTuyenSinh ?? string.Empty;
    public string ViTriFileNopTien => MatchedExcelRow is null
        ? "—"
        : $"{MatchedExcelRow.SheetName}#{MatchedExcelRow.RowNumber}";

    public bool IsSelectedForExport
    {
        get => _isSelectedForExport;
        set
        {
            if (_isSelectedForExport == value) return;
            _isSelectedForExport = value;
            OnPropertyChanged();
        }
    }

    public string SoDienThoaiExport
    {
        get => _soDienThoaiExport;
        set
        {
            var cleaned = value?.Trim() ?? string.Empty;
            if (_soDienThoaiExport == cleaned) return;
            _soDienThoaiExport = cleaned;
            OnPropertyChanged();
        }
    }

    public string GhiChuExport
    {
        get => _ghiChuExport;
        set
        {
            var trimmed = value?.Trim() ?? string.Empty;
            if (_ghiChuExport == trimmed) return;
            _ghiChuExport = trimmed;
            OnPropertyChanged();
        }
    }

    public TuitionMatchStatus Status
    {
        get => _status;
        private set
        {
            if (_status == value) return;
            _status = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(StatusCode));
            OnPropertyChanged(nameof(StatusBadge));
            OnPropertyChanged(nameof(IsPaid));
        }
    }

    public bool IsPaid => Status is TuitionMatchStatus.PaidExactMatch or TuitionMatchStatus.PaidPartialMismatch;

    public string StatusCode => Status switch
    {
        TuitionMatchStatus.PaidExactMatch => "PAID_EXACT",
        TuitionMatchStatus.PaidPartialMismatch => "PAID_PARTIAL",
        TuitionMatchStatus.UnpaidNotFound => "UNPAID",
        _ => "NOT_LOADED"
    };

    public string StatusBadge => Status switch
    {
        TuitionMatchStatus.PaidExactMatch => "✔ Đã nộp (Đủ 3 TT)",
        TuitionMatchStatus.PaidPartialMismatch => "⚠ Đã nộp (Lệch nhẹ 1 TT)",
        TuitionMatchStatus.UnpaidNotFound => "✖ Chưa nộp tiền",
        _ => "⏳ Chưa đối soát"
    };

    public string MatchDetail
    {
        get => _matchDetail;
        private set
        {
            if (_matchDetail == value) return;
            _matchDetail = value;
            OnPropertyChanged();
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public void ApplyDefaultFromDbOnly()
    {
        MatchedExcelRow = null;
        Status = TuitionMatchStatus.NotLoadedYet;
        DiaChiThuongTru = Student.DiaChiThuongTru;
        SoDienThoaiExport = Student.SoDienThoai;
        GhiChuExport = Student.GhiChu;
        IsSelectedForExport = false;
        MatchDetail = "Chưa nạp file danh sách đã nộp tiền.";
        NotifyMatchedProperties();
    }

    public void ApplyMatchResult(
        TuitionPaidExcelRow? matchedRow,
        TuitionMatchStatus status,
        string detail,
        bool fillPhoneFromExcelWhenDbEmpty,
        bool extractShortClassIntoNote,
        bool autoSelectForExport)
    {
        MatchedExcelRow = matchedRow;
        Status = status;
        MatchDetail = detail;
        DiaChiThuongTru = Student.DiaChiThuongTru;

        if (matchedRow is not null)
        {
            SoDienThoaiExport = !string.IsNullOrWhiteSpace(Student.SoDienThoai)
                ? Student.SoDienThoai
                : (fillPhoneFromExcelWhenDbEmpty ? matchedRow.SoDienThoai : string.Empty);

            if (extractShortClassIntoNote)
            {
                GhiChuExport = !string.IsNullOrWhiteSpace(matchedRow.ShortClassCode)
                    ? matchedRow.ShortClassCode
                    : Student.GhiChu;
            }
            else
            {
                GhiChuExport = !string.IsNullOrWhiteSpace(matchedRow.LopHocRaw)
                    ? matchedRow.LopHocRaw
                    : Student.GhiChu;
            }
        }
        else
        {
            SoDienThoaiExport = Student.SoDienThoai;
            GhiChuExport = Student.GhiChu;
        }

        IsSelectedForExport = autoSelectForExport;
        NotifyMatchedProperties();
    }

    private void NotifyMatchedProperties()
    {
        OnPropertyChanged(nameof(LopGocTrongFile));
        OnPropertyChanged(nameof(CanBoTuyenSinh));
        OnPropertyChanged(nameof(ViTriFileNopTien));
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
