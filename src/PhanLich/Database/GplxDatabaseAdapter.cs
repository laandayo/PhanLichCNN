using System.Data;
using System.Globalization;
using Microsoft.Data.SqlClient;
using PhanLich.Models;

namespace PhanLich.Database;

public sealed class GplxDatabaseAdapter(DatabaseDiscoveryService discovery)
{
    private static readonly IReadOnlyList<TrainingSubject> FallbackSubjects =
    [
        new("1", "Đạo đức lái xe"),
        new("2", "Cấu tạo & S.Chữa"),
        new("3", "Nghiệp vụ vận tải"),
        new("4", "Luật GT đường bộ"),
        new("5", "Kỹ thuật lái xe"),
        new("6", "Thực hành lái xe"),
        new("7", "Kiến thức mới về nâng hạng"),
        new("8", "Mô phỏng các tình huống giao thông"),
        new("9", "Thực hành trên cabin tập lái")
    ];

    public Task<DiscoveryReport> DiscoverAsync(SqlConnectionSettings settings, CancellationToken cancellationToken = default) =>
        discovery.DiscoverAsync(settings, cancellationToken);

    public async Task<(string Version, string Database)> TestConnectionAsync(SqlConnectionSettings settings, CancellationToken cancellationToken = default)
    {
        await using var connection = SqlConnectionFactory.Create(settings);
        await connection.OpenAsync(cancellationToken);
        await using var command = new SqlCommand("SELECT CAST(SERVERPROPERTY('ProductVersion') AS nvarchar(128)), DB_NAME();", connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        await reader.ReadAsync(cancellationToken);
        return (reader.GetString(0), reader.GetString(1));
    }

    public async Task<IReadOnlyList<string>> GetVisibleDatabasesAsync(SqlConnectionSettings settings, CancellationToken cancellationToken = default) =>
        await discovery.GetVisibleDatabasesAsync(settings, cancellationToken);

    public async Task<IReadOnlyList<Course>> LoadCoursesAsync(SqlConnectionSettings settings, CancellationToken cancellationToken = default)
    {
        const string sql = "SELECT MaKH, TenKH, NgayKG, NgayBG FROM dbo.KhoaHoc ORDER BY NgayKG DESC, MaKH DESC;";
        await using var connection = SqlConnectionFactory.Create(settings);
        await connection.OpenAsync(cancellationToken);
        await using var command = new SqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var rows = new List<Course>();
        while (await reader.ReadAsync(cancellationToken))
        {
            rows.Add(new Course(
                reader.GetString(0),
                reader.IsDBNull(1) ? string.Empty : reader.GetString(1),
                reader.IsDBNull(2) ? null : reader.GetDateTime(2),
                reader.IsDBNull(3) ? null : reader.GetDateTime(3)));
        }
        return rows;
    }

    public async Task<(IReadOnlyList<Teacher> Teachers, IReadOnlyList<TrainingVehicle> Vehicles)> LoadCourseResourcesAsync(
        SqlConnectionSettings settings,
        string courseId,
        CancellationToken cancellationToken = default)
    {
        const string teachersSql = """
            SELECT DISTINCT gv.MaGV, LTRIM(RTRIM(gv.HoTenDem + N' ' + gv.TenGV)), gv.LoaiHinh_DaoTao, gv.TrangThai
            FROM dbo.KhoaHoc_GiaoVien kg
            JOIN dbo.GiaoVien gv ON gv.MaGV=kg.MaGV
            WHERE kg.MaKH=@MaKH AND kg.TrangThai=1 AND kg.IsKhoaHocGiaoVien=1 AND gv.TrangThai=1
            ORDER BY gv.MaGV;
            """;

        await using var connection = SqlConnectionFactory.Create(settings);
        await connection.OpenAsync(cancellationToken);

        var hangExpr = await BuildXeTapHangSelectExpressionAsync(connection, "xe.", cancellationToken);
        var vehiclesSql = $"""
            SELECT DISTINCT xe.BienSoXe, xe.NhanHieu, xe.LoaiXe, {hangExpr} AS HangXeRaw, xe.MauXe, xe.TrangThai
            FROM dbo.KhoaHoc_XeTap kx
            JOIN dbo.XeTap xe ON xe.BienSoXe=kx.BienSoXe
            WHERE kx.MaKH=@MaKH AND kx.TrangThai=1 AND kx.IsKhoaHocXeTap=1 AND xe.TrangThai=1
            ORDER BY xe.BienSoXe;
            """;

        var teachers = new List<Teacher>();
        await using (var command = new SqlCommand(teachersSql, connection))
        {
            command.Parameters.Add("@MaKH", SqlDbType.VarChar, 13).Value = courseId;
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
                teachers.Add(new Teacher(reader.GetString(0), reader.IsDBNull(1) ? string.Empty : reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetString(2), reader.GetBoolean(3)));
        }
        var vehicles = new List<TrainingVehicle>();
        await using (var command = new SqlCommand(vehiclesSql, connection))
        {
            command.Parameters.Add("@MaKH", SqlDbType.VarChar, 13).Value = courseId;
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                var rawHang = reader.IsDBNull(3) ? null : reader.GetString(3).Trim();
                vehicles.Add(new TrainingVehicle(
                    BienSoXe: reader.GetString(0),
                    NhanHieu: reader.IsDBNull(1) ? null : reader.GetString(1),
                    LoaiXe: reader.IsDBNull(2) ? null : reader.GetString(2),
                    HangXe: VietnamLicenseClassConverter.ConvertOldToNew2025(rawHang),
                    MauXe: reader.IsDBNull(4) ? null : reader.GetString(4),
                    TrangThai: reader.GetBoolean(5),
                    HangXeGoc: string.IsNullOrWhiteSpace(rawHang) ? null : rawHang));
            }
        }
        return (teachers, vehicles);
    }

    public async Task<(IReadOnlyList<Teacher> Teachers, IReadOnlyList<TrainingVehicle> Vehicles)> LoadAllActiveResourcesAsync(
        SqlConnectionSettings settings,
        CancellationToken cancellationToken = default)
    {
        const string teachersSql = """
            SELECT MaGV, LTRIM(RTRIM(HoTenDem + N' ' + TenGV)), LoaiHinh_DaoTao, TrangThai
            FROM dbo.GiaoVien
            WHERE TrangThai = 1
            ORDER BY MaGV;
            """;

        await using var connection = SqlConnectionFactory.Create(settings);
        await connection.OpenAsync(cancellationToken);

        var hangExpr = await BuildXeTapHangSelectExpressionAsync(connection, string.Empty, cancellationToken);
        var vehiclesSql = $"""
            SELECT BienSoXe, NhanHieu, LoaiXe, {hangExpr} AS HangXeRaw, MauXe, TrangThai
            FROM dbo.XeTap
            WHERE TrangThai = 1
            ORDER BY BienSoXe;
            """;

        var teachers = new List<Teacher>();
        await using (var command = new SqlCommand(teachersSql, connection))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
                teachers.Add(new Teacher(reader.GetString(0), reader.IsDBNull(1) ? string.Empty : reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetString(2), reader.GetBoolean(3)));
        }
        var vehicles = new List<TrainingVehicle>();
        await using (var command = new SqlCommand(vehiclesSql, connection))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                var rawHang = reader.IsDBNull(3) ? null : reader.GetString(3).Trim();
                vehicles.Add(new TrainingVehicle(
                    BienSoXe: reader.GetString(0),
                    NhanHieu: reader.IsDBNull(1) ? null : reader.GetString(1),
                    LoaiXe: reader.IsDBNull(2) ? null : reader.GetString(2),
                    HangXe: VietnamLicenseClassConverter.ConvertOldToNew2025(rawHang),
                    MauXe: reader.IsDBNull(4) ? null : reader.GetString(4),
                    TrangThai: reader.GetBoolean(5),
                    HangXeGoc: string.IsNullOrWhiteSpace(rawHang) ? null : rawHang));
            }
        }
        return (teachers, vehicles);
    }

    public static async Task<string> BuildXeTapHangSelectExpressionAsync(SqlConnection connection, string aliasPrefix, CancellationToken ct)
    {
        const string colSql = """
            SELECT c.name
            FROM sys.tables t
            JOIN sys.schemas s ON s.schema_id = t.schema_id
            JOIN sys.columns c ON c.object_id = t.object_id
            WHERE s.name = N'dbo' AND t.name = N'XeTap';
            """;
        var cols = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using (var cmd = new SqlCommand(colSql, connection))
        await using (var reader = await cmd.ExecuteReaderAsync(ct))
        {
            while (await reader.ReadAsync(ct))
                cols.Add(reader.GetString(0));
        }

        var parts = new List<string>();
        foreach (var candidate in new[] { "HangGPLXXe", "HangGPLX", "HangXe" })
        {
            if (cols.Contains(candidate))
                parts.Add($"NULLIF(LTRIM(RTRIM({aliasPrefix}[{candidate}])), N'')");
        }

        return parts.Count switch
        {
            0 => "CAST(NULL AS nvarchar(20))",
            1 => parts[0],
            _ => $"COALESCE({string.Join(", ", parts)})"
        };
    }

    public async Task<IReadOnlyList<TrainingSubject>> LoadSubjectsAsync(
        SqlConnectionSettings settings,
        bool hasSubjectsProcedure,
        CancellationToken cancellationToken = default)
    {
        if (!hasSubjectsProcedure) return FallbackSubjects;
        try
        {
            await using var connection = SqlConnectionFactory.Create(settings);
            await connection.OpenAsync(cancellationToken);
            await using var command = new SqlCommand("dbo.usp_DM_MonHoc_SelectAll", connection)
            {
                CommandType = CommandType.StoredProcedure,
                CommandTimeout = 30
            };
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            var colNames = Enumerable.Range(0, reader.FieldCount).Select(reader.GetName).ToArray();
            var codeIdx = FindColumnIndex(colNames, "MaMonHoc", "MaMH", "Id", "ID") ?? 0;
            var nameIdx = FindColumnIndex(colNames, "TenMonHoc", "TenMH", "Ten", "Name") ?? (reader.FieldCount > 1 ? 1 : 0);
            var statusIdx = FindColumnIndex(colNames, "TrangThai", "IsActive");

            var list = new List<TrainingSubject>();
            while (await reader.ReadAsync(cancellationToken))
            {
                if (statusIdx is int sIdx && !reader.IsDBNull(sIdx))
                {
                    var rawStatus = Convert.ToString(reader.GetValue(sIdx), CultureInfo.InvariantCulture);
                    if (rawStatus is "0" or "False" or "false") continue;
                }
                if (reader.IsDBNull(codeIdx)) continue;
                var code = Convert.ToString(reader.GetValue(codeIdx), CultureInfo.InvariantCulture)?.Trim() ?? string.Empty;
                var name = reader.IsDBNull(nameIdx) ? string.Empty : (Convert.ToString(reader.GetValue(nameIdx), CultureInfo.InvariantCulture)?.Trim() ?? string.Empty);
                if (!string.IsNullOrWhiteSpace(code))
                    list.Add(new TrainingSubject(code, name));
            }
            return list.Count > 0 ? list : FallbackSubjects;
        }
        catch (SqlException)
        {
            return FallbackSubjects;
        }
    }

    private static int? FindColumnIndex(string[] names, params string[] candidates)
    {
        foreach (var candidate in candidates)
        {
            for (var i = 0; i < names.Length; i++)
                if (names[i].Equals(candidate, StringComparison.OrdinalIgnoreCase)) return i;
        }
        return null;
    }
}
