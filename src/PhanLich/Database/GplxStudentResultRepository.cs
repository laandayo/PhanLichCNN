using System.Data;
using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
using PhanLich.Models;

namespace PhanLich.Database;

public sealed class GplxStudentResultRepository : IStudentResultRepository
{
    private static readonly HashSet<string> SupportedScalarSqlTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "varchar", "nvarchar", "char", "nchar", "text", "ntext",
        "int", "bigint", "smallint", "tinyint", "decimal", "numeric", "float", "real", "bit",
        "date", "datetime", "datetime2", "smalldatetime"
    };

    public async Task<IReadOnlyList<CourseStudentRecord>> LoadCourseStudentsAsync(
        SqlConnectionSettings settings,
        string courseId,
        CancellationToken cancellationToken = default)
    {
        await using var connection = SqlConnectionFactory.Create(settings);
        await connection.OpenAsync(cancellationToken);

        var fallbackCourseClass = await ReadCourseTrainingClassAsync(connection, courseId, cancellationToken);

        // Primary: Inspect all actual columns of dbo.NguoiLX, dbo.NguoiLX_HoSo & all 2-level/3-level DVHC lookup tables
        var fromTables = await LoadViaDynamicStudentTablesAsync(connection, courseId, fallbackCourseClass, cancellationToken);

        // Secondary: Also try dbo.usp_NguoiLX_KetQuaDaoTao_CSDT_GetHocVien & dbo.usp_QuangLA_PM4_ThuNhanHS_DSHocVien if present
        var fromProcedure = await TryLoadViaGetHocVienProcAsync(connection, courseId, fallbackCourseClass, cancellationToken);
        var fromThuNhanProc = await TryLoadViaThuNhanDsHocVienProcAsync(connection, courseId, fallbackCourseClass, cancellationToken);

        IReadOnlyList<CourseStudentRecord> working = fromTables.Count > 0 ? fromTables : (fromProcedure.Count > 0 ? fromProcedure : fromThuNhanProc);
        if (working.Count == 0)
            return [];

        working = MergeSupplementList(working, fromProcedure);
        working = MergeSupplementList(working, fromThuNhanProc);
        return working;
    }

    private static IReadOnlyList<CourseStudentRecord> MergeSupplementList(
        IReadOnlyList<CourseStudentRecord> baseRows,
        IReadOnlyList<CourseStudentRecord> supplementRows)
    {
        if (supplementRows.Count == 0 || ReferenceEquals(baseRows, supplementRows))
            return baseRows;

        var map = new Dictionary<string, CourseStudentRecord>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in supplementRows)
            map.TryAdd(s.MaDK, s);

        var merged = new List<CourseStudentRecord>(baseRows.Count);
        foreach (var t in baseRows)
        {
            if (map.TryGetValue(t.MaDK, out var p))
            {
                merged.Add(t with
                {
                    SoHoSo = !string.IsNullOrWhiteSpace(t.SoHoSo) ? t.SoHoSo : p.SoHoSo,
                    GioiTinh = !string.IsNullOrWhiteSpace(t.GioiTinh) ? t.GioiTinh : p.GioiTinh,
                    DiaChiThuongTru = PickBetterAddress(t.DiaChiThuongTru, p.DiaChiThuongTru),
                    SoDienThoai = !string.IsNullOrWhiteSpace(t.SoDienThoai) ? t.SoDienThoai : p.SoDienThoai,
                    GhiChu = !string.IsNullOrWhiteSpace(t.GhiChu) ? t.GhiChu : p.GhiChu,
                    DuongDanAnh = !string.IsNullOrWhiteSpace(t.DuongDanAnh) ? t.DuongDanAnh : p.DuongDanAnh,
                    NgayCapCccd = t.NgayCapCccd ?? p.NgayCapCccd,
                    NgayCapCccdDisplay = !string.IsNullOrWhiteSpace(t.NgayCapCccdDisplay) ? t.NgayCapCccdDisplay : p.NgayCapCccdDisplay,
                    NgayNhanHoSo = t.NgayNhanHoSo ?? p.NgayNhanHoSo,
                    NgayNhanHoSoDisplay = !string.IsNullOrWhiteSpace(t.NgayNhanHoSoDisplay) ? t.NgayNhanHoSoDisplay : p.NgayNhanHoSoDisplay,
                    GplxDaCoSummary = !string.IsNullOrWhiteSpace(t.GplxDaCoSummary) ? t.GplxDaCoSummary : p.GplxDaCoSummary,
                    CanBoTuyenSinh = !string.IsNullOrWhiteSpace(t.CanBoTuyenSinh) ? t.CanBoTuyenSinh : p.CanBoTuyenSinh,
                    ExistingSoGiayCNTN = t.ExistingSoGiayCNTN ?? p.ExistingSoGiayCNTN,
                    ExistingDiemLyThuyet = t.ExistingDiemLyThuyet ?? p.ExistingDiemLyThuyet,
                    ExistingDiemMoPhong = t.ExistingDiemMoPhong ?? p.ExistingDiemMoPhong,
                    ExistingDiemHinh = t.ExistingDiemHinh ?? p.ExistingDiemHinh,
                    ExistingDiemChuChi = t.ExistingDiemChuChi ?? p.ExistingDiemChuChi,
                    ExistingDiemDuong = t.ExistingDiemDuong ?? p.ExistingDiemDuong,
                    ExistingGioDuong = t.ExistingGioDuong ?? p.ExistingGioDuong,
                    ExistingKmDuong = t.ExistingKmDuong ?? p.ExistingKmDuong,
                    ExistingGioHinh = t.ExistingGioHinh ?? p.ExistingGioHinh,
                    ExistingKmHinh = t.ExistingKmHinh ?? p.ExistingKmHinh
                });
            }
            else
            {
                merged.Add(t);
            }
        }
        return merged;
    }

    public async Task<int> WriteStudentResultsBatchAsync(
        SqlConnectionSettings settings,
        string courseId,
        CourseExamBatchParameters commonParameters,
        IReadOnlyList<StudentExamPreviewRow> selectedValidRows,
        CancellationToken cancellationToken = default)
    {
        if (selectedValidRows.Count == 0)
            throw new InvalidOperationException("Chưa có học viên hợp lệ nào được chọn để lưu.");

        foreach (var row in selectedValidRows)
        {
            if (row.Status != StudentResultPreviewStatus.ValidReady)
                throw new InvalidOperationException($"Học viên {row.MaDK} ({row.HoVaTen}) chưa hợp lệ đủ 2 file Excel.");
        }

        var tgBatDauStr = commonParameters.ThoiGianBatDauThucTe.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        var tgKetThucStr = commonParameters.ThoiGianKetThucThucTe.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        var ketLuanStr = string.IsNullOrWhiteSpace(commonParameters.KetLuanCsdtCode) ? "1" : commonParameters.KetLuanCsdtCode.Trim();

        await using var connection = SqlConnectionFactory.Create(settings);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);

        var commitStarted = false;
        try
        {
            foreach (var row in selectedValidRows)
            {
                cancellationToken.ThrowIfCancellationRequested();

                await using var cmd = new SqlCommand("dbo.usp_NguoiLX_KetQuaDaoTao_CSDT_CapNhat", connection, transaction)
                {
                    CommandType = CommandType.StoredProcedure,
                    CommandTimeout = 30
                };

                cmd.Parameters.Add(new SqlParameter("@MaDK", SqlDbType.VarChar, 50) { Value = row.MaDK });
                cmd.Parameters.Add(new SqlParameter("@MaKH", SqlDbType.VarChar, 50) { Value = courseId });
                cmd.Parameters.Add(new SqlParameter("@KQLyThuyet", SqlDbType.VarChar, 20) { Value = DBNull.Value });
                cmd.Parameters.Add(new SqlParameter("@KQThucHanh", SqlDbType.VarChar, 20) { Value = DBNull.Value });
                cmd.Parameters.Add(new SqlParameter("@TGBatDau", SqlDbType.VarChar, 20) { Value = tgBatDauStr });
                cmd.Parameters.Add(new SqlParameter("@TGKetThuc", SqlDbType.VarChar, 20) { Value = tgKetThucStr });
                cmd.Parameters.Add(new SqlParameter("@KetLuanCSDT", SqlDbType.VarChar, 20) { Value = ketLuanStr });

                cmd.Parameters.Add(new SqlParameter("@DiemKQLyThuyet", SqlDbType.Float) { Value = row.DiemLyThuyet!.Value });
                cmd.Parameters.Add(new SqlParameter("@DiemKQThucHanh", SqlDbType.Float) { Value = row.DiemDuong!.Value });
                cmd.Parameters.Add(new SqlParameter("@DiemKQMoPhong", SqlDbType.Float) { Value = row.DiemMoPhong!.Value });
                cmd.Parameters.Add(new SqlParameter("@DiemKQHinh", SqlDbType.Float) { Value = row.DiemHinh!.Value });
                cmd.Parameters.Add(new SqlParameter("@DiemKQTienLui", SqlDbType.Float)
                {
                    Value = row.DiemChuChi.HasValue ? row.DiemChuChi.Value : DBNull.Value
                });

                cmd.Parameters.Add(new SqlParameter("@TGThucHanhDuong", SqlDbType.Float) { Value = row.GioDuong!.Value });
                cmd.Parameters.Add(new SqlParameter("@TGThucHanhHinh", SqlDbType.Float) { Value = commonParameters.ThoiGianThucHanhHinhGio });
                cmd.Parameters.Add(new SqlParameter("@TongQDThucHanh", SqlDbType.Float) { Value = row.KmDuong!.Value });
                cmd.Parameters.Add(new SqlParameter("@QDThucHanhHinh", SqlDbType.Float) { Value = commonParameters.QuangDuongThucHanhHinhKm });

                cmd.Parameters.Add(new SqlParameter("@SoGiayCNTN", SqlDbType.NVarChar, 100) { Value = row.SoGiayCNTN });
                cmd.Parameters.Add(new SqlParameter("@NgayRaQDTN", SqlDbType.DateTime) { Value = commonParameters.NgayCapGiayHtkh });

                var returnParam = new SqlParameter("@RETURN_VALUE", SqlDbType.Int) { Direction = ParameterDirection.ReturnValue };
                cmd.Parameters.Add(returnParam);

                await cmd.ExecuteNonQueryAsync(cancellationToken);

                if (await ReadTransactionCountAsync(connection, transaction) == 0)
                {
                    throw new InvalidOperationException($"Stored procedure dbo.usp_NguoiLX_KetQuaDaoTao_CSDT_CapNhat đã tự hủy transaction tại học viên {row.MaDK} ({row.HoVaTen}).");
                }
            }

            commitStarted = true;
            await transaction.CommitAsync(CancellationToken.None);
            return selectedValidRows.Count;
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
                    ? "Không xác nhận được trạng thái rollback khi cập nhật kết quả đào tạo. Hãy kiểm tra lại trên phần mềm gốc trước khi thử lại."
                    : $"Cập nhật kết quả đào tạo thất bại và toàn bộ đợt ghi đã được hoàn tác: {ex.Message}",
                ex,
                outcomeUnknown);
        }
        catch (Exception ex)
        {
            throw new ScheduleWriteException(
                "Mất phản hồi trong lúc commit cập nhật kết quả đào tạo. Không rõ dữ liệu đã lưu hay chưa; hãy kiểm tra trên CSDL trước khi chạy lại.",
                ex,
                outcomeUnknown: true);
        }
    }

    private static async Task<string> ReadCourseTrainingClassAsync(SqlConnection connection, string courseId, CancellationToken ct)
    {
        var cols = await ReadScalarTableColumnsAsync(connection, "KhoaHoc", ct);
        var classCol = new[] { "HangDaoTao", "HangGPLX", "MaHangDT", "MaHang" }.FirstOrDefault(cols.Contains);
        if (classCol is null) return string.Empty;

        var sql = $"SELECT [{classCol}] FROM dbo.KhoaHoc WHERE MaKH = @maKH;";
        await using var cmd = new SqlCommand(sql, connection);
        cmd.Parameters.Add(new SqlParameter("@maKH", SqlDbType.VarChar, 50) { Value = courseId });
        var val = await cmd.ExecuteScalarAsync(ct);
        return val is null or DBNull ? string.Empty : Convert.ToString(val, CultureInfo.InvariantCulture)?.Trim() ?? string.Empty;
    }

    private static async Task<List<CourseStudentRecord>> TryLoadViaGetHocVienProcAsync(
        SqlConnection connection,
        string courseId,
        string fallbackCourseClass,
        CancellationToken ct)
    {
        const string prmSql = """
            SELECT prm.name, ty.name
            FROM sys.procedures p
            JOIN sys.schemas s ON s.schema_id = p.schema_id
            JOIN sys.parameters prm ON prm.object_id = p.object_id
            JOIN sys.types ty ON ty.user_type_id = prm.user_type_id
            WHERE s.name = N'dbo' AND p.name = N'usp_NguoiLX_KetQuaDaoTao_CSDT_GetHocVien' AND prm.parameter_id > 0
            ORDER BY prm.parameter_id;
            """;

        var prms = new List<(string Name, string SqlType)>();
        await using (var pCmd = new SqlCommand(prmSql, connection))
        await using (var pReader = await pCmd.ExecuteReaderAsync(ct))
        {
            while (await pReader.ReadAsync(ct))
                prms.Add((pReader.GetString(0), pReader.GetString(1)));
        }

        if (prms.Count == 0)
            return [];

        try
        {
            await using var cmd = new SqlCommand("dbo.usp_NguoiLX_KetQuaDaoTao_CSDT_GetHocVien", connection)
            {
                CommandType = CommandType.StoredProcedure,
                CommandTimeout = 20
            };

            foreach (var (name, sqlType) in prms)
            {
                if (name.Contains("Khoa", StringComparison.OrdinalIgnoreCase) || name.Equals("@MaKH", StringComparison.OrdinalIgnoreCase))
                {
                    cmd.Parameters.AddWithValue(name, courseId);
                }
                else if (sqlType.Contains("char", StringComparison.OrdinalIgnoreCase))
                {
                    cmd.Parameters.AddWithValue(name, string.Empty);
                }
                else
                {
                    cmd.Parameters.AddWithValue(name, DBNull.Value);
                }
            }

            await using var reader = await cmd.ExecuteReaderAsync(ct);
            return await MapStudentRowsFromReaderAsync(reader, courseId, fallbackCourseClass, ct);
        }
        catch (SqlException)
        {
            return [];
        }
    }

    private static async Task<List<CourseStudentRecord>> TryLoadViaThuNhanDsHocVienProcAsync(
        SqlConnection connection,
        string courseId,
        string fallbackCourseClass,
        CancellationToken ct)
    {
        const string prmSql = """
            SELECT prm.name, ty.name
            FROM sys.procedures p
            JOIN sys.schemas s ON s.schema_id = p.schema_id
            JOIN sys.parameters prm ON prm.object_id = p.object_id
            JOIN sys.types ty ON ty.user_type_id = prm.user_type_id
            WHERE s.name = N'dbo' AND p.name = N'usp_QuangLA_PM4_ThuNhanHS_DSHocVien' AND prm.parameter_id > 0
            ORDER BY prm.parameter_id;
            """;

        var prms = new List<(string Name, string SqlType)>();
        await using (var pCmd = new SqlCommand(prmSql, connection))
        await using (var pReader = await pCmd.ExecuteReaderAsync(ct))
        {
            while (await pReader.ReadAsync(ct))
                prms.Add((pReader.GetString(0), pReader.GetString(1)));
        }

        if (prms.Count == 0)
            return [];

        try
        {
            await using var cmd = new SqlCommand("dbo.usp_QuangLA_PM4_ThuNhanHS_DSHocVien", connection)
            {
                CommandType = CommandType.StoredProcedure,
                CommandTimeout = 25
            };

            foreach (var (name, sqlType) in prms)
            {
                if (name.Contains("MaKH", StringComparison.OrdinalIgnoreCase) || name.Contains("Khoa", StringComparison.OrdinalIgnoreCase))
                    cmd.Parameters.AddWithValue(name, courseId);
                else if (name.Contains("currentPage", StringComparison.OrdinalIgnoreCase) || name.Contains("pageIndex", StringComparison.OrdinalIgnoreCase))
                    cmd.Parameters.AddWithValue(name, 1);
                else if (name.Contains("rowsPerPage", StringComparison.OrdinalIgnoreCase) || name.Contains("pageSize", StringComparison.OrdinalIgnoreCase))
                    cmd.Parameters.AddWithValue(name, 10000);
                else if (sqlType.Contains("char", StringComparison.OrdinalIgnoreCase))
                    cmd.Parameters.AddWithValue(name, string.Empty);
                else if (sqlType.Contains("int", StringComparison.OrdinalIgnoreCase))
                    cmd.Parameters.AddWithValue(name, 0);
                else
                    cmd.Parameters.AddWithValue(name, DBNull.Value);
            }

            await using var reader = await cmd.ExecuteReaderAsync(ct);
            return await MapStudentRowsFromReaderAsync(reader, courseId, fallbackCourseClass, ct);
        }
        catch (SqlException)
        {
            return [];
        }
    }

    private static async Task<IReadOnlyList<CourseStudentRecord>> LoadViaDynamicStudentTablesAsync(
        SqlConnection connection,
        string courseId,
        string fallbackCourseClass,
        CancellationToken ct)
    {
        var lxCols = await ReadScalarTableColumnsAsync(connection, "NguoiLX", ct);
        if (!lxCols.Contains("MaDK")) return [];

        var hsCols = await ReadScalarTableColumnsAsync(connection, "NguoiLX_HoSo", ct);
        var hasHoSo = hsCols.Contains("MaDK");

        var whereClause = hasHoSo && hsCols.Contains("MaKH")
            ? "hs.[MaKH] = @maKH"
            : lxCols.Contains("MaKH")
                ? "lx.[MaKH] = @maKH"
                : hasHoSo && hsCols.Contains("MaKhoaHoc")
                    ? "hs.[MaKhoaHoc] = @maKH"
                    : lxCols.Contains("MaKhoaHoc")
                        ? "lx.[MaKhoaHoc] = @maKH"
                        : null;

        if (whereClause is null) return [];

        var selectParts = new List<string> { "lx.[MaDK] AS [MaDK]" };
        var usedAliases = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "MaDK" };

        void AddFirstAvailable(string alias, params (string Prefix, HashSet<string> Cols, string ColName)[] candidates)
        {
            foreach (var (prefix, set, col) in candidates)
            {
                if (set.Contains(col))
                {
                    selectParts.Add($"{prefix}.[{col}] AS [{alias}]");
                    usedAliases.Add(alias);
                    return;
                }
            }
        }

        AddFirstAvailable("HoVaTen", ("lx", lxCols, "HoVaTen"), ("lx", lxCols, "HoTenIn"), ("lx", lxCols, "TenNLX"));
        AddFirstAvailable("HoDem", ("lx", lxCols, "HoDem"), ("lx", lxCols, "HoTenDem"));
        AddFirstAvailable("Ten", ("lx", lxCols, "Ten"));
        AddFirstAvailable("SoHoSo", ("hs", hsCols, "SoHoSo"), ("lx", lxCols, "SoHoSo"));
        AddFirstAvailable("NgaySinh", ("lx", lxCols, "NgaySinh"));
        AddFirstAvailable("GioiTinh", ("lx", lxCols, "GioiTinh"), ("lx", lxCols, "Phai"), ("lx", lxCols, "MaGioiTinh"));
        AddFirstAvailable("SoCMT", ("lx", lxCols, "SoCMT"), ("lx", lxCols, "SoCCCD"), ("lx", lxCols, "CMND"), ("lx", lxCols, "SoCMND"));
        AddFirstAvailable("NgayCapCccd",
            ("lx", lxCols, "NgayCapCMT"), ("lx", lxCols, "CMT_NgayCap"), ("lx", lxCols, "NgayCapCCCD"),
            ("lx", lxCols, "NgayCapCMND"), ("lx", lxCols, "NgayCap"),
            ("hs", hsCols, "NgayCapCMT"), ("hs", hsCols, "CMT_NgayCap"), ("hs", hsCols, "NgayCap"));
        AddFirstAvailable("NgayNhanHoSo",
            ("hs", hsCols, "NgayNhanHSo"), ("hs", hsCols, "NgayNhanHS"), ("hs", hsCols, "NgayNhan"),
            ("hs", hsCols, "NgayThuNhan"), ("hs", hsCols, "NgayDangKy"),
            ("lx", lxCols, "NgayNhanHSo"), ("lx", lxCols, "NgayNhanHS"), ("lx", lxCols, "NgayNhan"),
            ("hs", hsCols, "NgayTao"), ("lx", lxCols, "NgayTao"));
        AddFirstAvailable("SoDienThoai",
            ("lx", lxCols, "DienThoai"), ("lx", lxCols, "SoDT"), ("lx", lxCols, "SoDienThoai"), ("lx", lxCols, "SDT"), ("lx", lxCols, "DiDong"),
            ("hs", hsCols, "DienThoai"), ("hs", hsCols, "SoDT"), ("hs", hsCols, "SoDienThoai"));
        AddFirstAvailable("GhiChu", ("hs", hsCols, "GhiChu"), ("lx", lxCols, "GhiChu"));
        AddFirstAvailable("CanBoTuyenSinh",
            ("hs", hsCols, "CanBoTuyenSinh"), ("hs", hsCols, "TenCanBoTuyenSinh"),
            ("hs", hsCols, "CBTS"), ("hs", hsCols, "CanBoTS"),
            ("hs", hsCols, "NguoiTuyenSinh"), ("hs", hsCols, "NguoiGioiThieu"),
            ("hs", hsCols, "NguoiNhanHSo"), ("hs", hsCols, "NguoiNhanHoSo"),
            ("lx", lxCols, "CanBoTuyenSinh"), ("lx", lxCols, "NguoiTuyenSinh"),
            ("lx", lxCols, "NguoiNhanHSo"), ("lx", lxCols, "NguoiNhanHoSo"));
        AddFirstAvailable("HangDaoTao",
            ("hs", hsCols, "HangDaoTao"), ("lx", lxCols, "HangDaoTao"),
            ("hs", hsCols, "HangGPLX"), ("lx", lxCols, "HangGPLX"));
        AddFirstAvailable("SoGPLXDaCo",
            ("hs", hsCols, "SoGPLXDaCo"), ("lx", lxCols, "SoGPLXDaCo"),
            ("hs", hsCols, "SoGPLX_DaCo"), ("lx", lxCols, "SoGPLX_DaCo"),
            ("hs", hsCols, "SoGPLXHienCo"), ("lx", lxCols, "SoGPLXHienCo"),
            ("hs", hsCols, "SoGPLXCu"), ("lx", lxCols, "SoGPLXCu"));
        AddFirstAvailable("HangGPLXDaCo",
            ("hs", hsCols, "HangGPLXDaCo"), ("lx", lxCols, "HangGPLXDaCo"),
            ("hs", hsCols, "HangGPLX_DaCo"), ("lx", lxCols, "HangGPLX_DaCo"),
            ("hs", hsCols, "HangGPLXHienCo"), ("lx", lxCols, "HangGPLXHienCo"),
            ("hs", hsCols, "HangGPLXCu"), ("lx", lxCols, "HangGPLXCu"));
        AddFirstAvailable("SoGiayCNTN", ("hs", hsCols, "SoGiayCNTN"), ("lx", lxCols, "SoGiayCNTN"));
        AddFirstAvailable("DiemKQLyThuyet", ("hs", hsCols, "DiemKQLyThuyet"), ("lx", lxCols, "DiemKQLyThuyet"));
        AddFirstAvailable("DiemKQMoPhong", ("hs", hsCols, "DiemKQMoPhong"), ("lx", lxCols, "DiemKQMoPhong"));
        AddFirstAvailable("DiemKQHinh", ("hs", hsCols, "DiemKQHinh"), ("lx", lxCols, "DiemKQHinh"));
        AddFirstAvailable("DiemKQTienLui", ("hs", hsCols, "DiemKQTienLui"), ("lx", lxCols, "DiemKQTienLui"));
        AddFirstAvailable("DiemKQThucHanh", ("hs", hsCols, "DiemKQThucHanh"), ("lx", lxCols, "DiemKQThucHanh"));
        AddFirstAvailable("TGThucHanhDuong", ("hs", hsCols, "TGThucHanhDuong"), ("lx", lxCols, "TGThucHanhDuong"));
        AddFirstAvailable("TongQDThucHanh", ("hs", hsCols, "TongQDThucHanh"), ("lx", lxCols, "TongQDThucHanh"));
        AddFirstAvailable("TGThucHanhHinh", ("hs", hsCols, "TGThucHanhHinh"), ("lx", lxCols, "TGThucHanhHinh"));
        AddFirstAvailable("QDThucHanhHinh", ("hs", hsCols, "QDThucHanhHinh"), ("lx", lxCols, "QDThucHanhHinh"));
        AddFirstAvailable("KetLuanCSDT", ("hs", hsCols, "KetLuanCSDT"), ("lx", lxCols, "KetLuanCSDT"));

        // Dynamically include ALL portrait photo path columns from dbo.NguoiLX and dbo.NguoiLX_HoSo
        var photoAliases = new List<string>();
        if (hasHoSo)
        {
            foreach (var col in hsCols.Where(IsPhotoPathColumnName).OrderBy(c => c, StringComparer.OrdinalIgnoreCase))
            {
                var alias = $"PHOTO_HS_{col}";
                if (usedAliases.Add(alias))
                {
                    selectParts.Add($"hs.[{col}] AS [{alias}]");
                    photoAliases.Add(alias);
                }
            }
        }
        foreach (var col in lxCols.Where(IsPhotoPathColumnName).OrderBy(c => c, StringComparer.OrdinalIgnoreCase))
        {
            var alias = $"PHOTO_LX_{col}";
            if (usedAliases.Add(alias))
            {
                selectParts.Add($"lx.[{col}] AS [{alias}]");
                photoAliases.Add(alias);
            }
        }

        // Dynamically include ALL address & 2-level/3-level DVHC columns from dbo.NguoiLX and dbo.NguoiLX_HoSo
        var addrAliases = new List<string>();
        foreach (var col in lxCols.Where(IsAddressOrDvhcColumnName).OrderBy(c => c, StringComparer.OrdinalIgnoreCase))
        {
            var alias = $"ADDR_LX_{col}";
            if (usedAliases.Add(alias))
            {
                selectParts.Add($"lx.[{col}] AS [{alias}]");
                addrAliases.Add(alias);
            }
        }
        if (hasHoSo)
        {
            foreach (var col in hsCols.Where(IsAddressOrDvhcColumnName).OrderBy(c => c, StringComparer.OrdinalIgnoreCase))
            {
                var alias = $"ADDR_HS_{col}";
                if (usedAliases.Add(alias))
                {
                    selectParts.Add($"hs.[{col}] AS [{alias}]");
                    addrAliases.Add(alias);
                }
            }
        }

        var joinClause = hasHoSo ? "LEFT JOIN dbo.NguoiLX_HoSo hs ON hs.[MaDK] = lx.[MaDK]" : string.Empty;
        var sql = $"SELECT {string.Join(", ", selectParts)} FROM dbo.NguoiLX lx {joinClause} WHERE {whereClause} ORDER BY lx.[MaDK];";

        List<CourseStudentRecord> rows;
        var perStudentAddrFields = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);

        await using (var cmd = new SqlCommand(sql, connection) { CommandTimeout = 25 })
        {
            cmd.Parameters.Add(new SqlParameter("@maKH", SqlDbType.VarChar, 50) { Value = courseId });
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            rows = await MapStudentRowsFromReaderAsync(reader, courseId, fallbackCourseClass, ct, addrAliases, perStudentAddrFields, photoAliases);
        }

        if (rows.Count > 0 && perStudentAddrFields.Count > 0)
        {
            var catalog = await TryLoadAllAdminUnitCatalogsAsync(connection, ct);
            for (var i = 0; i < rows.Count; i++)
            {
                var item = rows[i];
                if (!perStudentAddrFields.TryGetValue(item.MaDK, out var rawFields) || rawFields.Count == 0)
                    continue;

                var resolved = ResolveBestStudentAddress(rawFields, catalog);
                var best = PickBetterAddress(resolved, item.DiaChiThuongTru);
                if (!string.IsNullOrWhiteSpace(best))
                    rows[i] = item with { DiaChiThuongTru = best };
            }
        }

        if (rows.Count > 0)
        {
            var childLicenses = await TryLoadChildExistingLicensesAsync(connection, courseId, whereClause, hasHoSo, ct);
            if (childLicenses.Count > 0)
            {
                for (var i = 0; i < rows.Count; i++)
                {
                    var item = rows[i];
                    if (childLicenses.TryGetValue(item.MaDK, out var licSummary) && !string.IsNullOrWhiteSpace(licSummary))
                    {
                        if (string.IsNullOrWhiteSpace(item.GplxDaCoSummary) || licSummary.Length > item.GplxDaCoSummary.Length)
                            rows[i] = item with { GplxDaCoSummary = licSummary };
                    }
                }
            }
        }

        return rows;
    }

    private static async Task<Dictionary<string, string>> TryLoadChildExistingLicensesAsync(
        SqlConnection connection,
        string courseId,
        string whereClause,
        bool hasHoSo,
        CancellationToken ct)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        const string discoverChildTablesSql = """
            SELECT DISTINCT t.name
            FROM sys.tables t
            JOIN sys.schemas s ON s.schema_id = t.schema_id
            WHERE s.name = N'dbo'
              AND t.name NOT IN (N'NguoiLX', N'NguoiLX_HoSo', N'KhoaHoc', N'GiaoVien', N'XeTap', N'KhoaHoc_GiaoVien', N'KhoaHoc_XeTap')
              AND t.name NOT LIKE N'DM[_]%'
              AND EXISTS (SELECT 1 FROM sys.columns c1 WHERE c1.object_id = t.object_id AND c1.name = N'MaDK')
              AND (
                  EXISTS (
                      SELECT 1 FROM sys.columns c2
                      WHERE c2.object_id = t.object_id
                        AND (c2.name LIKE N'%GPLX%' OR c2.name LIKE N'%GiayPhep%' OR c2.name LIKE N'%BangLai%')
                  )
                  OR OBJECT_DEFINITION(OBJECT_ID(N'dbo.usp_QuangLA_PM4_ThuNhanHS_LoadThongTin')) LIKE N'%' + t.name + N'%'
              );
            """;

        var candidateTables = new List<string>();
        try
        {
            await using var dCmd = new SqlCommand(discoverChildTablesSql, connection) { CommandTimeout = 10 };
            await using var dReader = await dCmd.ExecuteReaderAsync(ct);
            while (await dReader.ReadAsync(ct))
                candidateTables.Add(dReader.GetString(0));
        }
        catch (SqlException)
        {
            return result;
        }

        if (candidateTables.Count == 0)
            return result;

        var perStudentEntries = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var joinHoSo = hasHoSo ? "LEFT JOIN dbo.NguoiLX_HoSo hs ON hs.[MaDK] = lx.[MaDK]" : string.Empty;

        foreach (var tbl in candidateTables)
        {
            try
            {
                var cols = await ReadScalarTableColumnsAsync(connection, tbl, ct);
                if (!cols.Contains("MaDK")) continue;

                var soCol = new[] { "SoGPLXDaCo", "SoGPLX", "So_GPLX", "MaGPLX", "SoGiayPhep" }.FirstOrDefault(cols.Contains);
                var hangCol = new[] { "HangGPLXDaCo", "HangGPLX", "MaHangGPLX", "MaHang", "HangGiayPhep" }.FirstOrDefault(cols.Contains);
                if (soCol is null && hangCol is null) continue;

                var soExpr = soCol is not null ? $"CONVERT(nvarchar(100), ch.[{soCol}])" : "N''";
                var hangExpr = hangCol is not null ? $"CONVERT(nvarchar(50), ch.[{hangCol}])" : "N''";
                var activeFilter = cols.Contains("TrangThai")
                    ? "AND (ch.[TrangThai] IS NULL OR CONVERT(nvarchar(10), ch.[TrangThai]) NOT IN (N'0', N'False'))"
                    : string.Empty;

                var sql = $"""
                    SELECT ch.[MaDK], {soExpr} AS [SoGPLX], {hangExpr} AS [HangGPLX]
                    FROM dbo.[{tbl}] ch
                    JOIN dbo.NguoiLX lx ON lx.[MaDK] = ch.[MaDK]
                    {joinHoSo}
                    WHERE {whereClause} {activeFilter};
                    """;

                await using var cmd = new SqlCommand(sql, connection) { CommandTimeout = 15 };
                cmd.Parameters.Add(new SqlParameter("@maKH", SqlDbType.VarChar, 50) { Value = courseId });
                await using var reader = await cmd.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    var maDk = reader.IsDBNull(0) ? string.Empty : Convert.ToString(reader.GetValue(0), CultureInfo.InvariantCulture)?.Trim() ?? string.Empty;
                    var rawSo = reader.IsDBNull(1) ? string.Empty : Convert.ToString(reader.GetValue(1), CultureInfo.InvariantCulture) ?? string.Empty;
                    var rawHang = reader.IsDBNull(2) ? string.Empty : Convert.ToString(reader.GetValue(2), CultureInfo.InvariantCulture) ?? string.Empty;

                    var formatted = FormatExistingLicensePair(rawHang, rawSo);
                    if (string.IsNullOrWhiteSpace(maDk) || string.IsNullOrWhiteSpace(formatted))
                        continue;

                    if (!perStudentEntries.TryGetValue(maDk, out var list))
                        perStudentEntries[maDk] = list = [];
                    if (!list.Contains(formatted, StringComparer.OrdinalIgnoreCase))
                        list.Add(formatted);
                }
            }
            catch (SqlException)
            {
                // Ignore non-matching auxiliary tables safely
            }
        }

        foreach (var kv in perStudentEntries)
            result[kv.Key] = string.Join("; ", kv.Value);

        return result;
    }

    public static string FormatExistingLicensePair(string? rawHang, string? rawSo)
    {
        var hangs = (rawHang ?? string.Empty)
            .Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(s => !string.IsNullOrWhiteSpace(s) && s != "0")
            .ToArray();

        var sos = (rawSo ?? string.Empty)
            .Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(s => !string.IsNullOrWhiteSpace(s) && s != "0")
            .ToArray();

        if (hangs.Length == 0 && sos.Length == 0)
            return string.Empty;

        if (hangs.Length > 0 && hangs.Length == sos.Length)
        {
            return string.Join("; ", hangs.Zip(sos, (h, s) => $"{h} ({s})"));
        }

        var hangPart = string.Join(", ", hangs);
        var soPart = string.Join(", ", sos);
        if (!string.IsNullOrEmpty(hangPart) && !string.IsNullOrEmpty(soPart))
            return $"{hangPart} ({soPart})";
        return !string.IsNullOrEmpty(hangPart) ? $"Hạng {hangPart}" : soPart;
    }

    private static bool IsPhotoPathColumnName(string colName)
    {
        var lower = colName.ToLowerInvariant();
        if (lower.Contains("thuchanh") || lower.Contains("sathach") || lower.Contains("thanh") ||
            lower.Contains("nhanh") || lower.Contains("danh") || lower.Contains("nganh") || lower.Contains("gplx"))
        {
            return false;
        }

        return lower is "duongdananh" or "anhchandung" or "duongdanfileanh" or "fileanh" or "tenfileanh" or
                        "pathanh" or "urlanh" or "linkanh" or "hinhanh" or "anhthe" or "anh3x4" or "anhhs" or
                        "anhnlx" or "anh" or "duongdan" or "tt_anh" or "duongdan_anh" ||
               lower.Contains("duongdananh") ||
               lower.Contains("anhchandung") ||
               lower.Contains("fileanh") ||
               lower.Contains("hinhanh") ||
               lower.EndsWith("_anh", StringComparison.Ordinal) ||
               lower.StartsWith("anh_", StringComparison.Ordinal);
    }

    private static bool IsAddressOrDvhcColumnName(string colName)
    {
        var lower = colName.ToLowerInvariant();
        if (lower.Contains("noicap") || lower.Contains("ngaycap") || lower.Contains("coquan") ||
            lower.Contains("macsdt") || lower.Contains("maso") || lower.Contains("madk") ||
            lower.Contains("makh") || lower.Contains("magv") || lower.Contains("quoctich") ||
            lower.Contains("dantoc") || lower.Contains("tongiao") || lower.Contains("ngaysinh") ||
            lower.Contains("gioitinh") || lower.Contains("socmt") || lower.Contains("cmnd") ||
            lower.Contains("cccd") || lower.Contains("dienthoai") || lower.Contains("sodt") ||
            lower.Contains("diem") || lower.Contains("trangthai") || lower.Contains("nguoitao") ||
            lower.Contains("ngaytao") || lower.Contains("nguoisua") || lower.Contains("ngaysua"))
        {
            return false;
        }

        return lower.Contains("noict") ||
               lower.Contains("noitt") ||
               lower.Contains("noidk") ||
               lower.Contains("noicu") ||
               lower.Contains("noio") ||
               lower.Contains("diachi") ||
               lower.Contains("dc_") ||
               lower.StartsWith("dc", StringComparison.Ordinal) ||
               lower.Contains("dvhc") ||
               lower.Contains("donvihc") ||
               lower.Contains("2cap") ||
               lower.Contains("haicap") ||
               lower.Contains("thuongtru") ||
               lower.Contains("cutru") ||
               lower.Contains("hktt") ||
               lower.Contains("khaisinh") ||
               lower.Contains("quequan") ||
               lower.Contains("chitiet") ||
               lower.Contains("xa") ||
               lower.Contains("phuong") ||
               lower.Contains("huyen") ||
               lower.Contains("quan") ||
               lower.Contains("tinh");
    }

    private sealed record AdminUnitNode(
        string Code,
        string Name,
        string FullAddress,
        string InlineProvinceName,
        string ParentCode,
        int TablePriority);

    private sealed class AdminUnitCatalog
    {
        private readonly Dictionary<string, AdminUnitNode> _exact = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, AdminUnitNode> _trimmedZeros = new(StringComparer.OrdinalIgnoreCase);

        public int Count => _exact.Count;

        public void Add(AdminUnitNode node)
        {
            if (string.IsNullOrWhiteSpace(node.Code)) return;
            if (!_exact.TryGetValue(node.Code, out var existing) || IsBetterNode(node, existing))
                _exact[node.Code] = node;

            if (node.Code.All(char.IsDigit))
            {
                var stripped = node.Code.TrimStart('0');
                if (!string.IsNullOrEmpty(stripped) &&
                    (!_trimmedZeros.TryGetValue(stripped, out var exStrip) || IsBetterNode(node, exStrip)))
                {
                    _trimmedZeros[stripped] = node;
                }
            }
        }

        public bool TryResolve(string? rawCode, out AdminUnitNode node)
        {
            node = default!;
            if (string.IsNullOrWhiteSpace(rawCode)) return false;
            var code = rawCode.Trim();
            if (_exact.TryGetValue(code, out var exactNode))
            {
                node = exactNode;
                return true;
            }
            if (code.All(char.IsDigit))
            {
                var stripped = code.TrimStart('0');
                if (!string.IsNullOrEmpty(stripped) && _trimmedZeros.TryGetValue(stripped, out var stripNode))
                {
                    node = stripNode;
                    return true;
                }
            }
            return false;
        }

        private static bool IsBetterNode(AdminUnitNode candidate, AdminUnitNode current)
        {
            if (candidate.TablePriority != current.TablePriority)
                return candidate.TablePriority < current.TablePriority;
            var candFull = !string.IsNullOrWhiteSpace(candidate.FullAddress) || !string.IsNullOrWhiteSpace(candidate.InlineProvinceName);
            var currFull = !string.IsNullOrWhiteSpace(current.FullAddress) || !string.IsNullOrWhiteSpace(current.InlineProvinceName);
            return candFull && !currFull;
        }
    }

    private static async Task<AdminUnitCatalog> TryLoadAllAdminUnitCatalogsAsync(SqlConnection connection, CancellationToken ct)
    {
        var catalog = new AdminUnitCatalog();

        // Discover all tables and views in dbo that represent administrative units (2-cấp or 3-cấp) or are FK targets of dbo.NguoiLX
        const string discoverSql = """
            SELECT DISTINCT o.name, o.type_desc
            FROM sys.objects o
            JOIN sys.schemas s ON s.schema_id = o.schema_id
            WHERE s.name = N'dbo'
              AND o.type IN ('U', 'V')
              AND (
                  o.name LIKE N'%DVHC%' OR
                  o.name LIKE N'%DonViHC%' OR
                  o.name LIKE N'%DonVi_HC%' OR
                  o.name LIKE N'%DonViHanhChinh%' OR
                  o.name LIKE N'%HanhChinh%' OR
                  o.name LIKE N'%DiaGioi%' OR
                  o.name LIKE N'%DiaPhuong%' OR
                  o.name LIKE N'%2Cap%' OR
                  o.name LIKE N'%Xa%' OR
                  o.name LIKE N'%Phuong%' OR
                  o.name LIKE N'%Tinh%' OR
                  o.object_id IN (
                      SELECT fk.referenced_object_id
                      FROM sys.foreign_keys fk
                      WHERE fk.parent_object_id = OBJECT_ID(N'dbo.NguoiLX')
                  )
              );
            """;

        var candidateSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var excludedCoreTables = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "KhoaHoc", "GiaoVien", "XeTap", "NguoiLX", "NguoiLX_HoSo",
            "KhoaHoc_GiaoVien", "KhoaHoc_XeTap", "DM_MonHoc", "DM_HangGPLX", "DM_QuocTich", "DM_DanToc"
        };

        try
        {
            await using (var cmd = new SqlCommand(discoverSql, connection) { CommandTimeout = 15 })
            await using (var reader = await cmd.ExecuteReaderAsync(ct))
            {
                while (await reader.ReadAsync(ct))
                {
                    var objName = reader.GetString(0);
                    if (!excludedCoreTables.Contains(objName))
                        candidateSet.Add(objName);
                }
            }

            // Also inspect JOIN targets inside any usp_%NguoiLX% stored procedures in sys.sql_modules
            const string procJoinSql = """
                SELECT m.definition
                FROM sys.procedures p
                JOIN sys.schemas s ON s.schema_id = p.schema_id
                JOIN sys.sql_modules m ON m.object_id = p.object_id
                WHERE s.name = N'dbo' AND p.name LIKE N'%NguoiLX%' AND m.definition IS NOT NULL;
                """;
            await using (var pCmd = new SqlCommand(procJoinSql, connection) { CommandTimeout = 10 })
            await using (var pReader = await pCmd.ExecuteReaderAsync(ct))
            {
                while (await pReader.ReadAsync(ct))
                {
                    var def = pReader.GetString(0);
                    foreach (Match m in Regex.Matches(def, @"\bjoin\s+(?:\[?dbo\]?\.)?\[?(?<tbl>[A-Za-z0-9_]+)\]?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                    {
                        var tbl = m.Groups["tbl"].Value;
                        if (!string.IsNullOrWhiteSpace(tbl) && !excludedCoreTables.Contains(tbl))
                            candidateSet.Add(tbl);
                    }
                }
            }
        }
        catch (SqlException)
        {
            return catalog;
        }

        var candidateObjects = candidateSet.ToList();

        // Prioritize 2-level DVHC tables/views first (e.g. DM_DonViHC_2Cap, DM_DVHC2Cap), then DM_DonViHC, then others
        var orderedObjects = candidateObjects
            .OrderBy(GetAdminTablePriority)
            .ThenBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToList();

        foreach (var objName in orderedObjects)
        {
            var cols = await ReadScalarObjectColumnsAsync(connection, objName, ct);
            if (cols.Count < 2) continue;

            var codeCol = PickColumn(cols,
                "MaDVHC2Cap", "MaDVHC_2Cap", "MaDVHC", "MaXa2Cap", "MaXa", "MaPhuongXa",
                "MaDonViHC", "MaDonVi", "MaTinh", "MaQuanHuyen", "Ma", "Code", "ID");
            if (codeCol is null) continue;

            var nameCol = PickColumn(cols.Where(c => !c.Equals(codeCol, StringComparison.OrdinalIgnoreCase)),
                "TenDVHC", "TenXa", "TenPhuongXa", "TenDonViHC", "TenDonVi", "TenTinh", "TenDVHC2Cap", "Ten", "Name");

            var fullCol = PickColumn(cols.Where(c => !c.Equals(codeCol, StringComparison.OrdinalIgnoreCase)),
                "DiaChiDVHC2Cap", "DiaChi2Cap", "TenDayDu", "DiaChiDayDu", "TenDVHCDayDu",
                "TenGhep", "FullName", "MoTaDayDu", "DiaChi", "MoTa");

            if (nameCol is null && fullCol is null) continue;

            var inlineProvinceCol = PickColumn(
                cols.Where(c => !c.Equals(codeCol, StringComparison.OrdinalIgnoreCase) &&
                                !c.Equals(nameCol, StringComparison.OrdinalIgnoreCase) &&
                                !c.Equals(fullCol, StringComparison.OrdinalIgnoreCase)),
                "TenTinh", "TenTinhThanh", "TenTP", "TenDVQL", "TinhThanh", "Tinh");

            var parentCol = PickColumn(
                cols.Where(c => !c.Equals(codeCol, StringComparison.OrdinalIgnoreCase) &&
                                !c.Equals(nameCol, StringComparison.OrdinalIgnoreCase)),
                "MaDVQL", "MaCapTren", "MaCha", "MaTinh", "MaTinhThanh", "MaQuanHuyen", "ParentCode", "ParentID");

            var selName = nameCol is not null ? $"[{nameCol}]" : "CAST(NULL AS nvarchar(255))";
            var selFull = fullCol is not null ? $"[{fullCol}]" : "CAST(NULL AS nvarchar(255))";
            var selProv = inlineProvinceCol is not null ? $"[{inlineProvinceCol}]" : "CAST(NULL AS nvarchar(255))";
            var selParent = parentCol is not null ? $"[{parentCol}]" : "CAST(NULL AS varchar(50))";

            var sql = $"SELECT TOP (100000) [{codeCol}], {selName}, {selFull}, {selProv}, {selParent} FROM dbo.[{objName.Replace("]", "]]")}];";
            var priority = GetAdminTablePriority(objName);

            try
            {
                await using var qCmd = new SqlCommand(sql, connection) { CommandTimeout = 15 };
                await using var qReader = await qCmd.ExecuteReaderAsync(ct);
                while (await qReader.ReadAsync(ct))
                {
                    if (qReader.IsDBNull(0)) continue;
                    var code = Convert.ToString(qReader.GetValue(0), CultureInfo.InvariantCulture)?.Trim() ?? string.Empty;
                    if (string.IsNullOrWhiteSpace(code)) continue;

                    var name = qReader.IsDBNull(1) ? string.Empty : (Convert.ToString(qReader.GetValue(1), CultureInfo.InvariantCulture)?.Trim() ?? string.Empty);
                    var full = qReader.IsDBNull(2) ? string.Empty : (Convert.ToString(qReader.GetValue(2), CultureInfo.InvariantCulture)?.Trim() ?? string.Empty);
                    var prov = qReader.IsDBNull(3) ? string.Empty : (Convert.ToString(qReader.GetValue(3), CultureInfo.InvariantCulture)?.Trim() ?? string.Empty);
                    var parent = qReader.IsDBNull(4) ? string.Empty : (Convert.ToString(qReader.GetValue(4), CultureInfo.InvariantCulture)?.Trim() ?? string.Empty);

                    // Only treat fullCol as FullAddress if it actually looks like an administrative name (not an internal numeric flag)
                    if (!string.IsNullOrWhiteSpace(full) && full.All(char.IsDigit))
                        full = string.Empty;

                    catalog.Add(new AdminUnitNode(code, name, full, prov, parent, priority));
                }
            }
            catch (SqlException)
            {
                // Ignore inaccessible view/table and continue checking remaining lookup tables
            }
        }

        return catalog;
    }

    private static int GetAdminTablePriority(string objName)
    {
        var lower = objName.ToLowerInvariant();
        if (lower.Contains("2cap") || lower.Contains("hai_cap") || lower.Contains("moi")) return 0;
        if (lower.Equals("dm_donvihc", StringComparison.Ordinal) || lower.Equals("dm_dvhc", StringComparison.Ordinal)) return 1;
        if (lower.Contains("dvhc") || lower.Contains("donvihc")) return 2;
        return 3;
    }

    private static string? PickColumn(IEnumerable<string> available, params string[] preferredNames)
    {
        var list = available.ToList();
        foreach (var pref in preferredNames)
        {
            var hit = list.FirstOrDefault(c => c.Equals(pref, StringComparison.OrdinalIgnoreCase));
            if (hit is not null) return hit;
        }
        return null;
    }

    private static string ResolveBestStudentAddress(
        Dictionary<string, string> rawFields,
        AdminUnitCatalog catalog)
    {
        // Strip ADDR_LX_ / ADDR_HS_ prefix while prioritizing lx over hs if same name
        var fields = new List<(string ColName, string Value, int Priority)>();
        foreach (var kvp in rawFields)
        {
            if (string.IsNullOrWhiteSpace(kvp.Value)) continue;
            var cleanCol = kvp.Key.StartsWith("ADDR_LX_", StringComparison.OrdinalIgnoreCase)
                ? kvp.Key["ADDR_LX_".Length..]
                : kvp.Key.StartsWith("ADDR_HS_", StringComparison.OrdinalIgnoreCase)
                    ? kvp.Key["ADDR_HS_".Length..]
                    : kvp.Key;
            fields.Add((cleanCol, kvp.Value.Trim(), RankAddressFieldPriority(cleanCol)));
        }

        if (fields.Count == 0) return string.Empty;
        fields.Sort((a, b) => a.Priority != b.Priority ? a.Priority.CompareTo(b.Priority) : string.Compare(a.ColName, b.ColName, StringComparison.OrdinalIgnoreCase));

        // Extract optional street / CCCD detail text ("Chi tiết (theo CCCD)", NoiTT, NoiCT when non-empty and not a pure code)
        var detailText = fields
            .Where(f => IsDetailStreetColumn(f.ColName) && !LooksLikePureCode(f.Value))
            .Select(f => f.Value)
            .FirstOrDefault() ?? string.Empty;

        // 1. Check if any column ALREADY contains a formatted 2-level / 3-level address text (e.g. "Xã Nam Trạch, Tỉnh Quảng Trị")
        var directFormatted = fields
            .Where(f => LooksLikeFormattedAdminAddress(f.Value))
            .Select(f => f.Value)
            .FirstOrDefault();

        if (!string.IsNullOrWhiteSpace(directFormatted))
            return MergeDetailAndAdminAddress(detailText, directFormatted);

        // 2. Resolve via administrative unit code columns against AdminUnitCatalog
        if (catalog.Count > 0)
        {
            // Find fallback parent/province codes on the student row (e.g. NoiCT_MaDVQL, NoiTT_MaDVQL, MaTinh)
            var fallbackParentCode = fields
                .Where(f => f.ColName.Contains("DVQL", StringComparison.OrdinalIgnoreCase) ||
                            f.ColName.Contains("MaTinh", StringComparison.OrdinalIgnoreCase))
                .Select(f => f.Value)
                .FirstOrDefault() ?? string.Empty;

            foreach (var f in fields)
            {
                // Skip pure province/parent code columns on first pass so we resolve from ward/commune up to province
                if (f.ColName.Contains("DVQL", StringComparison.OrdinalIgnoreCase) ||
                    f.ColName.Equals("MaTinh", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (catalog.TryResolve(f.Value, out var node))
                {
                    var adminFormatted = FormatCatalogNodeChain(node, fallbackParentCode, catalog);
                    if (!string.IsNullOrWhiteSpace(adminFormatted))
                        return MergeDetailAndAdminAddress(detailText, adminFormatted);
                }
            }
        }

        // 3. Fallback to any non-code text in NoiTT / NoiCT / DiaChi
        var anyText = fields
            .Where(f => !LooksLikePureCode(f.Value))
            .Select(f => f.Value)
            .FirstOrDefault();

        return anyText ?? string.Empty;
    }

    private static int RankAddressFieldPriority(string colName)
    {
        var lower = colName.ToLowerInvariant();
        var twoCapBonus = lower.Contains("2cap") ? 0 : 10;
        if (lower.Contains("noict") || lower.Contains("cutru")) return twoCapBonus + 1;
        if (lower.Contains("noitt") || lower.Contains("thuongtru") || lower.Contains("hktt")) return twoCapBonus + 2;
        if (lower.Contains("diachi") || lower.Contains("dvhc")) return twoCapBonus + 3;
        if (lower.Contains("noidk") || lower.Contains("khaisinh")) return twoCapBonus + 4;
        return twoCapBonus + 5;
    }

    private static bool IsDetailStreetColumn(string colName)
    {
        var lower = colName.ToLowerInvariant();
        if (lower.Contains("ma") || lower.Contains("dvhc") || lower.Contains("2cap")) return false;
        return lower is "noict" or "noitt" or "diachi" or "diachitt" or "diachict" ||
               lower.Contains("chitiet");
    }

    private static bool LooksLikePureCode(string val)
    {
        if (string.IsNullOrWhiteSpace(val)) return true;
        var t = val.Trim();
        if (t.All(c => char.IsDigit(c) || c is '-' or '_' or '.')) return true;
        return t.Length <= 8 && !t.Contains(' ') && t.Any(char.IsDigit);
    }

    private static bool LooksLikeFormattedAdminAddress(string val)
    {
        if (string.IsNullOrWhiteSpace(val) || LooksLikePureCode(val)) return false;
        if (val.Contains(',')) return true;
        return val.StartsWith("Xã ", StringComparison.OrdinalIgnoreCase) ||
               val.StartsWith("Phường ", StringComparison.OrdinalIgnoreCase) ||
               val.StartsWith("Thị trấn ", StringComparison.OrdinalIgnoreCase) ||
               val.StartsWith("Đặc khu ", StringComparison.OrdinalIgnoreCase) ||
               val.StartsWith("Tỉnh ", StringComparison.OrdinalIgnoreCase) ||
               val.StartsWith("Thành phố ", StringComparison.OrdinalIgnoreCase);
    }

    private static string FormatCatalogNodeChain(AdminUnitNode ward, string fallbackQlCode, AdminUnitCatalog catalog)
    {
        if (!string.IsNullOrWhiteSpace(ward.FullAddress) && ward.FullAddress.Contains(','))
            return ward.FullAddress;

        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(ward.Name))
            parts.Add(ward.Name);
        else if (!string.IsNullOrWhiteSpace(ward.FullAddress))
            parts.Add(ward.FullAddress);

        if (!string.IsNullOrWhiteSpace(ward.InlineProvinceName) &&
            !parts.Any(p => p.Contains(ward.InlineProvinceName, StringComparison.OrdinalIgnoreCase)))
        {
            parts.Add(ward.InlineProvinceName);
            return string.Join(", ", parts);
        }

        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ward.Code };
        var nextCode = !string.IsNullOrWhiteSpace(ward.ParentCode) ? ward.ParentCode : fallbackQlCode;
        var hops = 0;

        while (!string.IsNullOrWhiteSpace(nextCode) && hops < 3 && visited.Add(nextCode) && catalog.TryResolve(nextCode, out var parent))
        {
            hops++;
            if (!string.IsNullOrWhiteSpace(parent.FullAddress) && parent.FullAddress.Contains(',') && parts.Count <= 1)
            {
                if (parts.Count == 1 && !parent.FullAddress.Contains(parts[0], StringComparison.OrdinalIgnoreCase))
                    return $"{parts[0]}, {parent.FullAddress}";
                return parent.FullAddress;
            }

            if (!string.IsNullOrWhiteSpace(parent.Name) &&
                !parent.Name.Equals("Việt Nam", StringComparison.OrdinalIgnoreCase) &&
                !parent.Name.Equals("Toàn quốc", StringComparison.OrdinalIgnoreCase) &&
                !parts.Any(p => p.Equals(parent.Name, StringComparison.OrdinalIgnoreCase)))
            {
                parts.Add(parent.Name);
            }

            if (!string.IsNullOrWhiteSpace(parent.InlineProvinceName) &&
                !parts.Any(p => p.Equals(parent.InlineProvinceName, StringComparison.OrdinalIgnoreCase)))
            {
                parts.Add(parent.InlineProvinceName);
                break;
            }

            nextCode = parent.ParentCode;
        }

        if (parts.Count == 1 && !string.IsNullOrWhiteSpace(fallbackQlCode) && !visited.Contains(fallbackQlCode) &&
            catalog.TryResolve(fallbackQlCode, out var qlNode) && !string.IsNullOrWhiteSpace(qlNode.Name) &&
            !parts[0].Equals(qlNode.Name, StringComparison.OrdinalIgnoreCase))
        {
            parts.Add(qlNode.Name);
        }

        return string.Join(", ", parts);
    }

    private static string MergeDetailAndAdminAddress(string detail, string adminAddress)
    {
        if (string.IsNullOrWhiteSpace(detail)) return adminAddress;
        if (string.IsNullOrWhiteSpace(adminAddress)) return detail;
        if (detail.Contains(adminAddress, StringComparison.OrdinalIgnoreCase)) return detail;
        if (adminAddress.StartsWith(detail, StringComparison.OrdinalIgnoreCase) ||
            adminAddress.Contains(detail, StringComparison.OrdinalIgnoreCase))
        {
            return adminAddress;
        }
        return $"{detail}, {adminAddress}";
    }

    private static string PickBetterAddress(string? primary, string? secondary)
    {
        var a = primary?.Trim() ?? string.Empty;
        var b = secondary?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(a)) return b;
        if (string.IsNullOrEmpty(b)) return a;
        if (a.Contains(',') && !b.Contains(',')) return a;
        if (b.Contains(',') && !a.Contains(',')) return b;
        return a.Length >= b.Length ? a : b;
    }

    private static async Task<List<CourseStudentRecord>> MapStudentRowsFromReaderAsync(
        SqlDataReader reader,
        string courseId,
        string fallbackCourseClass,
        CancellationToken ct,
        IReadOnlyList<string>? addrAliases = null,
        Dictionary<string, Dictionary<string, string>>? rawAddrOut = null,
        IReadOnlyList<string>? photoAliases = null)
    {
        var colIndex = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < reader.FieldCount; i++)
            colIndex.TryAdd(reader.GetName(i), i);

        string ReadText(params string[] names)
        {
            foreach (var n in names)
            {
                if (colIndex.TryGetValue(n, out var idx) && !reader.IsDBNull(idx))
                {
                    var val = reader.GetValue(idx);
                    if (val is DateTime dt) return dt.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
                    var s = Convert.ToString(val, CultureInfo.InvariantCulture)?.Trim();
                    if (!string.IsNullOrWhiteSpace(s)) return s;
                }
            }
            return string.Empty;
        }

        (DateTime? Date, string Display) ReadDateValue(params string[] names)
        {
            foreach (var n in names)
            {
                if (colIndex.TryGetValue(n, out var idx) && !reader.IsDBNull(idx))
                {
                    var val = reader.GetValue(idx);
                    if (val is DateTime dt && dt.Year > 1900)
                        return (dt.Date, dt.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture));

                    var s = Convert.ToString(val, CultureInfo.InvariantCulture)?.Trim();
                    if (!string.IsNullOrWhiteSpace(s))
                    {
                        if (StudentIdentityNormalizer.TryParseDate(s, out var parsed) && parsed.Year > 1900)
                            return (parsed.Date, parsed.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture));
                        return (null, s);
                    }
                }
            }
            return (null, string.Empty);
        }

        double? ReadFloat(params string[] names)
        {
            foreach (var n in names)
            {
                if (colIndex.TryGetValue(n, out var idx) && !reader.IsDBNull(idx))
                {
                    var val = reader.GetValue(idx);
                    if (val is double d) return d;
                    if (val is float f) return f;
                    if (val is decimal dec) return (double)dec;
                    if (val is int iv) return iv;
                    if (StudentIdentityNormalizer.TryParseDouble(Convert.ToString(val, CultureInfo.InvariantCulture), out var parsed))
                        return parsed;
                }
            }
            return null;
        }

        var list = new List<CourseStudentRecord>();
        var seenMaDk = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        while (await reader.ReadAsync(ct))
        {
            var maDK = ReadText("MaDK", "MaHV", "MaHocVien");
            if (string.IsNullOrWhiteSpace(maDK) || !seenMaDk.Add(maDK)) continue;

            var hoVaTen = ReadText("HoVaTen", "TenHocVien", "HoTen", "TenNLX");
            if (string.IsNullOrWhiteSpace(hoVaTen))
            {
                var dem = ReadText("HoDem", "HoTenDem");
                var ten = ReadText("Ten");
                hoVaTen = $"{dem} {ten}".Trim();
            }

            var rawDob = ReadText("NgaySinh", "NgaySinhStr", "NTNS");
            DateTime? dob = null;
            var dobDisplay = rawDob;
            if (colIndex.TryGetValue("NgaySinh", out var dobIdx) && !reader.IsDBNull(dobIdx) && reader.GetValue(dobIdx) is DateTime directDt)
            {
                dob = directDt.Date;
                dobDisplay = directDt.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
            }
            else if (StudentIdentityNormalizer.TryParseDate(rawDob, out var parsedDob))
            {
                dob = parsedDob;
                dobDisplay = parsedDob.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
            }

            var cccd = ReadText("SoCMT", "SoCCCD", "CCCD", "CMND", "SoCMND");
            var hang = ReadText("HangDaoTao", "HangGPLX", "MaHangDT", "HangDT");
            if (string.IsNullOrWhiteSpace(hang)) hang = fallbackCourseClass;

            var gioiTinh = StudentIdentityNormalizer.NormalizeGender(ReadText("TenGioiTinh", "GioiTinh", "Phai", "MaGioiTinh"));
            var sdt = StudentIdentityNormalizer.CleanPhoneNumber(ReadText("SoDienThoai", "DienThoai", "SoDT", "SDT", "DiDong", "Mobile"));
            var ghiChu = ReadText("GhiChu", "Note");

            // Scan any direct address column in reader (also works for stored procedure result sets)
            var diaChi = ReadText(
                "DiaChiDVHC2Cap", "NoiCT_DVHC2Cap", "NoiTT_DVHC2Cap", "NoiDKKS_DVHC2Cap",
                "DiaChiThuongTru", "HoKhauThuongTru", "NoiDKHKTT", "DiaChiTT",
                "NoiCuTru", "DiaChiCT", "DiaChi", "TenDVHC", "TenDayDu", "NoiTT", "NoiCT");

            if (string.IsNullOrWhiteSpace(diaChi))
            {
                foreach (var kvp in colIndex)
                {
                    if (!IsAddressOrDvhcColumnName(kvp.Key) || reader.IsDBNull(kvp.Value)) continue;
                    var candidate = Convert.ToString(reader.GetValue(kvp.Value), CultureInfo.InvariantCulture)?.Trim() ?? string.Empty;
                    if (LooksLikeFormattedAdminAddress(candidate))
                    {
                        diaChi = candidate;
                        break;
                    }
                }
            }

            if (rawAddrOut is not null && addrAliases is not null)
            {
                var studentAddrMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var alias in addrAliases)
                {
                    var val = ReadText(alias);
                    if (!string.IsNullOrWhiteSpace(val))
                        studentAddrMap[alias] = val;
                }
                if (studentAddrMap.Count > 0)
                    rawAddrOut[maDK] = studentAddrMap;
            }

            var existingCert = ReadText("SoGiayCNTN", "SoGiayHTKH");
            var soHoSo = ReadText("SoHoSo", "SHS", "MaHoSo");

            var duongDanAnh = ReadText(
                "DuongDanAnh", "AnhChanDung", "DuongDanFileAnh", "FileAnh",
                "TenFileAnh", "PathAnh", "UrlAnh", "LinkAnh", "HinhAnh", "AnhThe", "Anh");

            if (string.IsNullOrWhiteSpace(duongDanAnh) && photoAliases is not null)
            {
                foreach (var pAlias in photoAliases)
                {
                    var candidate = ReadText(pAlias);
                    if (!string.IsNullOrWhiteSpace(candidate))
                    {
                        duongDanAnh = candidate;
                        break;
                    }
                }
            }

            if (string.IsNullOrWhiteSpace(duongDanAnh))
            {
                foreach (var kvp in colIndex)
                {
                    if (!IsPhotoPathColumnName(kvp.Key) || reader.IsDBNull(kvp.Value)) continue;
                    var candidate = Convert.ToString(reader.GetValue(kvp.Value), CultureInfo.InvariantCulture)?.Trim() ?? string.Empty;
                    if (!string.IsNullOrWhiteSpace(candidate) && !candidate.Equals("0", StringComparison.Ordinal))
                    {
                        duongDanAnh = candidate;
                        break;
                    }
                }
            }

            var (ngayCapDt, ngayCapStr) = ReadDateValue(
                "NgayCapCccd", "NgayCapCMT", "CMT_NgayCap", "NgayCapCCCD", "NgayCapCMND", "NgayCap");

            var (ngayNhanDt, ngayNhanStr) = ReadDateValue(
                "NgayNhanHoSo", "NgayNhanHSo", "NgayNhanHS", "NgayNhan", "NgayThuNhan", "NgayDangKy", "NgayTao");

            if (ngayNhanDt is null && CourseStudentRecord.TryExtractDateFromMaDk(maDK) is DateTime fallbackMaDkDate)
            {
                ngayNhanDt = fallbackMaDkDate;
                if (string.IsNullOrWhiteSpace(ngayNhanStr))
                    ngayNhanStr = fallbackMaDkDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
            }

            var soGplxDaCo = ReadText("SoGPLXDaCo", "SoGPLX_DaCo", "GPLXDaCo", "SoGPLXHienCo", "SoGPLXCu");
            var hangGplxDaCo = ReadText("HangGPLXDaCo", "HangGPLX_DaCo", "HangGPLXHienCo", "HangGPLXCu");
            var gplxDaCoSummary = FormatExistingLicensePair(hangGplxDaCo, soGplxDaCo);
            var canBoTuyenSinh = ReadText(
                "CanBoTuyenSinh", "TenCanBoTuyenSinh", "CBTS", "CanBoTS",
                "NguoiTuyenSinh", "NguoiGioiThieu", "NguoiNhanHSo", "NguoiNhanHoSo", "TenNguoiNhanHSo");

            list.Add(new CourseStudentRecord(
                MaDK: maDK,
                MaKH: courseId,
                HoVaTen: hoVaTen,
                NgaySinh: dob,
                NgaySinhDisplay: dobDisplay,
                SoCCCD: cccd,
                HangDaoTao: hang,
                ExistingSoGiayCNTN: string.IsNullOrWhiteSpace(existingCert) ? null : existingCert,
                ExistingDiemLyThuyet: ReadFloat("DiemKQLyThuyet"),
                ExistingDiemMoPhong: ReadFloat("DiemKQMoPhong"),
                ExistingDiemHinh: ReadFloat("DiemKQHinh"),
                ExistingDiemChuChi: ReadFloat("DiemKQTienLui"),
                ExistingDiemDuong: ReadFloat("DiemKQThucHanh"),
                ExistingGioDuong: ReadFloat("TGThucHanhDuong"),
                ExistingKmDuong: ReadFloat("TongQDThucHanh"),
                ExistingGioHinh: ReadFloat("TGThucHanhHinh"),
                ExistingKmHinh: ReadFloat("QDThucHanhHinh"),
                ExistingKetLuan: ReadText("KetLuanCSDT"),
                GioiTinh: gioiTinh,
                DiaChiThuongTru: LooksLikePureCode(diaChi) ? string.Empty : diaChi,
                SoDienThoai: sdt,
                GhiChu: ghiChu,
                SoHoSo: soHoSo,
                DuongDanAnh: duongDanAnh,
                NgayCapCccd: ngayCapDt,
                NgayCapCccdDisplay: ngayCapStr,
                NgayNhanHoSo: ngayNhanDt,
                NgayNhanHoSoDisplay: ngayNhanStr,
                GplxDaCoSummary: gplxDaCoSummary,
                CanBoTuyenSinh: canBoTuyenSinh));
        }

        return list;
    }

    private static async Task<HashSet<string>> ReadScalarTableColumnsAsync(SqlConnection connection, string tableName, CancellationToken ct) =>
        await ReadScalarObjectColumnsAsync(connection, tableName, ct);

    private static async Task<HashSet<string>> ReadScalarObjectColumnsAsync(SqlConnection connection, string objectName, CancellationToken ct)
    {
        const string sql = """
            SELECT c.name, TYPE_NAME(c.system_type_id)
            FROM sys.objects o
            JOIN sys.schemas s ON s.schema_id = o.schema_id
            JOIN sys.columns c ON c.object_id = o.object_id
            WHERE s.name = N'dbo' AND o.name = @objName AND o.type IN ('U', 'V');
            """;
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using var cmd = new SqlCommand(sql, connection);
        cmd.Parameters.Add(new SqlParameter("@objName", SqlDbType.NVarChar, 128) { Value = objectName });
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            var colName = reader.GetString(0);
            var typeName = reader.GetString(1);
            if (SupportedScalarSqlTypes.Contains(typeName))
                set.Add(colName);
        }
        return set;
    }

    private static async Task<int> ReadTransactionCountAsync(SqlConnection connection, SqlTransaction transaction)
    {
        await using var command = new SqlCommand("SELECT @@TRANCOUNT;", connection, transaction);
        return Convert.ToInt32(await command.ExecuteScalarAsync(CancellationToken.None), CultureInfo.InvariantCulture);
    }
}
