using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

namespace PhanLich.Models;

public sealed record LegacyCourseSourceInfo(
    string MaKH,
    string TenKH,
    string MaCSDT,
    string MaSoGTVT,
    string HangGPLX,
    string HangDT,
    DateTime? NgayKG,
    DateTime? NgayBG,
    int StudentCount,
    int VehicleScheduleCount,
    int TeacherScheduleCount)
{
    public string DisplayLabel =>
        $"{MaKH} - {TenKH} · Hạng: {HangGPLX} ({StudentCount} HV)";

    public bool HasAnySchedules => VehicleScheduleCount > 0 || TeacherScheduleCount > 0;
}

public sealed record LegacyMaDkConflictItem(
    string SourceMaDK,
    string TargetMaDK,
    string SourceHoVaTen,
    string SourceCCCD,
    string ExistingTargetHoVaTen,
    string ExistingTargetCCCD,
    string ExistingTargetMaKH,
    bool IsSamePerson)
{
    public string SummaryLine => IsSamePerson
        ? $"[Đã có - Cùng HV] {SourceMaDK} → {TargetMaDK}: {SourceHoVaTen} (CCCD: {SourceCCCD}) đã tồn tại ở khóa {ExistingTargetMaKH}"
        : $"[XUNG ĐỘT KHÁC NGƯỜI] {SourceMaDK} → {TargetMaDK}: nguồn='{SourceHoVaTen}' ({SourceCCCD}) ≠ đích='{ExistingTargetHoVaTen}' ({ExistingTargetCCCD}, khóa {ExistingTargetMaKH})";
}

public sealed record LegacySameDaySiblingWarning(
    string CheckedDatabase,
    string DateTokenYyyyMmDd,
    int ExistingCount,
    string MinMaDK,
    string MaxMaDK)
{
    public string FormattedDate =>
        DateTime.TryParseExact(DateTokenYyyyMmDd, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)
            : DateTokenYyyyMmDd;

    public string SummaryLine =>
        $"DB '{CheckedDatabase}' đã có {ExistingCount} hồ sơ ngày {FormattedDate} (dải {MinMaDK} → {MaxMaDK})";

    public int MaxDailySequence =>
        LegacyCourseCodeTransformer.TryExtractMaDkSequence(MaxMaDK, out _, out var seq) ? seq : 0;
}

public enum LegacyChonInGplxMode
{
    Auto = 0,
    Oto2 = 2,
    XeMay3 = 3,
    KeepSource = 99
}

public enum LegacyStudentComparisonStatus
{
    Matched = 0,
    MissingInTarget = 1,
    ExtraInTarget = 2,
    FieldMismatch = 3
}

public sealed record LegacyStudentComparisonRow(
    LegacyStudentComparisonStatus Status,
    string SoHoSo,
    string SourceMaDK,
    string TargetMaDK,
    string HoVaTen,
    string SoCCCD,
    string NgaySinh,
    string TargetChonInGplx,
    bool HasExpectedChonIn,
    bool SourceHasPhoto,
    bool TargetHasPhoto,
    string PhotoStatusLabel,
    string DifferenceNotes)
{
    public string StatusLabel => Status switch
    {
        LegacyStudentComparisonStatus.Matched => "✔ Khớp",
        LegacyStudentComparisonStatus.MissingInTarget => "✖ Thiếu ở DB cũ",
        LegacyStudentComparisonStatus.ExtraInTarget => "➕ Dư ở DB cũ",
        _ => "⚠ Lệch thông tin"
    };

    public bool HasAnyIssue => Status != LegacyStudentComparisonStatus.Matched;
    public bool IsMissingPhotoInTarget => SourceHasPhoto && !TargetHasPhoto;
}

public sealed record LegacyCourseComparisonReport(
    string SourceDatabase,
    string TargetDatabase,
    string SourceMaKH,
    string SourceTenKH,
    string SourceHangGPLX,
    string? TargetMaKH,
    string TargetTenKH,
    string TargetHangGPLX,
    bool TargetCourseExists,
    string DetectionMethod,
    int ExpectedChonInGplx,
    int SourceStudentCount,
    int TargetStudentCount,
    int MatchedStudentCount,
    int MissingInTargetCount,
    int ExtraInTargetCount,
    int FieldMismatchCount,
    int SourceGplxCount,
    int TargetGplxCount,
    int SourceGiayToCount,
    int TargetGiayToCount,
    int SourcePhotoCount,
    int TargetPhotoCount,
    int TargetCorrectChonInCount,
    int TargetWrongChonInCount,
    IReadOnlyList<string> CourseHeaderDifferences,
    IReadOnlyList<LegacyStudentComparisonRow> StudentRows)
{
    public bool IsIdentical =>
        TargetCourseExists &&
        CourseHeaderDifferences.Count == 0 &&
        MissingInTargetCount == 0 &&
        ExtraInTargetCount == 0 &&
        FieldMismatchCount == 0 &&
        SourceGplxCount == TargetGplxCount &&
        SourceGiayToCount == TargetGiayToCount &&
        TargetWrongChonInCount == 0;
}

public sealed record LegacyCoursePreflightReport(
    LegacyCourseSourceInfo SourceCourse,
    string SourceDatabase,
    string TargetDatabase,
    string SourceHangGplx,
    string ResolvedNewClassToken,
    string Step2MaKH,
    string InitialStep3MaKH,
    string FinalMaKH,
    bool WasMaKhIncremented,
    string TargetCsdt,
    string TargetMaSoGtvt,
    string TargetImageRoot,
    int PhotoCountWithPath,
    IReadOnlyList<LegacyMaDkConflictItem> MaDkConflicts,
    IReadOnlyList<LegacySameDaySiblingWarning> SameDaySiblingWarnings,
    int? PlannedChonInGplx = null)
{
    public bool HasHardDifferentPersonConflicts => MaDkConflicts.Any(c => !c.IsSamePerson);
    public bool HasSamePersonDuplicates => MaDkConflicts.Any(c => c.IsSamePerson);
    public int HardConflictCount => MaDkConflicts.Count(c => !c.IsSamePerson);
    public int SamePersonDuplicateCount => MaDkConflicts.Count(c => c.IsSamePerson);
}

public sealed record LegacyCourseCopyOptions(
    string SourceDatabase,
    string TargetDatabase,
    string SiblingNewDatabase,
    string TargetCsdt,
    string? HangGplxOverride,
    bool BackupTargetBeforeCopy,
    string BackupFolder,
    string? TargetImageRootOverride,
    bool SkipExistingSamePersonStudents = true,
    LegacyChonInGplxMode ChonInGplxMode = LegacyChonInGplxMode.Auto);

public sealed record LegacyCourseCopyResult(
    string SourceMaKH,
    string FinalMaKH,
    string TargetDatabase,
    string? BackupFilePath,
    int KhoaHocCount,
    int NguoiLxCount,
    int HoSoCount,
    int GplxCount,
    int GiayToCount,
    int SkippedSamePersonCount,
    int SkippedScheduleCount,
    int PhotosCopied,
    int PhotosAlreadyExisted,
    int PhotosFailed,
    string TargetCoursePhotoFolder,
    TimeSpan Elapsed,
    int? AppliedChonInGplx = null,
    int UpdatedChonInRowCount = 0);

public readonly record struct LegacyTargetMaKhPlan(
    string Step2MaKH,
    string InitialStep3MaKH,
    string FinalMaKH,
    bool WasIncremented);

public static class LegacyCourseCodeTransformer
{
    private static readonly Regex MaKhRegex = new(
        @"^(?<csdt>\d{4,6})K(?<yy>\d{2})(?<rest>[A-Za-z0-9\.]+)$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>
    /// Converts raw old/new GPLX class code into the token embedded in legacy MaKH
    /// (matching old.sql CreateNewMaKhoaHoc: REPLACE(MaHangMoi, '.', ''), strip trailing 'm'/'M').
    /// Examples: A1m -> A1, A.01 -> A1, A2 -> A, B11/B.01 -> B01, B12/B2 -> B, C1 -> C1, Cm -> C.
    /// </summary>
    public static string ResolveNewClassToken(string? rawHangGplx, string? dmHangGplxMaHangMoi = null)
    {
        var baseVal = !string.IsNullOrWhiteSpace(dmHangGplxMaHangMoi)
            ? dmHangGplxMaHangMoi.Trim()
            : (rawHangGplx?.Trim() ?? string.Empty);

        if (string.IsNullOrWhiteSpace(baseVal))
            return string.Empty;

        var upper = baseVal.ToUpperInvariant();
        if (upper is "A.01" or "A01" or "A1M" or "A11")
            return "A1";

        if (!string.IsNullOrWhiteSpace(dmHangGplxMaHangMoi))
        {
            var cleaned = upper.Replace(".", string.Empty);
            if (cleaned.Length > 1 && cleaned.EndsWith("M", StringComparison.Ordinal))
                cleaned = cleaned[..^1];
            return cleaned;
        }

        return upper switch
        {
            "A1" => "A1",
            "A2" or "A" or "AM" => "A",
            "B11" or "B.01" or "B01" => "B01",
            "B12" or "B1" or "B2" or "B" or "BM" => "B",
            "C1" or "C1M" => "C1",
            "CM" or "C" => "C",
            "D1" or "D1M" => "D1",
            "D2" or "D2M" or "DM" => "D2",
            "E" or "D" => "D",
            "FB2" or "BE" => "BE",
            "FC" or "CE" => "CE",
            "C1E" => "C1E",
            "D1E" => "D1E",
            "D2E" => "D2E",
            "FD" or "DE" => "DE",
            _ => Regex.Replace(upper.Replace(".", string.Empty), @"M$", string.Empty)
        };
    }

    /// <summary>
    /// Computes Step 2 (class token inserted), Step 3 (CSDT replaced), and Final MaKH (auto-incremented on collision).
    /// Fits within SQL Server varchar(13) KhoaHoc.MaKH constraint.
    /// </summary>
    public static LegacyTargetMaKhPlan BuildTargetMaKH(
        string sourceMaKH,
        string newClassToken,
        string targetCsdt,
        IReadOnlySet<string>? existingTargetMaKhs = null)
    {
        var cleanSrc = sourceMaKH?.Trim() ?? string.Empty;
        var cleanTargetCsdt = targetCsdt?.Trim() ?? string.Empty;
        var cleanToken = Regex.Replace((newClassToken ?? string.Empty).Trim().ToUpperInvariant(), @"[^A-Z0-9]", string.Empty);

        var match = MaKhRegex.Match(cleanSrc);
        if (!match.Success)
        {
            var fallbackFinal = cleanSrc.Length > 13 ? cleanSrc[..13] : cleanSrc;
            return new LegacyTargetMaKhPlan(fallbackFinal, fallbackFinal, fallbackFinal, false);
        }

        var srcCsdt = match.Groups["csdt"].Value;
        var yy = match.Groups["yy"].Value;
        var rest = match.Groups["rest"].Value;

        if (string.IsNullOrWhiteSpace(cleanTargetCsdt))
            cleanTargetCsdt = srcCsdt;

        // Extract trailing digits (handles both numeric-only 44012K261019 and already-classed 44001K26C1006)
        var digitMatch = Regex.Match(rest, @"(?<digits>\d+)$");
        var rawDigits = digitMatch.Success ? digitMatch.Groups["digits"].Value : "1";

        var step2Prefix = $"{srcCsdt}K{yy}{cleanToken}";
        var step3Prefix = $"{cleanTargetCsdt}K{yy}{cleanToken}";

        var suffixWidth = Math.Clamp(13 - step3Prefix.Length, 2, 3);
        var tailDigits = rawDigits.Length > suffixWidth ? rawDigits[^suffixWidth..] : rawDigits;
        if (!int.TryParse(tailDigits, NumberStyles.Integer, CultureInfo.InvariantCulture, out var seqNum) || seqNum < 0)
            seqNum = 1;

        var step2 = $"{step2Prefix}{seqNum.ToString($"D{suffixWidth}", CultureInfo.InvariantCulture)}";
        if (step2.Length > 13) step2 = step2[..13];

        var initialStep3 = $"{step3Prefix}{seqNum.ToString($"D{suffixWidth}", CultureInfo.InvariantCulture)}";
        if (initialStep3.Length > 13) initialStep3 = initialStep3[..13];

        var final = initialStep3;
        var incremented = false;
        if (existingTargetMaKhs is { Count: > 0 })
        {
            var guard = 0;
            while (existingTargetMaKhs.Contains(final) && guard < 999)
            {
                seqNum++;
                incremented = true;
                var fmt = seqNum.ToString($"D{suffixWidth}", CultureInfo.InvariantCulture);
                final = $"{step3Prefix}{fmt}";
                if (final.Length > 13)
                    final = $"{step3Prefix[..Math.Max(1, 13 - fmt.Length)]}{fmt}";
                guard++;
            }
        }

        return new LegacyTargetMaKhPlan(step2, initialStep3, final, incremented);
    }

    /// <summary>
    /// Guarantees exact prefix replacement for MaDK:
    /// 44012-20260706-000001 -> 44001-20260706-000001.
    /// </summary>
    public static string TransformMaDK(string sourceMaDk, string sourceCsdt, string targetCsdt)
    {
        var src = sourceMaDk?.Trim() ?? string.Empty;
        var dstCsdt = targetCsdt?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(src) || string.IsNullOrWhiteSpace(dstCsdt))
            return src;

        var dashIdx = src.IndexOf('-');
        if (dashIdx > 0)
            return $"{dstCsdt}{src[dashIdx..]}";

        var oldCsdt = sourceCsdt?.Trim() ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(oldCsdt) && src.StartsWith(oldCsdt, StringComparison.OrdinalIgnoreCase))
            return $"{dstCsdt}{src[oldCsdt.Length..]}";

        return src;
    }

    /// <summary>
    /// Extracts yyyyMMdd date segment from a MaDK like "44012-20260706-000001".
    /// </summary>
    public static string? TryExtractMaDkDateToken(string? maDk)
    {
        if (string.IsNullOrWhiteSpace(maDk)) return null;
        var parts = maDk.Trim().Split('-');
        if (parts.Length >= 2 && parts[1].Length == 8 && parts[1].All(char.IsDigit))
            return parts[1];
        return null;
    }

    /// <summary>
    /// Parses standard MaDK format "&lt;vpdk&gt;-&lt;yyyyMMdd&gt;-&lt;seq&gt;" (e.g. "44012-20261230-000045").
    /// </summary>
    public static bool TryExtractMaDkSequence(string? maDk, out string prefixWithDate, out int sequence)
    {
        prefixWithDate = string.Empty;
        sequence = 0;
        if (string.IsNullOrWhiteSpace(maDk)) return false;

        var parts = maDk.Trim().Split('-');
        if (parts.Length != 3) return false;
        if (parts[1].Length != 8 || !parts[1].All(char.IsDigit)) return false;
        if (!int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) || parsed < 0)
            return false;

        prefixWithDate = $"{parts[0]}-{parts[1]}";
        sequence = parsed;
        return true;
    }

    /// <summary>
    /// Rewrites portrait photo path under the target course folder keeping the original extension (defaults to .jp2).
    /// Preserves blank/null when the student has no portrait photo path.
    /// </summary>
    public static string BuildTargetPhotoPath(string? sourcePhotoPath, string targetCourseFolder, string targetMaDk)
    {
        if (string.IsNullOrWhiteSpace(sourcePhotoPath))
            return string.Empty;

        var ext = Path.GetExtension(sourcePhotoPath.Trim());
        if (string.IsNullOrWhiteSpace(ext))
            ext = ".jp2";

        var folder = (targetCourseFolder ?? string.Empty).Trim().TrimEnd('\\', '/');
        return string.IsNullOrWhiteSpace(folder)
            ? $"{targetMaDk}{ext}"
            : $"{folder}\\{targetMaDk}{ext}";
    }

    /// <summary>
    /// Extracts the root CSDT photo directory (parent of the course folder) from an existing DuongDanAnh.
    /// Example: "\\192.168.1.100\gplx\CSDT\44001K26A1019\44001-20261201-000001.jp2" -> "\\192.168.1.100\gplx\CSDT".
    /// </summary>
    public static string? ExtractImageRootFromPhotoPath(string? photoPath)
    {
        if (string.IsNullOrWhiteSpace(photoPath)) return null;
        var trimmed = photoPath.Trim();
        var lastSep = Math.Max(trimmed.LastIndexOf('\\'), trimmed.LastIndexOf('/'));
        if (lastSep <= 2) return null;
        var courseDir = trimmed[..lastSep];
        var parentSep = Math.Max(courseDir.LastIndexOf('\\'), courseDir.LastIndexOf('/'));
        if (parentSep <= 2) return null;
        return courseDir[..parentSep];
    }

    public static bool IsMotorcycleCourse(
        string? rawHangGplx,
        string? resolvedClassToken = null,
        string? sourceDatabase = null,
        string? sourceCsdt = null)
    {
        foreach (var candidate in new[] { resolvedClassToken, rawHangGplx })
        {
            var normalized = (candidate ?? string.Empty).Trim().ToUpperInvariant().Replace(".", string.Empty);
            if (string.IsNullOrWhiteSpace(normalized))
                continue;

            if (normalized is "A" or "A1" or "A01" or "A1M" or "A11" or "A2" or "A3" or "A4" or "AM" or "B1M")
                return true;

            if (normalized.StartsWith('B') ||
                normalized.StartsWith('C') ||
                normalized.StartsWith('D') ||
                normalized.StartsWith('E') ||
                normalized.StartsWith('F'))
                return false;
        }

        if (!string.IsNullOrWhiteSpace(sourceDatabase) &&
            sourceDatabase.Contains("MOTO", StringComparison.OrdinalIgnoreCase))
            return true;

        if (string.Equals(sourceCsdt?.Trim(), "44012", StringComparison.OrdinalIgnoreCase))
            return true;

        return false;
    }

    public static int? ResolveTargetChonInGplx(
        LegacyChonInGplxMode mode,
        string? rawHangGplx,
        string? resolvedClassToken = null,
        string? sourceDatabase = null,
        string? sourceCsdt = null) => mode switch
    {
        LegacyChonInGplxMode.Oto2 => 2,
        LegacyChonInGplxMode.XeMay3 => 3,
        LegacyChonInGplxMode.KeepSource => null,
        _ => IsMotorcycleCourse(rawHangGplx, resolvedClassToken, sourceDatabase, sourceCsdt) ? 3 : 2
    };

    public static string DescribeChonInGplx(int? value) => value switch
    {
        2 => "'2' (Ô tô)",
        3 => "'3' (Xe máy)",
        _ => "Giữ nguyên"
    };

    public static LegacyChonInGplxMode ParseChonInMode(string? text) => (text?.Trim().ToLowerInvariant()) switch
    {
        "oto2" or "2" => LegacyChonInGplxMode.Oto2,
        "xemay3" or "3" => LegacyChonInGplxMode.XeMay3,
        "keepsource" or "none" => LegacyChonInGplxMode.KeepSource,
        _ => LegacyChonInGplxMode.Auto
    };

    public static string FormatChonInMode(LegacyChonInGplxMode mode) => mode switch
    {
        LegacyChonInGplxMode.Oto2 => "Oto2",
        LegacyChonInGplxMode.XeMay3 => "XeMay3",
        LegacyChonInGplxMode.KeepSource => "KeepSource",
        _ => "Auto"
    };

    public static string ExtractFileName(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return string.Empty;
        var trimmed = path.Trim();
        var lastSep = Math.Max(trimmed.LastIndexOf('\\'), trimmed.LastIndexOf('/'));
        return lastSep >= 0 && lastSep < trimmed.Length - 1 ? trimmed[(lastSep + 1)..] : trimmed;
    }
}
