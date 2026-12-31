using System.Data;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using Microsoft.Data.SqlClient;
using PhanLich.Models;

namespace PhanLich.Database;

public sealed class LegacyCourseMigrationRepository
{
    private sealed record ColumnMeta(string Name, string TypeName, short MaxLength, bool IsNullable);

    private sealed record SourceStudentMini(string MaDK, string HoVaTen, string SoCMT, string DuongDanAnh);

    public async Task<IReadOnlyList<string>> ListServerDatabasesAsync(
        SqlConnectionSettings baseSettings,
        CancellationToken ct = default)
    {
        await using var conn = SqlConnectionFactory.Create(baseSettings, includeDatabase: false);
        await conn.OpenAsync(ct);

        const string sql = """
            SELECT name
            FROM sys.databases
            WHERE state_desc = N'ONLINE'
              AND name NOT IN (N'master', N'tempdb', N'model', N'msdb')
            ORDER BY name;
            """;

        var list = new List<string>();
        await using var cmd = new SqlCommand(sql, conn) { CommandTimeout = 15 };
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            if (!reader.IsDBNull(0))
                list.Add(reader.GetString(0));
        }
        return list;
    }

    public async Task<IReadOnlyList<LegacyCourseSourceInfo>> LoadSourceCoursesAsync(
        SqlConnectionSettings baseSettings,
        string sourceDb,
        CancellationToken ct = default)
    {
        var settings = baseSettings with { Database = sourceDb.Trim() };
        await using var conn = SqlConnectionFactory.Create(settings);
        await conn.OpenAsync(ct);

        var hasXeTap = await TableExistsAsync(conn, "KhoaHoc_XeTap", ct);
        var hasGiaoVien = await TableExistsAsync(conn, "KhoaHoc_GiaoVien", ct);
        var hasHoSo = await TableExistsAsync(conn, "NguoiLX_HoSo", ct);

        var studentExpr = hasHoSo
            ? "(SELECT COUNT(1) FROM [dbo].[NguoiLX_HoSo] hs WHERE hs.[MaKhoaHoc] = kh.[MaKH])"
            : "0";
        var xeTapExpr = hasXeTap
            ? "(SELECT COUNT(1) FROM [dbo].[KhoaHoc_XeTap] xt WHERE xt.[MaKH] = kh.[MaKH])"
            : "0";
        var gvExpr = hasGiaoVien
            ? "(SELECT COUNT(1) FROM [dbo].[KhoaHoc_GiaoVien] gv WHERE gv.[MaKH] = kh.[MaKH])"
            : "0";

        var sql = $"""
            SELECT kh.[MaKH], kh.[TenKH], kh.[MaCSDT], kh.[MaSoGTVT], kh.[HangGPLX], kh.[HangDT],
                   kh.[NgayKG], kh.[NgayBG],
                   {studentExpr} AS StudentCount,
                   {xeTapExpr} AS VehicleScheduleCount,
                   {gvExpr} AS TeacherScheduleCount
            FROM [dbo].[KhoaHoc] kh
            ORDER BY kh.[NgayKG] DESC, kh.[MaKH] DESC;
            """;

        var list = new List<LegacyCourseSourceInfo>();
        await using var cmd = new SqlCommand(sql, conn) { CommandTimeout = 30 };
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            list.Add(new LegacyCourseSourceInfo(
                MaKH: SafeString(reader, 0),
                TenKH: SafeString(reader, 1),
                MaCSDT: SafeString(reader, 2),
                MaSoGTVT: SafeString(reader, 3),
                HangGPLX: SafeString(reader, 4),
                HangDT: SafeString(reader, 5),
                NgayKG: reader.IsDBNull(6) ? null : reader.GetDateTime(6),
                NgayBG: reader.IsDBNull(7) ? null : reader.GetDateTime(7),
                StudentCount: reader.IsDBNull(8) ? 0 : reader.GetInt32(8),
                VehicleScheduleCount: reader.IsDBNull(9) ? 0 : reader.GetInt32(9),
                TeacherScheduleCount: reader.IsDBNull(10) ? 0 : reader.GetInt32(10)));
        }

        return list;
    }

    public async Task<IReadOnlyList<LegacySameDaySiblingWarning>> CheckSameDayMaDkActivityAsync(
        SqlConnectionSettings baseSettings,
        IEnumerable<string> databasesToCheck,
        string? excludeDb,
        IReadOnlyCollection<string> dateTokensYyyyMmDd,
        CancellationToken ct = default)
    {
        var cleanDates = dateTokensYyyyMmDd
            .Where(d => !string.IsNullOrWhiteSpace(d) && d.Length == 8 && d.All(char.IsDigit))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(d => d, StringComparer.Ordinal)
            .ToList();

        if (cleanDates.Count == 0)
            return [];

        var distinctDbs = databasesToCheck
            .Where(d => !string.IsNullOrWhiteSpace(d))
            .Select(d => d.Trim())
            .Where(d => !string.Equals(d, excludeDb?.Trim(), StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (distinctDbs.Count == 0)
            return [];

        var warnings = new List<LegacySameDaySiblingWarning>();
        foreach (var db in distinctDbs)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                await using var conn = SqlConnectionFactory.Create(baseSettings with { Database = db });
                await conn.OpenAsync(ct);

                if (!await TableExistsAsync(conn, "NguoiLX_HoSo", ct))
                    continue;

                var paramNames = cleanDates.Select((_, i) => $"@d{i}").ToArray();
                var sql = $"""
                    SELECT SUBSTRING([MaDK], CHARINDEX('-', [MaDK]) + 1, 8) AS DateToken,
                           COUNT(1) AS Cnt,
                           MIN([MaDK]) AS MinMaDK,
                           MAX([MaDK]) AS MaxMaDK
                    FROM [dbo].[NguoiLX_HoSo]
                    WHERE CHARINDEX('-', [MaDK]) > 0
                      AND SUBSTRING([MaDK], CHARINDEX('-', [MaDK]) + 1, 8) IN ({string.Join(", ", paramNames)})
                    GROUP BY SUBSTRING([MaDK], CHARINDEX('-', [MaDK]) + 1, 8)
                    ORDER BY DateToken;
                    """;

                await using var cmd = new SqlCommand(sql, conn) { CommandTimeout = 15 };
                for (var i = 0; i < cleanDates.Count; i++)
                    cmd.Parameters.Add(new SqlParameter(paramNames[i], SqlDbType.VarChar, 8) { Value = cleanDates[i] });

                await using var reader = await cmd.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    warnings.Add(new LegacySameDaySiblingWarning(
                        CheckedDatabase: db,
                        DateTokenYyyyMmDd: SafeString(reader, 0),
                        ExistingCount: reader.IsDBNull(1) ? 0 : reader.GetInt32(1),
                        MinMaDK: SafeString(reader, 2),
                        MaxMaDK: SafeString(reader, 3)));
                }
            }
            catch
            {
                // Best-effort check: ignore inaccessible or non-GPLX sibling databases
            }
        }

        return warnings;
    }

    public async Task<LegacyCoursePreflightReport> InspectPreflightAsync(
        SqlConnectionSettings baseSettings,
        LegacyCourseCopyOptions options,
        string sourceMaKH,
        CancellationToken ct = default)
    {
        var sourceDb = options.SourceDatabase.Trim();
        var targetDb = options.TargetDatabase.Trim();
        var targetCsdt = options.TargetCsdt.Trim();

        if (string.IsNullOrWhiteSpace(sourceDb) || string.IsNullOrWhiteSpace(targetDb))
            throw new InvalidOperationException("Chưa chọn Database nguồn hoặc Database đích.");
        if (string.Equals(sourceDb, targetDb, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Database nguồn và Database đích không được trùng nhau.");
        if (string.IsNullOrWhiteSpace(targetCsdt))
            throw new InvalidOperationException("Chưa nhập Mã CSĐT đích (VD: 44001).");

        var courses = await LoadSourceCoursesAsync(baseSettings, sourceDb, ct);
        var sourceCourse = courses.FirstOrDefault(c => string.Equals(c.MaKH, sourceMaKH, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException($"Không tìm thấy khóa học '{sourceMaKH}' trong database nguồn '{sourceDb}'.");

        var effectiveHangGplx = !string.IsNullOrWhiteSpace(options.HangGplxOverride)
            ? options.HangGplxOverride.Trim()
            : sourceCourse.HangGPLX;

        string? maHangMoi = null;
        List<SourceStudentMini> srcStudents;

        await using (var srcConn = SqlConnectionFactory.Create(baseSettings with { Database = sourceDb }))
        {
            await srcConn.OpenAsync(ct);
            maHangMoi = await TryReadMaHangMoiAsync(srcConn, effectiveHangGplx, ct);
            srcStudents = await ReadSourceStudentsMiniAsync(srcConn, sourceCourse.MaKH, ct);
        }

        var newClassToken = LegacyCourseCodeTransformer.ResolveNewClassToken(effectiveHangGplx, maHangMoi);

        var existingTargetMaKhs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var targetMaSoGtvt = targetCsdt.Length >= 2 ? targetCsdt[..2] : "44";
        string? detectedTargetImageRoot = null;
        var conflicts = new List<LegacyMaDkConflictItem>();

        await using (var dstConn = SqlConnectionFactory.Create(baseSettings with { Database = targetDb }))
        {
            await dstConn.OpenAsync(ct);

            existingTargetMaKhs = await ReadExistingMaKhsAsync(dstConn, ct);
            targetMaSoGtvt = await ResolveTargetMaSoGtvtAsync(dstConn, targetCsdt, targetMaSoGtvt, ct);
            detectedTargetImageRoot = await DetectRecentImageRootAsync(dstConn, ct);

            // Check every transformed TargetMaDK against Target DB NguoiLX
            if (srcStudents.Count > 0)
            {
                var mappedPairs = srcStudents
                    .Select(s => (Source: s, TargetMaDK: LegacyCourseCodeTransformer.TransformMaDK(s.MaDK, sourceCourse.MaCSDT, targetCsdt)))
                    .ToList();

                var existingByMaDk = await ReadExistingTargetStudentsByMaDkAsync(
                    dstConn,
                    mappedPairs.Select(p => p.TargetMaDK).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                    ct);

                foreach (var (src, targetMaDk) in mappedPairs)
                {
                    if (!existingByMaDk.TryGetValue(targetMaDk, out var dst)) continue;

                    var sameCccd = !string.IsNullOrWhiteSpace(src.SoCMT) &&
                                   string.Equals(
                                       StudentIdentityNormalizer.NormalizeIdCard(src.SoCMT),
                                       StudentIdentityNormalizer.NormalizeIdCard(dst.SoCMT),
                                       StringComparison.OrdinalIgnoreCase);
                    var sameName = !string.IsNullOrWhiteSpace(src.HoVaTen) &&
                                   string.Equals(
                                       StudentIdentityNormalizer.NormalizeUnsignedName(src.HoVaTen),
                                       StudentIdentityNormalizer.NormalizeUnsignedName(dst.HoVaTen),
                                       StringComparison.OrdinalIgnoreCase);

                    conflicts.Add(new LegacyMaDkConflictItem(
                        SourceMaDK: src.MaDK,
                        TargetMaDK: targetMaDk,
                        SourceHoVaTen: src.HoVaTen,
                        SourceCCCD: src.SoCMT,
                        ExistingTargetHoVaTen: dst.HoVaTen,
                        ExistingTargetCCCD: dst.SoCMT,
                        ExistingTargetMaKH: dst.MaKH,
                        IsSamePerson: sameCccd || sameName));
                }
            }
        }

        var maKhPlan = LegacyCourseCodeTransformer.BuildTargetMaKH(
            sourceCourse.MaKH,
            newClassToken,
            targetCsdt,
            existingTargetMaKhs);

        var imageRoot = !string.IsNullOrWhiteSpace(options.TargetImageRootOverride)
            ? options.TargetImageRootOverride.Trim().TrimEnd('\\', '/')
            : (detectedTargetImageRoot
                ?? srcStudents
                    .Select(s => LegacyCourseCodeTransformer.ExtractImageRootFromPhotoPath(s.DuongDanAnh))
                    .FirstOrDefault(p => !string.IsNullOrWhiteSpace(p))
                ?? @"\\192.168.1.100\gplx\CSDT");

        // Check ONLY the single sibling database explicitly chosen by the user (do not scan every database on server)
        var dateTokens = srcStudents
            .Select(s => LegacyCourseCodeTransformer.TryExtractMaDkDateToken(s.MaDK))
            .Where(d => d is not null)
            .Cast<string>()
            .Distinct(StringComparer.Ordinal)
            .ToList();

        var siblingWarnings = new List<LegacySameDaySiblingWarning>();
        if (dateTokens.Count > 0 && !string.IsNullOrWhiteSpace(options.SiblingNewDatabase))
        {
            var chosenSibling = options.SiblingNewDatabase.Trim();
            siblingWarnings.AddRange(await CheckSameDayMaDkActivityAsync(baseSettings, [chosenSibling], sourceDb, dateTokens, ct));
        }

        var plannedChonIn = LegacyCourseCodeTransformer.ResolveTargetChonInGplx(
            options.ChonInGplxMode,
            effectiveHangGplx,
            newClassToken,
            sourceDb,
            sourceCourse.MaCSDT);

        return new LegacyCoursePreflightReport(
            SourceCourse: sourceCourse,
            SourceDatabase: sourceDb,
            TargetDatabase: targetDb,
            SourceHangGplx: effectiveHangGplx,
            ResolvedNewClassToken: newClassToken,
            Step2MaKH: maKhPlan.Step2MaKH,
            InitialStep3MaKH: maKhPlan.InitialStep3MaKH,
            FinalMaKH: maKhPlan.FinalMaKH,
            WasMaKhIncremented: maKhPlan.WasIncremented,
            TargetCsdt: targetCsdt,
            TargetMaSoGtvt: targetMaSoGtvt,
            TargetImageRoot: imageRoot,
            PhotoCountWithPath: srcStudents.Count(s => !string.IsNullOrWhiteSpace(s.DuongDanAnh)),
            MaDkConflicts: conflicts,
            SameDaySiblingWarnings: siblingWarnings,
            PlannedChonInGplx: plannedChonIn);
    }

    public async Task<LegacyCourseCopyResult> ExecuteCopyCourseAsync(
        SqlConnectionSettings baseSettings,
        LegacyCourseCopyOptions options,
        string sourceMaKH,
        Action<string>? onLogLine = null,
        IProgress<(double Pct, string Step)>? progress = null,
        CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        void Emit(string line) => onLogLine?.Invoke($"- {line}");

        string? backupFilePath = null;

        // Step 0: Optional SQL Server backup of Target DB
        if (options.BackupTargetBeforeCopy)
        {
            var backupDir = string.IsNullOrWhiteSpace(options.BackupFolder)
                ? @"D:\GPLX_2026_back_2025CopyDoima"
                : options.BackupFolder.Trim().TrimEnd('\\', '/');
            var stamp = DateTime.Now.ToString("ddMMyyyy_HHmm", CultureInfo.InvariantCulture);
            var bakName = $"{options.TargetDatabase.Trim()}_{stamp}.bak";
            backupFilePath = $"{backupDir}\\{bakName}";

            progress?.Report((5, $"Bước 0/4: Đang sao lưu database '{options.TargetDatabase}'…"));
            Emit($"[Sao lưu] Bắt đầu sao lưu database '{options.TargetDatabase}' ra file: {backupFilePath}");

            await BackupDatabaseAsync(baseSettings, options.TargetDatabase.Trim(), backupDir, backupFilePath, ct);
            Emit($"[Sao lưu] Hoàn tất sao lưu '{options.TargetDatabase}' -> '{bakName}'");
        }

        // Re-run preflight right before copying so MaKH & MaDK checks reflect live target DB state
        progress?.Report((20, "Đang kiểm tra mã khóa & xung đột MaDK trên DB đích…"));
        var preflight = await InspectPreflightAsync(baseSettings, options, sourceMaKH, ct);

        if (preflight.HasHardDifferentPersonConflicts)
        {
            var sample = string.Join("\n", preflight.MaDkConflicts.Where(c => !c.IsSamePerson).Take(10).Select(c => "  • " + c.SummaryLine));
            throw new InvalidOperationException(
                $"Phát hiện {preflight.HardConflictCount} xung đột MaDK KHÁC NGƯỜI trong database đích '{preflight.TargetDatabase}'. Đã dừng trước khi ghi dữ liệu để bảo toàn tính nhất quán!\n{sample}");
        }

        if (preflight.WasMaKhIncremented)
        {
            Emit($"[Xác định mã] MaKH '{preflight.InitialStep3MaKH}' đã tồn tại trong {preflight.TargetDatabase} -> tự động tăng số thứ tự...");
            Emit($"[Xác định mã] MaKH '{preflight.InitialStep3MaKH}' bị trùng -> đã tự động đổi thành '{preflight.FinalMaKH}'");
        }

        Emit($"[Xác định mã] MaKH cuối cùng sẽ dùng ngay từ Bước 1: {preflight.SourceCourse.MaKH} -> {preflight.FinalMaKH} (hạng {preflight.SourceHangGplx}->{preflight.ResolvedNewClassToken}, CSDT->{preflight.TargetCsdt})");

        var skippedScheduleTotal = preflight.SourceCourse.VehicleScheduleCount + preflight.SourceCourse.TeacherScheduleCount;
        if (skippedScheduleTotal > 0)
        {
            Emit($"[Bỏ qua lịch] Bỏ qua {preflight.SourceCourse.VehicleScheduleCount} lịch xe tập & {preflight.SourceCourse.TeacherScheduleCount} lịch giáo viên (schema DB cũ không có các bảng phân lịch mới).");
        }

        var targetCourseFolder = $"{preflight.TargetImageRoot.TrimEnd('\\', '/')}\\{preflight.FinalMaKH}";
        var samePersonSkipSet = options.SkipExistingSamePersonStudents
            ? preflight.MaDkConflicts.Where(c => c.IsSamePerson).Select(c => c.TargetMaDK).ToHashSet(StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var sourceDb = preflight.SourceDatabase;
        var targetDb = preflight.TargetDatabase;
        var srcCsdt = preflight.SourceCourse.MaCSDT;
        var dstCsdt = preflight.TargetCsdt;
        var dstMaSoGtvt = preflight.TargetMaSoGtvt;

        var photoCopyPlan = new List<(string SourcePhotoPath, string TargetPhotoPath, string SourceFileName)>();
        var copiedKhoaHoc = 0;
        var copiedNguoiLx = 0;
        var copiedHoSo = 0;
        var copiedGplx = 0;
        var copiedGiayTo = 0;
        var updatedChonInCount = 0;
        var plannedChonIn = preflight.PlannedChonInGplx;

        progress?.Report((35, "Đang đọc dữ liệu 5 bảng cốt lõi từ DB nguồn…"));

        await using (var srcConn = SqlConnectionFactory.Create(baseSettings with { Database = sourceDb }))
        await using (var dstConn = SqlConnectionFactory.Create(baseSettings with { Database = targetDb }))
        {
            await srcConn.OpenAsync(ct);
            await dstConn.OpenAsync(ct);

            var targetHangGplx = await ResolveValidTargetClassAsync(dstConn, "DM_HangGPLX", "MaHang", preflight.SourceHangGplx, preflight.ResolvedNewClassToken, ct);
            var targetHangDt = await ResolveValidTargetClassAsync(dstConn, "DM_HangDT", "MaHangDT", preflight.SourceCourse.HangDT, preflight.ResolvedNewClassToken, ct);
            var targetMaGtSet = await ReadStringKeySetAsync(dstConn, "DM_GiayTo", "MaGT", ct);
            var targetMaBc1Set = await ReadStringKeySetAsync(dstConn, "BaoCaoI", "MaBCI", ct);
            var targetMaBc2Set = await ReadStringKeySetAsync(dstConn, "BaoCaoII", "MaBC2", ct);

            // Load common non-identity, non-computed columns for the 5 tables ONLY (skips KhoaHoc_XeTap, KhoaHoc_GiaoVien, LichHoc!)
            var khCols = await ReadCommonInsertableColumnsAsync(srcConn, dstConn, "KhoaHoc", ct);
            var lxCols = await ReadCommonInsertableColumnsAsync(srcConn, dstConn, "NguoiLX", ct);
            var dstHsAllCols = await ReadInsertableColumnsAsync(dstConn, "NguoiLX_HoSo", ct);
            var hsCols = await ReadCommonInsertableColumnsAsync(srcConn, dstConn, "NguoiLX_HoSo", ct);
            var gplxCols = await ReadCommonInsertableColumnsAsync(srcConn, dstConn, "NguoiLX_GPLX", ct);
            var gtCols = await ReadCommonInsertableColumnsAsync(srcConn, dstConn, "NguoiLXHS_GiayTo", ct);
            var targetChonInCol = dstHsAllCols.FirstOrDefault(c => string.Equals(c.Name, "CHON_IN_GPLX", StringComparison.OrdinalIgnoreCase));

            // Read all 5 tables from Source DB before starting target transaction
            var khRows = await ReadRowsAsync(srcConn, "KhoaHoc", khCols, "[MaKH] = @maKH", ("@maKH", preflight.SourceCourse.MaKH), ct);
            var hsRows = await ReadRowsAsync(srcConn, "NguoiLX_HoSo", hsCols, "[MaKhoaHoc] = @maKH", ("@maKH", preflight.SourceCourse.MaKH), ct);

            var srcMaDks = hsRows
                .Select(r => Convert.ToString(r.GetValueOrDefault("MaDK"), CultureInfo.InvariantCulture)?.Trim() ?? string.Empty)
                .Where(m => !string.IsNullOrWhiteSpace(m))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var lxRows = await ReadRowsByMaDkListAsync(srcConn, "NguoiLX", lxCols, srcMaDks, ct);
            var gplxRows = await ReadRowsByMaDkListAsync(srcConn, "NguoiLX_GPLX", gplxCols, srcMaDks, ct);
            var gtRows = await ReadRowsByMaDkListAsync(srcConn, "NguoiLXHS_GiayTo", gtCols, srcMaDks, ct);

            // Build MaDK map (100% consistent: 44012-20260706-000001 -> 44001-20260706-000001)
            var maDkMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var oldMaDk in srcMaDks)
                maDkMap[oldMaDk] = LegacyCourseCodeTransformer.TransformMaDK(oldMaDk, srcCsdt, dstCsdt);

            progress?.Report((55, $"Đang ghi khóa học {preflight.FinalMaKH} vào '{targetDb}'…"));

            await using var tx = (SqlTransaction)await dstConn.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
            try
            {
                // 1. KhoaHoc
                foreach (var row in khRows)
                {
                    row["MaKH"] = preflight.FinalMaKH;
                    row["MaCSDT"] = dstCsdt;
                    row["MaSoGTVT"] = dstMaSoGtvt;
                    if (row.ContainsKey("HangGPLX") && !string.IsNullOrWhiteSpace(targetHangGplx))
                        row["HangGPLX"] = targetHangGplx;
                    if (row.ContainsKey("HangDT") && !string.IsNullOrWhiteSpace(targetHangDt))
                        row["HangDT"] = targetHangDt;

                    await InsertRowAsync(dstConn, tx, "KhoaHoc", khCols, row, ct);
                    copiedKhoaHoc++;
                }

                // 2. NguoiLX
                foreach (var row in lxRows)
                {
                    var oldMaDk = Convert.ToString(row.GetValueOrDefault("MaDK"), CultureInfo.InvariantCulture)?.Trim() ?? string.Empty;
                    var newMaDk = maDkMap.TryGetValue(oldMaDk, out var mapped) ? mapped : LegacyCourseCodeTransformer.TransformMaDK(oldMaDk, srcCsdt, dstCsdt);
                    if (samePersonSkipSet.Contains(newMaDk)) continue;

                    row["MaDK"] = newMaDk;
                    if (row.ContainsKey("DonViNhanHSo"))
                        row["DonViNhanHSo"] = dstCsdt;
                    if (row.ContainsKey("HoVaTenIn"))
                    {
                        var hvtIn = Convert.ToString(row["HoVaTenIn"], CultureInfo.InvariantCulture);
                        if (string.IsNullOrWhiteSpace(hvtIn))
                            row["HoVaTenIn"] = row.GetValueOrDefault("HoVaTen") ?? string.Empty;
                    }

                    await InsertRowAsync(dstConn, tx, "NguoiLX", lxCols, row, ct);
                    copiedNguoiLx++;
                }

                // 3. NguoiLX_HoSo
                foreach (var row in hsRows)
                {
                    var oldMaDk = Convert.ToString(row.GetValueOrDefault("MaDK"), CultureInfo.InvariantCulture)?.Trim() ?? string.Empty;
                    var newMaDk = maDkMap.TryGetValue(oldMaDk, out var mapped) ? mapped : LegacyCourseCodeTransformer.TransformMaDK(oldMaDk, srcCsdt, dstCsdt);
                    if (samePersonSkipSet.Contains(newMaDk)) continue;

                    row["MaDK"] = newMaDk;
                    row["MaKhoaHoc"] = preflight.FinalMaKH;
                    row["MaCSDT"] = dstCsdt;
                    row["MaSoGTVT"] = dstMaSoGtvt;
                    if (row.ContainsKey("MaDVNhanHSo"))
                        row["MaDVNhanHSo"] = dstCsdt;
                    if (row.ContainsKey("DonViHocLX"))
                    {
                        var dvh = Convert.ToString(row["DonViHocLX"], CultureInfo.InvariantCulture)?.Trim();
                        if (string.Equals(dvh, srcCsdt, StringComparison.OrdinalIgnoreCase))
                            row["DonViHocLX"] = dstCsdt;
                    }
                    if (row.ContainsKey("HangGPLX") && !string.IsNullOrWhiteSpace(targetHangGplx))
                        row["HangGPLX"] = targetHangGplx;
                    if (row.ContainsKey("HangDaoTao") && !string.IsNullOrWhiteSpace(targetHangDt))
                        row["HangDaoTao"] = targetHangDt;

                    // Prevent FK errors on BaoCaoI / BaoCaoII references that don't exist in target DB
                    if (row.ContainsKey("MaBC1") && row["MaBC1"] is not null and not DBNull)
                    {
                        var bc1 = Convert.ToString(row["MaBC1"], CultureInfo.InvariantCulture)?.Trim() ?? string.Empty;
                        if (string.IsNullOrWhiteSpace(bc1) || !targetMaBc1Set.Contains(bc1))
                            row["MaBC1"] = DBNull.Value;
                    }
                    if (row.ContainsKey("MaBC2") && row["MaBC2"] is not null and not DBNull)
                    {
                        var bc2 = Convert.ToString(row["MaBC2"], CultureInfo.InvariantCulture)?.Trim() ?? string.Empty;
                        if (string.IsNullOrWhiteSpace(bc2) || (targetMaBc2Set.Count > 0 && !targetMaBc2Set.Contains(bc2)))
                            row["MaBC2"] = DBNull.Value;
                    }

                    // Rewrite portrait photo path (.jp2)
                    if (row.ContainsKey("DuongDanAnh"))
                    {
                        var oldPhoto = Convert.ToString(row["DuongDanAnh"], CultureInfo.InvariantCulture)?.Trim() ?? string.Empty;
                        if (!string.IsNullOrWhiteSpace(oldPhoto))
                        {
                            var newPhoto = LegacyCourseCodeTransformer.BuildTargetPhotoPath(oldPhoto, targetCourseFolder, newMaDk);
                            row["DuongDanAnh"] = newPhoto;
                            photoCopyPlan.Add((oldPhoto, newPhoto, LegacyCourseCodeTransformer.ExtractFileName(oldPhoto)));
                        }
                    }

                    await InsertRowAsync(dstConn, tx, "NguoiLX_HoSo", hsCols, row, ct);
                    copiedHoSo++;
                }

                // 4. NguoiLX_GPLX
                foreach (var row in gplxRows)
                {
                    var oldMaDk = Convert.ToString(row.GetValueOrDefault("MaDK"), CultureInfo.InvariantCulture)?.Trim() ?? string.Empty;
                    var newMaDk = maDkMap.TryGetValue(oldMaDk, out var mapped) ? mapped : LegacyCourseCodeTransformer.TransformMaDK(oldMaDk, srcCsdt, dstCsdt);
                    if (samePersonSkipSet.Contains(newMaDk)) continue;

                    row["MaDK"] = newMaDk;
                    foreach (var csdtCol in new[] { "NoiCapGPLX", "CoQuanQLGPLX", "NoiHocGPLX" })
                    {
                        if (row.ContainsKey(csdtCol))
                        {
                            var val = Convert.ToString(row[csdtCol], CultureInfo.InvariantCulture)?.Trim();
                            if (string.Equals(val, srcCsdt, StringComparison.OrdinalIgnoreCase))
                                row[csdtCol] = dstCsdt;
                        }
                    }
                    if (row.ContainsKey("DuongDanAnh"))
                    {
                        var oldPhoto = Convert.ToString(row["DuongDanAnh"], CultureInfo.InvariantCulture)?.Trim() ?? string.Empty;
                        if (!string.IsNullOrWhiteSpace(oldPhoto))
                            row["DuongDanAnh"] = LegacyCourseCodeTransformer.BuildTargetPhotoPath(oldPhoto, targetCourseFolder, newMaDk);
                    }

                    await InsertRowAsync(dstConn, tx, "NguoiLX_GPLX", gplxCols, row, ct);
                    copiedGplx++;
                }

                // 5. NguoiLXHS_GiayTo
                foreach (var row in gtRows)
                {
                    var oldMaDk = Convert.ToString(row.GetValueOrDefault("MaDK"), CultureInfo.InvariantCulture)?.Trim() ?? string.Empty;
                    var newMaDk = maDkMap.TryGetValue(oldMaDk, out var mapped) ? mapped : LegacyCourseCodeTransformer.TransformMaDK(oldMaDk, srcCsdt, dstCsdt);
                    if (samePersonSkipSet.Contains(newMaDk)) continue;

                    if (row.ContainsKey("MaGT"))
                    {
                        var maGtStr = Convert.ToString(row["MaGT"], CultureInfo.InvariantCulture)?.Trim() ?? string.Empty;
                        if (targetMaGtSet.Count > 0 && !targetMaGtSet.Contains(maGtStr))
                            continue;
                    }

                    row["MaDK"] = newMaDk;
                    await InsertRowAsync(dstConn, tx, "NguoiLXHS_GiayTo", gtCols, row, ct);
                    copiedGiayTo++;
                }

                // 6. Auto-update CHON_IN_GPLX on target old DB (Ô tô = '2', Xe máy = '3')
                if (plannedChonIn is int chonInVal && targetChonInCol is not null)
                {
                    updatedChonInCount = await ExecuteUpdateChonInGplxCoreAsync(
                        dstConn,
                        tx,
                        preflight.FinalMaKH,
                        chonInVal,
                        targetChonInCol,
                        ct);
                }

                await tx.CommitAsync(CancellationToken.None);
            }
            catch
            {
                try
                {
                    if (dstConn.State == ConnectionState.Open)
                        await tx.RollbackAsync(CancellationToken.None);
                }
                catch { }
                throw;
            }
        }

        Emit($"[Copy] Đã copy khóa học {preflight.SourceCourse.MaKH} -> {preflight.FinalMaKH} (KhoaHoc={copiedKhoaHoc}, NguoiLX={copiedNguoiLx}, HoSo={copiedHoSo}, GPLX={copiedGplx}, GiayTo={copiedGiayTo}, GiaoVien=0).");
        if (plannedChonIn is int appliedVal)
        {
            Emit($"[In CC] Đã chạy UPDATE NguoiLX_HoSo SET CHON_IN_GPLX = '{appliedVal}' WHERE MaKhoaHoc = '{preflight.FinalMaKH}' ({updatedChonInCount} hồ sơ - {(appliedVal == 3 ? "Xe máy" : "Ô tô")}).");
        }

        // Step 4: Copy .jp2 portrait photos
        progress?.Report((80, "Đang tạo thư mục & copy file ảnh .jp2…"));
        var photosCopied = 0;
        var photosExisted = 0;
        var photosFailed = 0;

        try
        {
            Directory.CreateDirectory(targetCourseFolder);
            Emit($"[Copy] Đã tạo thư mục ảnh: '{targetCourseFolder}'");
        }
        catch (Exception ex)
        {
            Emit($"[Cảnh báo ảnh] Không tạo được thư mục ảnh '{targetCourseFolder}': {ex.Message}");
        }

        var totalPhotos = photoCopyPlan.Count;
        for (var i = 0; i < totalPhotos; i++)
        {
            ct.ThrowIfCancellationRequested();
            var (srcPath, dstPath, srcFileName) = photoCopyPlan[i];

            try
            {
                if (File.Exists(dstPath))
                {
                    photosExisted++;
                    continue;
                }

                var resolvedSrc = ResolveExistingPhotoSource(srcPath, srcFileName, preflight.SourceCourse.MaKH, preflight.TargetImageRoot);
                if (resolvedSrc is null)
                {
                    photosFailed++;
                    Emit($"[Lỗi ảnh] Không tìm thấy file ảnh nguồn: '{srcPath}'");
                    continue;
                }

                File.Copy(resolvedSrc, dstPath, overwrite: false);
                photosCopied++;
            }
            catch (Exception ex)
            {
                photosFailed++;
                Emit($"[Lỗi ảnh] Không copy được '{srcPath}' -> '{dstPath}': {ex.Message}");
            }

            if (totalPhotos > 0 && (i % 10 == 0 || i == totalPhotos - 1))
            {
                var pct = 80.0 + ((i + 1) * 18.0 / totalPhotos);
                progress?.Report((pct, $"Đang copy ảnh {i + 1}/{totalPhotos}…"));
            }
        }

        Emit($"[Copy] Ảnh: đã copy {photosCopied}, đã có sẵn (bỏ qua) {photosExisted}, lỗi {photosFailed} - đã hoàn thành.");
        Emit($"=== HOÀN THÀNH. MaKH cuối cùng = {preflight.FinalMaKH} ===");
        progress?.Report((100, $"Hoàn thành! MaKH cuối cùng = {preflight.FinalMaKH}"));
        sw.Stop();

        return new LegacyCourseCopyResult(
            SourceMaKH: preflight.SourceCourse.MaKH,
            FinalMaKH: preflight.FinalMaKH,
            TargetDatabase: targetDb,
            BackupFilePath: backupFilePath,
            KhoaHocCount: copiedKhoaHoc,
            NguoiLxCount: copiedNguoiLx,
            HoSoCount: copiedHoSo,
            GplxCount: copiedGplx,
            GiayToCount: copiedGiayTo,
            SkippedSamePersonCount: samePersonSkipSet.Count,
            SkippedScheduleCount: skippedScheduleTotal,
            PhotosCopied: photosCopied,
            PhotosAlreadyExisted: photosExisted,
            PhotosFailed: photosFailed,
            TargetCoursePhotoFolder: targetCourseFolder,
            Elapsed: sw.Elapsed,
            AppliedChonInGplx: plannedChonIn,
            UpdatedChonInRowCount: updatedChonInCount);
    }

    public async Task<int> UpdateTargetCourseChonInGplxAsync(
        SqlConnectionSettings baseSettings,
        string targetDb,
        string targetMaKH,
        int chonInValue,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(targetDb) || string.IsNullOrWhiteSpace(targetMaKH))
            throw new InvalidOperationException("Thiếu Database đích hoặc Mã khóa học cần cập nhật CHON_IN_GPLX.");

        await using var dstConn = SqlConnectionFactory.Create(baseSettings with { Database = targetDb.Trim() });
        await dstConn.OpenAsync(ct);

        var cols = await ReadInsertableColumnsAsync(dstConn, "NguoiLX_HoSo", ct);
        var chonInCol = cols.FirstOrDefault(c => string.Equals(c.Name, "CHON_IN_GPLX", StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException($"Bảng NguoiLX_HoSo trong '{targetDb}' không có cột CHON_IN_GPLX.");

        await using var tx = (SqlTransaction)await dstConn.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        try
        {
            var affected = await ExecuteUpdateChonInGplxCoreAsync(dstConn, tx, targetMaKH.Trim(), chonInValue, chonInCol, ct);
            await tx.CommitAsync(CancellationToken.None);
            return affected;
        }
        catch
        {
            try
            {
                if (dstConn.State == ConnectionState.Open)
                    await tx.RollbackAsync(CancellationToken.None);
            }
            catch { }
            throw;
        }
    }

    private static async Task<int> ExecuteUpdateChonInGplxCoreAsync(
        SqlConnection dstConn,
        SqlTransaction tx,
        string targetMaKH,
        int chonInValue,
        ColumnMeta chonInCol,
        CancellationToken ct)
    {
        var typeLower = chonInCol.TypeName.ToLowerInvariant();
        var isNumeric = typeLower is "int" or "smallint" or "tinyint" or "bigint" or "numeric" or "decimal";
        const string sql = "UPDATE [dbo].[NguoiLX_HoSo] SET [CHON_IN_GPLX] = @chonIn WHERE [MaKhoaHoc] = @maKH;";
        await using var cmd = new SqlCommand(sql, dstConn, tx) { CommandTimeout = 30 };
        cmd.Parameters.Add(isNumeric
            ? new SqlParameter("@chonIn", SqlDbType.Int) { Value = chonInValue }
            : new SqlParameter("@chonIn", SqlDbType.VarChar, 10) { Value = chonInValue.ToString(CultureInfo.InvariantCulture) });
        cmd.Parameters.Add(new SqlParameter("@maKH", SqlDbType.VarChar, 20) { Value = targetMaKH });
        return await cmd.ExecuteNonQueryAsync(ct);
    }

    private sealed record StudentParityRecord(
        string MaDK,
        string SoHoSo,
        string HoVaTen,
        string SoCMT,
        string NgaySinh,
        string GioiTinh,
        string DuongDanAnh,
        string ChonInGplx);

    private sealed record CourseHeaderRecord(
        string MaKH,
        string TenKH,
        string MaCSDT,
        string HangGPLX,
        string HangDT,
        DateTime? NgayKG,
        DateTime? NgayBG);

    public async Task<LegacyCourseComparisonReport> CompareCourseParityAsync(
        SqlConnectionSettings baseSettings,
        LegacyCourseCopyOptions options,
        string sourceMaKH,
        string? explicitTargetMaKH = null,
        CancellationToken ct = default)
    {
        var sourceDb = options.SourceDatabase.Trim();
        var targetDb = options.TargetDatabase.Trim();
        var targetCsdt = options.TargetCsdt.Trim();

        if (string.IsNullOrWhiteSpace(sourceDb) || string.IsNullOrWhiteSpace(targetDb))
            throw new InvalidOperationException("Chưa chọn Database nguồn hoặc Database đích.");

        CourseHeaderRecord srcHeader;
        string? maHangMoi;
        List<StudentParityRecord> srcStudents;
        int srcGplxCount;
        List<string> srcGiayToKeys;

        await using (var srcConn = SqlConnectionFactory.Create(baseSettings with { Database = sourceDb }))
        {
            await srcConn.OpenAsync(ct);
            srcHeader = await ReadCourseHeaderAsync(srcConn, sourceMaKH, ct)
                ?? throw new InvalidOperationException($"Không tìm thấy khóa học '{sourceMaKH}' trong '{sourceDb}'.");

            var effHang = !string.IsNullOrWhiteSpace(options.HangGplxOverride)
                ? options.HangGplxOverride.Trim()
                : srcHeader.HangGPLX;
            maHangMoi = await TryReadMaHangMoiAsync(srcConn, effHang, ct);
            srcStudents = await ReadStudentsForParityAsync(srcConn, srcHeader.MaKH, hasChonInCol: false, ct);

            var srcMaDks = srcStudents.Select(s => s.MaDK).ToList();
            srcGplxCount = await CountRowsByMaDkAsync(srcConn, "NguoiLX_GPLX", srcMaDks, ct);
            srcGiayToKeys = await ReadGiayToMaGtsByMaDkAsync(srcConn, srcMaDks, ct);
        }

        var effectiveHangGplx = !string.IsNullOrWhiteSpace(options.HangGplxOverride)
            ? options.HangGplxOverride.Trim()
            : srcHeader.HangGPLX;
        var newClassToken = LegacyCourseCodeTransformer.ResolveNewClassToken(effectiveHangGplx, maHangMoi);
        var expectedMode = options.ChonInGplxMode == LegacyChonInGplxMode.KeepSource
            ? LegacyChonInGplxMode.Auto
            : options.ChonInGplxMode;
        var expectedChonIn = LegacyCourseCodeTransformer.ResolveTargetChonInGplx(
            expectedMode,
            effectiveHangGplx,
            newClassToken,
            sourceDb,
            srcHeader.MaCSDT) ?? 2;

        var srcByTargetMaDk = new Dictionary<string, StudentParityRecord>(StringComparer.OrdinalIgnoreCase);
        var srcMaDkToTarget = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in srcStudents)
        {
            var tMaDk = LegacyCourseCodeTransformer.TransformMaDK(s.MaDK, srcHeader.MaCSDT, targetCsdt);
            srcMaDkToTarget[s.MaDK] = tMaDk;
            srcByTargetMaDk[tMaDk] = s;
        }

        await using var dstConn = SqlConnectionFactory.Create(baseSettings with { Database = targetDb });
        await dstConn.OpenAsync(ct);

        var targetMaGtSet = await ReadStringKeySetAsync(dstConn, "DM_GiayTo", "MaGT", ct);
        var effectiveSrcGiayToCount = targetMaGtSet.Count > 0
            ? srcGiayToKeys.Count(g => targetMaGtSet.Contains(g))
            : srcGiayToKeys.Count;

        string? resolvedTargetMaKH = string.IsNullOrWhiteSpace(explicitTargetMaKH) ? null : explicitTargetMaKH.Trim();
        var detectionMethod = resolvedTargetMaKH is not null ? "Chọn thủ công" : string.Empty;

        if (resolvedTargetMaKH is null)
        {
            // 1. Auto-detect by transformed student MaDKs (most reliable, handles auto-incremented MaKH!)
            if (srcByTargetMaDk.Count > 0)
            {
                resolvedTargetMaKH = await FindMostCommonTargetCourseByMaDksAsync(dstConn, srcByTargetMaDk.Keys.ToList(), ct);
                if (!string.IsNullOrWhiteSpace(resolvedTargetMaKH))
                    detectionMethod = "Tự dò theo MaDK học viên";
            }

            // 2. Fallback: exact planned Step 3 MaKH or original source MaKH
            if (string.IsNullOrWhiteSpace(resolvedTargetMaKH))
            {
                var planned = LegacyCourseCodeTransformer.BuildTargetMaKH(srcHeader.MaKH, newClassToken, targetCsdt, null);
                var existingMaKhs = await ReadExistingMaKhsAsync(dstConn, ct);
                if (existingMaKhs.Contains(planned.InitialStep3MaKH))
                {
                    resolvedTargetMaKH = planned.InitialStep3MaKH;
                    detectionMethod = "Tự dò theo mã quy đổi";
                }
                else if (existingMaKhs.Contains(srcHeader.MaKH))
                {
                    resolvedTargetMaKH = srcHeader.MaKH;
                    detectionMethod = "Tự dò theo mã khóa gốc";
                }
            }

            // 3. Fallback: matching TenKH + NgayKG
            if (string.IsNullOrWhiteSpace(resolvedTargetMaKH) && !string.IsNullOrWhiteSpace(srcHeader.TenKH))
            {
                resolvedTargetMaKH = await FindTargetCourseByNameAndStartDateAsync(dstConn, srcHeader.TenKH, srcHeader.NgayKG, ct);
                if (!string.IsNullOrWhiteSpace(resolvedTargetMaKH))
                    detectionMethod = "Tự dò theo Tên khóa & Ngày KG";
            }
        }

        CourseHeaderRecord? dstHeader = null;
        if (!string.IsNullOrWhiteSpace(resolvedTargetMaKH))
            dstHeader = await ReadCourseHeaderAsync(dstConn, resolvedTargetMaKH, ct);

        if (dstHeader is null)
        {
            var missingRows = srcStudents.Select(s =>
            {
                var hasPhoto = !string.IsNullOrWhiteSpace(s.DuongDanAnh);
                return new LegacyStudentComparisonRow(
                    Status: LegacyStudentComparisonStatus.MissingInTarget,
                    SoHoSo: s.SoHoSo,
                    SourceMaDK: s.MaDK,
                    TargetMaDK: srcMaDkToTarget[s.MaDK],
                    HoVaTen: s.HoVaTen,
                    SoCCCD: s.SoCMT,
                    NgaySinh: s.NgaySinh,
                    TargetChonInGplx: "—",
                    HasExpectedChonIn: false,
                    SourceHasPhoto: hasPhoto,
                    TargetHasPhoto: false,
                    PhotoStatusLabel: hasPhoto ? "⚠ Chưa copy ảnh" : "— Không ảnh",
                    DifferenceNotes: "Chưa tìm thấy khóa học tương ứng ở database cũ.");
            }).ToList();

            return new LegacyCourseComparisonReport(
                SourceDatabase: sourceDb,
                TargetDatabase: targetDb,
                SourceMaKH: srcHeader.MaKH,
                SourceTenKH: srcHeader.TenKH,
                SourceHangGPLX: srcHeader.HangGPLX,
                TargetMaKH: resolvedTargetMaKH,
                TargetTenKH: string.Empty,
                TargetHangGPLX: string.Empty,
                TargetCourseExists: false,
                DetectionMethod: string.IsNullOrWhiteSpace(detectionMethod) ? "Chưa tìm thấy khóa cũ" : detectionMethod,
                ExpectedChonInGplx: expectedChonIn,
                SourceStudentCount: srcStudents.Count,
                TargetStudentCount: 0,
                MatchedStudentCount: 0,
                MissingInTargetCount: missingRows.Count,
                ExtraInTargetCount: 0,
                FieldMismatchCount: 0,
                SourceGplxCount: srcGplxCount,
                TargetGplxCount: 0,
                SourceGiayToCount: effectiveSrcGiayToCount,
                TargetGiayToCount: 0,
                SourcePhotoCount: srcStudents.Count(s => !string.IsNullOrWhiteSpace(s.DuongDanAnh)),
                TargetPhotoCount: 0,
                TargetCorrectChonInCount: 0,
                TargetWrongChonInCount: 0,
                CourseHeaderDifferences: ["Chưa tồn tại khóa học đối ứng trong database cũ."],
                StudentRows: missingRows);
        }

        var headerDiffs = new List<string>();
        if (!string.Equals(srcHeader.TenKH.Trim(), dstHeader.TenKH.Trim(), StringComparison.OrdinalIgnoreCase))
            headerDiffs.Add($"TenKH lệch: mới='{srcHeader.TenKH}' ≠ cũ='{dstHeader.TenKH}'");
        if (srcHeader.NgayKG?.Date != dstHeader.NgayKG?.Date)
            headerDiffs.Add($"NgayKG lệch: mới={srcHeader.NgayKG?.ToString("dd/MM/yyyy") ?? "—"} ≠ cũ={dstHeader.NgayKG?.ToString("dd/MM/yyyy") ?? "—"}");
        if (srcHeader.NgayBG?.Date != dstHeader.NgayBG?.Date)
            headerDiffs.Add($"NgayBG lệch: mới={srcHeader.NgayBG?.ToString("dd/MM/yyyy") ?? "—"} ≠ cũ={dstHeader.NgayBG?.ToString("dd/MM/yyyy") ?? "—"}");
        if (!string.Equals(dstHeader.MaCSDT.Trim(), targetCsdt, StringComparison.OrdinalIgnoreCase))
            headerDiffs.Add($"MaCSDT ở DB cũ='{dstHeader.MaCSDT}' (dự kiến '{targetCsdt}')");

        var dstHsCols = await ReadInsertableColumnsAsync(dstConn, "NguoiLX_HoSo", ct);
        var hasChonInCol = dstHsCols.Any(c => string.Equals(c.Name, "CHON_IN_GPLX", StringComparison.OrdinalIgnoreCase));
        var dstStudents = await ReadStudentsForParityAsync(dstConn, dstHeader.MaKH, hasChonInCol, ct);
        var dstByMaDk = dstStudents.ToDictionary(s => s.MaDK, StringComparer.OrdinalIgnoreCase);

        var dstMaDks = dstStudents.Select(s => s.MaDK).ToList();
        var dstGplxCount = await CountRowsByMaDkAsync(dstConn, "NguoiLX_GPLX", dstMaDks, ct);
        var dstGiayToCount = await CountRowsByMaDkAsync(dstConn, "NguoiLXHS_GiayTo", dstMaDks, ct);

        var expectedChonInStr = expectedChonIn.ToString(CultureInfo.InvariantCulture);
        var rows = new List<LegacyStudentComparisonRow>();
        var matched = 0;
        var missing = 0;
        var extra = 0;
        var mismatch = 0;
        var correctChonIn = 0;
        var wrongChonIn = 0;

        foreach (var src in srcStudents)
        {
            var tMaDk = srcMaDkToTarget[src.MaDK];
            var srcHasPhoto = !string.IsNullOrWhiteSpace(src.DuongDanAnh);

            if (!dstByMaDk.TryGetValue(tMaDk, out var dst))
            {
                missing++;
                rows.Add(new LegacyStudentComparisonRow(
                    Status: LegacyStudentComparisonStatus.MissingInTarget,
                    SoHoSo: src.SoHoSo,
                    SourceMaDK: src.MaDK,
                    TargetMaDK: tMaDk,
                    HoVaTen: src.HoVaTen,
                    SoCCCD: src.SoCMT,
                    NgaySinh: src.NgaySinh,
                    TargetChonInGplx: "—",
                    HasExpectedChonIn: false,
                    SourceHasPhoto: srcHasPhoto,
                    TargetHasPhoto: false,
                    PhotoStatusLabel: srcHasPhoto ? "⚠ Thiếu ở cũ" : "— Không ảnh",
                    DifferenceNotes: "Không có hồ sơ này trong khóa học ở database cũ."));
                continue;
            }

            var dstHasPhoto = !string.IsNullOrWhiteSpace(dst.DuongDanAnh);
            var chonInOk = !hasChonInCol || string.Equals(dst.ChonInGplx.Trim(), expectedChonInStr, StringComparison.Ordinal);
            if (chonInOk) correctChonIn++; else wrongChonIn++;

            var diffs = new List<string>();
            if (!string.Equals(src.HoVaTen.Trim(), dst.HoVaTen.Trim(), StringComparison.OrdinalIgnoreCase))
                diffs.Add($"Tên: '{src.HoVaTen}' ≠ '{dst.HoVaTen}'");

            var srcCccd = StudentIdentityNormalizer.NormalizeIdCard(src.SoCMT);
            var dstCccd = StudentIdentityNormalizer.NormalizeIdCard(dst.SoCMT);
            if (!string.Equals(srcCccd, dstCccd, StringComparison.OrdinalIgnoreCase))
                diffs.Add($"CCCD: '{src.SoCMT}' ≠ '{dst.SoCMT}'");

            if (!string.Equals(src.NgaySinh.Trim(), dst.NgaySinh.Trim(), StringComparison.OrdinalIgnoreCase))
                diffs.Add($"NS: '{src.NgaySinh}' ≠ '{dst.NgaySinh}'");

            if (!AreSoHoSoEquivalent(src.SoHoSo, dst.SoHoSo))
                diffs.Add($"Số HS: '{src.SoHoSo}' ≠ '{dst.SoHoSo}'");

            if (!string.Equals(src.GioiTinh.Trim(), dst.GioiTinh.Trim(), StringComparison.OrdinalIgnoreCase))
                diffs.Add($"GT: '{src.GioiTinh}' ≠ '{dst.GioiTinh}'");

            if (!chonInOk)
                diffs.Add($"CHON_IN_GPLX='{dst.ChonInGplx}' (cần '{expectedChonInStr}')");

            string photoLabel;
            if (!srcHasPhoto && !dstHasPhoto)
            {
                photoLabel = "— Không ảnh";
            }
            else if (srcHasPhoto && !dstHasPhoto)
            {
                photoLabel = "⚠ Thiếu ảnh ở cũ";
                diffs.Add("Thiếu đường dẫn ảnh ở DB cũ");
            }
            else if (!srcHasPhoto && dstHasPhoto)
            {
                photoLabel = "ℹ Chỉ có ở cũ";
            }
            else
            {
                var srcExt = Path.GetExtension(src.DuongDanAnh.Trim());
                var dstExt = Path.GetExtension(dst.DuongDanAnh.Trim());
                var expectedFileName = $"{tMaDk}{(string.IsNullOrWhiteSpace(srcExt) ? ".jp2" : srcExt)}";
                var actualFileName = LegacyCourseCodeTransformer.ExtractFileName(dst.DuongDanAnh);
                if (string.Equals(actualFileName, expectedFileName, StringComparison.OrdinalIgnoreCase))
                {
                    photoLabel = $"✔ Đủ ({(string.IsNullOrWhiteSpace(dstExt) ? ".jp2" : dstExt)})";
                }
                else
                {
                    photoLabel = "⚠ Lệch tên ảnh";
                    diffs.Add($"Ảnh đích='{actualFileName}' (dự kiến '{expectedFileName}')");
                }
            }

            if (diffs.Count == 0)
            {
                matched++;
                rows.Add(new LegacyStudentComparisonRow(
                    Status: LegacyStudentComparisonStatus.Matched,
                    SoHoSo: src.SoHoSo,
                    SourceMaDK: src.MaDK,
                    TargetMaDK: dst.MaDK,
                    HoVaTen: src.HoVaTen,
                    SoCCCD: src.SoCMT,
                    NgaySinh: src.NgaySinh,
                    TargetChonInGplx: hasChonInCol ? dst.ChonInGplx : "N/A",
                    HasExpectedChonIn: true,
                    SourceHasPhoto: srcHasPhoto,
                    TargetHasPhoto: dstHasPhoto,
                    PhotoStatusLabel: photoLabel,
                    DifferenceNotes: "Khớp toàn bộ"));
            }
            else
            {
                mismatch++;
                rows.Add(new LegacyStudentComparisonRow(
                    Status: LegacyStudentComparisonStatus.FieldMismatch,
                    SoHoSo: src.SoHoSo,
                    SourceMaDK: src.MaDK,
                    TargetMaDK: dst.MaDK,
                    HoVaTen: src.HoVaTen,
                    SoCCCD: src.SoCMT,
                    NgaySinh: src.NgaySinh,
                    TargetChonInGplx: hasChonInCol ? dst.ChonInGplx : "N/A",
                    HasExpectedChonIn: chonInOk,
                    SourceHasPhoto: srcHasPhoto,
                    TargetHasPhoto: dstHasPhoto,
                    PhotoStatusLabel: photoLabel,
                    DifferenceNotes: string.Join("; ", diffs)));
            }
        }

        foreach (var dst in dstStudents)
        {
            if (srcByTargetMaDk.ContainsKey(dst.MaDK))
                continue;

            extra++;
            var chonInOk = !hasChonInCol || string.Equals(dst.ChonInGplx.Trim(), expectedChonInStr, StringComparison.Ordinal);
            if (chonInOk) correctChonIn++; else wrongChonIn++;

            var dstHasPhoto = !string.IsNullOrWhiteSpace(dst.DuongDanAnh);
            rows.Add(new LegacyStudentComparisonRow(
                Status: LegacyStudentComparisonStatus.ExtraInTarget,
                SoHoSo: dst.SoHoSo,
                SourceMaDK: "—",
                TargetMaDK: dst.MaDK,
                HoVaTen: dst.HoVaTen,
                SoCCCD: dst.SoCMT,
                NgaySinh: dst.NgaySinh,
                TargetChonInGplx: hasChonInCol ? dst.ChonInGplx : "N/A",
                HasExpectedChonIn: chonInOk,
                SourceHasPhoto: false,
                TargetHasPhoto: dstHasPhoto,
                PhotoStatusLabel: dstHasPhoto ? "ℹ Ảnh ở cũ" : "— Không ảnh",
                DifferenceNotes: chonInOk
                    ? "Hồ sơ chỉ tồn tại ở database cũ (không có trong khóa nguồn)."
                    : $"Hồ sơ dư ở database cũ; CHON_IN_GPLX='{dst.ChonInGplx}' (cần '{expectedChonInStr}')"));
        }

        // Show issues first, then sorted by SoHoSo
        var orderedRows = rows
            .OrderBy(r => r.Status == LegacyStudentComparisonStatus.Matched ? 1 : 0)
            .ThenBy(r => r.Status)
            .ThenBy(r => r.SoHoSo, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.HoVaTen, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new LegacyCourseComparisonReport(
            SourceDatabase: sourceDb,
            TargetDatabase: targetDb,
            SourceMaKH: srcHeader.MaKH,
            SourceTenKH: srcHeader.TenKH,
            SourceHangGPLX: srcHeader.HangGPLX,
            TargetMaKH: dstHeader.MaKH,
            TargetTenKH: dstHeader.TenKH,
            TargetHangGPLX: dstHeader.HangGPLX,
            TargetCourseExists: true,
            DetectionMethod: detectionMethod,
            ExpectedChonInGplx: expectedChonIn,
            SourceStudentCount: srcStudents.Count,
            TargetStudentCount: dstStudents.Count,
            MatchedStudentCount: matched,
            MissingInTargetCount: missing,
            ExtraInTargetCount: extra,
            FieldMismatchCount: mismatch,
            SourceGplxCount: srcGplxCount,
            TargetGplxCount: dstGplxCount,
            SourceGiayToCount: effectiveSrcGiayToCount,
            TargetGiayToCount: dstGiayToCount,
            SourcePhotoCount: srcStudents.Count(s => !string.IsNullOrWhiteSpace(s.DuongDanAnh)),
            TargetPhotoCount: dstStudents.Count(s => !string.IsNullOrWhiteSpace(s.DuongDanAnh)),
            TargetCorrectChonInCount: correctChonIn,
            TargetWrongChonInCount: wrongChonIn,
            CourseHeaderDifferences: headerDiffs,
            StudentRows: orderedRows);
    }

    private static bool AreSoHoSoEquivalent(string a, string b)
    {
        var ta = a.Trim();
        var tb = b.Trim();
        if (string.Equals(ta, tb, StringComparison.OrdinalIgnoreCase)) return true;
        if (int.TryParse(ta, NumberStyles.Integer, CultureInfo.InvariantCulture, out var ia) &&
            int.TryParse(tb, NumberStyles.Integer, CultureInfo.InvariantCulture, out var ib))
            return ia == ib;
        return false;
    }

    private static async Task<CourseHeaderRecord?> ReadCourseHeaderAsync(
        SqlConnection conn,
        string maKH,
        CancellationToken ct)
    {
        const string sql = """
            SELECT TOP (1) [MaKH], ISNULL([TenKH], N''), ISNULL([MaCSDT], N''),
                   ISNULL([HangGPLX], N''), ISNULL([HangDT], N''), [NgayKG], [NgayBG]
            FROM [dbo].[KhoaHoc]
            WHERE [MaKH] = @maKH;
            """;
        await using var cmd = new SqlCommand(sql, conn) { CommandTimeout = 15 };
        cmd.Parameters.Add(new SqlParameter("@maKH", SqlDbType.VarChar, 20) { Value = maKH.Trim() });
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct)) return null;
        return new CourseHeaderRecord(
            MaKH: SafeString(reader, 0),
            TenKH: SafeString(reader, 1),
            MaCSDT: SafeString(reader, 2),
            HangGPLX: SafeString(reader, 3),
            HangDT: SafeString(reader, 4),
            NgayKG: reader.IsDBNull(5) ? null : reader.GetDateTime(5),
            NgayBG: reader.IsDBNull(6) ? null : reader.GetDateTime(6));
    }

    private static async Task<List<StudentParityRecord>> ReadStudentsForParityAsync(
        SqlConnection conn,
        string maKH,
        bool hasChonInCol,
        CancellationToken ct)
    {
        var chonInExpr = hasChonInCol ? "ISNULL(CAST(hs.[CHON_IN_GPLX] AS NVARCHAR(20)), N'')" : "N''";
        var sql = $"""
            SELECT hs.[MaDK], ISNULL(hs.[SoHoSo], N''), ISNULL(lx.[HoVaTen], N''),
                   ISNULL(lx.[SoCMT], N''), ISNULL(CONVERT(VARCHAR(20), lx.[NgaySinh]), N''),
                   ISNULL(lx.[GioiTinh], N''), ISNULL(hs.[DuongDanAnh], N''), {chonInExpr}
            FROM [dbo].[NguoiLX_HoSo] hs
            LEFT JOIN [dbo].[NguoiLX] lx ON lx.[MaDK] = hs.[MaDK]
            WHERE hs.[MaKhoaHoc] = @maKH
            ORDER BY hs.[SoHoSo], hs.[MaDK];
            """;

        var list = new List<StudentParityRecord>();
        await using var cmd = new SqlCommand(sql, conn) { CommandTimeout = 30 };
        cmd.Parameters.Add(new SqlParameter("@maKH", SqlDbType.VarChar, 20) { Value = maKH.Trim() });
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            list.Add(new StudentParityRecord(
                MaDK: SafeString(reader, 0),
                SoHoSo: SafeString(reader, 1),
                HoVaTen: SafeString(reader, 2),
                SoCMT: SafeString(reader, 3),
                NgaySinh: SafeString(reader, 4),
                GioiTinh: SafeString(reader, 5),
                DuongDanAnh: SafeString(reader, 6),
                ChonInGplx: SafeString(reader, 7)));
        }
        return list;
    }

    private static async Task<string?> FindMostCommonTargetCourseByMaDksAsync(
        SqlConnection dstConn,
        IReadOnlyList<string> targetMaDks,
        CancellationToken ct)
    {
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        const int batchSize = 200;
        for (var offset = 0; offset < targetMaDks.Count; offset += batchSize)
        {
            var chunk = targetMaDks.Skip(offset).Take(batchSize).ToList();
            var pNames = chunk.Select((_, idx) => $"@m{idx}").ToArray();
            var sql = $"""
                SELECT [MaKhoaHoc], COUNT(1)
                FROM [dbo].[NguoiLX_HoSo]
                WHERE [MaDK] IN ({string.Join(", ", pNames)})
                  AND [MaKhoaHoc] IS NOT NULL AND LTRIM(RTRIM([MaKhoaHoc])) <> N''
                GROUP BY [MaKhoaHoc];
                """;
            await using var cmd = new SqlCommand(sql, dstConn) { CommandTimeout = 20 };
            for (var i = 0; i < chunk.Count; i++)
                cmd.Parameters.Add(new SqlParameter(pNames[i], SqlDbType.VarChar, 30) { Value = chunk[i] });
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                var kh = SafeString(reader, 0);
                var cnt = reader.IsDBNull(1) ? 0 : reader.GetInt32(1);
                if (!string.IsNullOrWhiteSpace(kh))
                    counts[kh] = counts.TryGetValue(kh, out var prev) ? prev + cnt : cnt;
            }
        }

        return counts.Count == 0
            ? null
            : counts.OrderByDescending(kv => kv.Value).First().Key;
    }

    private static async Task<string?> FindTargetCourseByNameAndStartDateAsync(
        SqlConnection dstConn,
        string tenKH,
        DateTime? ngayKG,
        CancellationToken ct)
    {
        var sql = ngayKG is DateTime kg
            ? "SELECT TOP (1) [MaKH] FROM [dbo].[KhoaHoc] WHERE [TenKH] = @tenKH AND CAST([NgayKG] AS DATE) = @ngayKG ORDER BY [MaKH] DESC;"
            : "SELECT TOP (1) [MaKH] FROM [dbo].[KhoaHoc] WHERE [TenKH] = @tenKH ORDER BY [MaKH] DESC;";
        await using var cmd = new SqlCommand(sql, dstConn) { CommandTimeout = 15 };
        cmd.Parameters.Add(new SqlParameter("@tenKH", SqlDbType.NVarChar, 200) { Value = tenKH.Trim() });
        if (ngayKG is DateTime d)
            cmd.Parameters.Add(new SqlParameter("@ngayKG", SqlDbType.Date) { Value = d.Date });
        var val = await cmd.ExecuteScalarAsync(ct);
        return val is null or DBNull ? null : Convert.ToString(val, CultureInfo.InvariantCulture)?.Trim();
    }

    private static async Task<int> CountRowsByMaDkAsync(
        SqlConnection conn,
        string tableName,
        IReadOnlyList<string> maDks,
        CancellationToken ct)
    {
        if (maDks.Count == 0 || !await TableExistsAsync(conn, tableName, ct))
            return 0;

        var total = 0;
        const int batchSize = 200;
        for (var offset = 0; offset < maDks.Count; offset += batchSize)
        {
            var chunk = maDks.Skip(offset).Take(batchSize).ToList();
            var pNames = chunk.Select((_, idx) => $"@m{idx}").ToArray();
            var sql = $"SELECT COUNT(1) FROM [dbo].[{tableName}] WHERE [MaDK] IN ({string.Join(", ", pNames)});";
            await using var cmd = new SqlCommand(sql, conn) { CommandTimeout = 20 };
            for (var i = 0; i < chunk.Count; i++)
                cmd.Parameters.Add(new SqlParameter(pNames[i], SqlDbType.VarChar, 30) { Value = chunk[i] });
            total += Convert.ToInt32(await cmd.ExecuteScalarAsync(ct), CultureInfo.InvariantCulture);
        }
        return total;
    }

    private static async Task<List<string>> ReadGiayToMaGtsByMaDkAsync(
        SqlConnection conn,
        IReadOnlyList<string> maDks,
        CancellationToken ct)
    {
        var list = new List<string>();
        if (maDks.Count == 0 || !await TableExistsAsync(conn, "NguoiLXHS_GiayTo", ct))
            return list;

        const int batchSize = 200;
        for (var offset = 0; offset < maDks.Count; offset += batchSize)
        {
            var chunk = maDks.Skip(offset).Take(batchSize).ToList();
            var pNames = chunk.Select((_, idx) => $"@m{idx}").ToArray();
            var sql = $"SELECT ISNULL(CAST([MaGT] AS VARCHAR(20)), '') FROM [dbo].[NguoiLXHS_GiayTo] WHERE [MaDK] IN ({string.Join(", ", pNames)});";
            await using var cmd = new SqlCommand(sql, conn) { CommandTimeout = 20 };
            for (var i = 0; i < chunk.Count; i++)
                cmd.Parameters.Add(new SqlParameter(pNames[i], SqlDbType.VarChar, 30) { Value = chunk[i] });
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
                list.Add(SafeString(reader, 0));
        }
        return list;
    }

    private static string? ResolveExistingPhotoSource(
        string originalSourcePath,
        string sourceFileName,
        string sourceMaKH,
        string targetImageRoot)
    {
        if (File.Exists(originalSourcePath))
            return originalSourcePath;

        if (!string.IsNullOrWhiteSpace(targetImageRoot) && !string.IsNullOrWhiteSpace(sourceFileName))
        {
            var alt = Path.Combine(targetImageRoot, sourceMaKH, sourceFileName);
            if (File.Exists(alt)) return alt;
        }

        return null;
    }

    private static async Task BackupDatabaseAsync(
        SqlConnectionSettings baseSettings,
        string databaseName,
        string backupFolder,
        string backupFilePath,
        CancellationToken ct)
    {
        await using var conn = SqlConnectionFactory.Create(baseSettings, includeDatabase: false);
        await conn.OpenAsync(ct);

        try
        {
            await using var dirCmd = new SqlCommand("EXEC master.dbo.xp_create_subdir @dir;", conn) { CommandTimeout = 20 };
            dirCmd.Parameters.Add(new SqlParameter("@dir", SqlDbType.NVarChar, 4000) { Value = backupFolder });
            await dirCmd.ExecuteNonQueryAsync(ct);
        }
        catch
        {
            // Ignore if xp_create_subdir is unavailable or folder already exists
        }

        var safeDb = databaseName.Replace("]", "]]");
        var sql = $"BACKUP DATABASE [{safeDb}] TO DISK = @path WITH INIT;";
        await using var cmd = new SqlCommand(sql, conn) { CommandTimeout = 300 };
        cmd.Parameters.Add(new SqlParameter("@path", SqlDbType.NVarChar, 4000) { Value = backupFilePath });
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static async Task<bool> TableExistsAsync(SqlConnection conn, string tableName, CancellationToken ct)
    {
        const string sql = """
            SELECT COUNT(1)
            FROM sys.tables t
            JOIN sys.schemas s ON s.schema_id = t.schema_id
            WHERE s.name = N'dbo' AND t.name = @name;
            """;
        await using var cmd = new SqlCommand(sql, conn) { CommandTimeout = 15 };
        cmd.Parameters.Add(new SqlParameter("@name", SqlDbType.NVarChar, 128) { Value = tableName });
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct), CultureInfo.InvariantCulture) > 0;
    }

    private static async Task<string?> TryReadMaHangMoiAsync(SqlConnection conn, string maHang, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(maHang)) return null;
        try
        {
            const string sql = "SELECT TOP (1) [MaHangMoi] FROM [dbo].[DM_HangGPLX] WHERE [MaHang] = @maHang;";
            await using var cmd = new SqlCommand(sql, conn) { CommandTimeout = 15 };
            cmd.Parameters.Add(new SqlParameter("@maHang", SqlDbType.NVarChar, 20) { Value = maHang.Trim() });
            var val = await cmd.ExecuteScalarAsync(ct);
            return val is null or DBNull ? null : Convert.ToString(val, CultureInfo.InvariantCulture)?.Trim();
        }
        catch
        {
            return null;
        }
    }

    private static async Task<string> ResolveValidTargetClassAsync(
        SqlConnection dstConn,
        string tableName,
        string keyColumn,
        string? rawCode,
        string? newToken,
        CancellationToken ct)
    {
        var keys = await ReadStringKeySetAsync(dstConn, tableName, keyColumn, ct);
        if (keys.Count == 0)
            return rawCode?.Trim() ?? string.Empty;

        if (!string.IsNullOrWhiteSpace(rawCode) && keys.Contains(rawCode.Trim()))
            return rawCode.Trim();

        if (!string.IsNullOrWhiteSpace(newToken) && keys.Contains(newToken.Trim()))
            return newToken.Trim();

        return rawCode?.Trim() ?? string.Empty;
    }

    private static async Task<HashSet<string>> ReadStringKeySetAsync(
        SqlConnection conn,
        string tableName,
        string columnName,
        CancellationToken ct)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!await TableExistsAsync(conn, tableName, ct)) return set;
        try
        {
            var sql = $"SELECT [{columnName}] FROM [dbo].[{tableName}];";
            await using var cmd = new SqlCommand(sql, conn) { CommandTimeout = 15 };
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                if (!reader.IsDBNull(0))
                {
                    var val = Convert.ToString(reader.GetValue(0), CultureInfo.InvariantCulture)?.Trim();
                    if (!string.IsNullOrWhiteSpace(val))
                        set.Add(val);
                }
            }
        }
        catch { }
        return set;
    }

    private static async Task<HashSet<string>> ReadExistingMaKhsAsync(SqlConnection dstConn, CancellationToken ct)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        const string sql = "SELECT [MaKH] FROM [dbo].[KhoaHoc];";
        await using var cmd = new SqlCommand(sql, dstConn) { CommandTimeout = 20 };
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            var val = SafeString(reader, 0);
            if (!string.IsNullOrWhiteSpace(val))
                set.Add(val);
        }
        return set;
    }

    private static async Task<string> ResolveTargetMaSoGtvtAsync(
        SqlConnection dstConn,
        string targetCsdt,
        string fallback,
        CancellationToken ct)
    {
        try
        {
            const string sql = "SELECT TOP (1) [MaDVQL] FROM [dbo].[DM_DonViGTVT] WHERE [MaDV] = @maDV;";
            await using var cmd = new SqlCommand(sql, dstConn) { CommandTimeout = 15 };
            cmd.Parameters.Add(new SqlParameter("@maDV", SqlDbType.VarChar, 10) { Value = targetCsdt });
            var val = await cmd.ExecuteScalarAsync(ct);
            var s = val is null or DBNull ? string.Empty : Convert.ToString(val, CultureInfo.InvariantCulture)?.Trim() ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(s)) return s;
        }
        catch { }
        return fallback;
    }

    private static async Task<string?> DetectRecentImageRootAsync(SqlConnection dstConn, CancellationToken ct)
    {
        try
        {
            const string sql = """
                SELECT TOP (20) [DuongDanAnh]
                FROM [dbo].[NguoiLX_HoSo]
                WHERE [DuongDanAnh] IS NOT NULL AND LTRIM(RTRIM([DuongDanAnh])) <> N''
                ORDER BY [NgaySua] DESC;
                """;
            await using var cmd = new SqlCommand(sql, dstConn) { CommandTimeout = 15 };
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                var root = LegacyCourseCodeTransformer.ExtractImageRootFromPhotoPath(SafeString(reader, 0));
                if (!string.IsNullOrWhiteSpace(root))
                    return root;
            }
        }
        catch { }
        return null;
    }

    private static async Task<List<SourceStudentMini>> ReadSourceStudentsMiniAsync(
        SqlConnection srcConn,
        string sourceMaKH,
        CancellationToken ct)
    {
        const string sql = """
            SELECT hs.[MaDK], ISNULL(lx.[HoVaTen], N''), ISNULL(lx.[SoCMT], N''), ISNULL(hs.[DuongDanAnh], N'')
            FROM [dbo].[NguoiLX_HoSo] hs
            LEFT JOIN [dbo].[NguoiLX] lx ON lx.[MaDK] = hs.[MaDK]
            WHERE hs.[MaKhoaHoc] = @maKH
            ORDER BY hs.[MaDK];
            """;

        var list = new List<SourceStudentMini>();
        await using var cmd = new SqlCommand(sql, srcConn) { CommandTimeout = 30 };
        cmd.Parameters.Add(new SqlParameter("@maKH", SqlDbType.VarChar, 20) { Value = sourceMaKH });
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            list.Add(new SourceStudentMini(
                MaDK: SafeString(reader, 0),
                HoVaTen: SafeString(reader, 1),
                SoCMT: SafeString(reader, 2),
                DuongDanAnh: SafeString(reader, 3)));
        }
        return list;
    }

    private static async Task<Dictionary<string, (string HoVaTen, string SoCMT, string MaKH)>> ReadExistingTargetStudentsByMaDkAsync(
        SqlConnection dstConn,
        IReadOnlyList<string> targetMaDks,
        CancellationToken ct)
    {
        var map = new Dictionary<string, (string, string, string)>(StringComparer.OrdinalIgnoreCase);
        const int batchSize = 200;

        for (var offset = 0; offset < targetMaDks.Count; offset += batchSize)
        {
            var chunk = targetMaDks.Skip(offset).Take(batchSize).ToList();
            var pNames = chunk.Select((_, idx) => $"@m{idx}").ToArray();
            var sql = $"""
                SELECT lx.[MaDK], ISNULL(lx.[HoVaTen], N''), ISNULL(lx.[SoCMT], N''), ISNULL(hs.[MaKhoaHoc], N'')
                FROM [dbo].[NguoiLX] lx
                LEFT JOIN [dbo].[NguoiLX_HoSo] hs ON hs.[MaDK] = lx.[MaDK]
                WHERE lx.[MaDK] IN ({string.Join(", ", pNames)});
                """;

            await using var cmd = new SqlCommand(sql, dstConn) { CommandTimeout = 20 };
            for (var i = 0; i < chunk.Count; i++)
                cmd.Parameters.Add(new SqlParameter(pNames[i], SqlDbType.VarChar, 30) { Value = chunk[i] });

            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                var maDk = SafeString(reader, 0);
                map[maDk] = (SafeString(reader, 1), SafeString(reader, 2), SafeString(reader, 3));
            }
        }

        return map;
    }

    private static async Task<List<ColumnMeta>> ReadInsertableColumnsAsync(
        SqlConnection conn,
        string tableName,
        CancellationToken ct)
    {
        const string sql = """
            SELECT c.name, ty.name, c.max_length, c.is_nullable
            FROM sys.columns c
            JOIN sys.tables t ON t.object_id = c.object_id
            JOIN sys.schemas s ON s.schema_id = t.schema_id
            JOIN sys.types ty ON ty.user_type_id = c.user_type_id
            WHERE s.name = N'dbo' AND t.name = @tbl
              AND c.is_identity = 0
              AND c.is_computed = 0
              AND ty.name NOT IN (N'timestamp', N'rowversion')
            ORDER BY c.column_id;
            """;

        var list = new List<ColumnMeta>();
        await using var cmd = new SqlCommand(sql, conn) { CommandTimeout = 15 };
        cmd.Parameters.Add(new SqlParameter("@tbl", SqlDbType.NVarChar, 128) { Value = tableName });
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            list.Add(new ColumnMeta(
                Name: reader.GetString(0),
                TypeName: reader.GetString(1),
                MaxLength: reader.GetInt16(2),
                IsNullable: reader.GetBoolean(3)));
        }
        return list;
    }

    private static async Task<List<ColumnMeta>> ReadCommonInsertableColumnsAsync(
        SqlConnection srcConn,
        SqlConnection dstConn,
        string tableName,
        CancellationToken ct)
    {
        var srcCols = await ReadInsertableColumnsAsync(srcConn, tableName, ct);
        var dstCols = await ReadInsertableColumnsAsync(dstConn, tableName, ct);
        var srcSet = srcCols.Select(c => c.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

        // Keep destination column metadata (sizes & nullability) for safe truncation
        return dstCols.Where(c => srcSet.Contains(c.Name)).ToList();
    }

    private static async Task<List<Dictionary<string, object?>>> ReadRowsAsync(
        SqlConnection conn,
        string tableName,
        IReadOnlyList<ColumnMeta> cols,
        string whereClause,
        (string Name, object Value) param,
        CancellationToken ct)
    {
        var rows = new List<Dictionary<string, object?>>();
        if (cols.Count == 0) return rows;

        var selectList = string.Join(", ", cols.Select(c => $"[{c.Name}]"));
        var sql = $"SELECT {selectList} FROM [dbo].[{tableName}] WHERE {whereClause};";

        await using var cmd = new SqlCommand(sql, conn) { CommandTimeout = 60 };
        cmd.Parameters.Add(new SqlParameter(param.Name, param.Value));
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            var dict = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < cols.Count; i++)
                dict[cols[i].Name] = reader.IsDBNull(i) ? DBNull.Value : reader.GetValue(i);
            rows.Add(dict);
        }

        return rows;
    }

    private static async Task<List<Dictionary<string, object?>>> ReadRowsByMaDkListAsync(
        SqlConnection conn,
        string tableName,
        IReadOnlyList<ColumnMeta> cols,
        IReadOnlyList<string> maDks,
        CancellationToken ct)
    {
        var rows = new List<Dictionary<string, object?>>();
        if (cols.Count == 0 || maDks.Count == 0) return rows;

        var selectList = string.Join(", ", cols.Select(c => $"[{c.Name}]"));
        const int batchSize = 200;

        for (var offset = 0; offset < maDks.Count; offset += batchSize)
        {
            var chunk = maDks.Skip(offset).Take(batchSize).ToList();
            var pNames = chunk.Select((_, idx) => $"@m{idx}").ToArray();
            var sql = $"SELECT {selectList} FROM [dbo].[{tableName}] WHERE [MaDK] IN ({string.Join(", ", pNames)});";

            await using var cmd = new SqlCommand(sql, conn) { CommandTimeout = 60 };
            for (var i = 0; i < chunk.Count; i++)
                cmd.Parameters.Add(new SqlParameter(pNames[i], SqlDbType.VarChar, 30) { Value = chunk[i] });

            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                var dict = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
                for (var i = 0; i < cols.Count; i++)
                    dict[cols[i].Name] = reader.IsDBNull(i) ? DBNull.Value : reader.GetValue(i);
                rows.Add(dict);
            }
        }

        return rows;
    }

    private static async Task InsertRowAsync(
        SqlConnection dstConn,
        SqlTransaction tx,
        string tableName,
        IReadOnlyList<ColumnMeta> cols,
        Dictionary<string, object?> values,
        CancellationToken ct)
    {
        var colList = string.Join(", ", cols.Select(c => $"[{c.Name}]"));
        var paramList = string.Join(", ", cols.Select((_, i) => $"@p{i}"));
        var sql = $"INSERT INTO [dbo].[{tableName}] ({colList}) VALUES ({paramList});";

        await using var cmd = new SqlCommand(sql, dstConn, tx) { CommandTimeout = 30 };
        for (var i = 0; i < cols.Count; i++)
        {
            var col = cols[i];
            var rawVal = values.TryGetValue(col.Name, out var v) ? v : DBNull.Value;
            var safeVal = CoerceValueForTarget(col, rawVal);
            cmd.Parameters.Add(new SqlParameter($"@p{i}", safeVal ?? DBNull.Value));
        }

        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static object? CoerceValueForTarget(ColumnMeta col, object? value)
    {
        var typeLower = col.TypeName.ToLowerInvariant();
        var isStringCol = typeLower is "varchar" or "nvarchar" or "char" or "nchar";

        if (value is null or DBNull)
        {
            if (!col.IsNullable && isStringCol)
                return string.Empty;
            return DBNull.Value;
        }

        if (isStringCol && value is string s)
        {
            var maxChars = col.MaxLength < 0
                ? int.MaxValue
                : (typeLower is "nvarchar" or "nchar" ? col.MaxLength / 2 : col.MaxLength);
            if (maxChars > 0 && s.Length > maxChars)
                return s[..maxChars];
            return s;
        }

        return value;
    }

    private static string SafeString(SqlDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal)
            ? string.Empty
            : Convert.ToString(reader.GetValue(ordinal), CultureInfo.InvariantCulture)?.Trim() ?? string.Empty;
}
