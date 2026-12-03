using System.Text.RegularExpressions;

namespace PhanLich.Models;

/// <summary>
/// Converts pre-2025 Vietnamese driver's license / training vehicle classes (Luật GTĐB 2008: B11, B1, B2, C, D, E, FB2, FC, FD, FE...)
/// into the new 15-class system under Luật Trật tự, an toàn giao thông đường bộ 2024 (Luật 36/2024/QH15, Điều 57 &amp; Khoản 3 Điều 89).
/// </summary>
public static class VietnamLicenseClassConverter
{
    public static string? ConvertOldToNew2025(string? rawClass)
    {
        if (string.IsNullOrWhiteSpace(rawClass))
            return null;

        var tokens = Regex.Split(rawClass.Trim(), @"[,;/|\s]+")
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Select(MapSingleToken)
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        return tokens.Count == 0 ? null : string.Join(", ", tokens);
    }

    private static string MapSingleToken(string token)
    {
        var clean = token.Trim().ToUpperInvariant().Replace(".", "").Replace("-", "");
        return clean switch
        {
            // Nhóm mô tô
            "A1" => "A1m",
            "A2" => "Am",
            "A3" => "B1",
            "A4" => "B",

            // Nhóm ô tô con & tải nhẹ đến 3.500 kg (B11 số tự động cũ, B1/B12 số sàn cũ, B2 cũ -> Hạng B mới)
            "B1" or "B12" or "B2" or "B02" or "B" => "B",

            "B11" or "B01" => "B.01",

            // Nhóm ô tô tải
            "C1" => "C1",
            "C" => "Cm",

            // Nhóm ô tô chở người (D cũ 10-30 chỗ -> D2 mới đến 29 chỗ; E cũ >30 chỗ -> D mới trên 29 chỗ)
            "D1" => "D1",
            "D2" => "D2",
            "D" => "D2",
            "E" => "D",

            // Nhóm kéo rơ-moóc / sơ-mi rơ-moóc / nối toa
            "FB1" or "FB2" or "BE" => "BE",
            "C1E" => "C1E",
            "FC" or "CE" => "CE",
            "D1E" => "D1E",
            "FD" or "D2E" => "D2E",
            "FE" or "DE" => "DE",

            _ => clean
        };
    }
}
