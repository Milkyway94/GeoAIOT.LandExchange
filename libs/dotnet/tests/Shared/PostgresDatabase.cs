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

    /// <summary>Đầu ra của db/nap-thu.sh.</summary>
    public string LoadOutput { get; private set; } = string.Empty;

    public async ValueTask DisposeAsync() => await _container.DisposeAsync();
}
