using Gddd.Outbox;
using Identity.Domain;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Npgsql.EntityFrameworkCore.PostgreSQL.Infrastructure;

namespace Identity.Infrastructure;

/// <summary>
/// DbContext của identity-service, ánh xạ đúng tên bảng, cột, enum của db/identity/migrations/V001__init.sql và V004__access_review.sql
/// (enum notification_channel, case_type của db/common). Không sinh migration (migration là của contract-owner).
/// <para>
/// Không kế thừa Gddd.DataScope.ScopedDbContext: schema identity không bật chính sách hàng
/// (db/identity/migrations/V002__access.sql). Phạm vi dữ liệu của danh sách cán bộ áp bằng điều kiện lọc tường
/// minh ở <see cref="IdentityStore"/> (tầng truy vấn, ràng buộc 10).
/// </para>
/// </summary>
public sealed class IdentityDbContext(DbContextOptions<IdentityDbContext> options) : DbContext(options)
{
    /// <summary>Schema của service.</summary>
    public const string Schema = "identity";

    /// <summary>Schema của enum dùng chung.</summary>
    public const string CommonSchema = "common";

    /// <summary>officer.</summary>
    public DbSet<Officer> Officers => Set<Officer>();

    /// <summary>officer_role.</summary>
    public DbSet<OfficerRole> OfficerRoles => Set<OfficerRole>();

    /// <summary>officer_data_scope.</summary>
    public DbSet<OfficerDataScope> DataScopes => Set<OfficerDataScope>();

    /// <summary>officer_assigned_case_type.</summary>
    public DbSet<OfficerAssignedCaseType> AssignedCaseTypes => Set<OfficerAssignedCaseType>();

    /// <summary>officer_session.</summary>
    public DbSet<OfficerSession> Sessions => Set<OfficerSession>();

    /// <summary>officer_second_factor.</summary>
    public DbSet<OfficerSecondFactor> SecondFactors => Set<OfficerSecondFactor>();

    /// <summary>role.</summary>
    public DbSet<Role> Roles => Set<Role>();

    /// <summary>permission.</summary>
    public DbSet<PermissionDefinition> Permissions => Set<PermissionDefinition>();

    /// <summary>role_permission.</summary>
    public DbSet<RoleGrant> RolePermissions => Set<RoleGrant>();

    /// <summary>registry_branch.</summary>
    public DbSet<RegistryBranch> Branches => Set<RegistryBranch>();

    /// <summary>registry_branch_coverage.</summary>
    public DbSet<RegistryBranchCoverage> Coverage => Set<RegistryBranchCoverage>();

    /// <summary>citizen.</summary>
    public DbSet<Citizen> Citizens => Set<Citizen>();

    /// <summary>delegation (uỷ quyền công dân, docs/06 mục 6).</summary>
    public DbSet<Delegation> Delegations => Set<Delegation>();

    /// <summary>consent.</summary>
    public DbSet<Consent> Consents => Set<Consent>();

    /// <summary>organization.</summary>
    public DbSet<Organization> Organizations => Set<Organization>();

    /// <summary>access_review (V004).</summary>
    public DbSet<AccessReview> AccessReviews => Set<AccessReview>();

    /// <summary>personal_data_field_catalog (chỉ đọc, hai cột).</summary>
    public DbSet<PersonalDataField> PersonalDataFields => Set<PersonalDataField>();

    /// <summary>data_subject_request (task T4.2).</summary>
    public DbSet<DataSubjectRequest> DataSubjectRequests => Set<DataSubjectRequest>();

    /// <summary>data_subject_request_action (bất biến, chỉ thêm).</summary>
    public DbSet<DataSubjectRequestAction> DataSubjectRequestActions => Set<DataSubjectRequestAction>();

    /// <summary>Đăng ký enum Postgres cho Npgsql (gọi trong <c>UseNpgsql</c>).</summary>
    public static void MapEnums(NpgsqlDbContextOptionsBuilder npgsql)
    {
        ArgumentNullException.ThrowIfNull(npgsql);
        var translator = SnakeTranslator.Instance;
        npgsql.MapEnum<AccountStatus>("account_status", Schema, translator);
        npgsql.MapEnum<IdentityLevel>("identity_level", Schema, translator);
        npgsql.MapEnum<ConsentPurpose>("consent_purpose", Schema, translator);
        npgsql.MapEnum<ConsentStatus>("consent_status", Schema, translator);
        npgsql.MapEnum<OfficerIdentitySource>("officer_identity_source", Schema, translator);
        npgsql.MapEnum<SecondFactorMethod>("second_factor_method", Schema, translator);
        npgsql.MapEnum<SecondFactorStatus>("second_factor_status", Schema, translator);
        npgsql.MapEnum<OfficerSessionEndReason>("officer_session_end_reason", Schema, translator);
        npgsql.MapEnum<DataSubjectRequestType>("data_subject_request_type", Schema, translator);
        npgsql.MapEnum<DataSubjectRequestStatus>("data_subject_request_status", Schema, translator);
        npgsql.MapEnum<DataSubjectRequestDueBasis>("data_subject_request_due_basis", Schema, translator);
        npgsql.MapEnum<DataSubjectRequestActionCode>("data_subject_request_action_code", Schema, translator);
        npgsql.MapEnum<DelegationStatus>("delegation_status", Schema, translator);
        npgsql.MapEnum<DocumentSignatureStatus>("document_signature_status", CommonSchema, translator);
        npgsql.MapEnum<NotificationChannel>("notification_channel", CommonSchema, translator);
        npgsql.MapEnum<CaseType>("case_type", CommonSchema, translator);
    }

    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ConfigureOutbox(Schema);

        modelBuilder.Entity<Officer>(b =>
        {
            b.ToTable("officer");
            b.HasKey(e => e.Id);
            b.Property(e => e.Version).IsConcurrencyToken();
        });
        modelBuilder.Entity<OfficerRole>(b => b.ToTable("officer_role").HasKey(e => e.Id));
        modelBuilder.Entity<OfficerDataScope>(b => b.ToTable("officer_data_scope").HasKey(e => e.Id));
        modelBuilder.Entity<OfficerAssignedCaseType>(b => b.ToTable("officer_assigned_case_type").HasKey(e => new { e.OfficerId, e.CaseType }));
        modelBuilder.Entity<OfficerSession>(b => b.ToTable("officer_session").HasKey(e => e.Sid));
        modelBuilder.Entity<OfficerSecondFactor>(b => b.ToTable("officer_second_factor").HasKey(e => e.Id));
        modelBuilder.Entity<Role>(b => b.ToTable("role").HasKey(e => e.Code));
        modelBuilder.Entity<PermissionDefinition>(b => b.ToTable("permission").HasKey(e => e.Code));
        modelBuilder.Entity<RoleGrant>(b => b.ToTable("role_permission").HasKey(e => new { e.RoleCode, e.PermissionCode }));
        modelBuilder.Entity<RegistryBranch>(b => b.ToTable("registry_branch").HasKey(e => e.Id));
        modelBuilder.Entity<RegistryBranchCoverage>(b => b.ToTable("registry_branch_coverage").HasKey(e => new { e.BranchId, e.AdminUnitCode }));
        modelBuilder.Entity<Citizen>(b =>
        {
            b.ToTable("citizen");
            b.HasKey(e => e.Id);
            b.Property(e => e.Version).IsConcurrencyToken();
        });
        modelBuilder.Entity<Delegation>(b =>
        {
            b.ToTable("delegation");
            b.HasKey(e => e.Id);
            b.Property(e => e.Version).IsConcurrencyToken();
        });
        modelBuilder.Entity<Consent>(b =>
        {
            b.ToTable("consent");
            b.HasKey(e => e.Id);
            b.Property(e => e.Version).IsConcurrencyToken();
        });
        modelBuilder.Entity<Organization>(b => b.ToTable("organization").HasKey(e => e.Id));
        modelBuilder.Entity<PersonalDataField>(b => b.ToTable("personal_data_field_catalog").HasKey(e => e.Code));
        modelBuilder.Entity<AccessReview>(b =>
        {
            b.ToTable("access_review");
            b.HasKey(e => e.Id);
            b.Property(e => e.Version).IsConcurrencyToken();
        });

        modelBuilder.Entity<DataSubjectRequest>(b =>
        {
            b.ToTable("data_subject_request");
            b.HasKey(e => e.Id);
            b.Property(e => e.Version).IsConcurrencyToken();
            b.Ignore(e => e.IsOpen);
        });
        modelBuilder.Entity<DataSubjectRequestAction>(b => b.ToTable("data_subject_request_action").HasKey(e => e.Id));

        // Tên cột snake_case của tên thuộc tính, đúng như lược đồ (NationalIdEnc → national_id_enc).
        foreach (var entity in modelBuilder.Model.GetEntityTypes().Where(e => e.ClrType.Namespace == typeof(Officer).Namespace))
        {
            foreach (var property in entity.GetProperties())
            {
                property.SetColumnName(EnumText.ToSnake(property.Name));
                if (property.ClrType == typeof(Guid) && property.IsPrimaryKey())
                {
                    property.ValueGenerated = Microsoft.EntityFrameworkCore.Metadata.ValueGenerated.Never;
                }
            }
        }
    }

    private sealed class SnakeTranslator : INpgsqlNameTranslator
    {
        public static SnakeTranslator Instance { get; } = new();

        public string TranslateTypeName(string clrName) => EnumText.ToSnake(clrName);

        public string TranslateMemberName(string clrName) => EnumText.ToSnake(clrName);
    }
}
