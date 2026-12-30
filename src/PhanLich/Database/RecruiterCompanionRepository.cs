using System.Data;
using Microsoft.Data.SqlClient;
using PhanLich.Models;

namespace PhanLich.Database;

/// <summary>
/// Manages recruiter (Cán bộ tuyển sinh) records in a separate companion SQL Server database
/// so the main GPLX database is never altered.
/// </summary>
public sealed class RecruiterCompanionRepository
{
    public const string DefaultDatabaseName = "PhanLich_Support";

    public const string CompanionSchemaSql = """
        IF OBJECT_ID(N'dbo.HocVien_CanBoTuyenSinh', N'U') IS NULL
        BEGIN
            CREATE TABLE dbo.HocVien_CanBoTuyenSinh
            (
                Id                INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_HocVien_CanBoTuyenSinh PRIMARY KEY,
                MaKH              NVARCHAR(50)  NOT NULL,
                SoCCCD            NVARCHAR(32)  NOT NULL CONSTRAINT DF_HV_CBTS_SoCCCD DEFAULT (N''),
                HoVaTen           NVARCHAR(150) NOT NULL CONSTRAINT DF_HV_CBTS_HoVaTen DEFAULT (N''),
                HoVaTenKhongDau   NVARCHAR(150) NOT NULL CONSTRAINT DF_HV_CBTS_HoVaTenKD DEFAULT (N''),
                NamSinh           INT           NULL,
                CanBoTuyenSinh    NVARCHAR(150) NOT NULL,
                NguonNhap         NVARCHAR(50)  NOT NULL CONSTRAINT DF_HV_CBTS_NguonNhap DEFAULT (N'Excel'),
                UpdatedAt         DATETIME2(0)  NOT NULL CONSTRAINT DF_HV_CBTS_UpdatedAt DEFAULT (SYSDATETIME())
            );
        END;

        IF NOT EXISTS (
            SELECT 1 FROM sys.indexes
            WHERE name = N'IX_HV_CBTS_MaKH_SoCCCD' AND object_id = OBJECT_ID(N'dbo.HocVien_CanBoTuyenSinh')
        )
        BEGIN
            CREATE INDEX IX_HV_CBTS_MaKH_SoCCCD
                ON dbo.HocVien_CanBoTuyenSinh (MaKH, SoCCCD);
        END;

        IF NOT EXISTS (
            SELECT 1 FROM sys.indexes
            WHERE name = N'IX_HV_CBTS_SoCCCD' AND object_id = OBJECT_ID(N'dbo.HocVien_CanBoTuyenSinh')
        )
        BEGIN
            CREATE INDEX IX_HV_CBTS_SoCCCD
                ON dbo.HocVien_CanBoTuyenSinh (SoCCCD);
        END;

        IF NOT EXISTS (
            SELECT 1 FROM sys.indexes
            WHERE name = N'IX_HV_CBTS_MaKH_NameYear' AND object_id = OBJECT_ID(N'dbo.HocVien_CanBoTuyenSinh')
        )
        BEGIN
            CREATE INDEX IX_HV_CBTS_MaKH_NameYear
                ON dbo.HocVien_CanBoTuyenSinh (MaKH, HoVaTenKhongDau, NamSinh);
        END;
        """;

    public async Task<IReadOnlyList<string>> TestConnectionAndListDatabasesAsync(
        SqlConnectionSettings settings,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(settings.Server))
            throw new InvalidOperationException("Chưa nhập Server / Instance cho CSDL phụ.");

        await using var conn = SqlConnectionFactory.Create(settings, includeDatabase: false);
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

    public async Task EnsureSchemaAsync(SqlConnectionSettings settings, CancellationToken ct = default)
    {
        ValidateTarget(settings);
        await using var conn = SqlConnectionFactory.Create(settings, includeDatabase: true);
        await conn.OpenAsync(ct);

        const string guardSql = """
            SELECT CASE
                WHEN OBJECT_ID(N'dbo.NguoiLX', N'U') IS NOT NULL
                  OR OBJECT_ID(N'dbo.NguoiLX_HoSo', N'U') IS NOT NULL
                THEN 1 ELSE 0
            END;
            """;
        await using (var guardCmd = new SqlCommand(guardSql, conn) { CommandTimeout = 15 })
        {
            var isStateGplxDb = Convert.ToInt32(await guardCmd.ExecuteScalarAsync(ct)) == 1;
            if (isStateGplxDb)
            {
                throw new InvalidOperationException(
                    $"Tuyệt đối không được chọn database GPLX gốc ('{settings.Database}') làm CSDL phụ! Hãy trỏ CSDL phụ sang database riêng biệt (VD: PhanLich_Support) để giữ nguyên 100% khung xương database nhà nước.");
            }
        }

        await using var cmd = new SqlCommand(CompanionSchemaSql, conn) { CommandTimeout = 20 };
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<IReadOnlyList<RecruiterCompanionEntry>> LoadRecruitersForCourseAsync(
        SqlConnectionSettings settings,
        string maKH,
        CancellationToken ct = default)
    {
        ValidateTarget(settings);
        if (string.IsNullOrWhiteSpace(maKH))
            return [];

        await using var conn = SqlConnectionFactory.Create(settings, includeDatabase: true);
        await conn.OpenAsync(ct);

        const string existsSql = "SELECT CASE WHEN OBJECT_ID(N'dbo.HocVien_CanBoTuyenSinh', N'U') IS NULL THEN 0 ELSE 1 END;";
        await using (var checkCmd = new SqlCommand(existsSql, conn) { CommandTimeout = 15 })
        {
            var exists = Convert.ToInt32(await checkCmd.ExecuteScalarAsync(ct)) == 1;
            if (!exists) return [];
        }

        const string sql = """
            SELECT MaKH, SoCCCD, HoVaTen, NamSinh, CanBoTuyenSinh, NguonNhap
            FROM dbo.HocVien_CanBoTuyenSinh
            WHERE MaKH = @maKH
            ORDER BY Id;
            """;

        var list = new List<RecruiterCompanionEntry>();
        await using var cmd = new SqlCommand(sql, conn) { CommandTimeout = 20 };
        cmd.Parameters.Add(new SqlParameter("@maKH", SqlDbType.NVarChar, 50) { Value = maKH.Trim() });

        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            list.Add(new RecruiterCompanionEntry(
                MaKH: reader.IsDBNull(0) ? string.Empty : reader.GetString(0),
                SoCCCD: reader.IsDBNull(1) ? string.Empty : reader.GetString(1),
                HoVaTen: reader.IsDBNull(2) ? string.Empty : reader.GetString(2),
                NamSinh: reader.IsDBNull(3) ? null : reader.GetInt32(3),
                CanBoTuyenSinh: reader.IsDBNull(4) ? string.Empty : reader.GetString(4),
                NguonNhap: reader.IsDBNull(5) ? "Excel" : reader.GetString(5)));
        }

        return list;
    }

    public async Task<int> UpsertRecruitersAsync(
        SqlConnectionSettings settings,
        string maKH,
        IEnumerable<RecruiterCompanionEntry> entries,
        CancellationToken ct = default)
    {
        ValidateTarget(settings);
        var cleanMaKh = maKH?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(cleanMaKh))
            throw new InvalidOperationException("Chưa xác định Mã khóa học (MaKH) để lưu Cán bộ tuyển sinh.");

        var validEntries = entries
            .Where(e => !string.IsNullOrWhiteSpace(e.CanBoTuyenSinh))
            .Select(e => new
            {
                SoCCCD = StudentIdentityNormalizer.NormalizeIdCard(e.SoCCCD),
                HoVaTen = (e.HoVaTen ?? string.Empty).Trim(),
                HoVaTenKD = StudentIdentityNormalizer.NormalizeUnsignedName(e.HoVaTen),
                NamSinh = e.NamSinh is int yr && yr > 1900 ? e.NamSinh : null,
                CanBoTuyenSinh = e.CanBoTuyenSinh.Trim(),
                NguonNhap = string.IsNullOrWhiteSpace(e.NguonNhap) ? "Excel" : e.NguonNhap.Trim()
            })
            .Where(e => !string.IsNullOrWhiteSpace(e.SoCCCD) ||
                        (!string.IsNullOrWhiteSpace(e.HoVaTenKD) && e.NamSinh is not null))
            .ToList();

        if (validEntries.Count == 0)
            return 0;

        await EnsureSchemaAsync(settings, ct);

        await using var conn = SqlConnectionFactory.Create(settings, includeDatabase: true);
        await conn.OpenAsync(ct);

        await using var tx = (SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        try
        {
            const string updateByCccdSql = """
                UPDATE dbo.HocVien_CanBoTuyenSinh
                SET HoVaTen = CASE WHEN @hoVaTen <> N'' THEN @hoVaTen ELSE HoVaTen END,
                    HoVaTenKhongDau = CASE WHEN @hoVaTenKD <> N'' THEN @hoVaTenKD ELSE HoVaTenKhongDau END,
                    NamSinh = COALESCE(@namSinh, NamSinh),
                    CanBoTuyenSinh = @cbts,
                    NguonNhap = @nguon,
                    UpdatedAt = SYSDATETIME()
                WHERE MaKH = @maKH AND SoCCCD = @soCCCD AND @soCCCD <> N'';
                """;

            const string updateByNameYearSql = """
                UPDATE dbo.HocVien_CanBoTuyenSinh
                SET SoCCCD = CASE WHEN @soCCCD <> N'' THEN @soCCCD ELSE SoCCCD END,
                    HoVaTen = CASE WHEN @hoVaTen <> N'' THEN @hoVaTen ELSE HoVaTen END,
                    CanBoTuyenSinh = @cbts,
                    NguonNhap = @nguon,
                    UpdatedAt = SYSDATETIME()
                WHERE MaKH = @maKH
                  AND HoVaTenKhongDau = @hoVaTenKD
                  AND @hoVaTenKD <> N''
                  AND NamSinh = @namSinh
                  AND @namSinh IS NOT NULL;
                """;

            const string insertSql = """
                INSERT INTO dbo.HocVien_CanBoTuyenSinh
                    (MaKH, SoCCCD, HoVaTen, HoVaTenKhongDau, NamSinh, CanBoTuyenSinh, NguonNhap, UpdatedAt)
                VALUES
                    (@maKH, @soCCCD, @hoVaTen, @hoVaTenKD, @namSinh, @cbts, @nguon, SYSDATETIME());
                """;

            var affected = 0;
            foreach (var item in validEntries)
            {
                ct.ThrowIfCancellationRequested();

                var updated = 0;
                if (!string.IsNullOrWhiteSpace(item.SoCCCD))
                {
                    await using var cmd = new SqlCommand(updateByCccdSql, conn, tx) { CommandTimeout = 20 };
                    AddEntryParams(cmd, cleanMaKh, item.SoCCCD, item.HoVaTen, item.HoVaTenKD, item.NamSinh, item.CanBoTuyenSinh, item.NguonNhap);
                    updated = await cmd.ExecuteNonQueryAsync(ct);
                }

                if (updated == 0 && !string.IsNullOrWhiteSpace(item.HoVaTenKD) && item.NamSinh is not null)
                {
                    await using var cmd = new SqlCommand(updateByNameYearSql, conn, tx) { CommandTimeout = 20 };
                    AddEntryParams(cmd, cleanMaKh, item.SoCCCD, item.HoVaTen, item.HoVaTenKD, item.NamSinh, item.CanBoTuyenSinh, item.NguonNhap);
                    updated = await cmd.ExecuteNonQueryAsync(ct);
                }

                if (updated == 0)
                {
                    await using var cmd = new SqlCommand(insertSql, conn, tx) { CommandTimeout = 20 };
                    AddEntryParams(cmd, cleanMaKh, item.SoCCCD, item.HoVaTen, item.HoVaTenKD, item.NamSinh, item.CanBoTuyenSinh, item.NguonNhap);
                    await cmd.ExecuteNonQueryAsync(ct);
                }

                affected++;
            }

            await tx.CommitAsync(CancellationToken.None);
            return affected;
        }
        catch
        {
            try
            {
                if (conn.State == ConnectionState.Open)
                    await tx.RollbackAsync(CancellationToken.None);
            }
            catch { }
            throw;
        }
    }

    private static void AddEntryParams(
        SqlCommand cmd,
        string maKH,
        string soCCCD,
        string hoVaTen,
        string hoVaTenKD,
        int? namSinh,
        string cbts,
        string nguon)
    {
        cmd.Parameters.Add(new SqlParameter("@maKH", SqlDbType.NVarChar, 50) { Value = maKH });
        cmd.Parameters.Add(new SqlParameter("@soCCCD", SqlDbType.NVarChar, 32) { Value = soCCCD });
        cmd.Parameters.Add(new SqlParameter("@hoVaTen", SqlDbType.NVarChar, 150) { Value = hoVaTen });
        cmd.Parameters.Add(new SqlParameter("@hoVaTenKD", SqlDbType.NVarChar, 150) { Value = hoVaTenKD });
        cmd.Parameters.Add(new SqlParameter("@namSinh", SqlDbType.Int) { Value = namSinh is int yr ? yr : DBNull.Value });
        cmd.Parameters.Add(new SqlParameter("@cbts", SqlDbType.NVarChar, 150) { Value = cbts });
        cmd.Parameters.Add(new SqlParameter("@nguon", SqlDbType.NVarChar, 50) { Value = nguon });
    }

    private static void ValidateTarget(SqlConnectionSettings settings)
    {
        if (string.IsNullOrWhiteSpace(settings.Server))
            throw new InvalidOperationException("Chưa nhập Server / Instance cho CSDL phụ.");
        if (string.IsNullOrWhiteSpace(settings.Database))
            throw new InvalidOperationException("Chưa nhập tên Database cho CSDL phụ (VD: PhanLich_Support).");
    }
}
