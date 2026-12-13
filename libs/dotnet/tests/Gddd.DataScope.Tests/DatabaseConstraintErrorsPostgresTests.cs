using Gddd.Errors;
using Npgsql;
using Testcontainers.PostgreSql;

namespace Gddd.DataScope.Tests;

/// <summary>PostgreSQL trống (không nạp db/): chỉ để lấy PostgresException thật của Npgsql.</summary>
public sealed class BarePostgres : IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder(Gddd.Testing.PostgresDatabase.Image)
        .WithDatabase("loi")
        .WithUsername("postgres")
        .WithPassword("postgres-test-only")
        .Build();

    public string ConnectionString => _container.GetConnectionString();

    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync();
        await using var connection = new NpgsqlConnection(ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            "CREATE TABLE parent (id int PRIMARY KEY);" +
            "CREATE TABLE child (id int CONSTRAINT uq_child_id UNIQUE, parent_id int CONSTRAINT fk_child_parent REFERENCES parent(id)," +
            " qty int NOT NULL CONSTRAINT chk_child_qty CHECK (qty > 0));" +
            "INSERT INTO parent VALUES (1); INSERT INTO child VALUES (1, 1, 1);",
            connection);
        await command.ExecuteNonQueryAsync();
    }

    public ValueTask DisposeAsync() => Gddd.Testing.ContainerCleanup.DisposeQuietlyAsync(_container, "postgres-loi");
}

/// <summary>Bộ ánh xạ đọc được SQLSTATE, tên ràng buộc, thông điệp nguyên văn từ PostgresException thật.</summary>
public sealed class DatabaseConstraintErrorsPostgresTests(BarePostgres pg) : IClassFixture<BarePostgres>
{
    private async Task<PostgresException> FailAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(pg.ConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
#pragma warning disable CA2100 // Câu lệnh cố định của kiểm thử.
        await using var command = new NpgsqlCommand(sql, connection);
#pragma warning restore CA2100
        return await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("INSERT INTO child VALUES (1, 1, 1)", ErrorCodes.ConflictDuplicate, null)]
    [InlineData("INSERT INTO child VALUES (2, 1, 0)", ErrorCodes.ValidationFailed, "chk_child_qty")]
    [InlineData("INSERT INTO child VALUES (3, 99, 1)", ErrorCodes.ValidationFailed, "fk_child_parent")]
    [InlineData("INSERT INTO child (id, parent_id) VALUES (4, 1)", ErrorCodes.ValidationFailed, "qty")]
    public async Task Real_constraint_violation_maps_to_catalog_code(string sql, string expected, string? detailField)
    {
        var ex = await FailAsync(sql);

        Assert.True(DatabaseConstraintErrors.TryTranslate(new InvalidOperationException("ef", ex), out var error));
        Assert.Equal(expected, error.Code);
        if (detailField is not null)
        {
            Assert.Equal(detailField, Assert.Single(error.Details!).Field);
        }
    }

    [Fact]
    public async Task Real_trigger_raise_23000_keeps_verbatim_message_text_as_reason()
    {
        const string Text = "Ho so hinh thuc transfer thieu ben tham gia vai buyer";
        var ex = await FailAsync("DO $$ BEGIN RAISE EXCEPTION '" + Text + "' USING ERRCODE = 'integrity_constraint_violation'; END $$");

        Assert.True(DatabaseConstraintErrors.TryTranslate(ex, out var error));
        Assert.Equal(ErrorCodes.CasePartyRoleMissing, error.Code);
        Assert.Equal(Text, error.Reason);
    }

    [Fact]
    public async Task Real_raise_exception_P0001_is_read_like_23000()
    {
        const string Text = "Thoi han thue den 2080-01-01 vuot thoi han su dung dat den 2070-01-01";
        var ex = await FailAsync("DO $$ BEGIN RAISE EXCEPTION '" + Text + "'; END $$");

        Assert.Equal("P0001", ex.SqlState);
        Assert.True(DatabaseConstraintErrors.TryTranslate(ex, out var error));
        Assert.Equal(ErrorCodes.CaseLeaseTermExceedsLandTerm, error.Code);
        Assert.Equal(Text, error.Reason);
    }

    [Fact]
    public async Task Real_serialization_failure_maps_to_stale_version()
    {
        // Hai giao dịch SERIALIZABLE cùng đọc rồi cùng ghi: giao dịch commit sau nhận 40001.
        var ct = TestContext.Current.CancellationToken;
        await using var a = new NpgsqlConnection(pg.ConnectionString);
        await using var b = new NpgsqlConnection(pg.ConnectionString);
        await a.OpenAsync(ct);
        await b.OpenAsync(ct);
        await using var txA = await a.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        await using var txB = await b.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        await RunAsync(a, txA, "SELECT sum(id) FROM parent", ct);
        await RunAsync(b, txB, "SELECT sum(id) FROM parent", ct);
        await RunAsync(a, txA, "INSERT INTO parent VALUES (100)", ct);
        await RunAsync(b, txB, "INSERT INTO parent VALUES (200)", ct);
        await txA.CommitAsync(ct);
        var ex = await Assert.ThrowsAsync<PostgresException>(() => txB.CommitAsync(ct));

        Assert.Equal("40001", ex.SqlState);
        Assert.True(DatabaseConstraintErrors.TryTranslate(ex, out var error));
        Assert.Equal(ErrorCodes.ConflictStaleVersion, error.Code);
    }

    private static async Task RunAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, string sql, CancellationToken ct)
    {
#pragma warning disable CA2100 // Câu lệnh cố định của kiểm thử.
        await using var command = new NpgsqlCommand(sql, connection, transaction);
#pragma warning restore CA2100
        await command.ExecuteNonQueryAsync(ct);
    }
}
