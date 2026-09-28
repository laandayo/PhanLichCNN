using Microsoft.Data.SqlClient;
using PhanLich.Models;
using System.Text.RegularExpressions;

namespace PhanLich.Database;

public sealed class DatabaseDiscoveryService
{
    private sealed record ColumnDefinition(string Type, short MaxLength);

    private static readonly Dictionary<string, string[]> RequiredColumns = new(StringComparer.OrdinalIgnoreCase)
    {
        ["KhoaHoc"] = ["MaKH", "TenKH", "NgayKG", "NgayBG"],
        ["GiaoVien"] = ["MaGV", "HoTenDem", "TenGV", "LoaiHinh_DaoTao", "TrangThai"],
        ["XeTap"] = ["BienSoXe", "NhanHieu", "LoaiXe", "HangXe", "MauXe", "TrangThai"],
        ["KhoaHoc_GiaoVien"] = ["MaKH", "MaGV", "TrangThai", "IsKhoaHocGiaoVien", "NgayBD", "NgayKT", "MaLichLV"],
        ["KhoaHoc_XeTap"] = ["MaLichSD", "MaKH", "BienSoXe", "MaGV", "TenGV", "DiaDiem", "GhiChu", "TrangThai", "IsKhoaHocXeTap", "NgayBD", "NgayKT"]
    };

    private static readonly Dictionary<string, (string[] Types, short MinBytes)> ExpectedTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["KhoaHoc.MaKH"] = (["varchar"], 13), ["KhoaHoc.TenKH"] = (["varchar", "nvarchar"], 1),
        ["KhoaHoc.NgayKG"] = (["date", "datetime", "smalldatetime"], 0), ["KhoaHoc.NgayBG"] = (["date", "datetime", "smalldatetime"], 0),
        ["GiaoVien.MaGV"] = (["varchar"], 8), ["GiaoVien.HoTenDem"] = (["nvarchar"], 200), ["GiaoVien.TenGV"] = (["nvarchar"], 200),
        ["GiaoVien.LoaiHinh_DaoTao"] = (["nvarchar"], 2000), ["GiaoVien.TrangThai"] = (["bit"], 0),
        ["XeTap.BienSoXe"] = (["varchar"], 10), ["XeTap.NhanHieu"] = (["nvarchar"], 200), ["XeTap.LoaiXe"] = (["nvarchar"], 200),
        ["XeTap.HangXe"] = (["nvarchar"], 200), ["XeTap.MauXe"] = (["nvarchar"], 200), ["XeTap.TrangThai"] = (["bit"], 0),
        ["KhoaHoc_GiaoVien.MaKH"] = (["varchar"], 13), ["KhoaHoc_GiaoVien.MaGV"] = (["varchar"], 8),
        ["KhoaHoc_GiaoVien.TrangThai"] = (["bit"], 0), ["KhoaHoc_GiaoVien.IsKhoaHocGiaoVien"] = (["bit"], 0),
        ["KhoaHoc_GiaoVien.NgayBD"] = (["datetime"], 0), ["KhoaHoc_GiaoVien.NgayKT"] = (["datetime"], 0), ["KhoaHoc_GiaoVien.MaLichLV"] = (["int"], 0),
        ["KhoaHoc_XeTap.MaLichSD"] = (["int"], 0), ["KhoaHoc_XeTap.MaKH"] = (["varchar"], 13), ["KhoaHoc_XeTap.BienSoXe"] = (["varchar"], 10),
        ["KhoaHoc_XeTap.MaGV"] = (["varchar"], 8), ["KhoaHoc_XeTap.TenGV"] = (["nvarchar"], 400), ["KhoaHoc_XeTap.DiaDiem"] = (["nvarchar"], 500),
        ["KhoaHoc_XeTap.GhiChu"] = (["nvarchar"], 510), ["KhoaHoc_XeTap.TrangThai"] = (["bit"], 0), ["KhoaHoc_XeTap.IsKhoaHocXeTap"] = (["bit"], 0),
        ["KhoaHoc_XeTap.NgayBD"] = (["datetime"], 0), ["KhoaHoc_XeTap.NgayKT"] = (["datetime"], 0)
    };

    public async Task<IReadOnlyList<string>> GetVisibleDatabasesAsync(SqlConnectionSettings settings, CancellationToken cancellationToken = default)
    {
        await using var connection = SqlConnectionFactory.Create(settings, includeDatabase: false);
        await connection.OpenAsync(cancellationToken);
        await using var command = new SqlCommand("SELECT name FROM sys.databases WHERE state = 0 AND HAS_DBACCESS(name) = 1 ORDER BY name;", connection);
        var names = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken)) names.Add(reader.GetString(0));
        return names;
    }

    public async Task<DiscoveryReport> DiscoverAsync(SqlConnectionSettings settings, CancellationToken cancellationToken = default)
    {
        await using var connection = SqlConnectionFactory.Create(settings);
        await connection.OpenAsync(cancellationToken);
        var capabilities = new DatabaseCapabilities();
        var columns = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        var columnDefinitions = new Dictionary<string, ColumnDefinition>(StringComparer.OrdinalIgnoreCase);
        const string metadataSql = """
            SELECT s.name AS SchemaName, t.name AS TableName, c.name AS ColumnName,
                   ty.name AS TypeName, c.max_length, c.is_nullable
            FROM sys.tables t
            JOIN sys.schemas s ON s.schema_id = t.schema_id
            JOIN sys.columns c ON c.object_id = t.object_id
            JOIN sys.types ty ON ty.user_type_id = c.user_type_id
            WHERE s.name = N'dbo';
            """;
        await using (var command = new SqlCommand(metadataSql, connection))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                var table = reader.GetString(1);
                if (!columns.TryGetValue(table, out var set)) columns[table] = set = new(StringComparer.OrdinalIgnoreCase);
                var column = reader.GetString(2);
                set.Add(column);
                columnDefinitions[$"{table}.{column}"] = new ColumnDefinition(reader.GetString(3), reader.GetInt16(4));
            }
        }

        foreach (var expected in RequiredColumns)
        {
            var missing = expected.Value.Where(c => !columns.TryGetValue(expected.Key, out var actual) || !actual.Contains(c)).ToArray();
            if (missing.Length == 0) continue;
            capabilities.Issues.Add($"dbo.{expected.Key}: thiếu bảng hoặc cột {string.Join(", ", missing)}.");
        }
        foreach (var expected in ExpectedTypes)
        {
            if (!columnDefinitions.TryGetValue(expected.Key, out var actual)) continue;
            if (TypeMatches(actual, expected.Value)) continue;
            capabilities.Issues.Add($"dbo.{expected.Key}: kiểu/độ dài không tương thích (đang là {actual.Type}, {actual.MaxLength} bytes).");
        }
        capabilities = new DatabaseCapabilitiesWithIssues(capabilities, RequiredColumns.Keys.ToDictionary(
            name => name,
            name => columns.TryGetValue(name, out var actual) && RequiredColumns[name].All(actual.Contains) &&
                    ExpectedTypes.Where(t => t.Key.StartsWith(name + ".", StringComparison.OrdinalIgnoreCase)).All(t =>
                        columnDefinitions.TryGetValue(t.Key, out var column) && TypeMatches(column, t.Value)),
            StringComparer.OrdinalIgnoreCase)).Build();

        var relationships = await ReadForeignKeysAsync(connection, cancellationToken);
        var identities = await ReadIdentitiesAsync(connection, cancellationToken);
        var teacherIdentity = identities.Contains("KhoaHoc_GiaoVien.MaLichLV");
        var vehicleIdentity = identities.Contains("KhoaHoc_XeTap.MaLichSD");
        var procedures = await ReadProcedureParametersAsync(connection, cancellationToken);
        var definitions = await ReadProcedureDefinitionsAsync(connection, cancellationToken);
        var teacherValidation = HasParameters(procedures, "usp_CheckWarningLichLVGiaoVien", ("@MaKH", "varchar"), ("@MaGV", "varchar"), ("@NgayBD", "datetime"), ("@NgayKT", "datetime"), ("@MaLichLV", "int"));
        var vehicleValidation = HasParameters(procedures, "usp_CheckWarningLichLSDXeTap", ("@MaKH", "varchar"), ("@BienSoXe", "varchar"), ("@NgayBD", "datetime"), ("@NgayKT", "datetime"), ("@MaLichSD", "int"));
        var vehicleInsert = HasParameters(procedures, "LichSD_KhoaHoc_XeTap_Insert",
            ("@MaKH", "varchar"), ("@MaGV", "varchar"), ("@TenGV", "nvarchar"), ("@BienSoXe", "varchar"),
            ("@MaHV", "varchar"), ("@TenHV", "varchar"), ("@DiaDiem", "nvarchar"), ("@GhiChu", "nvarchar"),
            ("@TrangThai", "bit"), ("@NguoiTao", "nvarchar"), ("@NguoiSua", "nvarchar"), ("@NgayTao", "datetime"),
            ("@NgaySua", "datetime"), ("@NgayBD", "datetime"), ("@NgayKT", "datetime"), ("@IsKhoaHocXeTap", "bit"));
        var insertTransactionBehavior = HasExpectedNestedTransaction(definitions, "LichSD_KhoaHoc_XeTap_Insert");
        if (!teacherValidation) capabilities.Issues.Add("Stored procedure thiếu hoặc sai signature: dbo.usp_CheckWarningLichLVGiaoVien.");
        if (!vehicleValidation) capabilities.Issues.Add("Stored procedure thiếu hoặc sai signature: dbo.usp_CheckWarningLichLSDXeTap.");
        if (!vehicleInsert) capabilities.Issues.Add("Stored procedure thiếu hoặc sai signature: dbo.LichSD_KhoaHoc_XeTap_Insert.");
        if (!insertTransactionBehavior) capabilities.Issues.Add("Không xác nhận được behavior transaction của dbo.LichSD_KhoaHoc_XeTap_Insert từ sys.sql_modules; chức năng ghi bị khóa.");
        if (!teacherIdentity) capabilities.Issues.Add("KhoaHoc_GiaoVien.MaLichLV không phải identity seed=1 increment=1.");
        if (!vehicleIdentity) capabilities.Issues.Add("KhoaHoc_XeTap.MaLichSD không phải identity seed=1 increment=1.");
        return new DiscoveryReport(connection.ServerVersion, connection.Database,
            new DatabaseCapabilitiesReport(capabilities, relationships, teacherIdentity, vehicleIdentity, teacherValidation, vehicleValidation, vehicleInsert, insertTransactionBehavior).Build());
    }

    private static async Task<HashSet<string>> ReadForeignKeysAsync(SqlConnection connection, CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT ps.name + N'.' + pt.name + N'.' + pc.name + N'>' + rs.name + N'.' + rt.name + N'.' + rc.name
            FROM sys.foreign_key_columns fkc
            JOIN sys.tables pt ON pt.object_id=fkc.parent_object_id
            JOIN sys.schemas ps ON ps.schema_id=pt.schema_id
            JOIN sys.columns pc ON pc.object_id=fkc.parent_object_id AND pc.column_id=fkc.parent_column_id
            JOIN sys.tables rt ON rt.object_id=fkc.referenced_object_id
            JOIN sys.schemas rs ON rs.schema_id=rt.schema_id
            JOIN sys.columns rc ON rc.object_id=fkc.referenced_object_id AND rc.column_id=fkc.referenced_column_id;
            """;
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using var command = new SqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken)) result.Add(reader.GetString(0));
        return result;
    }

    private static async Task<HashSet<string>> ReadIdentitiesAsync(SqlConnection connection, CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT t.name + N'.' + c.name
            FROM sys.identity_columns ic
            JOIN sys.tables t ON t.object_id=ic.object_id
            JOIN sys.schemas s ON s.schema_id=t.schema_id
            JOIN sys.columns c ON c.object_id=ic.object_id AND c.column_id=ic.column_id
            JOIN sys.types ty ON ty.user_type_id=c.user_type_id
            WHERE s.name=N'dbo' AND CONVERT(varchar(30), ic.seed_value)='1' AND CONVERT(varchar(30), ic.increment_value)='1' AND ty.name=N'int';
            """;
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using var command = new SqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken)) result.Add(reader.GetString(0));
        return result;
    }

    private static async Task<Dictionary<string, string?>> ReadProcedureDefinitionsAsync(SqlConnection connection, CancellationToken cancellationToken)
    {
        const string sql = "SELECT p.name, m.definition FROM sys.procedures p JOIN sys.schemas s ON s.schema_id=p.schema_id LEFT JOIN sys.sql_modules m ON m.object_id=p.object_id WHERE s.name=N'dbo';";
        var result = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        await using var command = new SqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken)) result[reader.GetString(0)] = reader.IsDBNull(1) ? null : reader.GetString(1);
        return result;
    }

    private sealed record Parameter(string Name, string Type);
    private static async Task<Dictionary<string, List<Parameter>>> ReadProcedureParametersAsync(SqlConnection connection, CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT p.name, prm.name, ty.name
            FROM sys.procedures p
            JOIN sys.schemas s ON s.schema_id=p.schema_id
            JOIN sys.parameters prm ON prm.object_id=p.object_id
            JOIN sys.types ty ON ty.user_type_id=prm.user_type_id
            WHERE s.name=N'dbo' AND prm.parameter_id > 0;
            """;
        var map = new Dictionary<string, List<Parameter>>(StringComparer.OrdinalIgnoreCase);
        await using var command = new SqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var name = reader.GetString(0);
            if (!map.TryGetValue(name, out var list)) map[name] = list = [];
            list.Add(new Parameter(reader.GetString(1), reader.GetString(2)));
        }
        return map;
    }

    private static bool HasParameters(Dictionary<string, List<Parameter>> map, string procedure, params (string Name, string Type)[] expected)
    {
        if (!map.TryGetValue(procedure, out var actual) || actual.Count != expected.Length) return false;
        return expected.All(e => actual.Any(a => a.Name.Equals(e.Name, StringComparison.OrdinalIgnoreCase) && a.Type.Equals(e.Type, StringComparison.OrdinalIgnoreCase)));
    }

    private static bool TypeMatches(ColumnDefinition actual, (string[] Types, short MinBytes) expected) =>
        expected.Types.Contains(actual.Type, StringComparer.OrdinalIgnoreCase) && (actual.MaxLength < 0 || actual.MaxLength >= expected.MinBytes);

    private static bool HasExpectedNestedTransaction(Dictionary<string, string?> definitions, string procedure)
    {
        if (!definitions.TryGetValue(procedure, out var definition) || string.IsNullOrWhiteSpace(definition)) return false;
        var normalized = Regex.Replace(definition, @"\s+", " ", RegexOptions.CultureInvariant).Replace("[", string.Empty).Replace("]", string.Empty).ToLowerInvariant();
        return normalized.Contains("begin transaction", StringComparison.Ordinal) &&
               normalized.Contains("commit transaction", StringComparison.Ordinal) &&
               normalized.Contains("rollback transaction", StringComparison.Ordinal) &&
               normalized.Contains("insert into dbo.khoahoc_xetap", StringComparison.Ordinal) &&
               Regex.IsMatch(normalized, @"values\s*\([^)]*,\s*0\s*\)", RegexOptions.CultureInvariant);
    }

    private sealed class DatabaseCapabilitiesWithIssues(DatabaseCapabilities source, Dictionary<string, bool> found)
    {
        public DatabaseCapabilities Build() => new()
        {
            HasKhoaHoc = found["KhoaHoc"], HasGiaoVien = found["GiaoVien"], HasXeTap = found["XeTap"],
            HasKhoaHocGiaoVien = found["KhoaHoc_GiaoVien"], HasKhoaHocXeTap = found["KhoaHoc_XeTap"]
        }.CopyIssues(source.Issues);
    }
}

internal sealed class DatabaseCapabilitiesReport(DatabaseCapabilities source, HashSet<string> foreignKeys, bool teacherIdentity, bool vehicleIdentity, bool teacherValidation, bool vehicleValidation, bool vehicleInsert, bool insertTransactionBehavior)
{
    public DatabaseCapabilities Build()
    {
        var teacherFk = foreignKeys.Contains("dbo.KhoaHoc_GiaoVien.MaKH>dbo.KhoaHoc.MaKH") && foreignKeys.Contains("dbo.KhoaHoc_GiaoVien.MaGV>dbo.GiaoVien.MaGV");
        var vehicleFk = foreignKeys.Contains("dbo.KhoaHoc_XeTap.MaKH>dbo.KhoaHoc.MaKH") && foreignKeys.Contains("dbo.KhoaHoc_XeTap.BienSoXe>dbo.XeTap.BienSoXe");
        var result = new DatabaseCapabilities
        {
            HasKhoaHoc = source.HasKhoaHoc, HasGiaoVien = source.HasGiaoVien, HasXeTap = source.HasXeTap,
            HasKhoaHocGiaoVien = source.HasKhoaHocGiaoVien, HasKhoaHocXeTap = source.HasKhoaHocXeTap,
            HasTeacherMembershipForeignKeys = teacherFk, HasVehicleMembershipForeignKeys = vehicleFk,
            HasTeacherScheduleIdentity = teacherIdentity, HasVehicleScheduleIdentity = vehicleIdentity,
            HasTeacherScheduleValidation = teacherValidation, HasVehicleScheduleValidation = vehicleValidation,
            HasVehicleScheduleInsert = vehicleInsert, HasVerifiedInsertTransactionBehavior = insertTransactionBehavior
        };
        result.Issues.AddRange(source.Issues);
        if (!teacherFk) result.Issues.Add("Thiếu quan hệ khóa ngoại mong đợi cho giáo viên trong khóa học.");
        if (!vehicleFk) result.Issues.Add("Thiếu quan hệ khóa ngoại mong đợi cho xe trong khóa học.");
        return result;
    }
}

internal static class CapabilityExtensions
{
    public static DatabaseCapabilities CopyIssues(this DatabaseCapabilities target, IEnumerable<string> issues)
    {
        target.Issues.AddRange(issues);
        return target;
    }
}
