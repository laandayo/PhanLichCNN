using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
using PhanLich.Models;

namespace PhanLich.Database;

public sealed class DatabaseDiscoveryService
{
    private sealed record ColumnDefinition(string Type, short MaxLength);

    private static readonly string[] TextTypes = ["varchar", "nvarchar", "char", "nchar"];
    private static readonly string[] DateTypes = ["date", "datetime", "datetime2", "smalldatetime"];
    private static readonly string[] NumericTypes = ["float", "real", "decimal", "numeric", "int", "smallint", "tinyint"];

    private static readonly Dictionary<string, string[]> RequiredColumns = new(StringComparer.OrdinalIgnoreCase)
    {
        ["KhoaHoc"] = ["MaKH", "TenKH", "NgayKG", "NgayBG"],
        ["GiaoVien"] = ["MaGV", "HoTenDem", "TenGV", "LoaiHinh_DaoTao", "TrangThai"],
        ["XeTap"] = ["BienSoXe", "NhanHieu", "LoaiXe", "MauXe", "TrangThai"],
        ["KhoaHoc_GiaoVien"] = ["MaKH", "MaGV", "TrangThai", "IsKhoaHocGiaoVien", "NgayBD", "NgayKT", "MaLichLV"],
        ["KhoaHoc_XeTap"] = ["MaLichSD", "MaKH", "BienSoXe", "MaGV", "TenGV", "DiaDiem", "GhiChu", "TrangThai", "IsKhoaHocXeTap", "NgayBD", "NgayKT"]
    };

    private static readonly Dictionary<string, (string[] Types, short MinBytes)> ExpectedTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["KhoaHoc.MaKH"] = (TextTypes, 13),
        ["KhoaHoc.TenKH"] = (TextTypes, 1),
        ["KhoaHoc.NgayKG"] = (DateTypes, 0),
        ["KhoaHoc.NgayBG"] = (DateTypes, 0),
        ["GiaoVien.MaGV"] = (TextTypes, 8),
        ["GiaoVien.HoTenDem"] = (TextTypes, 1),
        ["GiaoVien.TenGV"] = (TextTypes, 1),
        ["GiaoVien.LoaiHinh_DaoTao"] = (TextTypes, 1),
        ["GiaoVien.TrangThai"] = (["bit"], 0),
        ["XeTap.BienSoXe"] = (TextTypes, 10),
        ["XeTap.NhanHieu"] = (TextTypes, 1),
        ["XeTap.LoaiXe"] = (TextTypes, 1),
        ["XeTap.MauXe"] = (TextTypes, 1),
        ["XeTap.TrangThai"] = (["bit"], 0),
        ["KhoaHoc_GiaoVien.MaKH"] = (TextTypes, 13),
        ["KhoaHoc_GiaoVien.MaGV"] = (TextTypes, 8),
        ["KhoaHoc_GiaoVien.TrangThai"] = (["bit"], 0),
        ["KhoaHoc_GiaoVien.IsKhoaHocGiaoVien"] = (["bit"], 0),
        ["KhoaHoc_GiaoVien.NgayBD"] = (DateTypes, 0),
        ["KhoaHoc_GiaoVien.NgayKT"] = (DateTypes, 0),
        ["KhoaHoc_GiaoVien.MaLichLV"] = (["int"], 0),
        ["KhoaHoc_XeTap.MaLichSD"] = (["int"], 0),
        ["KhoaHoc_XeTap.MaKH"] = (TextTypes, 13),
        ["KhoaHoc_XeTap.BienSoXe"] = (TextTypes, 10),
        ["KhoaHoc_XeTap.MaGV"] = (TextTypes, 8),
        ["KhoaHoc_XeTap.TenGV"] = (TextTypes, 1),
        ["KhoaHoc_XeTap.DiaDiem"] = (TextTypes, 1),
        ["KhoaHoc_XeTap.GhiChu"] = (TextTypes, 1),
        ["KhoaHoc_XeTap.TrangThai"] = (["bit"], 0),
        ["KhoaHoc_XeTap.IsKhoaHocXeTap"] = (["bit"], 0),
        ["KhoaHoc_XeTap.NgayBD"] = (DateTypes, 0),
        ["KhoaHoc_XeTap.NgayKT"] = (DateTypes, 0)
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

        var hasSubjectCols = columns.TryGetValue("KhoaHoc_GiaoVien", out var khgvCols) &&
                             khgvCols.Contains("TenMonHoc") && khgvCols.Contains("GhiChu");
        var hasNguoiLx = columns.TryGetValue("NguoiLX", out var nlxCols) && nlxCols.Contains("MaDK");
        var hasDmDvhc = columns.TryGetValue("DM_DVHC", out var dvhcCols) &&
                        dvhcCols.Contains("MaDvhc") && dvhcCols.Contains("MaDVQL") && dvhcCols.Contains("TenDvhc");

        capabilities = new DatabaseCapabilitiesWithIssues(capabilities, RequiredColumns.Keys.ToDictionary(
            name => name,
            name => columns.TryGetValue(name, out var actual) && RequiredColumns[name].All(actual.Contains) &&
                    ExpectedTypes.Where(t => t.Key.StartsWith(name + ".", StringComparison.OrdinalIgnoreCase)).All(t =>
                        columnDefinitions.TryGetValue(t.Key, out var column) && TypeMatches(column, t.Value)),
            StringComparer.OrdinalIgnoreCase), hasSubjectCols, hasNguoiLx, hasDmDvhc).Build();

        var relationships = await ReadForeignKeysAsync(connection, cancellationToken);
        var identities = await ReadIdentitiesAsync(connection, cancellationToken);
        var teacherIdentity = identities.Contains("KhoaHoc_GiaoVien.MaLichLV");
        var vehicleIdentity = identities.Contains("KhoaHoc_XeTap.MaLichSD");
        var procedures = await ReadProcedureParametersAsync(connection, cancellationToken);
        var definitions = await ReadProcedureDefinitionsAsync(connection, cancellationToken);

        var teacherValidation = HasParameters(procedures, "usp_CheckWarningLichLVGiaoVien",
            ("@MaKH", "text"), ("@MaGV", "text"), ("@NgayBD", "datetime"), ("@NgayKT", "datetime"), ("@MaLichLV", "int"));
        var vehicleValidation = HasParameters(procedures, "usp_CheckWarningLichLSDXeTap",
            ("@MaKH", "text"), ("@BienSoXe", "text"), ("@NgayBD", "datetime"), ("@NgayKT", "datetime"), ("@MaLichSD", "int"));

        var vehicleInsert = HasParameters(procedures, "LichSD_KhoaHoc_XeTap_Insert",
            ("@MaKH", "text"), ("@MaGV", "text"), ("@TenGV", "text"), ("@BienSoXe", "text"),
            ("@MaHV", "text"), ("@TenHV", "text"), ("@DiaDiem", "text"), ("@GhiChu", "text"),
            ("@TrangThai", "bit"), ("@NguoiTao", "text"), ("@NguoiSua", "text"), ("@NgayTao", "datetime"),
            ("@NgaySua", "datetime"), ("@NgayBD", "datetime"), ("@NgayKT", "datetime"), ("@IsKhoaHocXeTap", "bit"));
        var insertTransactionBehavior = HasExpectedNestedTransaction(definitions, "LichSD_KhoaHoc_XeTap_Insert");

        // Step 1 (Ảnh 1) — Membership assignment procedures
        var teacherMembershipInsert = HasParameters(procedures, "usp_KhoaHoc_GiaoVien_Insert",
            ("@MaKH", "text"), ("@MaGV", "text"), ("@TenGV", "text"), ("@BienSoXe", "text"),
            ("@LoaiGV", "text"), ("@SoHV", "int"), ("@NgayHL", "datetime"), ("@NgayHetHL", "datetime"),
            ("@GhiChu", "text"), ("@TrangThai", "bit"), ("@NguoiTao", "text"), ("@NguoiSua", "text"),
            ("@NgayTao", "datetime"), ("@NgaySua", "datetime"));
        var vehicleMembershipInsert = HasParameters(procedures, "usp_KhoaHoc_XeTap_Insert",
            ("@MaKH", "text"), ("@BienSoXe", "text"), ("@MaGV", "text"), ("@MaHV", "text"),
            ("@DiaDiem", "text"), ("@GhiChu", "text"), ("@TrangThai", "bit"),
            ("@NguoiTao", "text"), ("@NguoiSua", "text"), ("@NgayTao", "datetime"), ("@NgaySua", "datetime"));
        var membershipTxBehavior =
            HasSafeMembershipInsertBehavior(definitions, "usp_KhoaHoc_GiaoVien_Insert", "khoahoc_giaovien") &&
            HasSafeMembershipInsertBehavior(definitions, "usp_KhoaHoc_XeTap_Insert", "khoahoc_xetap");

        // Step 3 (Ảnh 3) — Teacher work schedule insert + subject catalog procedures
        var teacherWorkInsert = HasParameters(procedures, "usp_LichLV_KhoaHoc_GiaoVien_Insert",
            ("@MaKH", "text"), ("@MaGV", "text"), ("@TenGV", "text"), ("@BienSoXe", "text"),
            ("@LoaiGV", "text"), ("@SoHV", "int"), ("@NgayHL", "datetime"), ("@NgayHetHL", "datetime"),
            ("@GhiChu", "text"), ("@TrangThai", "bit"), ("@NguoiTao", "text"), ("@NguoiSua", "text"),
            ("@NgayTao", "datetime"), ("@NgaySua", "datetime"), ("@NgayBD", "datetime"), ("@NgayKT", "datetime"),
            ("@IsKhoaHocGiaoVien", "bit"), ("@MaMonHoc", "int"), ("@TenMonHoc", "text"));
        var teacherWorkTxBehavior = HasExpectedTeacherWorkNestedTransaction(definitions, "usp_LichLV_KhoaHoc_GiaoVien_Insert");
        var hasSubjectsProc = definitions.ContainsKey("usp_DM_MonHoc_SelectAll");

        // Student Training Results (Nhập điểm đào tạo)
        var studentResultUpdate = HasParameters(procedures, "usp_NguoiLX_KetQuaDaoTao_CSDT_CapNhat",
            ("@MaDK", "text"), ("@MaKH", "text"), ("@KQLyThuyet", "scalar"), ("@KQThucHanh", "scalar"),
            ("@TGBatDau", "scalar"), ("@TGKetThuc", "scalar"), ("@KetLuanCSDT", "scalar"),
            ("@DiemKQLyThuyet", "numeric"), ("@DiemKQThucHanh", "numeric"), ("@DiemKQMoPhong", "numeric"),
            ("@DiemKQHinh", "numeric"), ("@DiemKQTienLui", "numeric"), ("@TGThucHanhDuong", "numeric"),
            ("@TGThucHanhHinh", "numeric"), ("@TongQDThucHanh", "numeric"), ("@QDThucHanhHinh", "numeric"),
            ("@SoGiayCNTN", "text"), ("@NgayRaQDTN", "datetime"));
        var studentResultTxBehavior = HasSafeStudentResultUpdateBehavior(definitions, "usp_NguoiLX_KetQuaDaoTao_CSDT_CapNhat");

        // Student Profile Admission (Thu nhận hồ sơ học viên từ Excel)
        var studentAdmissionProc = HasRequiredParameters(procedures, "usp_QuangLA_PM4_ThuNhanHS_ThemMoiCapNhat",
            ("@p_out", "numeric"), ("@p_MaKH", "text"), ("@p_MaHangGPLX", "text"), ("@p_HangDaoTao", "text"),
            ("@p_MaDK", "text"), ("@p_SoHoSo", "text"), ("@p_HoVaTen", "text"), ("@p_HoVaTenIn", "text"),
            ("@p_NgaySinh", "scalar"), ("@p_GioiTinh", "text"), ("@p_MaQuocTich", "text"), ("@p_SoCMT", "text"),
            ("@p_NgayCap", "scalar"), ("@p_NoiCap", "scalar"), ("@p_MaDVHC_TT", "scalar"), ("@p_MaDVHC_CT", "scalar"));
        var studentAdmissionTxBehavior = HasSafeStudentAdmissionBehavior(definitions, "usp_QuangLA_PM4_ThuNhanHS_ThemMoiCapNhat");

        if (!teacherValidation) capabilities.Issues.Add("Stored procedure thiếu hoặc sai signature: dbo.usp_CheckWarningLichLVGiaoVien.");
        if (!vehicleValidation) capabilities.Issues.Add("Stored procedure thiếu hoặc sai signature: dbo.usp_CheckWarningLichLSDXeTap.");
        if (!vehicleInsert) capabilities.Issues.Add("Stored procedure thiếu hoặc sai signature: dbo.LichSD_KhoaHoc_XeTap_Insert.");
        if (!insertTransactionBehavior) capabilities.Issues.Add("Không xác nhận được behavior transaction của dbo.LichSD_KhoaHoc_XeTap_Insert từ sys.sql_modules; ghi lịch xe bị khóa.");
        if (!teacherMembershipInsert || !vehicleMembershipInsert) capabilities.Issues.Add("Thiếu hoặc khác chữ ký usp_KhoaHoc_GiaoVien_Insert / usp_KhoaHoc_XeTap_Insert; chức năng Gán GV/Xe vào khóa sẽ bị khóa.");
        else if (!membershipTxBehavior) capabilities.Issues.Add("Không đọc được định nghĩa usp_KhoaHoc_GiaoVien_Insert / usp_KhoaHoc_XeTap_Insert từ sys.sql_modules; chức năng Gán GV/Xe bị khóa.");
        if (!teacherWorkInsert) capabilities.Issues.Add("Thiếu hoặc khác chữ ký dbo.usp_LichLV_KhoaHoc_GiaoVien_Insert; chức năng Phân lịch Giáo viên bị khóa.");
        else if (!teacherWorkTxBehavior) capabilities.Issues.Add("Không xác nhận được transaction của dbo.usp_LichLV_KhoaHoc_GiaoVien_Insert từ sys.sql_modules; ghi lịch GV bị khóa.");
        if (!hasNguoiLx) capabilities.Issues.Add("Không tìm thấy bảng dbo.NguoiLX; chức năng Nhập điểm & Nhập hồ sơ sẽ bị khóa.");
        else if (!studentResultUpdate || !studentResultTxBehavior) capabilities.Issues.Add("Thiếu hoặc không đọc được định nghĩa dbo.usp_NguoiLX_KetQuaDaoTao_CSDT_CapNhat; ghi điểm đào tạo bị khóa.");
        if (!hasDmDvhc) capabilities.Issues.Add("Không tìm thấy bảng danh mục đơn vị hành chính dbo.DM_DVHC; chức năng Nhập hồ sơ học viên bị khóa.");
        else if (!studentAdmissionProc || !studentAdmissionTxBehavior) capabilities.Issues.Add("Thiếu hoặc không xác nhận được dbo.usp_QuangLA_PM4_ThuNhanHS_ThemMoiCapNhat; ghi hồ sơ học viên bị khóa.");
        if (!teacherIdentity) capabilities.Issues.Add("KhoaHoc_GiaoVien.MaLichLV không phải identity seed=1 increment=1.");
        if (!vehicleIdentity) capabilities.Issues.Add("KhoaHoc_XeTap.MaLichSD không phải identity seed=1 increment=1.");

        return new DiscoveryReport(connection.ServerVersion, connection.Database,
            new DatabaseCapabilitiesReport(
                capabilities,
                relationships,
                teacherIdentity,
                vehicleIdentity,
                teacherValidation,
                vehicleValidation,
                vehicleInsert,
                insertTransactionBehavior,
                teacherMembershipInsert,
                vehicleMembershipInsert,
                membershipTxBehavior,
                teacherWorkInsert,
                teacherWorkTxBehavior,
                hasSubjectsProc,
                studentResultUpdate,
                studentResultTxBehavior,
                studentAdmissionProc,
                studentAdmissionTxBehavior).Build());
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

    private static bool HasParameters(Dictionary<string, List<Parameter>> map, string procedure, params (string Name, string ExpectedKind)[] expected)
    {
        if (!map.TryGetValue(procedure, out var actual) || actual.Count != expected.Length) return false;
        return expected.All(e => actual.Any(a =>
            a.Name.Equals(e.Name, StringComparison.OrdinalIgnoreCase) &&
            ParameterTypeMatches(a.Type, e.ExpectedKind)));
    }

    private static bool HasRequiredParameters(Dictionary<string, List<Parameter>> map, string procedure, params (string Name, string ExpectedKind)[] required)
    {
        if (!map.TryGetValue(procedure, out var actual) || actual.Count < required.Length) return false;
        return required.All(e => actual.Any(a =>
            a.Name.Equals(e.Name, StringComparison.OrdinalIgnoreCase) &&
            ParameterTypeMatches(a.Type, e.ExpectedKind)));
    }

    private static bool ParameterTypeMatches(string actualSqlType, string expectedKind) =>
        expectedKind.Equals("text", StringComparison.OrdinalIgnoreCase)
            ? TextTypes.Contains(actualSqlType, StringComparer.OrdinalIgnoreCase)
            : expectedKind.Equals("datetime", StringComparison.OrdinalIgnoreCase)
                ? DateTypes.Contains(actualSqlType, StringComparer.OrdinalIgnoreCase)
                : expectedKind.Equals("numeric", StringComparison.OrdinalIgnoreCase)
                    ? NumericTypes.Contains(actualSqlType, StringComparer.OrdinalIgnoreCase)
                    : expectedKind.Equals("scalar", StringComparison.OrdinalIgnoreCase)
                        ? TextTypes.Contains(actualSqlType, StringComparer.OrdinalIgnoreCase) ||
                          NumericTypes.Contains(actualSqlType, StringComparer.OrdinalIgnoreCase) ||
                          DateTypes.Contains(actualSqlType, StringComparer.OrdinalIgnoreCase) ||
                          actualSqlType.Equals("bit", StringComparison.OrdinalIgnoreCase)
                        : actualSqlType.Equals(expectedKind, StringComparison.OrdinalIgnoreCase);

    private static bool TypeMatches(ColumnDefinition actual, (string[] Types, short MinBytes) expected) =>
        expected.Types.Contains(actual.Type, StringComparer.OrdinalIgnoreCase) && (actual.MaxLength < 0 || actual.MaxLength >= expected.MinBytes);

    private static string NormalizeSqlDefinition(string definition)
    {
        var withoutBlockComments = Regex.Replace(definition, @"/\*.*?\*/", " ", RegexOptions.Singleline | RegexOptions.CultureInvariant);
        var withoutLineComments = Regex.Replace(withoutBlockComments, @"--[^\r\n]*", " ", RegexOptions.CultureInvariant);
        return Regex.Replace(withoutLineComments, @"\s+", " ", RegexOptions.CultureInvariant)
            .Replace("[", string.Empty)
            .Replace("]", string.Empty)
            .ToLowerInvariant();
    }

    public static bool HasExpectedNestedTransaction(Dictionary<string, string?> definitions, string procedure)
    {
        if (!definitions.TryGetValue(procedure, out var definition) || string.IsNullOrWhiteSpace(definition)) return false;
        var normalized = NormalizeSqlDefinition(definition);
        return Regex.IsMatch(normalized, @"\bbegin\s+tran(saction)?\b", RegexOptions.CultureInvariant) &&
               Regex.IsMatch(normalized, @"\bcommit\s+tran(saction)?\b", RegexOptions.CultureInvariant) &&
               Regex.IsMatch(normalized, @"\brollback\s+tran(saction)?\b", RegexOptions.CultureInvariant) &&
               Regex.IsMatch(normalized, @"\binsert\s+into\s+(dbo\.)?khoahoc_xetap\b", RegexOptions.CultureInvariant) &&
               Regex.IsMatch(normalized, @"\bvalues\s*\([^)]*,\s*0\s*\)", RegexOptions.CultureInvariant);
    }

    public static bool HasExpectedTeacherWorkNestedTransaction(Dictionary<string, string?> definitions, string procedure)
    {
        if (!definitions.TryGetValue(procedure, out var definition) || string.IsNullOrWhiteSpace(definition)) return false;
        var normalized = NormalizeSqlDefinition(definition);
        return Regex.IsMatch(normalized, @"\bbegin\s+tran(saction)?\b", RegexOptions.CultureInvariant) &&
               Regex.IsMatch(normalized, @"\bcommit\s+tran(saction)?\b", RegexOptions.CultureInvariant) &&
               Regex.IsMatch(normalized, @"\brollback\s+tran(saction)?\b", RegexOptions.CultureInvariant) &&
               Regex.IsMatch(normalized, @"\binsert\s+into\s+(dbo\.)?khoahoc_giaovien\b", RegexOptions.CultureInvariant) &&
               Regex.IsMatch(normalized, @"\bvalues\s*\([^)]*,\s*0\s*,", RegexOptions.CultureInvariant);
    }

    public static bool HasSafeMembershipInsertBehavior(Dictionary<string, string?> definitions, string procedure, string expectedTableLower)
    {
        if (!definitions.TryGetValue(procedure, out var definition) || string.IsNullOrWhiteSpace(definition)) return false;
        var normalized = NormalizeSqlDefinition(definition);
        if (!Regex.IsMatch(normalized, $@"\binsert\s+into\s+(dbo\.)?{Regex.Escape(expectedTableLower)}\b", RegexOptions.CultureInvariant))
            return false;
        var hasBegin = Regex.IsMatch(normalized, @"\bbegin\s+tran(saction)?\b", RegexOptions.CultureInvariant);
        if (!hasBegin) return true;
        return Regex.IsMatch(normalized, @"\bcommit\s+tran(saction)?\b", RegexOptions.CultureInvariant) &&
               Regex.IsMatch(normalized, @"\brollback\s+tran(saction)?\b", RegexOptions.CultureInvariant);
    }

    public static bool HasSafeStudentResultUpdateBehavior(Dictionary<string, string?> definitions, string procedure)
    {
        if (!definitions.TryGetValue(procedure, out var definition) || string.IsNullOrWhiteSpace(definition)) return false;
        var normalized = NormalizeSqlDefinition(definition);
        if (!Regex.IsMatch(normalized, @"\b(update|insert)\b[\s\S]*\bnguoilx", RegexOptions.CultureInvariant))
            return false;
        if (Regex.IsMatch(normalized, @"\b(drop|alter|truncate)\s+table\b", RegexOptions.CultureInvariant))
            return false;
        var hasBegin = Regex.IsMatch(normalized, @"\bbegin\s+tran(saction)?\b", RegexOptions.CultureInvariant);
        if (!hasBegin) return true;
        return Regex.IsMatch(normalized, @"\bcommit\s+tran(saction)?\b", RegexOptions.CultureInvariant) &&
               Regex.IsMatch(normalized, @"\brollback\s+tran(saction)?\b", RegexOptions.CultureInvariant);
    }

    public static bool HasSafeStudentAdmissionBehavior(Dictionary<string, string?> definitions, string procedure)
    {
        if (!definitions.TryGetValue(procedure, out var definition) || string.IsNullOrWhiteSpace(definition)) return false;
        var normalized = NormalizeSqlDefinition(definition);
        if (!Regex.IsMatch(normalized, @"\b(insert|update|exec)\b[\s\S]*\bnguoilx", RegexOptions.CultureInvariant))
            return false;
        if (Regex.IsMatch(normalized, @"\b(drop|alter|truncate)\s+table\b", RegexOptions.CultureInvariant))
            return false;
        var hasBegin = Regex.IsMatch(normalized, @"\bbegin\s+tran(saction)?\b", RegexOptions.CultureInvariant);
        if (!hasBegin) return true;
        return Regex.IsMatch(normalized, @"\bcommit\s+tran(saction)?\b", RegexOptions.CultureInvariant) &&
               Regex.IsMatch(normalized, @"\brollback\s+tran(saction)?\b", RegexOptions.CultureInvariant);
    }

    private sealed class DatabaseCapabilitiesWithIssues(DatabaseCapabilities source, Dictionary<string, bool> found, bool hasSubjectCols, bool hasNguoiLx, bool hasDmDvhc)
    {
        public DatabaseCapabilities Build() => new DatabaseCapabilities
        {
            HasKhoaHoc = found["KhoaHoc"],
            HasGiaoVien = found["GiaoVien"],
            HasXeTap = found["XeTap"],
            HasKhoaHocGiaoVien = found["KhoaHoc_GiaoVien"],
            HasKhoaHocXeTap = found["KhoaHoc_XeTap"],
            HasKhoaHocGiaoVienSubjectColumns = hasSubjectCols,
            HasNguoiLX = hasNguoiLx,
            HasDmDvhc = hasDmDvhc
        }.CopyIssues(source.Issues);
    }
}

internal sealed class DatabaseCapabilitiesReport(
    DatabaseCapabilities source,
    HashSet<string> foreignKeys,
    bool teacherIdentity,
    bool vehicleIdentity,
    bool teacherValidation,
    bool vehicleValidation,
    bool vehicleInsert,
    bool insertTransactionBehavior,
    bool teacherMembershipInsert,
    bool vehicleMembershipInsert,
    bool membershipTxBehavior,
    bool teacherWorkInsert,
    bool teacherWorkTxBehavior,
    bool hasSubjectsProc,
    bool studentResultUpdate,
    bool studentResultTxBehavior,
    bool studentAdmissionProc,
    bool studentAdmissionTxBehavior)
{
    public DatabaseCapabilities Build()
    {
        var teacherFk = foreignKeys.Contains("dbo.KhoaHoc_GiaoVien.MaKH>dbo.KhoaHoc.MaKH") &&
                        foreignKeys.Contains("dbo.KhoaHoc_GiaoVien.MaGV>dbo.GiaoVien.MaGV");
        var vehicleFk = foreignKeys.Contains("dbo.KhoaHoc_XeTap.MaKH>dbo.KhoaHoc.MaKH") &&
                        foreignKeys.Contains("dbo.KhoaHoc_XeTap.BienSoXe>dbo.XeTap.BienSoXe");
        var result = new DatabaseCapabilities
        {
            HasKhoaHoc = source.HasKhoaHoc,
            HasGiaoVien = source.HasGiaoVien,
            HasXeTap = source.HasXeTap,
            HasKhoaHocGiaoVien = source.HasKhoaHocGiaoVien,
            HasKhoaHocXeTap = source.HasKhoaHocXeTap,
            HasKhoaHocGiaoVienSubjectColumns = source.HasKhoaHocGiaoVienSubjectColumns,
            HasNguoiLX = source.HasNguoiLX,
            HasDmDvhc = source.HasDmDvhc,
            HasTeacherMembershipForeignKeys = teacherFk,
            HasVehicleMembershipForeignKeys = vehicleFk,
            HasTeacherScheduleIdentity = teacherIdentity,
            HasVehicleScheduleIdentity = vehicleIdentity,
            HasTeacherScheduleValidation = teacherValidation,
            HasVehicleScheduleValidation = vehicleValidation,
            HasVehicleScheduleInsert = vehicleInsert,
            HasVerifiedInsertTransactionBehavior = insertTransactionBehavior,
            HasTeacherMembershipInsert = teacherMembershipInsert,
            HasVehicleMembershipInsert = vehicleMembershipInsert,
            HasVerifiedMembershipInsertBehavior = membershipTxBehavior,
            HasTeacherWorkScheduleInsert = teacherWorkInsert,
            HasVerifiedTeacherWorkTransactionBehavior = teacherWorkTxBehavior,
            HasSubjectsProcedure = hasSubjectsProc,
            HasStudentResultUpdateProc = studentResultUpdate,
            HasVerifiedStudentResultTxBehavior = studentResultTxBehavior,
            HasStudentAdmissionProc = studentAdmissionProc,
            HasVerifiedStudentAdmissionTxBehavior = studentAdmissionTxBehavior
        };
        result.Issues.AddRange(source.Issues);
        if (!teacherFk) result.Issues.Add("Lưu ý: Không thấy đủ ràng buộc khóa ngoại vật lý trên KhoaHoc_GiaoVien (ứng dụng tự kiểm tra qua truy vấn).");
        if (!vehicleFk) result.Issues.Add("Lưu ý: Không thấy đủ ràng buộc khóa ngoại vật lý trên KhoaHoc_XeTap (ứng dụng tự kiểm tra qua truy vấn).");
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
