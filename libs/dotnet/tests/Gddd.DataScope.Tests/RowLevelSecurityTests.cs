using Gddd.Errors;
using Gddd.Testing;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gddd.DataScope.Tests;

/// <summary>Tin đã lưu của công dân, ánh xạ một phần bảng transaction.saved_listing thật (không có địa bàn).</summary>
public sealed class SavedListingRow
{
    public Guid CitizenId { get; set; }

    public Guid ListingId { get; set; }
}

/// <summary>Thửa đất qua view công khai shared.public_land_parcel (đọc dưới vai trò gddd_public_read).</summary>
public sealed class PublicParcelRow
{
    public Guid Id { get; set; }

    public string ParcelCode { get; set; } = string.Empty;
}

public sealed class RlsTestContext(DbContextOptions<RlsTestContext> options, IDataScopeAccessor accessor)
    : ScopedDbContext(options, accessor)
{
    public DbSet<CaseRow> Cases => Set<CaseRow>();

    public DbSet<ParcelRow> Parcels => Set<ParcelRow>();

    public DbSet<SavedListingRow> SavedListings => Set<SavedListingRow>();

    public DbSet<PublicParcelRow> PublicParcels => Set<PublicParcelRow>();

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<CaseRow>(b =>
        {
            b.ToTable("transaction_case", "shared");
            b.Property(e => e.Id).HasColumnName("id");
            b.Property(e => e.CaseCode).HasColumnName("case_code");
            b.Property(e => e.AdminUnitCode).HasColumnName("admin_unit_code");
            ScopeByAdminUnit(b);
        });
        modelBuilder.Entity<ParcelRow>(b =>
        {
            b.ToTable("land_parcel", "shared");
            b.Property(e => e.Id).HasColumnName("id");
            b.Property(e => e.ParcelCode).HasColumnName("parcel_code");
            b.Property(e => e.AdminUnitCode).HasColumnName("admin_unit_code");
            ScopeByAdminUnit(b);
        });
        modelBuilder.Entity<SavedListingRow>(b =>
        {
            b.ToTable("saved_listing", "transaction");
            b.HasKey(e => new { e.CitizenId, e.ListingId });
            b.Property(e => e.CitizenId).HasColumnName("citizen_id");
            b.Property(e => e.ListingId).HasColumnName("listing_id");
        });
        modelBuilder.Entity<PublicParcelRow>(b =>
        {
            b.ToView("public_land_parcel", "shared");
            b.HasNoKey();
            b.Property(e => e.Id).HasColumnName("id");
            b.Property(e => e.ParcelCode).HasColumnName("parcel_code");
        });
    }

    public static RlsTestContext Create(string connectionString, DataScopeContext scope)
    {
        var accessor = new DataScopeAccessor();
        accessor.Set(scope);
        return new RlsTestContext(new DbContextOptionsBuilder<RlsTestContext>().UseNpgsql(connectionString).Options, accessor);
    }
}

/// <summary>
/// Dữ liệu giả lập của <see cref="SeededDatabase"/> cộng: hồ sơ xã A do công dân C1 lập. Kiểm thử kết nối
/// bằng tài khoản svc_transaction (không chủ bảng, không BYPASSRLS) như service thật.
/// </summary>
public sealed class ServiceAccountDatabase : IAsyncLifetime
{
    public static readonly Guid CitizenC1 = Guid.Parse("0193b7c2-0000-7000-8000-0000000000c1");

    public SeededDatabase Seeded { get; } = new();

    public string SvcTransaction { get; private set; } = string.Empty;

    public async ValueTask InitializeAsync()
    {
        await Seeded.InitializeAsync();
        await using (var connection = new NpgsqlConnection(Seeded.ConnectionString))
        {
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand(
                "UPDATE shared.transaction_case SET created_by_citizen_id = @c WHERE id = @id", connection);
            command.Parameters.AddWithValue("c", CitizenC1);
            command.Parameters.AddWithValue("id", Seeded.CaseA);
            await command.ExecuteNonQueryAsync();
        }

        SvcTransaction = await Seeded.Postgres.ConnectionStringForRoleAsync("svc_transaction");
    }

    public async ValueTask DisposeAsync() => await Seeded.DisposeAsync();
}

public sealed class RowLevelSecurityTests(ServiceAccountDatabase db) : IClassFixture<ServiceAccountDatabase>
{
    private static readonly Guid OfficerA = Guid.Parse("0193b7c2-0000-7000-8000-0000000000a1");
    private static readonly Guid Admin = Guid.Parse("0193b7c2-0000-7000-8000-0000000000ad");

    private static DataScopeContext OfficerOfA => DataScopeContext.ForOfficer(OfficerA, ["receiving_officer"], false, ["TEST-A"], true);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<string[]> CasesIgnoringLayer1(DataScopeContext scope)
    {
        await using var ctx = RlsTestContext.Create(db.SvcTransaction, scope);
        return await ctx.Cases.IgnoreQueryFilters().Select(c => c.CaseCode).OrderBy(c => c).ToArrayAsync(Ct);
    }

    [Fact]
    public async Task Connection_runs_as_svc_transaction_without_bypassrls()
    {
        await using var ctx = RlsTestContext.Create(db.SvcTransaction, OfficerOfA);
        var row = await ctx.Database
            .SqlQueryRaw<string>("SELECT current_user || ':' || r.rolbypassrls || ':' || r.rolsuper AS \"Value\" FROM pg_roles r WHERE r.rolname = current_user")
            .SingleAsync(Ct);

        Assert.Equal("svc_transaction:false:false", row);
    }

    [Fact]
    public async Task Officer_of_A_does_not_see_case_of_B_even_with_IgnoreQueryFilters()
    {
        Assert.Equal(["CT-TA-001-001"], await CasesIgnoringLayer1(OfficerOfA));

        await using var ctx = RlsTestContext.Create(db.SvcTransaction, OfficerOfA);
        Assert.Null(await ctx.Cases.IgnoreQueryFilters().SingleOrDefaultAsync(c => c.Id == db.Seeded.CaseB, Ct));
        Assert.Equal(["TEST-PA"], await ctx.Parcels.IgnoreQueryFilters().Select(p => p.ParcelCode).ToArrayAsync(Ct));
        // SQL thô cũng đi qua interceptor và chịu chính sách hàng.
        Assert.Equal(1, await ctx.Database.SqlQueryRaw<int>("SELECT count(*)::int AS \"Value\" FROM shared.transaction_case").SingleAsync(Ct));
    }

    [Fact]
    public void Synchronous_query_and_save_are_wrapped_too()
    {
        using var ctx = RlsTestContext.Create(db.SvcTransaction, OfficerOfA);

        var codes = ctx.Cases.IgnoreQueryFilters().Select(c => c.CaseCode).ToArray();
        var caseA = ctx.Cases.Single(c => c.Id == db.Seeded.CaseA);
        ctx.Entry(caseA).Property(c => c.CaseCode).IsModified = true;

        Assert.Equal(["CT-TA-001-001"], codes);
        Assert.Equal(1, ctx.SaveChanges());
    }

    [Fact]
    public async Task Explicit_transaction_gets_session_variables_too()
    {
        await using var ctx = RlsTestContext.Create(db.SvcTransaction, OfficerOfA);
        await using var tx = await ctx.Database.BeginTransactionAsync(Ct);

        var codes = await ctx.Cases.IgnoreQueryFilters().Select(c => c.CaseCode).ToArrayAsync(Ct);
        var kind = await ctx.Database.SqlQueryRaw<string>("SELECT current_setting('app.actor_kind') AS \"Value\"").SingleAsync(Ct);
        var units = await ctx.Database.SqlQueryRaw<string>("SELECT current_setting('app.admin_unit_codes') AS \"Value\"").SingleAsync(Ct);
        await tx.CommitAsync(Ct);

        Assert.Equal(["CT-TA-001-001"], codes);
        Assert.Equal("officer", kind);
        Assert.Equal("{\"TEST-A\"}", units);
    }

    [Fact]
    public async Task Missing_context_sees_zero_rows_and_variables_do_not_leak_across_pooled_transactions()
    {
        // Phiên trước (cùng bể kết nối) đã đặt biến của cán bộ xã A; SET LOCAL hết hạn theo giao dịch.
        Assert.Equal(["CT-TA-001-001"], await CasesIgnoringLayer1(OfficerOfA));

        Assert.Empty(await CasesIgnoringLayer1(DataScopeContext.None));
        await using (var ctx = new RlsTestContext(
            new DbContextOptionsBuilder<RlsTestContext>().UseNpgsql(db.SvcTransaction).Options, new DataScopeAccessor()))
        {
            Assert.Empty(await ctx.Parcels.IgnoreQueryFilters().ToArrayAsync(Ct));
        }

        // Kết nối thô bằng svc_transaction, không đặt biến nào: chính sách hàng đóng mặc định.
        await using var connection = new NpgsqlConnection(db.SvcTransaction);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand("SELECT count(*) FROM shared.transaction_case", connection);
        Assert.Equal(0L, await command.ExecuteScalarAsync(Ct));
    }

    [Fact]
    public async Task System_admin_sees_zero_rows_of_case_content_at_layer_2()
    {
        var admin = DataScopeContext.ForOfficer(Admin, ["system_admin"], true, ["TEST-A", "TEST-B"], true);

        Assert.Equal(["system_admin"], admin.RoleCodes);
        Assert.Empty(await CasesIgnoringLayer1(admin));
        await using var ctx = RlsTestContext.Create(db.SvcTransaction, admin);
        Assert.Empty(await ctx.Parcels.IgnoreQueryFilters().ToArrayAsync(Ct));
    }

    [Fact]
    public async Task Officer_of_A_moving_own_case_to_B_by_raw_sql_is_denied_with_data_scope_code()
    {
        await using var ctx = RlsTestContext.Create(db.SvcTransaction, OfficerOfA);

        var ex = await Assert.ThrowsAnyAsync<Exception>(() => ctx.Database.ExecuteSqlRawAsync(
            "UPDATE shared.transaction_case SET admin_unit_code = 'TEST-B' WHERE case_code = 'CT-TA-001-001'", Ct));

        Assert.True(DatabaseErrors.TryTranslate(ex, out var error), ex.ToString());
        Assert.Equal(ErrorCodes.DataScopeDenied, error.Code);
        Assert.Equal(["CT-TA-001-001"], await CasesIgnoringLayer1(OfficerOfA));
    }

    [Fact]
    public async Task Officer_of_A_cannot_touch_case_of_B_bypassing_layer_1()
    {
        await using var ctx = RlsTestContext.Create(db.SvcTransaction, OfficerOfA);

        var affected = await ctx.Cases.IgnoreQueryFilters()
            .Where(c => c.Id == db.Seeded.CaseB)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.CaseCode, "CT-TB-001-001"), Ct);

        Assert.Equal(0, affected);
    }

    [Fact]
    public async Task Citizen_sees_own_case_only_and_cannot_save_listing_for_another_citizen()
    {
        var citizen = DataScopeContext.ForCitizen(ServiceAccountDatabase.CitizenC1);

        Assert.Equal(["CT-TA-001-001"], await CasesIgnoringLayer1(citizen));
        Assert.Empty(await CasesIgnoringLayer1(DataScopeContext.ForCitizen(Guid.CreateVersion7())));

        await using var ctx = RlsTestContext.Create(db.SvcTransaction, citizen);
        ctx.SavedListings.Add(new SavedListingRow { CitizenId = Guid.CreateVersion7(), ListingId = Guid.CreateVersion7() });
        var ex = await Assert.ThrowsAsync<GdddException>(() => ctx.SaveChangesAsync(Ct));

        Assert.Equal(ErrorCodes.DataScopeDenied, ex.Code);
    }

    [Fact]
    public async Task Write_without_table_grant_maps_to_permission_denied()
    {
        // svc_transaction không có DELETE trên saved_listing (db/README.md, ma trận quyền).
        await using var ctx = RlsTestContext.Create(db.SvcTransaction, DataScopeContext.ForCitizen(ServiceAccountDatabase.CitizenC1));
        ctx.SavedListings.Remove(new SavedListingRow { CitizenId = ServiceAccountDatabase.CitizenC1, ListingId = Guid.CreateVersion7() });

        var ex = await Assert.ThrowsAsync<GdddException>(() => ctx.SaveChangesAsync(Ct));

        Assert.Equal(ErrorCodes.PermissionDenied, ex.Code);
    }

    [Fact]
    public async Task Public_context_reads_only_public_views_under_gddd_public_read()
    {
        await using var ctx = RlsTestContext.Create(db.SvcTransaction, DataScopeContext.Public);

        var parcels = await ctx.PublicParcels.Select(p => p.ParcelCode).OrderBy(c => c).ToArrayAsync(Ct);
        var role = await ctx.Database.SqlQueryRaw<string>("SELECT current_user::text AS \"Value\"").SingleAsync(Ct);
        var ex = await Assert.ThrowsAnyAsync<Exception>(() => ctx.Cases.IgnoreQueryFilters().ToArrayAsync(Ct));

        Assert.Equal(["TEST-PA", "TEST-PB"], parcels);
        Assert.Equal("gddd_public_read", role);
        Assert.True(DatabaseErrors.TryTranslate(ex, out var error), ex.ToString());
        Assert.Equal(ErrorCodes.PermissionDenied, error.Code);
    }

    [Fact]
    public async Task Public_context_cannot_write_at_layer_1()
    {
        await using var ctx = RlsTestContext.Create(db.SvcTransaction, DataScopeContext.Public);
        ctx.SavedListings.Add(new SavedListingRow { CitizenId = Guid.CreateVersion7(), ListingId = Guid.CreateVersion7() });

        var ex = await Assert.ThrowsAsync<GdddException>(() => ctx.SaveChangesAsync(Ct));

        Assert.Equal(ErrorCodes.PermissionDenied, ex.Code);
    }
}

public sealed class DataScopeSessionTests
{
    [Fact]
    public void Values_follow_db_readme_format()
    {
        var officer = DataScopeContext.ForOfficer(
            Guid.Parse("0193b7c2-0000-7000-8000-0000000000a1"), ["unit_leader", "receiving_officer"], false, ["31120", "31117"], true);

        Assert.Equal(
            ["officer", "0193b7c2-0000-7000-8000-0000000000a1", "{\"receiving_officer\",\"unit_leader\"}", "{\"31117\",\"31120\"}", "off", "on"],
            DataScopeSession.Values(officer)!);
        Assert.Equal(["system", "", "{}", "{}", "on", "on"], DataScopeSession.Values(DataScopeContext.ForServiceAccount("nhac-sla"))!);
        Assert.Equal(["public", "", "{}", "{}", "off", "off"], DataScopeSession.Values(DataScopeContext.Public)!);
        Assert.Null(DataScopeSession.Values(DataScopeContext.None));
    }

    [Fact]
    public void City_wide_officer_sends_empty_unit_array()
    {
        var cityWide = DataScopeContext.ForOfficer(Guid.CreateVersion7(), ["unit_leader"], true, ["31117"], true);

        Assert.Equal("{}", DataScopeSession.Values(cityWide)![3]);
        Assert.Equal("on", DataScopeSession.Values(cityWide)![4]);
    }

    [Fact]
    public void Array_literal_escapes_quotes_and_backslashes()
    {
        Assert.Equal("{\"a\\\"b\",\"c\\\\d\"}", DataScopeSession.ArrayLiteral(["a\"b", "c\\d"]));
    }

    [Fact]
    public void Citizen_context_carries_actor_id_and_no_scope()
    {
        var id = Guid.CreateVersion7();
        var citizen = DataScopeContext.ForCitizen(id);

        Assert.Equal(DataScopeKind.Citizen, citizen.Kind);
        Assert.Equal(id, citizen.ActorId);
        Assert.False(citizen.Covers("TEST-A"));
        Assert.Equal(["citizen", id.ToString("D"), "{}", "{}", "off", "off"], DataScopeSession.Values(citizen)!);
        Assert.Throws<ArgumentException>(() => DataScopeContext.ForCitizen(Guid.Empty));
    }
}
