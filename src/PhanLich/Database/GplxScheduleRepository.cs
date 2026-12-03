using System.Collections.Concurrent;
using System.Data;
using System.Globalization;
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

        await PopulateCoursesAsync(connection, courseIds, snapshot, cancellationToken);
        await PopulateTeachersAsync(connection, teacherIds, snapshot, cancellationToken);
        await PopulateVehiclesAsync(connection, plates, snapshot, cancellationToken);

        foreach (var chunk in rows.Chunk(350))
        {
            var teacherSql = "SELECT MaKH, MaGV FROM dbo.KhoaHoc_GiaoVien WHERE TrangThai=1 AND IsKhoaHocGiaoVien=1 AND (" + PairPredicate(chunk, r => r.MaKH, r => r.MaGV, "MaGV", "g") + ");";
            await using (var command = new SqlCommand(teacherSql, connection))
            {
                AddPairParameters(command, chunk, r => r.MaKH, r => r.MaGV, 8, "g");
                await using var reader = await command.ExecuteReaderAsync(cancellationToken);
                while (await reader.ReadAsync(cancellationToken)) snapshot.TeacherMemberships.Add((reader.GetString(0), reader.GetString(1)));
            }

            var vehicleSql = "SELECT MaKH, BienSoXe FROM dbo.KhoaHoc_XeTap WHERE TrangThai=1 AND IsKhoaHocXeTap=1 AND (" + PairPredicate(chunk, r => r.MaKH, r => r.BienSoXe, "BienSoXe", "v") + ");";
            await using (var command = new SqlCommand(vehicleSql, connection))
            {
                AddPairParameters(command, chunk, r => r.MaKH, r => r.BienSoXe, 10, "v");
                await using var reader = await command.ExecuteReaderAsync(cancellationToken);
                while (await reader.ReadAsync(cancellationToken)) snapshot.VehicleMemberships.Add((reader.GetString(0), reader.GetString(1)));
            }
        }

        await LoadVehicleSchedulesByKeyAsync(connection, teacherIds, "MaGV", "BienSoXe", 8, snapshot.TeacherSchedules, cancellationToken);
        await LoadVehicleSchedulesByKeyAsync(connection, plates, "BienSoXe", "MaGV", 10, snapshot.VehicleSchedules, cancellationToken);
        return snapshot;
    }

    public async Task<ValidationSnapshot> LoadTeacherWorkValidationSnapshotAsync(SqlConnectionSettings settings, IReadOnlyList<TeacherWorkImportRow> rows, CancellationToken cancellationToken = default)
    {
        var snapshot = new ValidationSnapshot();
        var courseIds = Distinct(rows.Select(r => r.MaKH));
        var teacherIds = Distinct(rows.Select(r => r.MaGV));
        await using var connection = SqlConnectionFactory.Create(settings);
        await connection.OpenAsync(cancellationToken);

        await PopulateCoursesAsync(connection, courseIds, snapshot, cancellationToken);
        await PopulateTeachersAsync(connection, teacherIds, snapshot, cancellationToken);

        foreach (var chunk in rows.Chunk(350))
        {
            var teacherSql = "SELECT MaKH, MaGV FROM dbo.KhoaHoc_GiaoVien WHERE TrangThai=1 AND IsKhoaHocGiaoVien=1 AND (" + PairPredicate(chunk, r => r.MaKH, r => r.MaGV, "MaGV", "g") + ");";
            await using var command = new SqlCommand(teacherSql, connection);
            AddPairParameters(command, chunk, r => r.MaKH, r => r.MaGV, 8, "g");
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken)) snapshot.TeacherMemberships.Add((reader.GetString(0), reader.GetString(1)));
        }

        // Teacher Work Schedules (Ảnh 3) ONLY check overlaps inside dbo.KhoaHoc_GiaoVien (IsKhoaHocGiaoVien=0), NEVER KhoaHoc_XeTap!
        if (teacherIds.Count > 0)
        {
            foreach (var chunk in teacherIds.Chunk(QueryChunkSize))
            {
                var sql = $"SELECT MaGV, NgayBD, NgayKT, MaKH FROM dbo.KhoaHoc_GiaoVien WHERE MaGV IN ({ParameterList(chunk.Length, "t")}) AND IsKhoaHocGiaoVien = 0 AND TrangThai = 1 AND NgayBD IS NOT NULL AND NgayKT IS NOT NULL;";
                await using var command = new SqlCommand(sql, connection);
                AddValues(command, chunk, "t", SqlDbType.VarChar, 8);
                await using var reader = await command.ExecuteReaderAsync(cancellationToken);
                while (await reader.ReadAsync(cancellationToken))
                {
                    if (reader.IsDBNull(0)) continue;
                    snapshot.TeacherSchedules.Add(new ExistingSchedule(
                        reader.GetString(0),
                        reader.GetDateTime(1),
                        reader.GetDateTime(2),
                        ReadString(reader, 3)));
                }
            }
        }
        return snapshot;
    }

    public async Task<IReadOnlyList<ScheduledVehicleRow>> LoadCourseSchedulesAsync(SqlConnectionSettings settings, string courseId, CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT kx.MaLichSD, kx.MaGV,
                   COALESCE(NULLIF(LTRIM(RTRIM(gv.HoTenDem + N' ' + gv.TenGV)), N''), kx.TenGV),
                   kx.BienSoXe, kx.NgayBD, kx.NgayKT, kx.DiaDiem, kx.GhiChu, kx.TrangThai
            FROM dbo.KhoaHoc_XeTap kx
            LEFT JOIN dbo.GiaoVien gv ON gv.MaGV = kx.MaGV
            WHERE kx.MaKH=@MaKH AND kx.IsKhoaHocXeTap=0
            ORDER BY kx.NgayBD ASC;
            """;
        var schedules = new List<ScheduledVehicleRow>();
        await using var connection = SqlConnectionFactory.Create(settings);
        await connection.OpenAsync(cancellationToken);
        await using var command = new SqlCommand(sql, connection);
        command.Parameters.Add("@MaKH", SqlDbType.VarChar, 13).Value = courseId;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            schedules.Add(new ScheduledVehicleRow(
                reader.GetInt32(0),
                ReadString(reader, 1),
                ReadString(reader, 2),
                reader.GetString(3),
                reader.IsDBNull(4) ? null : reader.GetDateTime(4),
                reader.IsDBNull(5) ? null : reader.GetDateTime(5),
                ReadString(reader, 6),
                ReadString(reader, 7),
                reader.GetBoolean(8)));
        }
        return schedules;
    }

    public async Task<IReadOnlyList<TeacherWorkScheduleRow>> LoadCourseTeacherWorkSchedulesAsync(
        SqlConnectionSettings settings,
        string courseId,
        bool includeSubjectCols = false,
        CancellationToken cancellationToken = default)
    {
        var sql = includeSubjectCols
            ? """
              SELECT kg.MaLichLV, kg.MaKH, ISNULL(kh.TenKH, N''), kg.MaGV,
                     COALESCE(NULLIF(LTRIM(RTRIM(gv.HoTenDem + N' ' + gv.TenGV)), N''), N''),
                     kg.NgayBD, kg.NgayKT, kg.TrangThai, kg.TenMonHoc, kg.GhiChu
              FROM dbo.KhoaHoc_GiaoVien kg
              LEFT JOIN dbo.KhoaHoc kh ON kh.MaKH = kg.MaKH
              LEFT JOIN dbo.GiaoVien gv ON gv.MaGV = kg.MaGV
              WHERE kg.MaKH = @MaKH AND kg.IsKhoaHocGiaoVien = 0 AND kg.NgayBD IS NOT NULL AND kg.NgayKT IS NOT NULL
              ORDER BY kg.NgayBD ASC;
              """
            : """
              SELECT kg.MaLichLV, kg.MaKH, ISNULL(kh.TenKH, N''), kg.MaGV,
                     COALESCE(NULLIF(LTRIM(RTRIM(gv.HoTenDem + N' ' + gv.TenGV)), N''), N''),
                     kg.NgayBD, kg.NgayKT, kg.TrangThai
              FROM dbo.KhoaHoc_GiaoVien kg
              LEFT JOIN dbo.KhoaHoc kh ON kh.MaKH = kg.MaKH
              LEFT JOIN dbo.GiaoVien gv ON gv.MaGV = kg.MaGV
              WHERE kg.MaKH = @MaKH AND kg.IsKhoaHocGiaoVien = 0 AND kg.NgayBD IS NOT NULL AND kg.NgayKT IS NOT NULL
              ORDER BY kg.NgayBD ASC;
              """;

        var list = new List<TeacherWorkScheduleRow>();
        await using var connection = SqlConnectionFactory.Create(settings);
        await connection.OpenAsync(cancellationToken);
        await using var command = new SqlCommand(sql, connection);
        command.Parameters.Add("@MaKH", SqlDbType.VarChar, 13).Value = courseId;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            list.Add(new TeacherWorkScheduleRow(
                reader.GetInt32(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetString(3),
                ReadString(reader, 4),
                reader.GetDateTime(5),
                reader.GetDateTime(6),
                reader.GetBoolean(7),
                includeSubjectCols ? ReadString(reader, 8) : null,
                includeSubjectCols ? ReadString(reader, 9) : null));
        }
        return list;
    }

    public async Task<ScheduleExplorerSnapshot> LoadScheduleExplorerAsync(
        SqlConnectionSettings settings,
        DateTime? fromDate,
        DateTime? toDate,
        bool includeTeacherWorkSchedules = true,
        bool includeSubjectCols = false,
        CancellationToken cancellationToken = default)
    {
        const string vehicleSql = """
            SELECT kx.MaLichSD, kx.MaKH, ISNULL(kh.TenKH, N''), kx.BienSoXe, kx.MaGV,
                   COALESCE(NULLIF(LTRIM(RTRIM(gv.HoTenDem + N' ' + gv.TenGV)), N''), kx.TenGV, N''),
                   kx.NgayBD, kx.NgayKT, kx.DiaDiem, kx.GhiChu, kx.TrangThai
            FROM dbo.KhoaHoc_XeTap kx
            LEFT JOIN dbo.KhoaHoc kh ON kh.MaKH = kx.MaKH
            LEFT JOIN dbo.GiaoVien gv ON gv.MaGV = kx.MaGV
            WHERE kx.IsKhoaHocXeTap = 0
              AND kx.TrangThai = 1
              AND kx.NgayBD IS NOT NULL
              AND kx.NgayKT IS NOT NULL
              AND (@FromDate IS NULL OR kx.NgayKT > @FromDate)
              AND (@ToDate IS NULL OR kx.NgayBD < @ToDate)
            ORDER BY kx.NgayBD DESC, kx.BienSoXe ASC;
            """;

        var teacherWorkSql = includeSubjectCols
            ? """
              SELECT kg.MaLichLV, kg.MaKH, ISNULL(kh.TenKH, N''), kg.MaGV,
                     COALESCE(NULLIF(LTRIM(RTRIM(gv.HoTenDem + N' ' + gv.TenGV)), N''), N''),
                     kg.NgayBD, kg.NgayKT, kg.TrangThai, kg.TenMonHoc, kg.GhiChu
              FROM dbo.KhoaHoc_GiaoVien kg
              LEFT JOIN dbo.KhoaHoc kh ON kh.MaKH = kg.MaKH
              LEFT JOIN dbo.GiaoVien gv ON gv.MaGV = kg.MaGV
              WHERE kg.IsKhoaHocGiaoVien = 0
                AND kg.TrangThai = 1
                AND kg.NgayBD IS NOT NULL
                AND kg.NgayKT IS NOT NULL
                AND (@FromDate IS NULL OR kg.NgayKT > @FromDate)
                AND (@ToDate IS NULL OR kg.NgayBD < @ToDate)
              ORDER BY kg.NgayBD DESC, kg.MaGV ASC;
              """
            : """
              SELECT kg.MaLichLV, kg.MaKH, ISNULL(kh.TenKH, N''), kg.MaGV,
                     COALESCE(NULLIF(LTRIM(RTRIM(gv.HoTenDem + N' ' + gv.TenGV)), N''), N''),
                     kg.NgayBD, kg.NgayKT, kg.TrangThai
              FROM dbo.KhoaHoc_GiaoVien kg
              LEFT JOIN dbo.KhoaHoc kh ON kh.MaKH = kg.MaKH
              LEFT JOIN dbo.GiaoVien gv ON gv.MaGV = kg.MaGV
              WHERE kg.IsKhoaHocGiaoVien = 0
                AND kg.TrangThai = 1
                AND kg.NgayBD IS NOT NULL
                AND kg.NgayKT IS NOT NULL
                AND (@FromDate IS NULL OR kg.NgayKT > @FromDate)
                AND (@ToDate IS NULL OR kg.NgayBD < @ToDate)
              ORDER BY kg.NgayBD DESC, kg.MaGV ASC;
              """;

        var vehicleSchedules = new List<CrossCourseVehicleScheduleRow>();
        var teacherWorkSchedules = new List<TeacherWorkScheduleRow>();

        await using var connection = SqlConnectionFactory.Create(settings);
        await connection.OpenAsync(cancellationToken);

        await using (var command = new SqlCommand(vehicleSql, connection) { CommandTimeout = 60 })
        {
            command.Parameters.Add("@FromDate", SqlDbType.DateTime).Value = (object?)fromDate ?? DBNull.Value;
            command.Parameters.Add("@ToDate", SqlDbType.DateTime).Value = (object?)toDate ?? DBNull.Value;
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                vehicleSchedules.Add(new CrossCourseVehicleScheduleRow(
                    reader.GetInt32(0),
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.GetString(3),
                    ReadString(reader, 4),
                    ReadString(reader, 5),
                    reader.GetDateTime(6),
                    reader.GetDateTime(7),
                    ReadString(reader, 8),
                    ReadString(reader, 9),
                    reader.GetBoolean(10)));
            }
        }

        if (includeTeacherWorkSchedules)
        {
            await using var command = new SqlCommand(teacherWorkSql, connection) { CommandTimeout = 60 };
            command.Parameters.Add("@FromDate", SqlDbType.DateTime).Value = (object?)fromDate ?? DBNull.Value;
            command.Parameters.Add("@ToDate", SqlDbType.DateTime).Value = (object?)toDate ?? DBNull.Value;
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                teacherWorkSchedules.Add(new TeacherWorkScheduleRow(
                    reader.GetInt32(0),
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.GetString(3),
                    ReadString(reader, 4),
                    reader.GetDateTime(5),
                    reader.GetDateTime(6),
                    reader.GetBoolean(7),
                    includeSubjectCols ? ReadString(reader, 8) : null,
                    includeSubjectCols ? ReadString(reader, 9) : null));
            }
        }

        return new ScheduleExplorerSnapshot(vehicleSchedules, teacherWorkSchedules);
    }

    public async Task<(int AddedTeachers, int AddedVehicles)> WriteCourseMembershipsAsync(
        SqlConnectionSettings settings,
        string courseId,
        IReadOnlyList<Teacher> newTeachers,
        IReadOnlyList<TrainingVehicle> newVehicles,
        string actor,
        CancellationToken cancellationToken = default)
    {
        if (newTeachers.Count == 0 && newVehicles.Count == 0) return (0, 0);
        var safeActor = TruncateActor(actor);

        await using var connection = SqlConnectionFactory.Create(settings);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var commitStarted = false;
        var addedT = 0;
        var addedV = 0;
        try
        {
            var now = DateTime.Now;
            foreach (var teacher in newTeachers.DistinctBy(t => t.MaGV, StringComparer.OrdinalIgnoreCase))
            {
                if (await MembershipExistsAsync(connection, transaction, "dbo.KhoaHoc_GiaoVien", "IsKhoaHocGiaoVien", "MaGV", courseId, teacher.MaGV, 8, cancellationToken))
                    continue;

                await using var cmd = new SqlCommand("dbo.usp_KhoaHoc_GiaoVien_Insert", connection, transaction)
                {
                    CommandType = CommandType.StoredProcedure,
                    CommandTimeout = 60
                };
                var safeName = teacher.DisplayName.Length > 50 ? teacher.DisplayName[..50] : teacher.DisplayName;
                cmd.Parameters.Add("@MaKH", SqlDbType.VarChar, 13).Value = courseId;
                cmd.Parameters.Add("@MaGV", SqlDbType.VarChar, 8).Value = teacher.MaGV;
                cmd.Parameters.Add("@TenGV", SqlDbType.NVarChar, 50).Value = safeName;
                cmd.Parameters.Add("@BienSoXe", SqlDbType.VarChar, 10).Value = DBNull.Value;
                cmd.Parameters.Add("@LoaiGV", SqlDbType.Char, 2).Value = "  ";
                cmd.Parameters.Add("@SoHV", SqlDbType.Int).Value = DBNull.Value;
                cmd.Parameters.Add("@NgayHL", SqlDbType.DateTime).Value = DBNull.Value;
                cmd.Parameters.Add("@NgayHetHL", SqlDbType.DateTime).Value = DBNull.Value;
                cmd.Parameters.Add("@GhiChu", SqlDbType.NVarChar, 255).Value = string.Empty;
                cmd.Parameters.Add("@TrangThai", SqlDbType.Bit).Value = true;
                cmd.Parameters.Add("@NguoiTao", SqlDbType.NVarChar, 30).Value = safeActor;
                cmd.Parameters.Add("@NguoiSua", SqlDbType.NVarChar, 30).Value = safeActor;
                cmd.Parameters.Add("@NgayTao", SqlDbType.DateTime).Value = now;
                cmd.Parameters.Add("@NgaySua", SqlDbType.DateTime).Value = now;
                await cmd.ExecuteNonQueryAsync(cancellationToken);
                addedT++;
            }

            foreach (var vehicle in newVehicles.DistinctBy(v => v.BienSoXe, StringComparer.OrdinalIgnoreCase))
            {
                if (await MembershipExistsAsync(connection, transaction, "dbo.KhoaHoc_XeTap", "IsKhoaHocXeTap", "BienSoXe", courseId, vehicle.BienSoXe, 10, cancellationToken))
                    continue;

                await using var cmd = new SqlCommand("dbo.usp_KhoaHoc_XeTap_Insert", connection, transaction)
                {
                    CommandType = CommandType.StoredProcedure,
                    CommandTimeout = 60
                };
                cmd.Parameters.Add("@MaKH", SqlDbType.VarChar, 13).Value = courseId;
                cmd.Parameters.Add("@BienSoXe", SqlDbType.VarChar, 10).Value = vehicle.BienSoXe;
                cmd.Parameters.Add("@MaGV", SqlDbType.NVarChar, 25).Value = DBNull.Value;
                cmd.Parameters.Add("@MaHV", SqlDbType.NVarChar, 50).Value = DBNull.Value;
                cmd.Parameters.Add("@DiaDiem", SqlDbType.NVarChar, 250).Value = DBNull.Value;
                cmd.Parameters.Add("@GhiChu", SqlDbType.NVarChar, 255).Value = string.Empty;
                cmd.Parameters.Add("@TrangThai", SqlDbType.Bit).Value = true;
                cmd.Parameters.Add("@NguoiTao", SqlDbType.NVarChar, 30).Value = safeActor;
                cmd.Parameters.Add("@NguoiSua", SqlDbType.NVarChar, 30).Value = safeActor;
                cmd.Parameters.Add("@NgayTao", SqlDbType.DateTime).Value = now;
                cmd.Parameters.Add("@NgaySua", SqlDbType.DateTime).Value = now;
                await cmd.ExecuteNonQueryAsync(cancellationToken);
                addedV++;
            }

            commitStarted = true;
            await transaction.CommitAsync(cancellationToken);
            return (addedT, addedV);
        }
        catch (Exception writeException)
        {
            await RollbackOrThrowUnknownAsync(transaction, commitStarted, writeException);
            throw;
        }
    }

    public async Task<int> WriteBatchAsync(
        SqlConnectionSettings settings,
        IReadOnlyList<ScheduleImportRow> rows,
        string actor,
        bool blockTeacherVehicleConflict = true,
        CancellationToken cancellationToken = default)
    {
        if (rows.Count == 0) return 0;
        var safeActor = TruncateActor(actor);

        await using var connection = SqlConnectionFactory.Create(settings);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var commitStarted = false;
        try
        {
            foreach (var row in rows)
            {
                await EnsureCurrentAssignmentsAsync(connection, transaction, row, cancellationToken);
                await EnsureNoLiveConflictAsync(connection, transaction, row, blockTeacherVehicleConflict, cancellationToken);
                await InsertScheduleAsync(connection, transaction, row, safeActor, cancellationToken);
            }
            commitStarted = true;
            await transaction.CommitAsync(cancellationToken);
            return rows.Count;
        }
        catch (Exception writeException)
        {
            await RollbackOrThrowUnknownAsync(transaction, commitStarted, writeException);
            throw;
        }
    }

    public async Task<int> WriteTeacherWorkBatchAsync(
        SqlConnectionSettings settings,
        IReadOnlyList<TeacherWorkImportRow> rows,
        string actor,
        CancellationToken cancellationToken = default)
    {
        if (rows.Count == 0) return 0;
        var safeActor = TruncateActor(actor);

        await using var connection = SqlConnectionFactory.Create(settings);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var commitStarted = false;
        try
        {
            foreach (var row in rows)
            {
                await EnsureCurrentTeacherAssignmentAsync(connection, transaction, row, cancellationToken);
                var teacherWarning = await RunWarningProcedureAsync(
                    connection,
                    transaction,
                    "dbo.usp_CheckWarningLichLVGiaoVien",
                    row.MaKH,
                    "@MaGV",
                    row.MaGV,
                    row.NgayBD!.Value,
                    row.NgayKT!.Value,
                    "@MaLichLV",
                    0,
                    cancellationToken);
                if (teacherWarning is not null)
                    throw new InvalidOperationException($"Dòng {row.RowNumber} (GV {row.MaGV}): {teacherWarning}");

                await InsertTeacherWorkScheduleAsync(connection, transaction, row, safeActor, cancellationToken);
            }
            commitStarted = true;
            await transaction.CommitAsync(cancellationToken);
            return rows.Count;
        }
        catch (Exception writeException)
        {
            await RollbackOrThrowUnknownAsync(transaction, commitStarted, writeException);
            throw;
        }
    }

    private static async Task RollbackOrThrowUnknownAsync(SqlTransaction transaction, bool commitStarted, Exception writeException)
    {
        try { await transaction.RollbackAsync(CancellationToken.None); }
        catch (Exception rollbackException)
        {
            throw new ScheduleWriteException(
                "Không xác nhận được kết quả batch từ SQL Server. Không tự động thử lại; hãy kiểm tra database trước.",
                new AggregateException(writeException, rollbackException),
                true);
        }
        if (commitStarted)
        {
            throw new ScheduleWriteException(
                "SQL Server không xác nhận kết quả commit. Trạng thái ghi có thể chưa xác định; hãy kiểm tra database trước khi thử lại.",
                writeException,
                true);
        }
        throw new ScheduleWriteException("Ghi batch thất bại và transaction đã rollback: " + writeException.Message, writeException, false);
    }

    private static async Task<bool> MembershipExistsAsync(
        SqlConnection connection,
        SqlTransaction transaction,
        string table,
        string flagCol,
        string resourceCol,
        string courseId,
        string resourceValue,
        int resourceSize,
        CancellationToken cancellationToken)
    {
        var sql = $"SELECT TOP 1 1 FROM {table} WHERE MaKH=@MaKH AND {resourceCol}=@Res AND {flagCol}=1 AND TrangThai=1;";
        await using var cmd = new SqlCommand(sql, connection, transaction);
        cmd.Parameters.Add("@MaKH", SqlDbType.VarChar, 13).Value = courseId;
        cmd.Parameters.Add("@Res", SqlDbType.VarChar, resourceSize).Value = resourceValue;
        var found = await cmd.ExecuteScalarAsync(cancellationToken);
        return found is not null and not DBNull;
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
            WHERE kh.MaKH=@MaKH
              AND @NgayBD > kh.NgayKG
              AND @NgayKT < DATEADD(SECOND, -1, DATEADD(DAY, 1, kh.NgayBG));
            """;
        await using var command = new SqlCommand(sql, connection, transaction);
        command.Parameters.Add("@MaKH", SqlDbType.VarChar, 13).Value = row.MaKH;
        command.Parameters.Add("@MaGV", SqlDbType.VarChar, 8).Value = row.MaGV;
        command.Parameters.Add("@BienSoXe", SqlDbType.VarChar, 10).Value = row.BienSoXe;
        command.Parameters.Add("@NgayBD", SqlDbType.DateTime).Value = row.NgayBD!.Value;
        command.Parameters.Add("@NgayKT", SqlDbType.DateTime).Value = row.NgayKT!.Value;
        var name = await command.ExecuteScalarAsync(cancellationToken);
        if (name is not string teacherName || string.IsNullOrWhiteSpace(teacherName))
            throw new InvalidOperationException($"Dữ liệu khóa học, biên ngày, giáo viên hoặc xe ở dòng {row.RowNumber} không còn hợp lệ kể từ lúc kiểm tra.");
        row.TenGV = teacherName;
    }

    private static async Task EnsureCurrentTeacherAssignmentAsync(SqlConnection connection, SqlTransaction transaction, TeacherWorkImportRow row, CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT LTRIM(RTRIM(gv.HoTenDem + N' ' + gv.TenGV))
            FROM dbo.KhoaHoc kh
            JOIN dbo.KhoaHoc_GiaoVien kg ON kg.MaKH=kh.MaKH AND kg.MaGV=@MaGV AND kg.TrangThai=1 AND kg.IsKhoaHocGiaoVien=1
            JOIN dbo.GiaoVien gv ON gv.MaGV=kg.MaGV AND gv.TrangThai=1
            WHERE kh.MaKH=@MaKH
              AND @NgayBD > kh.NgayKG
              AND @NgayKT < DATEADD(SECOND, -1, DATEADD(DAY, 1, kh.NgayBG));
            """;
        await using var command = new SqlCommand(sql, connection, transaction);
        command.Parameters.Add("@MaKH", SqlDbType.VarChar, 13).Value = row.MaKH;
        command.Parameters.Add("@MaGV", SqlDbType.VarChar, 8).Value = row.MaGV;
        command.Parameters.Add("@NgayBD", SqlDbType.DateTime).Value = row.NgayBD!.Value;
        command.Parameters.Add("@NgayKT", SqlDbType.DateTime).Value = row.NgayKT!.Value;
        var name = await command.ExecuteScalarAsync(cancellationToken);
        if (name is not string teacherName || string.IsNullOrWhiteSpace(teacherName))
            throw new InvalidOperationException($"Dữ liệu khóa học, biên ngày hoặc giáo viên ở dòng {row.RowNumber} không còn hợp lệ kể từ lúc kiểm tra.");
        row.TenGV = teacherName;
    }

    private static async Task EnsureNoLiveConflictAsync(
        SqlConnection connection,
        SqlTransaction transaction,
        ScheduleImportRow row,
        bool blockTeacherVehicleConflict,
        CancellationToken cancellationToken)
    {
        var vehicleWarning = await RunWarningProcedureAsync(
            connection,
            transaction,
            "dbo.usp_CheckWarningLichLSDXeTap",
            row.MaKH,
            "@BienSoXe",
            row.BienSoXe,
            row.NgayBD!.Value,
            row.NgayKT!.Value,
            "@MaLichSD",
            0,
            cancellationToken);
        if (vehicleWarning is not null)
            throw new InvalidOperationException($"Dòng {row.RowNumber} ({row.BienSoXe}): {vehicleWarning}");

        if (blockTeacherVehicleConflict)
        {
            const string teacherVehicleConflictSql = """
                SELECT TOP 1 kx.MaKH + N' (xe ' + kx.BienSoXe + N')'
                FROM dbo.KhoaHoc_XeTap kx
                WHERE kx.MaGV = @MaGV
                  AND kx.IsKhoaHocXeTap = 0
                  AND kx.TrangThai = 1
                  AND kx.NgayBD IS NOT NULL
                  AND kx.NgayKT IS NOT NULL
                  AND NOT (@NgayKT <= kx.NgayBD OR @NgayBD >= kx.NgayKT);
                """;
            await using var command = new SqlCommand(teacherVehicleConflictSql, connection, transaction);
            command.Parameters.Add("@MaGV", SqlDbType.VarChar, 8).Value = row.MaGV;
            command.Parameters.Add("@NgayBD", SqlDbType.DateTime).Value = row.NgayBD!.Value;
            command.Parameters.Add("@NgayKT", SqlDbType.DateTime).Value = row.NgayKT!.Value;
            var conflict = await command.ExecuteScalarAsync(cancellationToken);
            if (conflict is string detail && !string.IsNullOrWhiteSpace(detail))
                throw new InvalidOperationException($"Dòng {row.RowNumber}: Giáo viên {row.MaGV} đã có lịch dạy xe trùng giờ ở khóa {detail}.");
        }
    }

    public static bool IsSuccessWarningCode(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return true;
        var trimmed = value.Trim();
        return trimmed.Equals("1", StringComparison.OrdinalIgnoreCase) ||
               trimmed.Equals("OK", StringComparison.OrdinalIgnoreCase) ||
               trimmed.Equals("VALID", StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<string?> RunWarningProcedureAsync(
        SqlConnection connection,
        SqlTransaction transaction,
        string procedure,
        string maKH,
        string resourceParameter,
        string resourceValue,
        DateTime ngayBD,
        DateTime ngayKT,
        string identityParameter,
        int identityValue,
        CancellationToken cancellationToken)
    {
        await using var command = new SqlCommand(procedure, connection, transaction)
        {
            CommandType = CommandType.StoredProcedure,
            CommandTimeout = 60
        };
        command.Parameters.Add("@MaKH", SqlDbType.VarChar, 25).Value = maKH;
        command.Parameters.Add(resourceParameter, SqlDbType.VarChar, resourceParameter == "@MaGV" ? 8 : 25).Value = resourceValue;
        command.Parameters.Add("@NgayBD", SqlDbType.DateTime).Value = ngayBD;
        command.Parameters.Add("@NgayKT", SqlDbType.DateTime).Value = ngayKT;
        command.Parameters.Add(identityParameter, SqlDbType.Int).Value = identityValue;

        var outputs = new ConcurrentQueue<string>();
        SqlInfoMessageEventHandler infoHandler = (_, e) =>
        {
            if (!string.IsNullOrWhiteSpace(e.Message)) outputs.Enqueue(e.Message.Trim());
        };
        connection.InfoMessage += infoHandler;
        try
        {
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            do
            {
                while (await reader.ReadAsync(cancellationToken))
                {
                    for (var i = 0; i < reader.FieldCount; i++)
                    {
                        if (reader.IsDBNull(i)) continue;
                        var raw = Convert.ToString(reader.GetValue(i), CultureInfo.InvariantCulture);
                        if (!string.IsNullOrWhiteSpace(raw)) outputs.Enqueue(raw.Trim());
                    }
                }
            } while (await reader.NextResultAsync(cancellationToken));
        }
        finally
        {
            connection.InfoMessage -= infoHandler;
        }

        return outputs.FirstOrDefault(value => !IsSuccessWarningCode(value));
    }

    private static async Task InsertScheduleAsync(
        SqlConnection connection,
        SqlTransaction transaction,
        ScheduleImportRow row,
        string actor,
        CancellationToken cancellationToken)
    {
        await using var command = new SqlCommand("dbo.LichSD_KhoaHoc_XeTap_Insert", connection, transaction)
        {
            CommandType = CommandType.StoredProcedure,
            CommandTimeout = 60
        };
        command.Parameters.Add("@MaKH", SqlDbType.VarChar, 13).Value = row.MaKH;
        command.Parameters.Add("@MaGV", SqlDbType.VarChar, 8).Value = row.MaGV;
        command.Parameters.Add("@TenGV", SqlDbType.NVarChar, 50).Value = string.Empty;
        command.Parameters.Add("@BienSoXe", SqlDbType.VarChar, 10).Value = row.BienSoXe;
        command.Parameters.Add("@MaHV", SqlDbType.VarChar, 25).Value = string.Empty;
        command.Parameters.Add("@TenHV", SqlDbType.VarChar, 50).Value = string.Empty;
        command.Parameters.Add("@DiaDiem", SqlDbType.NVarChar, 250).Value = row.DiaDiem ?? string.Empty;
        command.Parameters.Add("@GhiChu", SqlDbType.NVarChar, 255).Value = string.IsNullOrWhiteSpace(row.GhiChu) ? string.Empty : row.GhiChu;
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

    private static async Task InsertTeacherWorkScheduleAsync(
        SqlConnection connection,
        SqlTransaction transaction,
        TeacherWorkImportRow row,
        string actor,
        CancellationToken cancellationToken)
    {
        // Verified via SQL Server Profiler (15:47:42.677) & SP definition:
        // @TenGV, @BienSoXe, @LoaiGV, @SoHV, @NgayHL, @NgayHetHL, @MaMonHoc are passed as NULL;
        // @TenMonHoc holds the comma-separated subject codes (e.g. "1,2,3,4,5,6,7,8,9").
        await using var command = new SqlCommand("dbo.usp_LichLV_KhoaHoc_GiaoVien_Insert", connection, transaction)
        {
            CommandType = CommandType.StoredProcedure,
            CommandTimeout = 60
        };
        command.Parameters.Add("@MaKH", SqlDbType.VarChar, 13).Value = row.MaKH;
        command.Parameters.Add("@MaGV", SqlDbType.VarChar, 8).Value = row.MaGV;
        command.Parameters.Add("@TenGV", SqlDbType.NVarChar, 50).Value = DBNull.Value;
        command.Parameters.Add("@BienSoXe", SqlDbType.VarChar, 10).Value = DBNull.Value;
        command.Parameters.Add("@LoaiGV", SqlDbType.Char, 2).Value = DBNull.Value;
        command.Parameters.Add("@SoHV", SqlDbType.Int).Value = DBNull.Value;
        command.Parameters.Add("@NgayHL", SqlDbType.DateTime).Value = DBNull.Value;
        command.Parameters.Add("@NgayHetHL", SqlDbType.DateTime).Value = DBNull.Value;
        command.Parameters.Add("@GhiChu", SqlDbType.NVarChar, 255).Value = string.IsNullOrWhiteSpace(row.GhiChu) ? string.Empty : row.GhiChu;
        command.Parameters.Add("@TrangThai", SqlDbType.Bit).Value = true;
        command.Parameters.Add("@NguoiTao", SqlDbType.NVarChar, 30).Value = actor;
        command.Parameters.Add("@NguoiSua", SqlDbType.NVarChar, 30).Value = actor;
        var now = DateTime.Now;
        command.Parameters.Add("@NgayTao", SqlDbType.DateTime).Value = now;
        command.Parameters.Add("@NgaySua", SqlDbType.DateTime).Value = now;
        command.Parameters.Add("@NgayBD", SqlDbType.DateTime).Value = row.NgayBD!.Value;
        command.Parameters.Add("@NgayKT", SqlDbType.DateTime).Value = row.NgayKT!.Value;
        command.Parameters.Add("@IsKhoaHocGiaoVien", SqlDbType.Bit).Value = false;
        command.Parameters.Add("@MaMonHoc", SqlDbType.Int).Value = DBNull.Value;
        command.Parameters.Add("@TenMonHoc", SqlDbType.NVarChar, 255).Value = row.TenMonHoc;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task PopulateCoursesAsync(SqlConnection connection, IReadOnlyList<string> courseIds, ValidationSnapshot snapshot, CancellationToken cancellationToken)
    {
        await ForEachChunk(courseIds, async chunk =>
        {
            var sql = $"SELECT MaKH, TenKH, NgayKG, NgayBG FROM dbo.KhoaHoc WHERE MaKH IN ({ParameterList(chunk.Count, "c")});";
            await using var command = new SqlCommand(sql, connection);
            AddValues(command, chunk, "c", SqlDbType.VarChar, 13);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                snapshot.Courses[reader.GetString(0)] = new Course(
                    reader.GetString(0),
                    reader.IsDBNull(1) ? string.Empty : reader.GetString(1),
                    reader.IsDBNull(2) ? null : reader.GetDateTime(2),
                    reader.IsDBNull(3) ? null : reader.GetDateTime(3));
            }
        });
    }

    private static async Task PopulateTeachersAsync(SqlConnection connection, IReadOnlyList<string> teacherIds, ValidationSnapshot snapshot, CancellationToken cancellationToken)
    {
        await ForEachChunk(teacherIds, async chunk =>
        {
            var sql = "SELECT MaGV, HoTenDem, TenGV, LoaiHinh_DaoTao, TrangThai FROM dbo.GiaoVien WHERE MaGV IN (" + ParameterList(chunk.Count, "t") + ");";
            await using var command = new SqlCommand(sql, connection);
            AddValues(command, chunk, "t", SqlDbType.VarChar, 8);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                var display = string.Join(" ", new[] { reader.IsDBNull(1) ? "" : reader.GetString(1), reader.IsDBNull(2) ? "" : reader.GetString(2) }.Where(s => !string.IsNullOrWhiteSpace(s)));
                snapshot.Teachers[reader.GetString(0)] = new Teacher(
                    reader.GetString(0),
                    display,
                    reader.IsDBNull(3) ? null : reader.GetString(3),
                    !reader.IsDBNull(4) && reader.GetBoolean(4));
            }
        });
    }

    private static async Task PopulateVehiclesAsync(SqlConnection connection, IReadOnlyList<string> plates, ValidationSnapshot snapshot, CancellationToken cancellationToken)
    {
        if (plates.Count == 0) return;
        var hangExpr = await GplxDatabaseAdapter.BuildXeTapHangSelectExpressionAsync(connection, string.Empty, cancellationToken);
        await ForEachChunk(plates, async chunk =>
        {
            var sql = $"SELECT BienSoXe, NhanHieu, LoaiXe, {hangExpr} AS HangXeRaw, MauXe, TrangThai FROM dbo.XeTap WHERE BienSoXe IN (" + ParameterList(chunk.Count, "x") + ");";
            await using var command = new SqlCommand(sql, connection);
            AddValues(command, chunk, "x", SqlDbType.VarChar, 10);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                var rawHang = ReadString(reader, 3);
                snapshot.Vehicles[reader.GetString(0)] = new TrainingVehicle(
                    reader.GetString(0),
                    ReadString(reader, 1),
                    ReadString(reader, 2),
                    VietnamLicenseClassConverter.ConvertOldToNew2025(rawHang),
                    ReadString(reader, 4),
                    !reader.IsDBNull(5) && reader.GetBoolean(5),
                    rawHang);
            }
        });
    }

    private static async Task LoadVehicleSchedulesByKeyAsync(
        SqlConnection connection,
        IReadOnlyList<string> keys,
        string keyColumn,
        string counterpartColumn,
        int keyMaxSize,
        List<ExistingSchedule> destination,
        CancellationToken cancellationToken)
    {
        if (keys.Count == 0) return;
        foreach (var chunk in keys.Chunk(QueryChunkSize))
        {
            var sql = $"SELECT {keyColumn}, NgayBD, NgayKT, MaKH, {counterpartColumn} FROM dbo.KhoaHoc_XeTap WHERE {keyColumn} IN ({ParameterList(chunk.Length, "s")}) AND IsKhoaHocXeTap = 0 AND TrangThai = 1 AND NgayBD IS NOT NULL AND NgayKT IS NOT NULL;";
            await using var command = new SqlCommand(sql, connection);
            AddValues(command, chunk, "s", SqlDbType.VarChar, keyMaxSize);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                if (reader.IsDBNull(0)) continue;
                destination.Add(new ExistingSchedule(
                    reader.GetString(0),
                    reader.GetDateTime(1),
                    reader.GetDateTime(2),
                    ReadString(reader, 3),
                    ReadString(reader, 4)));
            }
        }
    }

    private static string TruncateActor(string actor) =>
        string.IsNullOrWhiteSpace(actor)
            ? string.Empty
            : (actor.Trim().Length > 30 ? actor.Trim()[..30] : actor.Trim());

    private static string PairPredicate<TRow>(IReadOnlyList<TRow> rows, Func<TRow, string> courseSel, Func<TRow, string> resSel, string resourceColumn, string prefix) =>
        string.Join(" OR ", rows.Select((_, i) => $"(MaKH=@{prefix}c{i} AND {resourceColumn}=@{prefix}r{i})"));

    private static void AddPairParameters<TRow>(SqlCommand command, IReadOnlyList<TRow> rows, Func<TRow, string> courseSel, Func<TRow, string> resSel, int resSize, string prefix)
    {
        for (var i = 0; i < rows.Count; i++)
        {
            command.Parameters.Add($"@{prefix}c{i}", SqlDbType.VarChar, 13).Value = courseSel(rows[i]);
            command.Parameters.Add($"@{prefix}r{i}", SqlDbType.VarChar, resSize).Value = resSel(rows[i]);
        }
    }

    private static string ParameterList(int count, string prefix) => string.Join(",", Enumerable.Range(0, count).Select(i => $"@{prefix}{i}"));

    private static void AddValues(SqlCommand command, IReadOnlyList<string> values, string prefix, SqlDbType type, int size)
    {
        for (var i = 0; i < values.Count; i++) command.Parameters.Add($"@{prefix}{i}", type, size).Value = values[i];
    }

    private static List<string> Distinct(IEnumerable<string> values) =>
        values.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    private static string? ReadString(SqlDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);

    private static async Task ForEachChunk(IReadOnlyList<string> values, Func<IReadOnlyList<string>, Task> action)
    {
        if (values.Count == 0) return;
        foreach (var chunk in values.Chunk(QueryChunkSize)) await action(chunk);
    }
}
