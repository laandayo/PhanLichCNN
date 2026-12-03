using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using Microsoft.Data.SqlClient;
using PhanLich.Database;

namespace PhanLich.Services;

public sealed record ClockDriftSnapshot(
    bool IsVerified,
    bool IsDrifted,
    DateTime LocalNow,
    DateTime? RealLocalNow,
    TimeSpan Drift,
    string SourceName,
    string ShortBannerText,
    string DetailedMessage);

public sealed class SystemClockDriftService
{
    private static readonly string[] NtpHosts =
    [
        "time.google.com",
        "time.windows.com",
        "pool.ntp.org"
    ];

    // Plain HTTP endpoints (no TLS certificate validity check) so time retrieval succeeds even if PC clock is years off
    private static readonly string[] PlainHttpTimeUrls =
    [
        "http://www.msftconnecttest.com/connecttest.txt",
        "http://connectivitycheck.gstatic.com/generate_204",
        "http://detectportal.firefox.com/success.txt"
    ];

    private static readonly HttpClient SharedHttp = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        ConnectTimeout = TimeSpan.FromSeconds(2.5),
        PooledConnectionLifetime = TimeSpan.FromMinutes(2)
    })
    {
        Timeout = TimeSpan.FromSeconds(3)
    };

    public static readonly TimeSpan DriftThreshold = TimeSpan.FromMinutes(5);

    private DateTime? _syncedAuthoritativeUtc;
    private Stopwatch? _monotonicSinceSync;
    private string _syncedSourceName = string.Empty;

    public bool HasSyncedReference => _syncedAuthoritativeUtc is not null && _monotonicSinceSync is not null;

    /// <summary>
    /// Computes live clock drift instantly with zero network traffic using the monotonic hardware timer
    /// anchored to the last synced authoritative UTC timestamp.
    /// </summary>
    public ClockDriftSnapshot? TryGetLiveSnapshot()
    {
        if (_syncedAuthoritativeUtc is not DateTime baseUtc || _monotonicSinceSync is not Stopwatch sw)
            return null;

        var currentAuthoritativeUtc = baseUtc + sw.Elapsed;
        return EvaluateDrift(DateTime.UtcNow, currentAuthoritativeUtc, _syncedSourceName);
    }

    public async Task<ClockDriftSnapshot> CheckClockDriftAsync(
        SqlConnectionSettings? fallbackSqlSettings = null,
        CancellationToken cancellationToken = default)
    {
        // 1. Primary: UDP NTP (immune to shifted system date & SSL cert errors)
        foreach (var host in NtpHosts)
        {
            var ntpUtc = await TryQueryNtpUtcAsync(host, cancellationToken);
            if (ntpUtc is DateTime validUtc)
            {
                RecordSyncAnchor(validUtc, $"NTP ({host})");
                return EvaluateDrift(DateTime.UtcNow, validUtc, _syncedSourceName);
            }
        }

        // 2. Secondary: Plain HTTP Date response header (works behind UDP-restricted networks without SSL failures)
        foreach (var url in PlainHttpTimeUrls)
        {
            var httpUtc = await TryQueryPlainHttpUtcAsync(url, cancellationToken);
            if (httpUtc is DateTime validHttpUtc)
            {
                RecordSyncAnchor(validHttpUtc, "Internet HTTP Time");
                return EvaluateDrift(DateTime.UtcNow, validHttpUtc, _syncedSourceName);
            }
        }

        // 3. Offline LAN Fallback: Compare against SQL Server clock if connected
        if (fallbackSqlSettings is not null && !string.IsNullOrWhiteSpace(fallbackSqlSettings.Server))
        {
            var sqlUtc = await TryQuerySqlServerUtcAsync(fallbackSqlSettings, cancellationToken);
            if (sqlUtc is DateTime validSqlUtc)
            {
                RecordSyncAnchor(validSqlUtc, $"Máy chủ SQL ({fallbackSqlSettings.Server})");
                return EvaluateDrift(DateTime.UtcNow, validSqlUtc, _syncedSourceName);
            }
        }

        if (TryGetLiveSnapshot() is ClockDriftSnapshot cached)
            return cached;

        var now = DateTime.Now;
        return new ClockDriftSnapshot(
            IsVerified: false,
            IsDrifted: false,
            LocalNow: now,
            RealLocalNow: null,
            Drift: TimeSpan.Zero,
            SourceName: string.Empty,
            ShortBannerText: string.Empty,
            DetailedMessage: "Chưa kết nối được nguồn thời gian chuẩn để đối chiếu giờ máy tính.");
    }

    private void RecordSyncAnchor(DateTime authoritativeUtc, string sourceName)
    {
        _syncedAuthoritativeUtc = DateTime.SpecifyKind(authoritativeUtc, DateTimeKind.Utc);
        _monotonicSinceSync = Stopwatch.StartNew();
        _syncedSourceName = sourceName;
    }

    public static ClockDriftSnapshot EvaluateDrift(DateTime localUtcNow, DateTime authoritativeUtcNow, string sourceName)
    {
        var localNow = localUtcNow.ToLocalTime();
        var realLocalNow = DateTime.SpecifyKind(authoritativeUtcNow, DateTimeKind.Utc).ToLocalTime();
        var drift = localUtcNow - authoritativeUtcNow;
        var absDrift = drift.Duration();

        var isDifferentDate = localNow.Date != realLocalNow.Date;
        var isDrifted = isDifferentDate || absDrift >= DriftThreshold;

        if (!isDrifted)
        {
            return new ClockDriftSnapshot(
                IsVerified: true,
                IsDrifted: false,
                LocalNow: localNow,
                RealLocalNow: realLocalNow,
                Drift: drift,
                SourceName: sourceName,
                ShortBannerText: string.Empty,
                DetailedMessage:
                    $"Thời gian máy tính đang khớp chuẩn với thời gian thực tế.\n\n" +
                    $"• Giờ máy tính: {localNow:dd/MM/yyyy HH:mm:ss}\n" +
                    $"• Giờ thực tế ({sourceName}): {realLocalNow:dd/MM/yyyy HH:mm:ss}");
        }

        var direction = drift > TimeSpan.Zero ? "nhanh hơn" : "chậm hơn";
        var deltaLabel = FormatHumanDuration(absDrift);

        var shortBanner = isDifferentDate
            ? $"⚠ CẢNH BÁO: Ngày/giờ máy đang khác thực tế! (Máy: {localNow:dd/MM/yyyy HH:mm} ≠ Thực tế: {realLocalNow:dd/MM/yyyy HH:mm})"
            : $"⚠ CẢNH BÁO: Giờ máy tính đang lệch {deltaLabel} (Máy: {localNow:HH:mm} ≠ Thực tế: {realLocalNow:HH:mm})";

        var detailed =
            $"CẢNH BÁO: Thời gian trên máy tính của bạn đang {direction} thời gian thực tế {deltaLabel}!\n\n" +
            $"• Thời gian máy tính hiện tại: {localNow:dd/MM/yyyy HH:mm:ss}\n" +
            $"• Thời gian thực tế chuẩn ({sourceName}): {realLocalNow:dd/MM/yyyy HH:mm:ss}\n\n" +
            $"Lưu ý: Các giá trị tự động như 'Ngày cấp CCCD mặc định' hay lịch gợi ý đang lấy theo ngày của máy tính. " +
            $"Hãy kiểm tra lại đồng hồ Windows nếu bạn vừa chỉnh lùi/tiến ngày hệ thống.";

        return new ClockDriftSnapshot(
            IsVerified: true,
            IsDrifted: true,
            LocalNow: localNow,
            RealLocalNow: realLocalNow,
            Drift: drift,
            SourceName: sourceName,
            ShortBannerText: shortBanner,
            DetailedMessage: detailed);
    }

    public static string FormatHumanDuration(TimeSpan span)
    {
        var d = span.Duration();
        if (d.TotalDays >= 1.0)
        {
            var days = (int)Math.Floor(d.TotalDays);
            var hours = d.Hours;
            return hours > 0
                ? string.Create(CultureInfo.InvariantCulture, $"{days} ngày {hours} giờ")
                : string.Create(CultureInfo.InvariantCulture, $"{days} ngày");
        }
        if (d.TotalHours >= 1.0)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{(int)Math.Floor(d.TotalHours)} giờ {d.Minutes} phút");
        }
        return string.Create(CultureInfo.InvariantCulture, $"{Math.Max(1, (int)Math.Round(d.TotalMinutes))} phút");
    }

    private static async Task<DateTime?> TryQueryNtpUtcAsync(string host, CancellationToken ct)
    {
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromMilliseconds(2200));

            var addresses = await Dns.GetHostAddressesAsync(host, timeoutCts.Token);
            var ip = addresses.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork)
                     ?? addresses.FirstOrDefault();
            if (ip is null) return null;

            using var udp = new UdpClient(ip.AddressFamily);
            var req = new byte[48];
            req[0] = 0x1B; // LI = 0, VN = 3, Mode = 3 (Client)

            await udp.SendAsync(req, new IPEndPoint(ip, 123), timeoutCts.Token);
            var recv = await udp.ReceiveAsync(timeoutCts.Token);
            if (recv.Buffer is null || recv.Buffer.Length < 48)
                return null;

            var intPart = BinaryPrimitives.ReadUInt32BigEndian(recv.Buffer.AsSpan(40, 4));
            var fractPart = BinaryPrimitives.ReadUInt32BigEndian(recv.Buffer.AsSpan(44, 4));
            if (intPart == 0) return null;

            var milliseconds = (intPart * 1000.0) + ((fractPart * 1000.0) / 4294967296.0);
            var ntpEpoch = new DateTime(1900, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            var utc = ntpEpoch.AddMilliseconds(milliseconds);

            return utc.Year is >= 2024 and <= 2100 ? utc : null;
        }
        catch
        {
            return null;
        }
    }

    private static async Task<DateTime?> TryQueryPlainHttpUtcAsync(string url, CancellationToken ct)
    {
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromMilliseconds(2500));

            using var req = new HttpRequestMessage(HttpMethod.Head, url);
            using var resp = await SharedHttp.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token);
            if (resp.Headers.Date is DateTimeOffset dto && dto.UtcDateTime.Year is >= 2024 and <= 2100)
                return dto.UtcDateTime;
            return null;
        }
        catch
        {
            return null;
        }
    }

    private static async Task<DateTime?> TryQuerySqlServerUtcAsync(SqlConnectionSettings settings, CancellationToken ct)
    {
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(3));

            await using var conn = SqlConnectionFactory.Create(settings, includeDatabase: false);
            await conn.OpenAsync(timeoutCts.Token);
            await using var cmd = new SqlCommand("SELECT GETUTCDATE();", conn) { CommandTimeout = 3 };
            var val = await cmd.ExecuteScalarAsync(timeoutCts.Token);
            if (val is DateTime dt && dt.Year is >= 2024 and <= 2100)
                return DateTime.SpecifyKind(dt, DateTimeKind.Utc);
            return null;
        }
        catch
        {
            return null;
        }
    }
}
