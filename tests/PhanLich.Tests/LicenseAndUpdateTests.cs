using System.Text.Json;
using PhanLich.Models;
using PhanLich.Services;
using Xunit;

namespace PhanLich.Tests;

public sealed class LicenseAndUpdateTests
{
    [Theory]
    [InlineData("B11", "B.01")]
    [InlineData("B1", "B")]
    [InlineData("B2", "B")]
    [InlineData("C1", "C1")]
    [InlineData("C", "Cm")]
    [InlineData("D", "D2")]
    [InlineData("E", "D")]
    [InlineData("FB2", "BE")]
    [InlineData("FC", "CE")]
    [InlineData("FD", "D2E")]
    [InlineData("FE", "DE")]
    [InlineData("A2", "Am")]
    [InlineData("A1", "A1m")]
    [InlineData("A3", "B1")]
    [InlineData("B1, B2", "B")]
    [InlineData("B2/C", "B, Cm")]
    public void VietnamLicenseClassConverter_ConvertsOldClassesToNew2025LawAccurately(string rawOld, string expectedNew)
    {
        Assert.Equal(expectedNew, VietnamLicenseClassConverter.ConvertOldToNew2025(rawOld));
    }

    [Theory]
    [InlineData("v1.5.0", "1.4.0", 1)]
    [InlineData("1.4.1", "v1.4.0", 1)]
    [InlineData("v1.4.0", "1.4.0", 0)]
    [InlineData("v1.3.9", "1.4.0", -1)]
    public void CompareSemanticVersions_ComparesTagsCorrectly(string first, string second, int expectedSign)
    {
        var cmp = GitHubUpdateService.CompareSemanticVersions(first, second);
        Assert.Equal(expectedSign, Math.Sign(cmp));
    }

    [Fact]
    public void ParseReleaseJson_DetectsNewerVersionAndSelectsPreferredExeAsset()
    {
        const string sampleJson = """
            {
              "tag_name": "v2.0.0",
              "name": "Phiên bản 2.0.0",
              "body": "- Thêm tính năng mới\n- Cải thiện tốc độ",
              "html_url": "https://github.com/laandayo/PhanLichCNN/releases/tag/v2.0.0",
              "published_at": "2026-12-03T01:00:00Z",
              "assets": [
                {
                  "name": "PhanLich.exe",
                  "browser_download_url": "https://github.com/laandayo/PhanLichCNN/releases/download/v2.0.0/PhanLich.exe",
                  "size": 31457280
                }
              ]
            }
            """;

        using var doc = JsonDocument.Parse(sampleJson);
        var check = GitHubUpdateService.ParseReleaseJson(doc.RootElement, "1.4.0", "laandayo", "PhanLichCNN");

        Assert.True(check.IsUpdateAvailable);
        Assert.True(check.HasAnyReleaseOnRepo);
        Assert.Equal("2.0.0", check.LatestVersion);
        Assert.NotNull(check.PreferredAsset);
        Assert.Equal("PhanLich.exe", check.PreferredAsset!.Name);
        Assert.Equal(UpdateAssetKind.PortableExe, check.PreferredAsset.Kind);
    }

    [Fact]
    public void CentralizedAppMetadata_ExposesConfiguredRepoAndVersion()
    {
        Assert.False(string.IsNullOrWhiteSpace(AppMetadata.AppName));
        Assert.False(string.IsNullOrWhiteSpace(AppMetadata.Version));
        Assert.Equal("laandayo", AppMetadata.GitHubOwner);
        Assert.Equal("PhanLichCNN", AppMetadata.GitHubRepo);
    }
}
