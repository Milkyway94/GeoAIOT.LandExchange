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
            "INSERT INTO parent VALUES (1); INSERT INTO child VALUES (1, 1, 1);" +
            // Bản thu nhỏ của ba đối tượng db/transaction V007 (cùng tên ràng buộc, cùng thông điệp trigger).
            "CREATE TABLE reject_reason (code text PRIMARY KEY, is_active boolean NOT NULL," +
            " CONSTRAINT chk_reject_not_return_group CHECK (code <> 'supplement_expired' OR NOT is_active));" +
            "INSERT INTO reject_reason VALUES ('supplement_expired', false), ('ho_so_sai', true), ('cu', false);" +
            "CREATE TABLE case_state_history (id int PRIMARY KEY, from_state text, to_state text NOT NULL, action_code text NOT NULL, reject_reason_code text," +
            " CONSTRAINT chk_csh_reject_to_rejected CHECK (action_code <> 'reject' OR to_state = 'rejected')," +
            " CONSTRAINT chk_csh_return_to_returned CHECK (action_code <> 'return' OR to_state = 'returned')," +
            " CONSTRAINT chk_csh_returned_not_reject CHECK (to_state <> 'returned' OR from_state IS NOT DISTINCT FROM 'returned'" +
            "   OR (action_code = 'return' AND reject_reason_code IS NULL)));" +
            "CREATE FUNCTION guard_reject_reason_active() RETURNS trigger LANGUAGE plpgsql AS $f$ BEGIN" +
            " IF NOT EXISTS (SELECT 1 FROM reject_reason r WHERE r.code = NEW.reject_reason_code AND r.is_active) THEN" +
            " RAISE EXCEPTION 'case_state_history: ly do tu choi % khong con hieu luc hoac thuoc nhom tra lai (returned)', NEW.reject_reason_code" +
            " USING ERRCODE = 'check_violation'; END IF; RETURN NEW; END; $f$;" +
            "CREATE TRIGGER trg_csh_reject_reason_active BEFORE INSERT ON case_state_history FOR EACH ROW" +
            " WHEN (NEW.action_code = 'reject') EXECUTE FUNCTION guard_reject_reason_active();",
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
    public async Task Real_v007_reject_not_return_group_maps_to_is_active_return_group()
    {
        var ex = await FailAsync("UPDATE reject_reason SET is_active = true WHERE code = 'supplement_expired'");

        Assert.Equal("chk_reject_not_return_group", ex.ConstraintName);
        Assert.True(DatabaseConstraintErrors.TryTranslate(new InvalidOperationException("ef", ex), out var error));
        Assert.Equal(ErrorCodes.ValidationFailed, error.Code);
        Assert.Equal(new ErrorDetail("is_active", "return_group"), Assert.Single(error.Details!));
        Assert.Equal("chk_reject_not_return_group", error.Reason);
    }

    [Theory]
    [InlineData("cu")]
    [InlineData("supplement_expired")]
    public async Task Real_v007_inactive_reject_reason_trigger_maps_to_reject_reason_required(string code)
    {
        var ex = await FailAsync(
            "INSERT INTO case_state_history VALUES (1, 'verifying', 'rejected', 'reject', '" + code + "')");

        Assert.Equal("23514", ex.SqlState);
        Assert.Null(ex.ConstraintName);
        Assert.True(DatabaseConstraintErrors.TryTranslate(new InvalidOperationException("ef", ex), out var error));
        Assert.Equal(ErrorCodes.CaseRejectReasonRequired, error.Code);
        Assert.Equal(422, error.Definition.HttpStatus);
        Assert.Equal(new ErrorDetail("reject_reason_code", "inactive"), Assert.Single(error.Details!));
    }

    [Theory]
    [InlineData("INSERT INTO case_state_history VALUES (2, 'received', 'verifying', 'reject', 'ho_so_sai')", "chk_csh_reject_to_rejected")]
    [InlineData("INSERT INTO case_state_history VALUES (3, 'awaiting_supplement', 'rejected', 'return', NULL)", "chk_csh_return_to_returned")]
    [InlineData("INSERT INTO case_state_history VALUES (4, 'awaiting_supplement', 'returned', 'expire', NULL)", "chk_csh_returned_not_reject")]
    public async Task Real_v007_case_history_shape_violation_is_internal_error(string sql, string constraint)
    {
        var ex = await FailAsync(sql);

        Assert.Equal(constraint, ex.ConstraintName);
        Assert.True(DatabaseConstraintErrors.TryTranslate(new InvalidOperationException("ef", ex), out var error));
        Assert.Equal(ErrorCodes.InternalError, error.Code);
        Assert.Equal(500, error.Definition.HttpStatus);
        Assert.Equal(constraint, error.Reason);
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
