using System.Data;
using System.Globalization;
using Microsoft.Data.SqlClient;
using PhanLich.Models;

namespace PhanLich.Database;

public sealed class GplxStudentAdmissionRepository : IStudentAdmissionRepository
{
    private sealed record ProcParamMeta(
        string Name,
        string SqlTypeName,
        short MaxLength,
        bool IsOutput,
        bool HasDefaultValue);

    public async Task<StudentAdmissionCatalogBundle> LoadCatalogBundleAsync(
        SqlConnectionSettings settings,
        CancellationToken cancellationToken = default)
    {
        await using var connection = SqlConnectionFactory.Create(settings);
        await connection.OpenAsync(cancellationToken);

        var (dvhcItems, provinces) = await LoadDvhcAndProvincesAsync(connection, cancellationToken);
        var licenseClasses = await LoadLicenseClassesAsync(connection, cancellationToken);
        var trainingClasses = await LoadTrainingClassesAsync(connection, cancellationToken);

        return new StudentAdmissionCatalogBundle(dvhcItems, provinces, licenseClasses, trainingClasses);
    }

    public async Task<AdmissionCourseMetadata> LoadCourseAdmissionMetadataAsync(
        SqlConnectionSettings settings,
        string courseId,
        CancellationToken cancellationToken = default)
    {
        await using var connection = SqlConnectionFactory.Create(settings);
        await connection.OpenAsync(cancellationToken);

        var maHangGplx = string.Empty;
        var hangDaoTao = string.Empty;
        int? minAge = null;
        int? maxStudents = null;

        // 1. Try stored procedure usp_QuangLA_PM4_ThuNhanHS_DSKhoaHoc @p_MaKH (from SQL Profiler trace)
        if (await ProcedureExistsAsync(connection, "usp_QuangLA_PM4_ThuNhanHS_DSKhoaHoc", cancellationToken))
        {
            try
            {
                await using var procCmd = new SqlCommand("dbo.usp_QuangLA_PM4_ThuNhanHS_DSKhoaHoc", connection)
                {
                    CommandType = CommandType.StoredProcedure,
                    CommandTimeout = 20
                };
                procCmd.Parameters.Add(new SqlParameter("@p_MaKH", SqlDbType.NVarChar, 50) { Value = courseId });

                await using var reader = await procCmd.ExecuteReaderAsync(cancellationToken);
                if (await reader.ReadAsync(cancellationToken))
                {
                    var rowDict = ReadRowCaseInsensitive(reader);
                    maHangGplx = FirstNonEmpty(rowDict, "MaHangGPLX", "HangGPLX", "MaHang");
                    hangDaoTao = FirstNonEmpty(rowDict, "HangDaoTao", "MaHangDT", "HeDaoTao");
                    minAge = FirstPositiveInt(rowDict, "TuoiToiThieu", "TuoiTT");
                    maxStudents = FirstPositiveInt(rowDict, "TongSoHV", "LuuLuong", "SoHocVien", "SoHVToiDa");
                }
            }
            catch (SqlException)
            {
                // Fallback to direct dbo.KhoaHoc inspection below
            }
        }

        // 2. Supplement from dbo.KhoaHoc columns if any metadata field is still empty
        var khCols = await ReadTableColumnsAsync(connection, "KhoaHoc", cancellationToken);
        if (khCols.Contains("MaKH"))
        {
            var wanted = new[]
            {
                "MaHangGPLX", "HangGPLX", "MaHang",
                "HangDaoTao", "MaHangDT",
                "TuoiToiThieu", "TongSoHV", "SoHocVien", "LuuLuong"
            }.Where(khCols.Contains).ToArray();

            if (wanted.Length > 0)
            {
                var selectList = string.Join(", ", wanted.Select(c => $"[{c}]"));
                var sql = $"SELECT TOP (1) {selectList} FROM dbo.KhoaHoc WHERE [MaKH] = @maKH;";
                await using var cmd = new SqlCommand(sql, connection);
                cmd.Parameters.Add(new SqlParameter("@maKH", SqlDbType.NVarChar, 50) { Value = courseId });
                await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
                if (await reader.ReadAsync(cancellationToken))
                {
                    var rowDict = ReadRowCaseInsensitive(reader);
                    if (string.IsNullOrWhiteSpace(maHangGplx))
                        maHangGplx = FirstNonEmpty(rowDict, "MaHangGPLX", "HangGPLX", "MaHang");
                    if (string.IsNullOrWhiteSpace(hangDaoTao))
                        hangDaoTao = FirstNonEmpty(rowDict, "HangDaoTao", "MaHangDT", "HangGPLX", "MaHangGPLX");
                    minAge ??= FirstPositiveInt(rowDict, "TuoiToiThieu");
                    maxStudents ??= FirstPositiveInt(rowDict, "TongSoHV", "SoHocVien", "LuuLuong");
                }
            }
        }

        if (string.IsNullOrWhiteSpace(maHangGplx) && !string.IsNullOrWhiteSpace(hangDaoTao))
            maHangGplx = hangDaoTao;
        if (string.IsNullOrWhiteSpace(hangDaoTao) && !string.IsNullOrWhiteSpace(maHangGplx))
            hangDaoTao = maHangGplx;

        minAge ??= InferDefaultMinimumAge(maHangGplx);

        // 3. Read existing course students' SoHoSo, Name, BirthYear, and CCCD (NguoiLX + NguoiLX_HoSo)
        var (existingCount, usedSoHoSoInts, usedSoHoSoRaw, existingCccds, existingIdentities) =
            await ReadExistingCourseAdmissionStateAsync(connection, courseId, cancellationToken);

        var nextSeq = 1;
        while (usedSoHoSoInts.Contains(nextSeq))
            nextSeq++;

        return new AdmissionCourseMetadata(
            MaKH: courseId,
            MaHangGPLX: maHangGplx,
            HangDaoTao: hangDaoTao,
            MinAge: minAge,
            MaxStudents: maxStudents,
            ExistingStudentCount: existingCount,
            NextSoHoSoInt: nextSeq,
            ExistingNormalizedCccds: existingCccds,
            UsedSoHoSoInts: usedSoHoSoInts,
            UsedSoHoSoRaw: usedSoHoSoRaw,
            ExistingIdentities: existingIdentities);
    }

    public async Task<int> WriteStudentAdmissionsBatchAsync(
        SqlConnectionSettings settings,
        StudentAdmissionBatchOptions options,
        IReadOnlyList<StudentAdmissionPreviewRow> selectedRows,
        bool uppercaseNames = true,
        IProgress<(int Completed, int Total, string CurrentStudent)>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (selectedRows.Count == 0)
            throw new InvalidOperationException("Chưa có hồ sơ học viên hợp lệ nào được tích chọn để lưu.");

        if (string.IsNullOrWhiteSpace(options.MaKH))
            throw new InvalidOperationException("Chưa chọn Khóa học đích.");

        if (string.IsNullOrWhiteSpace(options.MaHangGPLX) || string.IsNullOrWhiteSpace(options.HangDaoTao))
            throw new InvalidOperationException("Khóa học chưa xác định được Hạng GPLX / Hệ đào tạo. Hãy chọn Hạng GPLX trước khi lưu.");

        foreach (var row in selectedRows)
        {
            if (string.IsNullOrWhiteSpace(row.HoVaTen))
            {
                throw new InvalidOperationException(
                    $"Hồ sơ dòng #{row.Stt} đang trống Họ và tên.");
            }
        }

        await using var connection = SqlConnectionFactory.Create(settings);
        await connection.OpenAsync(cancellationToken);

        var procParams = await ReadProcedureParameterMetaAsync(
            connection,
            "usp_QuangLA_PM4_ThuNhanHS_ThemMoiCapNhat",
            cancellationToken);

        if (procParams.Count == 0)
        {
            throw new InvalidOperationException(
                "Không tìm thấy stored procedure dbo.usp_QuangLA_PM4_ThuNhanHS_ThemMoiCapNhat trên database hiện tại.");
        }

        var hsCols = await ReadTableColumnsAsync(connection, "NguoiLX_HoSo", cancellationToken);
        var lxCols = await ReadTableColumnsAsync(connection, "NguoiLX", cancellationToken);

        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var commitStarted = false;

        try
        {
            var (liveUsedInts, liveUsedRaw) = await ReadUsedSoHoSoInTransactionAsync(
                connection,
                transaction,
                hsCols,
                lxCols,
                options.MaKH,
                cancellationToken);
            var nextCandidate = 1;

            var total = selectedRows.Count;
            for (var i = 0; i < total; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var row = selectedRows[i];

                var effectiveSoHoSo = AllocateEffectiveSoHoSo(
                    row.SoHoSo,
                    liveUsedInts,
                    liveUsedRaw,
                    ref nextCandidate);

                var fullName = uppercaseNames
                    ? VietnameseCccdHelper.NormalizeUpperFullName(row.HoVaTen)
                    : row.HoVaTen.Trim();

                var ngaySinhSql = row.NgaySinh is DateTime dob
                    ? dob.ToString("yyyyMMdd", CultureInfo.InvariantCulture)
                    : string.Empty;
                var ngayCapSql = (row.NgayCap ?? DateTime.Today).ToString("yyyyMMdd", CultureInfo.InvariantCulture);
                var dvhcCode = row.MatchedDvhc?.MaDvhc ?? string.Empty;
                var noiCapCode = !string.IsNullOrWhiteSpace(row.NoiCapCode)
                    ? row.NoiCapCode.Trim()
                    : (row.MatchedDvhc?.MaDVQL ?? "44");
                var gioiTinhCode = !string.IsNullOrWhiteSpace(row.GioiTinhSqlCode) ? row.GioiTinhSqlCode : "M";
                var isUpgrade = options.AutoFillUpgradePlaceholders || UpgradeCourseHelper.IsUpgradeCourse(options.HangDaoTao);

                var soNamLx = isUpgrade ? Math.Max(options.UpgradeSoNamLaiXe, 1) : 0;
                var soKmLx = isUpgrade ? Math.Max(options.UpgradeSoKmLaiXe, 1000) : 0;
                var giayTo = isUpgrade && (string.IsNullOrWhiteSpace(options.GiayTo) || options.GiayTo == "1,2,3,")
                    ? "1,2,3,4,5,"
                    : (string.IsNullOrWhiteSpace(options.GiayTo) ? "1,2,3," : options.GiayTo);
                var soGplxDaCo = string.Empty;
                var hangGplxDaCo = string.Empty;
                var ngayTtSql = string.Empty;
                var ngayCapGplxSql = string.Empty;
                var ngayHhSql = string.Empty;
                var dvCapGplx = string.Empty;

                if (row.HasExcelGplx)
                {
                    soGplxDaCo = row.GplxSo.Trim();
                    var gplxDate = row.GplxNgayCap;
                    var rawClass = !string.IsNullOrWhiteSpace(row.GplxHangRaw)
                        ? row.GplxHangRaw
                        : (isUpgrade
                            ? (!string.IsNullOrWhiteSpace(options.UpgradeHangGplxDaCo)
                                ? options.UpgradeHangGplxDaCo
                                : UpgradeCourseHelper.ExtractSourceLicenseClass(options.HangDaoTao))
                            : string.Empty);
                    hangGplxDaCo = UpgradeCourseHelper.ResolveGplxClassForIssueDate(rawClass, gplxDate);
                    ngayCapGplxSql = gplxDate is DateTime gd ? gd.ToString("yyyyMMdd", CultureInfo.InvariantCulture) : string.Empty;
                    ngayTtSql = ngayCapGplxSql;
                    ngayHhSql = UpgradeCourseHelper.BuildExistingGplxExpirySql(hangGplxDaCo, gplxDate);
                    dvCapGplx = noiCapCode;
                }
                else if (isUpgrade)
                {
                    hangGplxDaCo = !string.IsNullOrWhiteSpace(options.UpgradeHangGplxDaCo)
                        ? options.UpgradeHangGplxDaCo.Trim()
                        : UpgradeCourseHelper.ExtractSourceLicenseClass(options.HangDaoTao);
                    dvCapGplx = !string.IsNullOrWhiteSpace(noiCapCode)
                        ? noiCapCode
                        : (!string.IsNullOrWhiteSpace(options.UpgradeDvCapGplx) ? options.UpgradeDvCapGplx.Trim() : "44");
                    soGplxDaCo = UpgradeCourseHelper.BuildPlaceholderGplxNumber(row.SoCCCD, dvCapGplx);
                    (ngayTtSql, ngayCapGplxSql, ngayHhSql) = UpgradeCourseHelper.BuildPlaceholderGplxDates(DateTime.Today, soNamLx);
                }

                await using var cmd = new SqlCommand("dbo.usp_QuangLA_PM4_ThuNhanHS_ThemMoiCapNhat", connection, transaction)
                {
                    CommandType = CommandType.StoredProcedure,
                    CommandTimeout = 30
                };

                var valueMap = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
                {
                    ["@p_out"] = 0,
                    ["@p_MaKH"] = options.MaKH,
                    ["@p_MaHangGPLX"] = options.MaHangGPLX,
                    ["@p_HangDaoTao"] = options.HangDaoTao,
                    ["@p_MaDK"] = string.Empty,
                    ["@p_SoHoSo"] = effectiveSoHoSo,
                    ["@p_NguoiNhanHSo"] = options.NguoiNhanHoSo ?? string.Empty,
                    ["@p_HoVaTen"] = fullName,
                    ["@p_HoVaTenIn"] = fullName,
                    ["@p_NgaySinh"] = ngaySinhSql,
                    ["@p_GioiTinh"] = gioiTinhCode,
                    ["@p_MaQuocTich"] = string.IsNullOrWhiteSpace(options.MaQuocTich) ? "VNM" : options.MaQuocTich,
                    ["@p_SoCMT"] = row.SoCCCD,
                    ["@p_NgayCap"] = ngayCapSql,
                    ["@p_NoiCap"] = noiCapCode,
                    ["@p_MaDVHC_TT"] = dvhcCode,
                    ["@p_ChiTiet_TT"] = string.Empty,
                    ["@p_MaDVHC_CT"] = dvhcCode,
                    ["@p_ChiTiet_CT"] = string.Empty,
                    ["@p_SoNamLX"] = soNamLx,
                    ["@p_SoKmLX"] = soKmLx,
                    ["@p_GiayTo"] = giayTo,
                    ["@p_SoGPLXDaCo"] = soGplxDaCo,
                    ["@p_HangGPLXDaCo"] = hangGplxDaCo,
                    ["@p_NgayTTGPLXDaCo"] = ngayTtSql,
                    ["@p_NgayCapGPLXDaCo"] = ngayCapGplxSql,
                    ["@p_NgayHHGPLXDaCo"] = ngayHhSql,
                    ["@p_DVCapGPLXDaCo"] = dvCapGplx,
                    ["@p_NoiCapGPLXDaCo"] = string.Empty,
                    ["@p_GhiChu"] = row.GhiChu ?? string.Empty,
                    ["@p_CHON_IN_GPLX"] = string.IsNullOrWhiteSpace(options.ChonInGplx) ? "1" : options.ChonInGplx,
                    ["@p_SO_CMND_CU"] = string.Empty
                };

                SqlParameter? pOutParam = null;
                SqlParameter? pMaDkParam = null;

                foreach (var meta in procParams)
                {
                    if (valueMap.TryGetValue(meta.Name, out var provided))
                    {
                        var sqlParam = CreateSqlParameter(meta, provided);
                        if (meta.Name.Equals("@p_out", StringComparison.OrdinalIgnoreCase))
                            pOutParam = sqlParam;
                        else if (meta.Name.Equals("@p_MaDK", StringComparison.OrdinalIgnoreCase))
                            pMaDkParam = sqlParam;
                        cmd.Parameters.Add(sqlParam);
                    }
                    else if (IsPhoneParameterName(meta.Name))
                    {
                        cmd.Parameters.Add(CreateSqlParameter(meta, row.SoDienThoai ?? string.Empty));
                    }
                    else if (!meta.HasDefaultValue)
                    {
                        var fallback = meta.SqlTypeName.Contains("char", StringComparison.OrdinalIgnoreCase)
                            ? (object)string.Empty
                            : meta.SqlTypeName.Contains("int", StringComparison.OrdinalIgnoreCase)
                                ? 0
                                : DBNull.Value;
                        cmd.Parameters.Add(CreateSqlParameter(meta, fallback));
                    }
                }

                await cmd.ExecuteNonQueryAsync(cancellationToken);

                if (await ReadTransactionCountAsync(connection, transaction) == 0)
                {
                    throw new InvalidOperationException(
                        $"Stored procedure đã tự hủy transaction tại hồ sơ #{effectiveSoHoSo} — {fullName} (CCCD: {row.SoCCCD}).");
                }

                var outVal = pOutParam?.Value is null or DBNull
                    ? 0
                    : Convert.ToInt32(pOutParam.Value, CultureInfo.InvariantCulture);
                var generatedMaDk = pMaDkParam?.Value is null or DBNull
                    ? string.Empty
                    : Convert.ToString(pMaDkParam.Value, CultureInfo.InvariantCulture)?.Trim() ?? string.Empty;

                if (outVal == 0 &&
                    options.MinDailyMaDkSequence > 1 &&
                    LegacyCourseCodeTransformer.TryExtractMaDkSequence(generatedMaDk, out var prefixWithDate, out var currentSeq) &&
                    currentSeq < options.MinDailyMaDkSequence)
                {
                    var shiftedMaDk = $"{prefixWithDate}-{options.MinDailyMaDkSequence:D6}";
                    await ShiftNewlyInsertedMaDkInTransactionAsync(
                        connection,
                        transaction,
                        generatedMaDk,
                        shiftedMaDk,
                        cancellationToken);
                    generatedMaDk = shiftedMaDk;
                }

                var verifiedInDb = await VerifyInsertedStudentInTransactionAsync(
                    connection,
                    transaction,
                    lxCols,
                    hsCols,
                    options.MaKH,
                    generatedMaDk,
                    effectiveSoHoSo,
                    row.SoCCCD,
                    cancellationToken);

                if (!verifiedInDb)
                {
                    var extraHint = outVal switch
                    {
                        -4 => " Gợi ý (mã -4): Kiểm tra điều kiện nâng hạng (Số năm lái xe, Số km lái xe tối thiểu — VD 50000, và thông tin GPLX hiện có).",
                        -2 => " Gợi ý (mã -2): Trùng Số CCCD/CMND hoặc Số hồ sơ đã tồn tại trong khóa học (hoặc vượt sĩ số tối đa của khóa).",
                        _ => " Hãy kiểm tra CCCD hoặc Số hồ sơ có bị trùng trên hệ thống không."
                    };
                    throw new InvalidOperationException(
                        $"Không tạo được hồ sơ #{effectiveSoHoSo} — {fullName} (CCCD: {row.SoCCCD}, mã trả về @p_out={outVal}).{extraHint}");
                }

                progress?.Report((i + 1, total, fullName));
            }

            commitStarted = true;
            await transaction.CommitAsync(CancellationToken.None);
            return selectedRows.Count;
        }
        catch (Exception ex) when (!commitStarted)
        {
            var outcomeUnknown = false;
            try
            {
                if (connection.State == ConnectionState.Open && await ReadTransactionCountAsync(connection, transaction) > 0)
                    await transaction.RollbackAsync(CancellationToken.None);
            }
            catch
            {
                outcomeUnknown = true;
            }

            throw new ScheduleWriteException(
                outcomeUnknown
                    ? "Không xác nhận được trạng thái rollback khi lưu hồ sơ học viên. Hãy kiểm tra danh sách khóa học trước khi thử lại."
                    : $"Lưu hồ sơ học viên thất bại và toàn bộ đợt nhập đã được hoàn tác an toàn: {ex.Message}",
                ex,
                outcomeUnknown);
        }
        catch (Exception ex)
        {
            throw new ScheduleWriteException(
                "Mất phản hồi trong lúc commit đợt nhập hồ sơ học viên. Không rõ dữ liệu đã lưu hay chưa; hãy tải lại danh sách học viên của khóa trước khi thực hiện lại.",
                ex,
                outcomeUnknown: true);
        }
    }

    private static async Task<(IReadOnlyList<DvhcItem> Items, IReadOnlyList<ProvinceOption> Provinces)> LoadDvhcAndProvincesAsync(
        SqlConnection connection,
        CancellationToken ct)
    {
        var cols = await ReadTableColumnsAsync(connection, "DM_DVHC", ct);
        if (!cols.Contains("MaDvhc") || !cols.Contains("TenDvhc"))
            return ([], []);

        var selectParts = new List<string>
        {
            "[MaDvhc]",
            cols.Contains("MaDVQL") ? "[MaDVQL]" : "N'' AS [MaDVQL]",
            "[TenDvhc]",
            cols.Contains("TenDayDu") ? "[TenDayDu]" : "N'' AS [TenDayDu]",
            cols.Contains("TenNganGon") ? "[TenNganGon]" : "N'' AS [TenNganGon]",
            cols.Contains("LoaiDvhc") ? "CONVERT(nvarchar(20), [LoaiDvhc]) AS [LoaiDvhc]" : "N'' AS [LoaiDvhc]",
            cols.Contains("TrangThai") ? "CONVERT(nvarchar(20), [TrangThai]) AS [TrangThai]" : "N'1' AS [TrangThai]"
        };

        var sql = $"SELECT {string.Join(", ", selectParts)} FROM [dbo].[DM_DVHC];";
        var rawRows = new List<(string MaDvhc, string MaDVQL, string TenDvhc, string TenDayDu, string TenNganGon, string LoaiDvhc, bool IsActive)>();

        await using (var cmd = new SqlCommand(sql, connection) { CommandTimeout = 30 })
        await using (var reader = await cmd.ExecuteReaderAsync(ct))
        {
            while (await reader.ReadAsync(ct))
            {
                var maDvhc = SafeString(reader, 0);
                var maDvql = SafeString(reader, 1);
                var tenDvhc = SafeString(reader, 2);
                var tenDayDu = SafeString(reader, 3);
                var tenNganGon = SafeString(reader, 4);
                var loai = SafeString(reader, 5);
                var ttRaw = SafeString(reader, 6);
                var active = string.IsNullOrWhiteSpace(ttRaw) ||
                             ttRaw.Equals("1", StringComparison.OrdinalIgnoreCase) ||
                             ttRaw.Equals("True", StringComparison.OrdinalIgnoreCase);

                if (!string.IsNullOrWhiteSpace(maDvhc) && !string.IsNullOrWhiteSpace(tenDvhc))
                {
                    rawRows.Add((maDvhc, maDvql, tenDvhc, tenDayDu, tenNganGon, loai, active));
                }
            }
        }

        var working = rawRows.Any(r => r.IsActive) ? rawRows.Where(r => r.IsActive).ToList() : rawRows;

        var provinceByCode = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in working)
        {
            if (string.IsNullOrWhiteSpace(r.MaDVQL)) continue;

            if (!string.IsNullOrWhiteSpace(r.TenDayDu) && r.TenDayDu.Contains(','))
            {
                var pName = DvhcMatcher.ExtractCleanProvinceName(r.TenDayDu);
                if (!string.IsNullOrWhiteSpace(pName))
                    provinceByCode.TryAdd(r.MaDVQL, pName);
            }
            else if (string.Equals(r.MaDvhc, r.MaDVQL, StringComparison.OrdinalIgnoreCase))
            {
                var pName = DvhcMatcher.ExtractCleanProvinceName(r.TenDvhc);
                if (!string.IsNullOrWhiteSpace(pName))
                    provinceByCode[r.MaDVQL] = pName;
            }
        }

        // Ward/commune rows are 2nd-level units (either TenDayDu contains ',' or MaDvhc != MaDVQL)
        var wardCandidates = working
            .Where(r => (!string.IsNullOrWhiteSpace(r.TenDayDu) && r.TenDayDu.Contains(',')) ||
                        (!string.IsNullOrWhiteSpace(r.MaDVQL) && !string.Equals(r.MaDvhc, r.MaDVQL, StringComparison.OrdinalIgnoreCase)))
            .ToList();

        if (wardCandidates.Count == 0)
            wardCandidates = working;

        var viComparer = StringComparer.Create(CultureInfo.GetCultureInfo("vi-VN"), ignoreCase: true);

        var dvhcItems = wardCandidates
            .Select(r =>
            {
                var provName = provinceByCode.TryGetValue(r.MaDVQL, out var p)
                    ? p
                    : DvhcMatcher.ExtractCleanProvinceName(r.TenDayDu);
                return new DvhcItem(
                    MaDvhc: r.MaDvhc,
                    MaDVQL: r.MaDVQL,
                    TenDvhc: r.TenDvhc,
                    TenDayDu: r.TenDayDu,
                    ProvinceName: provName,
                    TenNganGon: r.TenNganGon,
                    LoaiDvhc: r.LoaiDvhc);
            })
            .OrderBy(i => string.Equals(i.MaDVQL, "44", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenBy(i => i.ProvinceName, viComparer)
            .ThenBy(i => i.TenDvhc, viComparer)
            .ToList();

        var provinces = provinceByCode
            .Select(kv => new ProvinceOption(kv.Key, kv.Value))
            .OrderBy(p => string.Equals(p.MaDVQL, "44", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenBy(p => p.ProvinceName, viComparer)
            .ToList();

        return (dvhcItems, provinces);
    }

    private static async Task<IReadOnlyList<LicenseClassOption>> LoadLicenseClassesAsync(SqlConnection connection, CancellationToken ct)
    {
        var cols = await ReadTableColumnsAsync(connection, "DM_HangGPLX", ct);
        if (cols.Contains("MaHang") && cols.Contains("MaHangMoi"))
        {
            const string sql = """
                SELECT MaHangMoi AS TenHangGPLX, MaHang AS MaHangGPLX
                FROM dbo.DM_HangGPLX
                WHERE TrangThai = 1 AND LoaiHang IN (1, 2)
                  AND MaHang IN (SELECT MIN(MaHang) FROM dbo.DM_HangGPLX GROUP BY MaHangMoi)
                ORDER BY MaHangMoi;
                """;
            try
            {
                var list = new List<LicenseClassOption>();
                await using var cmd = new SqlCommand(sql, connection);
                await using var reader = await cmd.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    var ten = SafeString(reader, 0);
                    var ma = SafeString(reader, 1);
                    if (!string.IsNullOrWhiteSpace(ma))
                        list.Add(new LicenseClassOption(ma, string.IsNullOrWhiteSpace(ten) ? ma : ten));
                }
                if (list.Count > 0) return list;
            }
            catch (SqlException) { }
        }

        return
        [
            new("B.01", "B.01"),
            new("B", "B"),
            new("C1", "C1"),
            new("C", "C"),
            new("D1", "D1"),
            new("D2", "D2"),
            new("D", "D"),
            new("BE", "BE"),
            new("C1E", "C1E"),
            new("CE", "CE")
        ];
    }

    private static async Task<IReadOnlyList<LicenseClassOption>> LoadTrainingClassesAsync(SqlConnection connection, CancellationToken ct)
    {
        var cols = await ReadTableColumnsAsync(connection, "DM_HangDT", ct);
        if (cols.Contains("MaHangDT") && cols.Contains("TenHangDT"))
        {
            const string sql = "SELECT MaHangDT, REPLACE(TenHangDT, N'Hạng ', '') AS TenHangDT FROM dbo.DM_HangDT ORDER BY MaHangDT;";
            try
            {
                var list = new List<LicenseClassOption>();
                await using var cmd = new SqlCommand(sql, connection);
                await using var reader = await cmd.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    var ma = SafeString(reader, 0);
                    var ten = SafeString(reader, 1);
                    if (!string.IsNullOrWhiteSpace(ma))
                        list.Add(new LicenseClassOption(ma, string.IsNullOrWhiteSpace(ten) ? ma : ten));
                }
                if (list.Count > 0) return list;
            }
            catch (SqlException) { }
        }

        return
        [
            new("B.01", "B.01"),
            new("B01", "B01"),
            new("B", "B"),
            new("C1", "C1"),
            new("C", "C"),
            new("D1", "D1"),
            new("D2", "D2"),
            new("D", "D")
        ];
    }

    private static async Task<(int Count, HashSet<int> UsedInts, HashSet<string> UsedRaw, HashSet<string> ExistingCccds, List<ExistingStudentIdentity> Identities)>
        ReadExistingCourseAdmissionStateAsync(SqlConnection connection, string courseId, CancellationToken ct)
    {
        var usedInts = new HashSet<int>();
        var usedRaw = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var cccds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var identities = new List<ExistingStudentIdentity>();
        var count = 0;

        var lxCols = await ReadTableColumnsAsync(connection, "NguoiLX", ct);
        var hsCols = await ReadTableColumnsAsync(connection, "NguoiLX_HoSo", ct);
        if (!lxCols.Contains("MaDK"))
            return (0, usedInts, usedRaw, cccds, identities);

        var hasHoSo = hsCols.Contains("MaDK");
        var khFilter = hasHoSo && hsCols.Contains("MaKhoaHoc")
            ? "hs.[MaKhoaHoc] = @maKH"
            : hasHoSo && hsCols.Contains("MaKH")
                ? "hs.[MaKH] = @maKH"
                : lxCols.Contains("MaKhoaHoc")
                    ? "lx.[MaKhoaHoc] = @maKH"
                    : lxCols.Contains("MaKH")
                        ? "lx.[MaKH] = @maKH"
                        : null;

        if (khFilter is null)
            return (0, usedInts, usedRaw, cccds, identities);

        var soHoSoExpr = hasHoSo && hsCols.Contains("SoHoSo")
            ? "hs.[SoHoSo]"
            : lxCols.Contains("SoHoSo")
                ? "lx.[SoHoSo]"
                : "N''";

        var cmtCol = new[] { "SoCMT", "SoCCCD", "CMND", "SoCMND" }.FirstOrDefault(lxCols.Contains);
        var cmtExpr = cmtCol is not null ? $"lx.[{cmtCol}]" : "N''";

        var nameCol = new[] { "HoVaTen", "HoTenIn", "TenNLX" }.FirstOrDefault(lxCols.Contains);
        var nameExpr = nameCol is not null
            ? $"lx.[{nameCol}]"
            : (lxCols.Contains("HoDem") && lxCols.Contains("Ten")
                ? "(ISNULL(lx.[HoDem], N'') + N' ' + ISNULL(lx.[Ten], N''))"
                : "N''");

        var dobExpr = lxCols.Contains("NgaySinh") ? "lx.[NgaySinh]" : "N''";
        var joinClause = hasHoSo ? "LEFT JOIN [dbo].[NguoiLX_HoSo] hs ON hs.[MaDK] = lx.[MaDK]" : string.Empty;

        var sql = $"SELECT lx.[MaDK], {soHoSoExpr} AS [SoHoSo], {cmtExpr} AS [SoCMT], {nameExpr} AS [HoVaTen], {dobExpr} AS [NgaySinh] FROM [dbo].[NguoiLX] lx {joinClause} WHERE {khFilter};";

        await using (var cmd = new SqlCommand(sql, connection))
        {
            cmd.Parameters.Add(new SqlParameter("@maKH", SqlDbType.NVarChar, 50) { Value = courseId });
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                count++;
                var maDk = SafeString(reader, 0);
                var soHoSo = SafeString(reader, 1);
                if (!string.IsNullOrWhiteSpace(soHoSo))
                {
                    usedRaw.Add(soHoSo);
                    if (int.TryParse(soHoSo, NumberStyles.Integer, CultureInfo.InvariantCulture, out var num) && num > 0)
                        usedInts.Add(num);
                }

                var cmt = StudentIdentityNormalizer.NormalizeIdCard(SafeString(reader, 2));
                if (!string.IsNullOrWhiteSpace(cmt))
                    cccds.Add(cmt);

                var hoTen = SafeString(reader, 3);
                int? birthYear = null;
                if (!reader.IsDBNull(4))
                {
                    var rawDobVal = reader.GetValue(4);
                    if (rawDobVal is DateTime dtVal && dtVal.Year > 1900)
                        birthYear = dtVal.Year;
                    else if (StudentIdentityNormalizer.TryExtractBirthYear(Convert.ToString(rawDobVal, CultureInfo.InvariantCulture), null, out var parsedYr))
                        birthYear = parsedYr;
                }

                identities.Add(new ExistingStudentIdentity(maDk, soHoSo, hoTen, birthYear, cmt));
            }
        }

        // Supplement directly from dbo.NguoiLX_HoSo to guarantee 100% parity with PM4's SoHoSo collision check
        // (even if any row exists in NguoiLX_HoSo without a matching NguoiLX row yet).
        if (hasHoSo && hsCols.Contains("SoHoSo") && (hsCols.Contains("MaKhoaHoc") || hsCols.Contains("MaKH")))
        {
            var khCol = hsCols.Contains("MaKhoaHoc") ? "MaKhoaHoc" : "MaKH";
            var hsSql = $"SELECT [SoHoSo] FROM [dbo].[NguoiLX_HoSo] WHERE [{khCol}] = @maKH AND [SoHoSo] IS NOT NULL;";
            await using var hsCmd = new SqlCommand(hsSql, connection);
            hsCmd.Parameters.Add(new SqlParameter("@maKH", SqlDbType.NVarChar, 50) { Value = courseId });
            await using var hsReader = await hsCmd.ExecuteReaderAsync(ct);
            while (await hsReader.ReadAsync(ct))
            {
                var raw = SafeString(hsReader, 0);
                if (string.IsNullOrWhiteSpace(raw)) continue;
                usedRaw.Add(raw);
                if (int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var num) && num > 0)
                    usedInts.Add(num);
            }
        }

        return (count, usedInts, usedRaw, cccds, identities);
    }

    public static string AllocateEffectiveSoHoSo(
        string? preferredSoHoSo,
        HashSet<int> usedInts,
        HashSet<string> usedRaw,
        ref int nextCandidate)
    {
        var preferred = preferredSoHoSo?.Trim() ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(preferred))
        {
            var isPreferredInt = int.TryParse(preferred, NumberStyles.Integer, CultureInfo.InvariantCulture, out var prefNum) && prefNum > 0;
            var collides = usedRaw.Contains(preferred) ||
                           (isPreferredInt && usedInts.Contains(prefNum));
            if (!collides)
            {
                usedRaw.Add(preferred);
                if (isPreferredInt)
                    usedInts.Add(prefNum);
                return preferred;
            }
        }

        if (nextCandidate < 1)
            nextCandidate = 1;

        while (usedInts.Contains(nextCandidate) ||
               usedRaw.Contains(VietnameseCccdHelper.FormatSoHoSo(nextCandidate)))
        {
            nextCandidate++;
        }

        var allocated = VietnameseCccdHelper.FormatSoHoSo(nextCandidate);
        usedInts.Add(nextCandidate);
        usedRaw.Add(allocated);
        nextCandidate++;
        return allocated;
    }

    private static async Task<(HashSet<int> UsedInts, HashSet<string> UsedRaw)> ReadUsedSoHoSoInTransactionAsync(
        SqlConnection connection,
        SqlTransaction transaction,
        HashSet<string> hsCols,
        HashSet<string> lxCols,
        string courseId,
        CancellationToken ct)
    {
        var usedInts = new HashSet<int>();
        var usedRaw = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        string? sql = null;
        if (hsCols.Contains("SoHoSo") && (hsCols.Contains("MaKhoaHoc") || hsCols.Contains("MaKH")))
        {
            var khCol = hsCols.Contains("MaKhoaHoc") ? "MaKhoaHoc" : "MaKH";
            sql = $"SELECT [SoHoSo] FROM [dbo].[NguoiLX_HoSo] WHERE [{khCol}] = @maKH AND [SoHoSo] IS NOT NULL;";
        }
        else if (lxCols.Contains("SoHoSo") && (lxCols.Contains("MaKhoaHoc") || lxCols.Contains("MaKH")))
        {
            var khCol = lxCols.Contains("MaKhoaHoc") ? "MaKhoaHoc" : "MaKH";
            sql = $"SELECT [SoHoSo] FROM [dbo].[NguoiLX] WHERE [{khCol}] = @maKH AND [SoHoSo] IS NOT NULL;";
        }

        if (sql is null)
            return (usedInts, usedRaw);

        await using var cmd = new SqlCommand(sql, connection, transaction) { CommandTimeout = 20 };
        cmd.Parameters.Add(new SqlParameter("@maKH", SqlDbType.NVarChar, 50) { Value = courseId });
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            var raw = SafeString(reader, 0);
            if (string.IsNullOrWhiteSpace(raw)) continue;
            usedRaw.Add(raw);
            if (int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var num) && num > 0)
                usedInts.Add(num);
        }

        return (usedInts, usedRaw);
    }

    private static async Task<bool> VerifyInsertedStudentInTransactionAsync(
        SqlConnection connection,
        SqlTransaction transaction,
        HashSet<string> lxCols,
        HashSet<string> hsCols,
        string courseId,
        string generatedMaDk,
        string soHoSo,
        string soCccd,
        CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(generatedMaDk) && lxCols.Contains("MaDK"))
        {
            const string byMaDkSql = "SELECT COUNT(1) FROM [dbo].[NguoiLX] WHERE [MaDK] = @maDK;";
            await using var cmd = new SqlCommand(byMaDkSql, connection, transaction);
            cmd.Parameters.Add(new SqlParameter("@maDK", SqlDbType.NVarChar, 50) { Value = generatedMaDk });
            var cnt = Convert.ToInt32(await cmd.ExecuteScalarAsync(ct), CultureInfo.InvariantCulture);
            if (cnt > 0) return true;
        }

        if (hsCols.Contains("MaDK") && hsCols.Contains("SoHoSo") && (hsCols.Contains("MaKhoaHoc") || hsCols.Contains("MaKH")))
        {
            var khCol = hsCols.Contains("MaKhoaHoc") ? "MaKhoaHoc" : "MaKH";
            var cmtCol = new[] { "SoCMT", "SoCCCD", "CMND" }.FirstOrDefault(lxCols.Contains);
            var sql = cmtCol is not null
                ? $"SELECT COUNT(1) FROM [dbo].[NguoiLX_HoSo] hs JOIN [dbo].[NguoiLX] lx ON lx.[MaDK] = hs.[MaDK] WHERE hs.[{khCol}] = @maKH AND hs.[SoHoSo] = @soHoSo AND lx.[{cmtCol}] = @soCMT;"
                : $"SELECT COUNT(1) FROM [dbo].[NguoiLX_HoSo] hs WHERE hs.[{khCol}] = @maKH AND hs.[SoHoSo] = @soHoSo;";

            await using var cmd = new SqlCommand(sql, connection, transaction);
            cmd.Parameters.Add(new SqlParameter("@maKH", SqlDbType.NVarChar, 50) { Value = courseId });
            cmd.Parameters.Add(new SqlParameter("@soHoSo", SqlDbType.NVarChar, 20) { Value = soHoSo });
            if (cmtCol is not null)
                cmd.Parameters.Add(new SqlParameter("@soCMT", SqlDbType.NVarChar, 30) { Value = soCccd });

            var cnt = Convert.ToInt32(await cmd.ExecuteScalarAsync(ct), CultureInfo.InvariantCulture);
            return cnt > 0;
        }

        return !string.IsNullOrWhiteSpace(generatedMaDk);
    }

    private static async Task ShiftNewlyInsertedMaDkInTransactionAsync(
        SqlConnection connection,
        SqlTransaction transaction,
        string oldMaDk,
        string newMaDk,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(oldMaDk) ||
            string.IsNullOrWhiteSpace(newMaDk) ||
            string.Equals(oldMaDk, newMaDk, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        const string checkExistsSql = "SELECT COUNT(1) FROM [dbo].[NguoiLX] WHERE [MaDK] = @newMaDk;";
        await using (var checkCmd = new SqlCommand(checkExistsSql, connection, transaction) { CommandTimeout = 15 })
        {
            checkCmd.Parameters.Add(new SqlParameter("@newMaDk", SqlDbType.VarChar, 30) { Value = newMaDk });
            if (Convert.ToInt32(await checkCmd.ExecuteScalarAsync(ct), CultureInfo.InvariantCulture) > 0)
            {
                throw new InvalidOperationException(
                    $"Không thể tự nối mã MaDK '{oldMaDk}' → '{newMaDk}' vì mã '{newMaDk}' đã tồn tại trên DB hiện tại.");
            }
        }

        var tablesInInsertOrder = new[] { "NguoiLX", "NguoiLX_HoSo", "NguoiLXHS_GiayTo" };
        foreach (var table in tablesInInsertOrder)
        {
            var cols = await ReadCopyableColumnNamesInTransactionAsync(connection, transaction, table, ct);
            if (cols.Count == 0 || !cols.Contains("MaDK", StringComparer.OrdinalIgnoreCase))
                continue;

            var targetList = string.Join(", ", cols.Select(c => $"[{c}]"));
            var selectList = string.Join(", ", cols.Select(c =>
                string.Equals(c, "MaDK", StringComparison.OrdinalIgnoreCase) ? "@newMaDk" : $"[{c}]"));

            var cloneSql = $"INSERT INTO [dbo].[{table}] ({targetList}) SELECT {selectList} FROM [dbo].[{table}] WHERE [MaDK] = @oldMaDk;";
            await using var cloneCmd = new SqlCommand(cloneSql, connection, transaction) { CommandTimeout = 20 };
            cloneCmd.Parameters.Add(new SqlParameter("@newMaDk", SqlDbType.VarChar, 30) { Value = newMaDk });
            cloneCmd.Parameters.Add(new SqlParameter("@oldMaDk", SqlDbType.VarChar, 30) { Value = oldMaDk });
            await cloneCmd.ExecuteNonQueryAsync(ct);
        }

        var tablesInDeleteOrder = new[] { "NguoiLXHS_GiayTo", "NguoiLX_HoSo", "NguoiLX" };
        foreach (var table in tablesInDeleteOrder)
        {
            var delSql = $"DELETE FROM [dbo].[{table}] WHERE [MaDK] = @oldMaDk;";
            await using var delCmd = new SqlCommand(delSql, connection, transaction) { CommandTimeout = 20 };
            delCmd.Parameters.Add(new SqlParameter("@oldMaDk", SqlDbType.VarChar, 30) { Value = oldMaDk });
            await delCmd.ExecuteNonQueryAsync(ct);
        }
    }

    private static async Task<List<string>> ReadCopyableColumnNamesInTransactionAsync(
        SqlConnection connection,
        SqlTransaction transaction,
        string tableName,
        CancellationToken ct)
    {
        const string sql = """
            SELECT c.name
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

        var list = new List<string>();
        await using var cmd = new SqlCommand(sql, connection, transaction) { CommandTimeout = 15 };
        cmd.Parameters.Add(new SqlParameter("@tbl", SqlDbType.NVarChar, 128) { Value = tableName });
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            list.Add(reader.GetString(0));
        return list;
    }

    private static SqlParameter CreateSqlParameter(ProcParamMeta meta, object value)
    {
        var typeLower = meta.SqlTypeName.ToLowerInvariant();
        SqlParameter p;

        if (typeLower is "int" or "smallint" or "tinyint" or "bigint")
        {
            var dbType = typeLower switch
            {
                "bigint" => SqlDbType.BigInt,
                "smallint" => SqlDbType.SmallInt,
                "tinyint" => SqlDbType.TinyInt,
                _ => SqlDbType.Int
            };
            p = new SqlParameter(meta.Name, dbType)
            {
                Value = value is DBNull ? DBNull.Value : Convert.ToInt32(value, CultureInfo.InvariantCulture)
            };
        }
        else if (typeLower is "nvarchar" or "nchar")
        {
            var charLen = meta.MaxLength < 0 ? -1 : Math.Max(meta.MaxLength / 2, 50);
            p = new SqlParameter(meta.Name, SqlDbType.NVarChar, charLen)
            {
                Value = value is DBNull ? DBNull.Value : Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty
            };
        }
        else if (typeLower is "varchar" or "char")
        {
            var byteLen = meta.MaxLength < 0 ? -1 : Math.Max((int)meta.MaxLength, 50);
            p = new SqlParameter(meta.Name, SqlDbType.VarChar, byteLen)
            {
                Value = value is DBNull ? DBNull.Value : Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty
            };
        }
        else
        {
            p = new SqlParameter(meta.Name, value ?? DBNull.Value);
        }

        if (meta.IsOutput)
        {
            p.Direction = meta.Name.Equals("@p_out", StringComparison.OrdinalIgnoreCase)
                ? ParameterDirection.Output
                : ParameterDirection.InputOutput;
        }

        return p;
    }

    private static bool IsPhoneParameterName(string paramName) =>
        paramName.Contains("DienThoai", StringComparison.OrdinalIgnoreCase) ||
        paramName.Contains("SoDT", StringComparison.OrdinalIgnoreCase) ||
        paramName.Contains("DiDong", StringComparison.OrdinalIgnoreCase);

    private static int? InferDefaultMinimumAge(string? licenseClass)
    {
        if (string.IsNullOrWhiteSpace(licenseClass)) return 18;
        var norm = licenseClass.Trim().ToUpperInvariant();
        if (norm is "C" or "D1") return 21;
        if (norm is "D2") return 24;
        if (norm is "D" or "CE" or "D1E" or "D2E" or "DE") return 27;
        return 18; // A1, A, B1, B.01, B, C1
    }

    private static async Task<bool> ProcedureExistsAsync(SqlConnection connection, string procName, CancellationToken ct)
    {
        const string sql = """
            SELECT COUNT(1)
            FROM sys.procedures p
            JOIN sys.schemas s ON s.schema_id = p.schema_id
            WHERE s.name = N'dbo' AND p.name = @procName;
            """;
        await using var cmd = new SqlCommand(sql, connection);
        cmd.Parameters.Add(new SqlParameter("@procName", SqlDbType.NVarChar, 128) { Value = procName });
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct), CultureInfo.InvariantCulture) > 0;
    }

    private static async Task<List<ProcParamMeta>> ReadProcedureParameterMetaAsync(
        SqlConnection connection,
        string procName,
        CancellationToken ct)
    {
        const string sql = """
            SELECT prm.name, ty.name, prm.max_length, prm.is_output, prm.has_default_value
            FROM sys.procedures p
            JOIN sys.schemas s ON s.schema_id = p.schema_id
            JOIN sys.parameters prm ON prm.object_id = p.object_id
            JOIN sys.types ty ON ty.user_type_id = prm.user_type_id
            WHERE s.name = N'dbo' AND p.name = @procName AND prm.parameter_id > 0
            ORDER BY prm.parameter_id;
            """;
        var list = new List<ProcParamMeta>();
        await using var cmd = new SqlCommand(sql, connection);
        cmd.Parameters.Add(new SqlParameter("@procName", SqlDbType.NVarChar, 128) { Value = procName });
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            list.Add(new ProcParamMeta(
                Name: reader.GetString(0),
                SqlTypeName: reader.GetString(1),
                MaxLength: reader.GetInt16(2),
                IsOutput: reader.GetBoolean(3),
                HasDefaultValue: reader.GetBoolean(4)));
        }
        return list;
    }

    private static async Task<HashSet<string>> ReadTableColumnsAsync(SqlConnection connection, string tableName, CancellationToken ct)
    {
        const string sql = """
            SELECT c.name
            FROM sys.tables t
            JOIN sys.schemas s ON s.schema_id = t.schema_id
            JOIN sys.columns c ON c.object_id = t.object_id
            WHERE s.name = N'dbo' AND t.name = @table;
            """;
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using var cmd = new SqlCommand(sql, connection);
        cmd.Parameters.Add(new SqlParameter("@table", SqlDbType.NVarChar, 128) { Value = tableName });
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            set.Add(reader.GetString(0));
        return set;
    }

    private static Dictionary<string, string> ReadRowCaseInsensitive(SqlDataReader reader)
    {
        var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < reader.FieldCount; i++)
        {
            var colName = reader.GetName(i);
            if (string.IsNullOrWhiteSpace(colName) || reader.IsDBNull(i)) continue;
            dict[colName] = Convert.ToString(reader.GetValue(i), CultureInfo.InvariantCulture)?.Trim() ?? string.Empty;
        }
        return dict;
    }

    private static string FirstNonEmpty(Dictionary<string, string> dict, params string[] keys)
    {
        foreach (var k in keys)
        {
            if (dict.TryGetValue(k, out var val) && !string.IsNullOrWhiteSpace(val))
                return val;
        }
        return string.Empty;
    }

    private static int? FirstPositiveInt(Dictionary<string, string> dict, params string[] keys)
    {
        foreach (var k in keys)
        {
            if (dict.TryGetValue(k, out var val) &&
                int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) &&
                parsed > 0)
            {
                return parsed;
            }
        }
        return null;
    }

    private static string SafeString(SqlDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal)
            ? string.Empty
            : Convert.ToString(reader.GetValue(ordinal), CultureInfo.InvariantCulture)?.Trim() ?? string.Empty;

    private static async Task<int> ReadTransactionCountAsync(SqlConnection connection, SqlTransaction transaction)
    {
        await using var cmd = new SqlCommand("SELECT @@TRANCOUNT;", connection, transaction);
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(), CultureInfo.InvariantCulture);
    }
}
