using System.Data;
using System.Collections.Concurrent;
using Microsoft.Data.SqlClient;
using PhanLich.Models;

namespace PhanLich.Database;

public sealed class GplxScheduleRepository : IScheduleRepository
{
    private const int QueryChunkSize = 700;

    public async Task<ValidationSnapshot> LoadValidationSnapshotAsync(SqlConnectionSettings settings, IReadOnlyList<ScheduleImportRow> rows, CancellationToken cancellationToken = default)
    {
        var snapshot = new ValidationSnapshot();
        var courseIds = Distinct(rows.Select(r => r.MaKH));
        var teacherIds = Distinct(rows.Select(r => r.MaGV));
        var plates = Distinct(rows.Select(r => r.BienSoXe));
        await using var connection = SqlConnectionFactory.Create(settings);
        await connection.OpenAsync(cancellationToken);

        await ForEachChunk(courseIds, async chunk =>
        {
            var sql = $"SELECT MaKH, TenKH, NgayKG, NgayBG FROM dbo.KhoaHoc WHERE MaKH IN ({ParameterList(chunk.Count, "c")});";
            await using var command = new SqlCommand(sql, connection);
            AddValues(command, chunk, "c", SqlDbType.VarChar, 13);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
                snapshot.Courses[reader.GetString(0)] = new Course(reader.GetString(0), reader.IsDBNull(1) ? string.Empty : reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetDateTime(2), reader.IsDBNull(3) ? null : reader.GetDateTime(3));
        });

        await ForEachChunk(teacherIds, async chunk =>
        {
            const string sqlPrefix = "SELECT MaGV, HoTenDem, TenGV, LoaiHinh_DaoTao, TrangThai FROM dbo.GiaoVien WHERE MaGV IN (";
            var sql = sqlPrefix + ParameterList(chunk.Count, "t") + ");";
            await using var command = new SqlCommand(sql, connection);
            AddValues(command, chunk, "t", SqlDbType.VarChar, 8);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                var display = string.Join(" ", new[] { reader.IsDBNull(1) ? "" : reader.GetString(1), reader.IsDBNull(2) ? "" : reader.GetString(2) }.Where(s => !string.IsNullOrWhiteSpace(s)));
                snapshot.Teachers[reader.GetString(0)] = new Teacher(reader.GetString(0), display, reader.IsDBNull(3) ? null : reader.GetString(3), !reader.IsDBNull(4) && reader.GetBoolean(4));
            }
        });

        await ForEachChunk(plates, async chunk =>
        {
            var sql = "SELECT BienSoXe, NhanHieu, LoaiXe, HangXe, MauXe, TrangThai FROM dbo.XeTap WHERE BienSoXe IN (" + ParameterList(chunk.Count, "x") + ");";
            await using var command = new SqlCommand(sql, connection);
            AddValues(command, chunk, "x", SqlDbType.VarChar, 10);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
                snapshot.Vehicles[reader.GetString(0)] = new TrainingVehicle(reader.GetString(0), ReadString(reader, 1), ReadString(reader, 2), ReadString(reader, 3), ReadString(reader, 4), !reader.IsDBNull(5) && reader.GetBoolean(5));
        });

        foreach (var chunk in rows.Chunk(350))
        {
            var teacherSql = "SELECT MaKH, MaGV FROM dbo.KhoaHoc_GiaoVien WHERE TrangThai=1 AND IsKhoaHocGiaoVien=1 AND (" + PairPredicate(chunk, "MaGV", "g") + ");";
            await using (var command = new SqlCommand(teacherSql, connection))
            {
                AddPairParameters(command, chunk, "g");
                await using var reader = await command.ExecuteReaderAsync(cancellationToken);
                while (await reader.ReadAsync(cancellationToken)) snapshot.TeacherMemberships.Add((reader.GetString(0), reader.GetString(1)));
            }
            var vehicleSql = "SELECT MaKH, BienSoXe FROM dbo.KhoaHoc_XeTap WHERE TrangThai=1 AND IsKhoaHocXeTap=1 AND (" + PairPredicate(chunk, "BienSoXe", "v") + ");";
            await using (var command = new SqlCommand(vehicleSql, connection))
            {
                AddPairParameters(command, chunk, "v");
                await using var reader = await command.ExecuteReaderAsync(cancellationToken);
                while (await reader.ReadAsync(cancellationToken)) snapshot.VehicleMemberships.Add((reader.GetString(0), reader.GetString(1)));
            }
        }

        await LoadSchedulesAsync(connection, teacherIds, "dbo.KhoaHoc_GiaoVien", "MaGV", snapshot.TeacherSchedules, cancellationToken);
        await LoadSchedulesAsync(connection, plates, "dbo.KhoaHoc_XeTap", "BienSoXe", snapshot.VehicleSchedules, cancellationToken);
        return snapshot;
    }

    public async Task<IReadOnlyList<ScheduledVehicleRow>> LoadCourseSchedulesAsync(SqlConnectionSettings settings, string courseId, CancellationToken cancellationToken = default)
    {
        const string sql = "SELECT MaLichSD, MaGV, TenGV, BienSoXe, NgayBD, NgayKT, DiaDiem, GhiChu, TrangThai FROM dbo.KhoaHoc_XeTap WHERE MaKH=@MaKH AND IsKhoaHocXeTap=0 ORDER BY NgayBD ASC;";
        var schedules = new List<ScheduledVehicleRow>();
        await using var connection = SqlConnectionFactory.Create(settings);
        await connection.OpenAsync(cancellationToken);
        await using var command = new SqlCommand(sql, connection);
        command.Parameters.Add("@MaKH", SqlDbType.VarChar, 13).Value = courseId;
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
            while (await reader.ReadAsync(cancellationToken)) schedules.Add(new ScheduledVehicleRow(reader.GetInt32(0), ReadString(reader, 1), ReadString(reader, 2), reader.GetString(3), reader.IsDBNull(4) ? null : reader.GetDateTime(4), reader.IsDBNull(5) ? null : reader.GetDateTime(5), ReadString(reader, 6), ReadString(reader, 7), reader.GetBoolean(8)));
        return schedules;
    }

    public async Task<int> WriteBatchAsync(SqlConnectionSettings settings, IReadOnlyList<ScheduleImportRow> rows, string actor, CancellationToken cancellationToken = default)
    {
        if (rows.Count == 0) return 0;
        if (actor.Length > 30) throw new InvalidOperationException("Tên người dùng Windows vượt giới hạn 30 ký tự mà stored procedure hỗ trợ.");
        await using var connection = SqlConnectionFactory.Create(settings);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var commitStarted = false;
        try
        {
            foreach (var row in rows)
            {
                await EnsureCurrentAssignmentsAsync(connection, transaction, row, cancellationToken);
                await EnsureNoLiveConflictAsync(connection, transaction, row, cancellationToken);
                await InsertScheduleAsync(connection, transaction, row, actor, cancellationToken);
            }
            commitStarted = true;
            await transaction.CommitAsync(cancellationToken);
            return rows.Count;
        }
        catch (Exception writeException)
        {
            try { await transaction.RollbackAsync(CancellationToken.None); }
            catch (Exception rollbackException)
            {
                throw new ScheduleWriteException("Không xác nhận được kết quả batch từ SQL Server. Không tự động thử lại; hãy kiểm tra database trước.", new AggregateException(writeException, rollbackException), true);
            }
            if (commitStarted)
                throw new ScheduleWriteException("SQL Server không xác nhận kết quả commit. Trạng thái ghi có thể chưa xác định; hãy kiểm tra database trước khi thử lại.", writeException, true);
            throw new ScheduleWriteException("Ghi batch thất bại và transaction đã rollback.", writeException, false);
        }
    }

    private static async Task EnsureCurrentAssignmentsAsync(SqlConnection connection, SqlTransaction transaction, ScheduleImportRow row, CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT LTRIM(RTRIM(gv.HoTenDem + N' ' + gv.TenGV))
            FROM dbo.KhoaHoc kh
            JOIN dbo.KhoaHoc_GiaoVien kg ON kg.MaKH=kh.MaKH AND kg.MaGV=@MaGV AND kg.TrangThai=1 AND kg.IsKhoaHocGiaoVien=1
            JOIN dbo.GiaoVien gv ON gv.MaGV=kg.MaGV AND gv.TrangThai=1
            JOIN dbo.KhoaHoc_XeTap kx ON kx.MaKH=kh.MaKH AND kx.BienSoXe=@BienSoXe AND kx.TrangThai=1 AND kx.IsKhoaHocXeTap=1
            JOIN dbo.XeTap xe ON xe.BienSoXe=kx.BienSoXe AND xe.TrangThai=1
            WHERE kh.MaKH=@MaKH AND kh.NgayKG <= @NgayBD AND kh.NgayBG >= @NgayKT;
            """;
        await using var command = new SqlCommand(sql, connection, transaction);
        command.Parameters.Add("@MaKH", SqlDbType.VarChar, 13).Value = row.MaKH;
        command.Parameters.Add("@MaGV", SqlDbType.VarChar, 8).Value = row.MaGV;
        command.Parameters.Add("@BienSoXe", SqlDbType.VarChar, 10).Value = row.BienSoXe;
        command.Parameters.Add("@NgayBD", SqlDbType.DateTime).Value = row.NgayBD!.Value;
        command.Parameters.Add("@NgayKT", SqlDbType.DateTime).Value = row.NgayKT!.Value;
        var name = await command.ExecuteScalarAsync(cancellationToken);
        if (name is not string teacherName || string.IsNullOrWhiteSpace(teacherName))
            throw new InvalidOperationException($"Dữ liệu khóa học, giáo viên hoặc xe ở dòng Excel {row.RowNumber} đã thay đổi kể từ lúc kiểm tra.");
        row.TenGV = teacherName;
    }

    private static async Task EnsureNoLiveConflictAsync(SqlConnection connection, SqlTransaction transaction, ScheduleImportRow row, CancellationToken cancellationToken)
    {
        var teacherWarning = await RunWarningProcedureAsync(connection, transaction, "dbo.usp_CheckWarningLichLVGiaoVien", row, "@MaGV", row.MaGV, "@MaLichLV", 0, cancellationToken);
        if (teacherWarning is not null) throw new InvalidOperationException("Dữ liệu giáo viên đã thay đổi kể từ lúc kiểm tra: " + teacherWarning);
        var vehicleWarning = await RunWarningProcedureAsync(connection, transaction, "dbo.usp_CheckWarningLichLSDXeTap", row, "@BienSoXe", row.BienSoXe, "@MaLichSD", 0, cancellationToken);
        if (vehicleWarning is not null) throw new InvalidOperationException("Dữ liệu xe đã thay đổi kể từ lúc kiểm tra: " + vehicleWarning);
    }

    private static async Task<string?> RunWarningProcedureAsync(SqlConnection connection, SqlTransaction transaction, string procedure, ScheduleImportRow row, string resourceParameter, string resourceValue, string identityParameter, int identityValue, CancellationToken cancellationToken)
    {
        await using var command = new SqlCommand(procedure, connection, transaction) { CommandType = CommandType.StoredProcedure, CommandTimeout = 60 };
        command.Parameters.Add("@MaKH", SqlDbType.VarChar, 25).Value = row.MaKH;
        command.Parameters.Add(resourceParameter, SqlDbType.VarChar, resourceParameter == "@MaGV" ? 8 : 25).Value = resourceValue;
        command.Parameters.Add("@NgayBD", SqlDbType.DateTime).Value = row.NgayBD!.Value;
        command.Parameters.Add("@NgayKT", SqlDbType.DateTime).Value = row.NgayKT!.Value;
        command.Parameters.Add(identityParameter, SqlDbType.Int).Value = identityValue;
        var outputs = new ConcurrentQueue<string>();
        SqlInfoMessageEventHandler infoHandler = (_, e) => outputs.Enqueue(e.Message);
        connection.InfoMessage += infoHandler;
        try
        {
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            do
            {
                while (await reader.ReadAsync(cancellationToken))
                    for (var i = 0; i < reader.FieldCount; i++)
                        if (!reader.IsDBNull(i) && reader.GetValue(i) is string value && !string.IsNullOrWhiteSpace(value)) outputs.Enqueue(value.Trim());
            } while (await reader.NextResultAsync(cancellationToken));
        }
        finally { connection.InfoMessage -= infoHandler; }
        var warning = outputs.FirstOrDefault(value => !value.Equals("OK", StringComparison.OrdinalIgnoreCase) && !value.Equals("VALID", StringComparison.OrdinalIgnoreCase));
        return warning;
    }

    private static async Task InsertScheduleAsync(SqlConnection connection, SqlTransaction transaction, ScheduleImportRow row, string actor, CancellationToken cancellationToken)
    {
        await using var command = new SqlCommand("dbo.LichSD_KhoaHoc_XeTap_Insert", connection, transaction)
        {
            CommandType = CommandType.StoredProcedure,
            CommandTimeout = 60
        };
        command.Parameters.Add("@MaKH", SqlDbType.VarChar, 13).Value = row.MaKH;
        command.Parameters.Add("@MaGV", SqlDbType.VarChar, 8).Value = row.MaGV;
        command.Parameters.Add("@TenGV", SqlDbType.NVarChar, 50).Value = row.TenGV;
        command.Parameters.Add("@BienSoXe", SqlDbType.VarChar, 10).Value = row.BienSoXe;
        command.Parameters.Add("@MaHV", SqlDbType.VarChar, 25).Value = DBNull.Value;
        command.Parameters.Add("@TenHV", SqlDbType.VarChar, 50).Value = DBNull.Value;
        command.Parameters.Add("@DiaDiem", SqlDbType.NVarChar, 250).Value = (object?)row.DiaDiem ?? DBNull.Value;
        command.Parameters.Add("@GhiChu", SqlDbType.NVarChar, 255).Value = string.IsNullOrWhiteSpace(row.GhiChu) ? DBNull.Value : row.GhiChu;
        command.Parameters.Add("@TrangThai", SqlDbType.Bit).Value = true;
        command.Parameters.Add("@NguoiTao", SqlDbType.NVarChar, 30).Value = actor;
        command.Parameters.Add("@NguoiSua", SqlDbType.NVarChar, 30).Value = actor;
        var now = DateTime.Now;
        command.Parameters.Add("@NgayTao", SqlDbType.DateTime).Value = now;
        command.Parameters.Add("@NgaySua", SqlDbType.DateTime).Value = now;
        command.Parameters.Add("@NgayBD", SqlDbType.DateTime).Value = row.NgayBD!.Value;
        command.Parameters.Add("@NgayKT", SqlDbType.DateTime).Value = row.NgayKT!.Value;
        command.Parameters.Add("@IsKhoaHocXeTap", SqlDbType.Bit).Value = false;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task LoadSchedulesAsync(SqlConnection connection, IReadOnlyList<string> keys, string table, string keyColumn, List<ExistingSchedule> destination, CancellationToken cancellationToken)
    {
        foreach (var chunk in keys.Chunk(QueryChunkSize))
        {
            var sql = $"SELECT {keyColumn}, NgayBD, NgayKT, MaKH FROM {table} WHERE {keyColumn} IN ({ParameterList(chunk.Length, "s")}) AND Is{(table.EndsWith("GiaoVien", StringComparison.Ordinal) ? "KhoaHocGiaoVien" : "KhoaHocXeTap")} = 0 AND TrangThai=1 AND NgayBD IS NOT NULL AND NgayKT IS NOT NULL;";
            await using var command = new SqlCommand(sql, connection);
            AddValues(command, chunk, "s", SqlDbType.VarChar, table.EndsWith("GiaoVien", StringComparison.Ordinal) ? 8 : 10);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken)) destination.Add(new ExistingSchedule(reader.GetString(0), reader.GetDateTime(1), reader.GetDateTime(2), reader.GetString(3)));
        }
    }

    private static string PairPredicate(IReadOnlyList<ScheduleImportRow> rows, string resourceColumn, string prefix) =>
        string.Join(" OR ", rows.Select((_, i) => $"(MaKH=@{prefix}c{i} AND {resourceColumn}=@{prefix}r{i})"));

    private static void AddPairParameters(SqlCommand command, IReadOnlyList<ScheduleImportRow> rows, string prefix)
    {
        for (var i = 0; i < rows.Count; i++)
        {
            command.Parameters.Add($"@{prefix}c{i}", SqlDbType.VarChar, 13).Value = rows[i].MaKH;
            command.Parameters.Add($"@{prefix}r{i}", SqlDbType.VarChar, prefix == "g" ? 8 : 10).Value = prefix == "g" ? rows[i].MaGV : rows[i].BienSoXe;
        }
    }

    private static string ParameterList(int count, string prefix) => string.Join(",", Enumerable.Range(0, count).Select(i => $"@{prefix}{i}"));
    private static void AddValues(SqlCommand command, IReadOnlyList<string> values, string prefix, SqlDbType type, int size)
    {
        for (var i = 0; i < values.Count; i++) command.Parameters.Add($"@{prefix}{i}", type, size).Value = values[i];
    }
    private static List<string> Distinct(IEnumerable<string> values) => values.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    private static string? ReadString(SqlDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);

    private static async Task ForEachChunk(IReadOnlyList<string> values, Func<IReadOnlyList<string>, Task> action)
    {
        foreach (var chunk in values.Chunk(QueryChunkSize)) await action(chunk);
    }
}
