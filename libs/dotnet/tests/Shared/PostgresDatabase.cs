using DotNet.Testcontainers.Builders;
using Testcontainers.PostgreSql;

namespace Gddd.Testing;

/// <summary>
/// PostgreSQL 16 + PostGIS thật (postgis/postgis:16-3.4) trong container riêng của lần chạy kiểm thử:
/// cổng ngẫu nhiên, xoá khi xong. Nạp toàn bộ db/ bằng db/nap-thu.sh theo db/thu-tu-nap.txt.
/// </summary>
public sealed class PostgresDatabase : IAsyncLifetime
{
    public const string Image = "postgis/postgis:16-3.4";

    private const string DatabaseName = "gddd";

    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder(Image)
        .WithDatabase(DatabaseName)
        .WithUsername("postgres")
        .WithPassword("postgres-test-only")
        .WithResourceMapping(DirectoryPath.Of(RepoPaths.Db), DirectoryPath.Of("/gddd-db/"))
        .Build();

    public string ConnectionString => _container.GetConnectionString();

    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync();
        var result = await _container.ExecAsync(
        [
            "bash", "-c",
            $"PSQL='psql -U postgres -d {DatabaseName}' bash /gddd-db/nap-thu.sh",
        ]);
        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException("Nạp db/ thất bại: " + result.Stdout + result.Stderr);
        }

        LoadOutput = result.Stdout;
    }

    /// <summary>
    /// Chuỗi kết nối bằng một tài khoản ứng dụng <c>svc_*</c> (không chủ bảng, không BYPASSRLS; lớp 2 có
    /// hiệu lực). Mật khẩu sinh ngẫu nhiên cho riêng container này, đặt bằng siêu người dùng; migration
    /// không chứa mật khẩu nào (db/README.md mục "Mật khẩu").
    /// </summary>
    public async Task<string> ConnectionStringForRoleAsync(string role)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(role);
        if (!role.StartsWith("svc_", StringComparison.Ordinal) || !role.All(c => char.IsAsciiLetterLower(c) || c == '_'))
        {
            throw new ArgumentException("Chỉ nhận tài khoản svc_* của db/common/migrations/V002__roles.sql.", nameof(role));
        }

        var password = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(24));
        await using (var connection = new Npgsql.NpgsqlConnection(ConnectionString))
        {
            await connection.OpenAsync();
            // Tên vai trò đã kiểm chỉ gồm chữ thường và gạch dưới; mật khẩu là chuỗi hex.
#pragma warning disable CA2100
            await using var command = new Npgsql.NpgsqlCommand($"ALTER ROLE {role} PASSWORD '{password}'", connection);
#pragma warning restore CA2100
            await command.ExecuteNonQueryAsync();
        }

        var builder = new Npgsql.NpgsqlConnectionStringBuilder(ConnectionString)
        {
            Username = role,
            Password = password,
        };
        return builder.ConnectionString;
    }

    /// <summary>Đầu ra của db/nap-thu.sh.</summary>
    public string LoadOutput { get; private set; } = string.Empty;

    public ValueTask DisposeAsync() => ContainerCleanup.DisposeQuietlyAsync(_container, Image);
}
