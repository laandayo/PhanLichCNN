using System.Data;
using System.Globalization;
using Microsoft.Data.SqlClient;
using PhanLich.Models;

namespace PhanLich.Database;

public sealed class GplxStudentResultRepository : IStudentResultRepository
{
    public async Task<IReadOnlyList<CourseStudentRecord>> LoadCourseStudentsAsync(
        SqlConnectionSettings settings,
        string courseId,
        CancellationToken cancellationToken = default)
    {
        await using var connection = SqlConnectionFactory.Create(settings);
        await connection.OpenAsync(cancellationToken);

        // Read course fallback license class if present (e.g. HangDaoTao / HangGPLX on dbo.KhoaHoc)
        var fallbackCourseClass = await ReadCourseTrainingClassAsync(connection, courseId, cancellationToken);

        // Strategy 1: Try calling dbo.usp_NguoiLX_KetQuaDaoTao_CSDT_GetHocVien(@MaKhoaHoc, @MaDK = N'') if it exists
        var fromProcedure = await TryLoadViaGetHocVienProcAsync(connection, courseId, fallbackCourseClass, cancellationToken);
        if (fromProcedure.Count > 0)
            return fromProcedure;

        // Strategy 2: Inspect actual columns of dbo.NguoiLX & dbo.NguoiLX_HoSo via sys.columns and load safely
        return await LoadViaDynamicStudentTablesAsync(connection, courseId, fallbackCourseClass, cancellationToken);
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
                cmd.Parameters.Add(new SqlParameter("@DiemKQTienLui", SqlDbType.Float) { Value = row.DiemChuChi!.Value });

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
        var cols = await ReadTableColumnsAsync(connection, "KhoaHoc", ct);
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
        const string checkSql = """
            SELECT COUNT(*) FROM sys.procedures p
            JOIN sys.schemas s ON s.schema_id = p.schema_id
            WHERE s.name = N'dbo' AND p.name = N'usp_NguoiLX_KetQuaDaoTao_CSDT_GetHocVien';
            """;
        await using (var checkCmd = new SqlCommand(checkSql, connection))
        {
            var exists = Convert.ToInt32(await checkCmd.ExecuteScalarAsync(ct), CultureInfo.InvariantCulture) > 0;
            if (!exists) return [];
        }

        try
        {
            await using var cmd = new SqlCommand("dbo.usp_NguoiLX_KetQuaDaoTao_CSDT_GetHocVien", connection)
            {
                CommandType = CommandType.StoredProcedure,
                CommandTimeout = 20
            };
            cmd.Parameters.Add(new SqlParameter("@MaKhoaHoc", SqlDbType.VarChar, 50) { Value = courseId });
            cmd.Parameters.Add(new SqlParameter("@MaDK", SqlDbType.NVarChar, 50) { Value = string.Empty });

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
        var lxCols = await ReadTableColumnsAsync(connection, "NguoiLX", ct);
        if (!lxCols.Contains("MaDK")) return [];

        var hsCols = await ReadTableColumnsAsync(connection, "NguoiLX_HoSo", ct);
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

        void AddFirstAvailable(string alias, params (string Prefix, HashSet<string> Cols, string ColName)[] candidates)
        {
            foreach (var (prefix, set, col) in candidates)
            {
                if (set.Contains(col))
                {
                    selectParts.Add($"{prefix}.[{col}] AS [{alias}]");
                    return;
                }
            }
        }

        AddFirstAvailable("HoVaTen", ("lx", lxCols, "HoVaTen"), ("lx", lxCols, "TenNLX"));
        AddFirstAvailable("HoDem", ("lx", lxCols, "HoDem"), ("lx", lxCols, "HoTenDem"));
        AddFirstAvailable("Ten", ("lx", lxCols, "Ten"));
        AddFirstAvailable("NgaySinh", ("lx", lxCols, "NgaySinh"));
        AddFirstAvailable("SoCMT", ("lx", lxCols, "SoCMT"), ("lx", lxCols, "SoCCCD"), ("lx", lxCols, "CMND"));
        AddFirstAvailable("HangDaoTao",
            ("hs", hsCols, "HangDaoTao"), ("lx", lxCols, "HangDaoTao"),
            ("hs", hsCols, "HangGPLX"), ("lx", lxCols, "HangGPLX"));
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

        var joinClause = hasHoSo ? "LEFT JOIN dbo.NguoiLX_HoSo hs ON hs.[MaDK] = lx.[MaDK]" : string.Empty;
        var sql = $"SELECT {string.Join(", ", selectParts)} FROM dbo.NguoiLX lx {joinClause} WHERE {whereClause} ORDER BY lx.[MaDK];";

        await using var cmd = new SqlCommand(sql, connection) { CommandTimeout = 25 };
        cmd.Parameters.Add(new SqlParameter("@maKH", SqlDbType.VarChar, 50) { Value = courseId });
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        return await MapStudentRowsFromReaderAsync(reader, courseId, fallbackCourseClass, ct);
    }

    private static async Task<List<CourseStudentRecord>> MapStudentRowsFromReaderAsync(
        SqlDataReader reader,
        string courseId,
        string fallbackCourseClass,
        CancellationToken ct)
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

            var existingCert = ReadText("SoGiayCNTN", "SoGiayHTKH");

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
                ExistingKetLuan: ReadText("KetLuanCSDT")));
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
            WHERE s.name = N'dbo' AND t.name = @tableName;
            """;
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using var cmd = new SqlCommand(sql, connection);
        cmd.Parameters.Add(new SqlParameter("@tableName", SqlDbType.NVarChar, 128) { Value = tableName });
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct)) set.Add(reader.GetString(0));
        return set;
    }

    private static async Task<int> ReadTransactionCountAsync(SqlConnection connection, SqlTransaction transaction)
    {
        await using var command = new SqlCommand("SELECT @@TRANCOUNT;", connection, transaction);
        return Convert.ToInt32(await command.ExecuteScalarAsync(CancellationToken.None), CultureInfo.InvariantCulture);
    }
}
