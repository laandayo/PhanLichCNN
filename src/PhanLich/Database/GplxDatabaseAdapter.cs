using Microsoft.Data.SqlClient;
using PhanLich.Models;

namespace PhanLich.Database;

public sealed class GplxDatabaseAdapter(DatabaseDiscoveryService discovery)
{
    public Task<DiscoveryReport> DiscoverAsync(SqlConnectionSettings settings, CancellationToken cancellationToken = default) => discovery.DiscoverAsync(settings, cancellationToken);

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
        const string sql = "SELECT MaKH, TenKH, NgayKG, NgayBG FROM dbo.KhoaHoc ORDER BY NgayKG DESC, MaKH;";
        await using var connection = SqlConnectionFactory.Create(settings);
        await connection.OpenAsync(cancellationToken);
        await using var command = new SqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var rows = new List<Course>();
        while (await reader.ReadAsync(cancellationToken))
            rows.Add(new Course(reader.GetString(0), reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetDateTime(2), reader.IsDBNull(3) ? null : reader.GetDateTime(3)));
        return rows;
    }

    public async Task<(IReadOnlyList<Teacher> Teachers, IReadOnlyList<TrainingVehicle> Vehicles)> LoadCourseResourcesAsync(SqlConnectionSettings settings, string courseId, CancellationToken cancellationToken = default)
    {
        const string teachersSql = """
            SELECT DISTINCT gv.MaGV, LTRIM(RTRIM(gv.HoTenDem + N' ' + gv.TenGV)), gv.LoaiHinh_DaoTao, gv.TrangThai
            FROM dbo.KhoaHoc_GiaoVien kg
            JOIN dbo.GiaoVien gv ON gv.MaGV=kg.MaGV
            WHERE kg.MaKH=@MaKH AND kg.TrangThai=1 AND kg.IsKhoaHocGiaoVien=1 AND gv.TrangThai=1
            ORDER BY gv.MaGV;
            """;
        const string vehiclesSql = """
            SELECT DISTINCT xe.BienSoXe, xe.NhanHieu, xe.LoaiXe, xe.HangXe, xe.MauXe, xe.TrangThai
            FROM dbo.KhoaHoc_XeTap kx
            JOIN dbo.XeTap xe ON xe.BienSoXe=kx.BienSoXe
            WHERE kx.MaKH=@MaKH AND kx.TrangThai=1 AND kx.IsKhoaHocXeTap=1 AND xe.TrangThai=1
            ORDER BY xe.BienSoXe;
            """;
        await using var connection = SqlConnectionFactory.Create(settings);
        await connection.OpenAsync(cancellationToken);
        var teachers = new List<Teacher>();
        await using (var command = new SqlCommand(teachersSql, connection))
        {
            command.Parameters.Add("@MaKH", System.Data.SqlDbType.VarChar, 13).Value = courseId;
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken)) teachers.Add(new Teacher(reader.GetString(0), reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetString(2), reader.GetBoolean(3)));
        }
        var vehicles = new List<TrainingVehicle>();
        await using (var command = new SqlCommand(vehiclesSql, connection))
        {
            command.Parameters.Add("@MaKH", System.Data.SqlDbType.VarChar, 13).Value = courseId;
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken)) vehicles.Add(new TrainingVehicle(reader.GetString(0), reader.IsDBNull(1) ? null : reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetString(2), reader.IsDBNull(3) ? null : reader.GetString(3), reader.IsDBNull(4) ? null : reader.GetString(4), reader.GetBoolean(5)));
        }
        return (teachers, vehicles);
    }
}
