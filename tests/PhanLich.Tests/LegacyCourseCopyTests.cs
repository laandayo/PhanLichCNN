using PhanLich.Models;
using Xunit;

namespace PhanLich.Tests;

public sealed class LegacyCourseCopyTests
{
    [Fact]
    public void BuildTargetMaKH_TransformsA1mAndA2MatchingProductionLogs()
    {
        // Matches nhat_ky_thuc_hiena1.txt: 44012K261019 (A1m -> A1, CSDT -> 44001) => 44001K26A1019
        var a1Token = LegacyCourseCodeTransformer.ResolveNewClassToken("A1m");
        var a1Plan = LegacyCourseCodeTransformer.BuildTargetMaKH("44012K261019", a1Token, "44001");
        Assert.Equal("A1", a1Token);
        Assert.Equal("44012K26A1019", a1Plan.Step2MaKH);
        Assert.Equal("44001K26A1019", a1Plan.FinalMaKH);
        Assert.False(a1Plan.WasIncremented);

        // Matches nhat_ky_thuc_hien.txt: 44012K261020 (A2 -> A, collision on 44001K26A020 => 44001K26A021)
        var a2Token = LegacyCourseCodeTransformer.ResolveNewClassToken("A2");
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "44001K26A020" };
        var a2Plan = LegacyCourseCodeTransformer.BuildTargetMaKH("44012K261020", a2Token, "44001", existing);
        Assert.Equal("A", a2Token);
        Assert.Equal("44001K26A020", a2Plan.InitialStep3MaKH);
        Assert.Equal("44001K26A021", a2Plan.FinalMaKH);
        Assert.True(a2Plan.WasIncremented);
    }

    [Fact]
    public void BuildTargetMaKH_Handles3CharAnd2CharCarClassesWithin13Chars()
    {
        var b01Token = LegacyCourseCodeTransformer.ResolveNewClassToken("B11", "B.01");
        var b01Plan = LegacyCourseCodeTransformer.BuildTargetMaKH("44001K261071", b01Token, "44001");
        Assert.Equal("B01", b01Token);
        Assert.Equal("44001K26B0171", b01Plan.FinalMaKH);
        Assert.True(b01Plan.FinalMaKH.Length <= 13);

        var c1Token = LegacyCourseCodeTransformer.ResolveNewClassToken("C1", "C1");
        var c1Plan = LegacyCourseCodeTransformer.BuildTargetMaKH("44001K261083", c1Token, "44001");
        Assert.Equal("C1", c1Token);
        Assert.Equal("44001K26C1083", c1Plan.FinalMaKH);
        Assert.True(c1Plan.FinalMaKH.Length <= 13);
    }

    [Fact]
    public void TransformMaDK_MaintainsStrictPrefixConsistency()
    {
        Assert.Equal(
            "44001-20260706-000001",
            LegacyCourseCodeTransformer.TransformMaDK("44012-20260706-000001", "44012", "44001"));

        Assert.Equal(
            "44001-20261230-000042",
            LegacyCourseCodeTransformer.TransformMaDK("44001-20261230-000042", "44001", "44001"));

        Assert.Equal("20260706", LegacyCourseCodeTransformer.TryExtractMaDkDateToken("44012-20260706-000001"));
    }

    [Fact]
    public void TryExtractMaDkSequence_ParsesPrefixAndSequenceForAppLayerContinuation()
    {
        Assert.True(LegacyCourseCodeTransformer.TryExtractMaDkSequence("44012-20261230-000045", out var prefix, out var seq));
        Assert.Equal("44012-20261230", prefix);
        Assert.Equal(45, seq);

        var warning = new LegacySameDaySiblingWarning("GPLX_CSDT_CDB_OTO", "20261230", 12, "44001-20261230-000001", "44001-20261230-000012");
        Assert.Equal(12, warning.MaxDailySequence);
        Assert.False(LegacyCourseCodeTransformer.TryExtractMaDkSequence("INVALID", out _, out _));
    }

    [Fact]
    public void BuildTargetPhotoPath_RewritesJp2AndPreservesEmpty()
    {
        var rewritten = LegacyCourseCodeTransformer.BuildTargetPhotoPath(
            @"\\192.168.1.100\gplx\CSDT\44012K261019\44012-20260706-000001.jp2",
            @"\\192.168.1.100\gplx\CSDT\44001K26A1019",
            "44001-20260706-000001");

        Assert.Equal(
            @"\\192.168.1.100\gplx\CSDT\44001K26A1019\44001-20260706-000001.jp2",
            rewritten);

        Assert.Equal(
            string.Empty,
            LegacyCourseCodeTransformer.BuildTargetPhotoPath("", @"\\192.168.1.100\gplx\CSDT\44001K26A1019", "44001-20260706-000001"));

        Assert.Equal(
            @"\\192.168.1.100\gplx\CSDT",
            LegacyCourseCodeTransformer.ExtractImageRootFromPhotoPath(@"\\192.168.1.100\gplx\CSDT\44001K26A1019\44001-20260706-000001.jp2"));
    }
}
