using Microsoft.Data.SqlClient;

namespace PhanLich.Database;

public sealed record SqlConnectionSettings(string Server, string? Database, bool UseWindowsAuthentication, string? UserName, string? Password);

public static class SqlConnectionFactory
{
    public static SqlConnection Create(SqlConnectionSettings settings, bool includeDatabase = true)
    {
        var builder = new SqlConnectionStringBuilder
        {
            DataSource = settings.Server.Trim(),
            InitialCatalog = includeDatabase && !string.IsNullOrWhiteSpace(settings.Database) ? settings.Database.Trim() : "master",
            IntegratedSecurity = settings.UseWindowsAuthentication,
            ConnectTimeout = 15,
            Encrypt = true,
            TrustServerCertificate = true,
            ApplicationName = "PhanLich"
        };
        if (!settings.UseWindowsAuthentication)
        {
            builder.UserID = settings.UserName ?? string.Empty;
            builder.Password = settings.Password ?? string.Empty;
            builder.PersistSecurityInfo = false;
        }
        return new SqlConnection(builder.ConnectionString);
    }
}
