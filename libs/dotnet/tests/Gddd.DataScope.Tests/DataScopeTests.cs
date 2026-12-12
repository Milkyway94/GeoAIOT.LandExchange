using Gddd.Errors;
using Gddd.Identity.V1;
using Gddd.Testing;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gddd.DataScope.Tests;

/// <summary>Hồ sơ giao dịch, ánh xạ một phần bảng shared.transaction_case thật.</summary>
public sealed class CaseRow : IAdminUnitScoped, ICaseContent
{
    public Guid Id { get; set; }

    public string CaseCode { get; set; } = string.Empty;

    public string AdminUnitCode { get; set; } = string.Empty;
}

/// <summary>Thửa đất, ánh xạ một phần bảng shared.land_parcel thật; có địa bàn nhưng không đánh dấu nội dung hồ sơ.</summary>
public sealed class ParcelRow : IAdminUnitScoped
{
    public Guid Id { get; set; }

    public string ParcelCode { get; set; } = string.Empty;

    public string AdminUnitCode { get; set; } = string.Empty;
}

public sealed class ScopedTestContext(DbContextOptions<ScopedTestContext> options, IDataScopeAccessor accessor)
    : ScopedDbContext(options, accessor)
{
    public DbSet<CaseRow> Cases => Set<CaseRow>();

    public DbSet<ParcelRow> Parcels => Set<ParcelRow>();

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
    }

    public static ScopedTestContext Create(string connectionString, DataScopeContext scope)
    {
        var accessor = new DataScopeAccessor();
        accessor.Set(scope);
        return new ScopedTestContext(new DbContextOptionsBuilder<ScopedTestContext>().UseNpgsql(connectionString).Options, accessor);
    }
}

/// <summary>Context thiếu khai báo bộ lọc cho thực thể có phạm vi: phải không dựng được mô hình.</summary>
public sealed class ForgetfulContext(DbContextOptions<ForgetfulContext> options, IDataScopeAccessor accessor)
    : ScopedDbContext(options, accessor)
{
    protected override void ConfigureModel(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<CaseRow>(b => b.ToTable("transaction_case", "shared"));
}

/// <summary>
/// Hai phường giả lập TEST-A, TEST-B (dữ liệu giả lập, không phải đơn vị hành chính thật), mỗi
/// phường một thửa và một hồ sơ nháp, nạp vào lược đồ thật của db/.
/// </summary>
public sealed class SeededDatabase : IAsyncLifetime
{
    public PostgresDatabase Postgres { get; } = new();

    public Guid CaseA { get; private set; }

    public Guid CaseB { get; private set; }

    public string ConnectionString => Postgres.ConnectionString;

    public async ValueTask InitializeAsync()
    {
        await Postgres.InitializeAsync();
        await using var connection = new NpgsqlConnection(Postgres.ConnectionString);
        await connection.OpenAsync();
        const string sql = """
            INSERT INTO land_parcel.admin_unit (code, name, short_code, level, parent_code, status, valid_from) VALUES
              ('TEST-A', 'Phường A (dữ liệu giả lập)', 'TA', 'ward', '92', 'active', '2025-07-01'),
              ('TEST-B', 'Xã B (dữ liệu giả lập)', 'TB', 'commune', '92', 'active', '2025-07-01');
            INSERT INTO shared.land_parcel (parcel_code, map_sheet_no, parcel_no, admin_unit_code, land_type_code, area_m2, term_type) VALUES
              ('TEST-PA', '1', '1', 'TEST-A', 'ODT', 100.00, 'indefinite'),
              ('TEST-PB', '1', '1', 'TEST-B', 'ODT', 200.00, 'indefinite');
            INSERT INTO shared.transaction_case (case_code, case_type, parcel_id, admin_unit_code)
              SELECT 'CT-TA-001-001', 'transfer', id, 'TEST-A' FROM shared.land_parcel WHERE parcel_code = 'TEST-PA';
            INSERT INTO shared.transaction_case (case_code, case_type, parcel_id, admin_unit_code)
              SELECT 'CT-TB-001-001', 'transfer', id, 'TEST-B' FROM shared.land_parcel WHERE parcel_code = 'TEST-PB';
            """;
        await using (var command = new NpgsqlCommand(sql, connection))
        {
            await command.ExecuteNonQueryAsync();
        }

        await using var read = new NpgsqlCommand("SELECT id, admin_unit_code FROM shared.transaction_case WHERE case_code LIKE 'CT-T_-001-001'", connection);
        await using var reader = await read.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            if (reader.GetString(1) == "TEST-A")
            {
                CaseA = reader.GetGuid(0);
            }
            else
            {
                CaseB = reader.GetGuid(0);
            }
        }
    }

    public async ValueTask DisposeAsync() => await Postgres.DisposeAsync();
}

public sealed class DataScopeQueryTests(SeededDatabase db) : IClassFixture<SeededDatabase>
{
    private static readonly Guid OfficerA = Guid.Parse("0193b7c2-0000-7000-8000-0000000000a1");
    private static readonly Guid OfficerB = Guid.Parse("0193b7c2-0000-7000-8000-0000000000b1");
    private static readonly Guid Admin = Guid.Parse("0193b7c2-0000-7000-8000-0000000000ad");

    private static DataScopeContext OfficerOfA => DataScopeContext.ForOfficer(OfficerA, ["receiving_officer"], false, ["TEST-A"], true);

    private static DataScopeContext OfficerOfB => DataScopeContext.ForOfficer(OfficerB, ["receiving_officer"], false, ["TEST-B"], true);

    private async Task<string[]> VisibleCaseCodes(DataScopeContext scope)
    {
        await using var ctx = ScopedTestContext.Create(db.ConnectionString, scope);
        return await ctx.Cases.Select(c => c.CaseCode).OrderBy(c => c).ToArrayAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Officer_of_unit_A_does_not_see_case_of_unit_B()
    {
        Assert.Equal(["CT-TA-001-001"], await VisibleCaseCodes(OfficerOfA));

        await using var ctx = ScopedTestContext.Create(db.ConnectionString, OfficerOfA);
        var caseB = await ctx.Cases.FindAsync([db.CaseB], TestContext.Current.CancellationToken);
        var caseBByQuery = await ctx.Cases.Where(c => c.Id == db.CaseB).SingleOrDefaultAsync(TestContext.Current.CancellationToken);

        // Ngoài phạm vi thì như không tồn tại: tầng API trả 404, không trả 403 (docs/06 mục 7.1).
        Assert.Null(caseB);
        Assert.Null(caseBByQuery);
        Assert.Equal(["TEST-PA"], await ctx.Parcels.Select(p => p.ParcelCode).ToArrayAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Officer_of_unit_B_sees_only_unit_B()
    {
        Assert.Equal(["CT-TB-001-001"], await VisibleCaseCodes(OfficerOfB));
    }

    [Fact]
    public async Task Filter_is_in_sql_not_in_memory()
    {
        await using var ctx = ScopedTestContext.Create(db.ConnectionString, OfficerOfA);

        var sql = ctx.Cases.ToQueryString();

        Assert.Contains("admin_unit_code", sql, StringComparison.Ordinal);
        Assert.Contains("ANY", sql, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task City_wide_officer_and_service_account_see_both()
    {
        var cityWide = DataScopeContext.ForOfficer(OfficerA, ["unit_leader"], true, [], true);

        Assert.Equal(["CT-TA-001-001", "CT-TB-001-001"], await VisibleCaseCodes(cityWide));
        Assert.Equal(["CT-TA-001-001", "CT-TB-001-001"], await VisibleCaseCodes(DataScopeContext.ForServiceAccount("nhac-sla")));
    }

    [Fact]
    public async Task System_admin_cannot_query_case_content_even_if_scope_rows_say_city_wide()
    {
        // Gán sai: system_admin có phạm vi toàn thành phố và cờ xem nội dung. Tầng truy vấn vẫn chặn (ràng buộc 9).
        var admin = DataScopeContext.ForOfficer(Admin, ["system_admin"], true, ["TEST-A", "TEST-B"], true);

        Assert.Empty(await VisibleCaseCodes(admin));
        await using var ctx = ScopedTestContext.Create(db.ConnectionString, admin);
        Assert.Null(await ctx.Cases.FindAsync([db.CaseA], TestContext.Current.CancellationToken));
        Assert.Empty(await ctx.Parcels.ToArrayAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task System_admin_from_identity_access_context_sees_nothing()
    {
        var response = new GetOfficerAccessContextResponse
        {
            OfficerId = Admin.ToString("D"),
            AccountStatus = AccountStatus.Active,
            IsCityWide = true,
            CanViewCaseContent = true,
        };
        response.Roles.Add(new OfficerRole { RoleCode = "system_admin", CanViewCaseContent = false });

        var scope = DataScopeContext.FromAccessContext(response);

        Assert.False(scope.CanViewCaseContent);
        Assert.Empty(await VisibleCaseCodes(scope));
    }

    [Fact]
    public async Task Access_context_of_officer_maps_effective_units()
    {
        var response = new GetOfficerAccessContextResponse
        {
            OfficerId = OfficerA.ToString("D"),
            AccountStatus = AccountStatus.Active,
            CanViewCaseContent = true,
        };
        response.Roles.Add(new OfficerRole { RoleCode = "verification_officer", CanViewCaseContent = true });
        response.EffectiveAdminUnitCodes.Add("TEST-A");

        Assert.Equal(["CT-TA-001-001"], await VisibleCaseCodes(DataScopeContext.FromAccessContext(response)));
    }

    [Fact]
    public async Task Locked_account_or_missing_context_sees_nothing()
    {
        var locked = new GetOfficerAccessContextResponse
        {
            OfficerId = OfficerA.ToString("D"),
            AccountStatus = AccountStatus.Locked,
            IsCityWide = true,
            CanViewCaseContent = true,
        };

        Assert.Same(DataScopeContext.None, DataScopeContext.FromAccessContext(locked));
        Assert.Empty(await VisibleCaseCodes(DataScopeContext.None));
        await using var ctx = new ScopedTestContext(
            new DbContextOptionsBuilder<ScopedTestContext>().UseNpgsql(db.ConnectionString).Options, new DataScopeAccessor());
        Assert.Empty(await ctx.Parcels.ToArrayAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Officer_of_A_cannot_write_case_of_B()
    {
        await using var ctx = ScopedTestContext.Create(db.ConnectionString, OfficerOfA);
        var entry = ctx.Cases.Attach(new CaseRow { Id = db.CaseB, CaseCode = "CT-TB-001-001", AdminUnitCode = "TEST-B" });
        entry.Property(c => c.CaseCode).IsModified = true;

        var ex = await Assert.ThrowsAsync<GdddException>(() => ctx.SaveChangesAsync(TestContext.Current.CancellationToken));

        Assert.Equal(ErrorCodes.DataScopeDenied, ex.Code);
    }

    [Fact]
    public async Task Officer_of_A_cannot_move_case_into_or_out_of_scope()
    {
        await using (var ctx = ScopedTestContext.Create(db.ConnectionString, OfficerOfA))
        {
            var caseA = await ctx.Cases.SingleAsync(c => c.Id == db.CaseA, TestContext.Current.CancellationToken);
            caseA.AdminUnitCode = "TEST-B";
            var ex = await Assert.ThrowsAsync<GdddException>(() => ctx.SaveChangesAsync(TestContext.Current.CancellationToken));
            Assert.Equal(ErrorCodes.DataScopeDenied, ex.Code);
        }

        await using (var ctx = ScopedTestContext.Create(db.ConnectionString, OfficerOfA))
        {
            var entry = ctx.Cases.Attach(new CaseRow { Id = db.CaseB, CaseCode = "CT-TB-001-001", AdminUnitCode = "TEST-B" });
            entry.Entity.AdminUnitCode = "TEST-A";
            entry.Property(c => c.AdminUnitCode).IsModified = true;
            var ex = await Assert.ThrowsAsync<GdddException>(() => ctx.SaveChangesAsync(TestContext.Current.CancellationToken));
            Assert.Equal(ErrorCodes.DataScopeDenied, ex.Code);
        }
    }

    [Fact]
    public async Task System_admin_cannot_write_case_content()
    {
        var admin = DataScopeContext.ForOfficer(Admin, ["system_admin"], true, [], true);
        await using var ctx = ScopedTestContext.Create(db.ConnectionString, admin);
        ctx.Cases.Attach(new CaseRow { Id = db.CaseA, CaseCode = "CT-TA-001-001", AdminUnitCode = "TEST-A" })
            .Property(c => c.CaseCode).IsModified = true;

        var ex = await Assert.ThrowsAsync<GdddException>(() => ctx.SaveChangesAsync(TestContext.Current.CancellationToken));

        Assert.Equal(ErrorCodes.PermissionDenied, ex.Code);
    }

    [Fact]
    public async Task Officer_of_A_can_update_own_case()
    {
        await using var ctx = ScopedTestContext.Create(db.ConnectionString, OfficerOfA);
        var caseA = await ctx.Cases.SingleAsync(c => c.Id == db.CaseA, TestContext.Current.CancellationToken);
        caseA.CaseCode = "CT-TA-001-001";
        ctx.Entry(caseA).Property(c => c.CaseCode).IsModified = true;

        Assert.Equal(1, await ctx.SaveChangesAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Model_without_declared_filter_fails_to_build()
    {
        using var ctx = new ForgetfulContext(
            new DbContextOptionsBuilder<ForgetfulContext>().UseNpgsql("Host=khong-ket-noi;Database=x").Options, new DataScopeAccessor());

        var ex = Assert.Throws<InvalidOperationException>(() => ctx.Model);

        Assert.Contains(ScopedDbContext.FilterName, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Accessor_cannot_be_changed_within_a_request()
    {
        var accessor = new DataScopeAccessor();
        accessor.Set(DataScopeContext.ForServiceAccount("x"));

        Assert.Throws<InvalidOperationException>(() => accessor.Set(DataScopeContext.None));
    }
}
