using Gddd.DataScope;
using Gddd.Document.Domain;
using Gddd.Outbox;
using Microsoft.EntityFrameworkCore;
using Npgsql.EntityFrameworkCore.PostgreSQL.Infrastructure;

namespace Gddd.Document.Infrastructure.Persistence;

/// <summary>
/// DbContext của document-service, đúng tên bảng, cột của db/document/migrations/V001__init.sql, V003__version_head_withdraw.sql, V004__officer_signature_verification.sql, V006__remote_signing.sql, V007__retention_hold_history.sql (kể cả retention_policy, retention_due_item, document_template, document_template_version của V001, task T4.3). Không sinh
/// migration (migration thuộc contract-owner). Kế thừa <see cref="ScopedDbContext"/>: case_document là nội
/// dung hồ sơ (<see cref="ICaseContent"/>), ngữ cảnh không xem được nội dung hồ sơ (system_admin) không thấy
/// và không ghi được bản ghi nào; lớp 2 là chính sách hàng p_case_document_content, p_case_document_citizen
/// (db/document/migrations/V002__access.sql).
/// <para>
/// Chưa lọc theo địa bàn ở lớp 1 và lớp 2 vì case_document không mang mã phường, xã
/// (CẦN CHỐT: T1.C1-DOC-SCOPE trong V002__access.sql). Đường dẫn REST hiện có không cho cán bộ đọc
/// case_document; gRPC chạy bằng tài khoản dịch vụ, transaction-service tự lọc hồ sơ theo phạm vi.
/// </para>
/// </summary>
public sealed class DocumentDbContext(DbContextOptions<DocumentDbContext> options, IDataScopeAccessor scope)
    : ScopedDbContext(options, scope)
{
    /// <summary>Schema của service.</summary>
    public const string Schema = "document";

    /// <summary>document_type.</summary>
    public DbSet<DocumentType> DocumentTypes => Set<DocumentType>();

    /// <summary>case_document.</summary>
    public DbSet<CaseDocument> CaseDocuments => Set<CaseDocument>();

    /// <summary>officer_signature_verification (V004): nội dung thao tác nghiệp vụ, bất biến.</summary>
    public DbSet<OfficerSignatureVerification> OfficerSignatureVerifications => Set<OfficerSignatureVerification>();

    /// <summary>signer_certificate_binding (V006): gắn chứng thư cá nhân với tài khoản cán bộ.</summary>
    public DbSet<SignerCertificateBinding> SignerCertificateBindings => Set<SignerCertificateBinding>();

    /// <summary>signing_request (V006): yêu cầu ký từ xa; chỉ người ký và tiến trình nền đọc được (p_sr_read).</summary>
    public DbSet<SigningRequest> SigningRequests => Set<SigningRequest>();

    /// <summary>retention_policy (V001): danh mục thời hạn lưu trữ, không phải nội dung hồ sơ.</summary>
    public DbSet<RetentionPolicy> RetentionPolicies => Set<RetentionPolicy>();

    /// <summary>retention_due_item (V001, V007): lọc địa bàn tường minh trong RetentionStore và chính sách hàng p_rdi_*.</summary>
    public DbSet<RetentionDueItem> RetentionDueItems => Set<RetentionDueItem>();

    /// <summary>retention_policy_history (V007): chỉ đọc.</summary>
    public DbSet<RetentionPolicyVersion> RetentionPolicyHistory => Set<RetentionPolicyVersion>();

    /// <summary>retention_legal_hold (V007): lọc địa bàn tường minh trong RetentionStore và chính sách hàng p_rlh_*.</summary>
    public DbSet<RetentionLegalHold> RetentionLegalHolds => Set<RetentionLegalHold>();

    /// <summary>document_template (V001).</summary>
    public DbSet<DocumentTemplate> DocumentTemplates => Set<DocumentTemplate>();

    /// <summary>document_template_version (V001).</summary>
    public DbSet<DocumentTemplateVersion> DocumentTemplateVersions => Set<DocumentTemplateVersion>();

    /// <summary>Ánh xạ enum Postgres (đúng schema của db/).</summary>
    public static void ConfigureNpgsql(NpgsqlDbContextOptionsBuilder npgsql)
    {
        ArgumentNullException.ThrowIfNull(npgsql);
        npgsql.MapEnum<CaseType>("case_type", "common");
        npgsql.MapEnum<DocumentSignatureStatus>("document_signature_status", "common");
        npgsql.MapEnum<DocumentReviewStatus>("document_review_status", Schema);
        npgsql.MapEnum<RetentionStartEvent>("retention_start_event", Schema);
        npgsql.MapEnum<RetentionExpiryAction>("retention_expiry_action", Schema);
        npgsql.MapEnum<RetentionDueStatus>("retention_due_status", Schema);
        npgsql.MapEnum<DocumentTemplateKind>("document_template_kind", Schema);
        npgsql.MapEnum<PublishableContentStatus>("publishable_content_status", "common");
    }

    /// <inheritdoc />
    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.HasDefaultSchema(Schema);

        modelBuilder.Entity<DocumentType>(b =>
        {
            b.ToTable("document_type");
            b.HasKey(e => e.Code);
            b.Property(e => e.Code).HasColumnName("code");
            b.Property(e => e.Name).HasColumnName("name");
            b.Property(e => e.AppliesToCaseTypes).HasColumnName("applies_to_case_types").HasColumnType("common.case_type[]");
            b.Property(e => e.IsRequired).HasColumnName("is_required");
            b.Property(e => e.RequiresDigitalSignature).HasColumnName("requires_digital_signature");
            b.Property(e => e.RequiresNotarization).HasColumnName("requires_notarization");
            b.Property(e => e.MaxFileSizeMb).HasColumnName("max_file_size_mb");
            b.Property(e => e.AllowedMimeTypes).HasColumnName("allowed_mime_types");
            b.Property(e => e.LegalBasis).HasColumnName("legal_basis");
            b.Property(e => e.SortOrder).HasColumnName("sort_order");
            b.Property(e => e.IsActive).HasColumnName("is_active");
            b.Property(e => e.RetentionPolicyCode).HasColumnName("retention_policy_code");
            b.Property(e => e.Version).HasColumnName("version").IsConcurrencyToken();
            b.Ignore(e => e.MaxFileSizeBytes);
        });

        modelBuilder.Entity<CaseDocument>(b =>
        {
            b.ToTable("case_document");
            b.HasKey(e => e.Id);
            ScopeAsCaseContent(b);
            b.Property(e => e.Id).HasColumnName("id").ValueGeneratedNever();
            b.Property(e => e.CaseId).HasColumnName("case_id");
            b.Property(e => e.DocumentTypeCode).HasColumnName("document_type_code");
            b.Property(e => e.VersionNo).HasColumnName("version_no");
            b.Property(e => e.SupersedesId).HasColumnName("supersedes_id");
            b.Property(e => e.FileName).HasColumnName("file_name");
            b.Property(e => e.StorageKey).HasColumnName("storage_key");
            b.Property(e => e.MimeType).HasColumnName("mime_type");
            b.Property(e => e.SizeBytes).HasColumnName("size_bytes");
            b.Property(e => e.Sha256).HasColumnName("sha256");
            b.Property(e => e.SignatureStatus).HasColumnName("signature_status").HasColumnType("common.document_signature_status");
            b.Property(e => e.SignatureInfo).HasColumnName("signature_info").HasColumnType("jsonb");
            b.Property(e => e.OcrConfidence).HasColumnName("ocr_confidence").HasColumnType("numeric(5,2)");
            b.Property(e => e.ReviewStatus).HasColumnName("review_status").HasColumnType("document.document_review_status");
            b.Property(e => e.ReviewNote).HasColumnName("review_note");
            b.Property(e => e.ReviewedBy).HasColumnName("reviewed_by");
            b.Property(e => e.ReviewedAt).HasColumnName("reviewed_at");
            b.Property(e => e.SupplementRequestId).HasColumnName("supplement_request_id");
            b.Property(e => e.UploadedByCitizenId).HasColumnName("uploaded_by_citizen_id");
            b.Property(e => e.UploadedByOfficerId).HasColumnName("uploaded_by_officer_id");
            b.Property(e => e.UploadedAt).HasColumnName("uploaded_at");
            b.Property(e => e.Version).HasColumnName("version").IsConcurrencyToken();
            b.Property(e => e.WithdrawnAt).HasColumnName("withdrawn_at");
            b.Property(e => e.WithdrawnByCitizenId).HasColumnName("withdrawn_by_citizen_id");
            b.Property(e => e.DestroyedAt).HasColumnName("destroyed_at");
            b.Property(e => e.DestroyedByDueItemId).HasColumnName("destroyed_by_due_item_id");
            b.Ignore(e => e.IsWithdrawn);
            b.Ignore(e => e.IsDestroyed);
        });

        modelBuilder.Entity<OfficerSignatureVerification>(b =>
        {
            b.ToTable("officer_signature_verification");
            b.HasKey(e => e.Id);
            ScopeAsCaseContent(b);
            b.Property(e => e.Id).HasColumnName("id").ValueGeneratedNever();
            b.Property(e => e.SignatureId).HasColumnName("signature_id");
            b.Property(e => e.CertificateSerial).HasColumnName("certificate_serial");
            b.Property(e => e.OfficerId).HasColumnName("officer_id");
            b.Property(e => e.CitizenId).HasColumnName("citizen_id");
            b.Property(e => e.ActionCode).HasColumnName("action_code");
            b.Property(e => e.TargetType).HasColumnName("target_type");
            b.Property(e => e.TargetId).HasColumnName("target_id");
            b.Property(e => e.TargetVersion).HasColumnName("target_version");
            b.Property(e => e.SignedDigest).HasColumnName("signed_digest");
            b.Property(e => e.CanonicalJson).HasColumnName("canonical_json");
            b.Property(e => e.CanonicalSha256).HasColumnName("canonical_sha256");
            b.Property(e => e.CanonicalizationVersion).HasColumnName("canonicalization_version");
            b.Property(e => e.IsValid).HasColumnName("is_valid");
            b.Property(e => e.FailureReason).HasColumnName("failure_reason");
            b.Property(e => e.Evidence).HasColumnName("evidence").HasColumnType("jsonb");
            b.Property(e => e.SignedAt).HasColumnName("signed_at");
            b.Property(e => e.CheckedAt).HasColumnName("checked_at");
        });

        ConfigureRemoteSigning(modelBuilder);
        ConfigureRetention(modelBuilder);
        ConfigureTemplates(modelBuilder);
        modelBuilder.ConfigureOutbox(Schema);
    }

    // V001 mục 10.14, 10.15: danh mục và mục đến hạn không phải nội dung hồ sơ (chỉ siêu dữ liệu, nhãn tham chiếu).
    private static void ConfigureRetention(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<RetentionPolicy>(b =>
        {
            b.ToTable("retention_policy");
            b.HasKey(e => e.Code);
            b.Property(e => e.Code).HasColumnName("code");
            b.Property(e => e.Name).HasColumnName("name");
            b.Property(e => e.DocumentGroup).HasColumnName("document_group");
            b.Property(e => e.RetentionMonths).HasColumnName("retention_months");
            b.Property(e => e.IsPermanent).HasColumnName("is_permanent");
            b.Property(e => e.StartEvent).HasColumnName("start_event").HasColumnType("document.retention_start_event");
            b.Property(e => e.ActionOnExpiry).HasColumnName("action_on_expiry").HasColumnType("document.retention_expiry_action");
            b.Property(e => e.LegalBasis).HasColumnName("legal_basis");
            b.Property(e => e.EffectiveFrom).HasColumnName("effective_from");
            b.Property(e => e.EffectiveTo).HasColumnName("effective_to");
            b.Property(e => e.UpdatedBy).HasColumnName("updated_by");
            b.Property(e => e.Version).HasColumnName("version").IsConcurrencyToken();
            b.Ignore(e => e.AllowsDestruction);
        });

        modelBuilder.Entity<RetentionDueItem>(b =>
        {
            b.ToTable("retention_due_item");
            b.HasKey(e => e.Id);
            b.Property(e => e.Id).HasColumnName("id").ValueGeneratedNever();
            b.Property(e => e.PolicyCode).HasColumnName("policy_code");
            b.Property(e => e.TargetType).HasColumnName("target_type");
            b.Property(e => e.TargetId).HasColumnName("target_id");
            b.Property(e => e.TargetLabel).HasColumnName("target_label");
            b.Property(e => e.AdminUnitCode).HasColumnName("admin_unit_code");
            b.Property(e => e.RegistryBranchId).HasColumnName("registry_branch_id");
            b.Property(e => e.RetentionStartedAt).HasColumnName("retention_started_at");
            b.Property(e => e.RetentionExpiredAt).HasColumnName("retention_expired_at");
            b.Property(e => e.Status).HasColumnName("status").HasColumnType("document.retention_due_status");
            b.Property(e => e.LegalHold).HasColumnName("legal_hold");
            b.Property(e => e.LegalHoldReason).HasColumnName("legal_hold_reason");
            b.Property(e => e.LegalHoldSetBy).HasColumnName("legal_hold_set_by");
            b.Property(e => e.LegalHoldSetAt).HasColumnName("legal_hold_set_at");
            b.Property(e => e.LegalHoldReleasedBy).HasColumnName("legal_hold_released_by");
            b.Property(e => e.LegalHoldReleasedAt).HasColumnName("legal_hold_released_at");
            b.Property(e => e.LegalHoldReleaseReason).HasColumnName("legal_hold_release_reason");
            b.Property(e => e.LegalHoldId).HasColumnName("legal_hold_id");

            // Khoá ngoại retention_due_item_legal_hold_id_fkey (V007): khai báo để EF chèn cờ giữ lại trước khi cập nhật
            // các mục trỏ tới nó trong cùng SaveChanges (đặt cờ, QT-RT9).
            b.HasOne<RetentionLegalHold>().WithMany().HasForeignKey(e => e.LegalHoldId).OnDelete(DeleteBehavior.Restrict);
            b.Property(e => e.PolicyVersion).HasColumnName("policy_version");
            b.Property(e => e.ConfirmedByOfficerId).HasColumnName("confirmed_by_officer_id");
            b.Property(e => e.ConfirmedAt).HasColumnName("confirmed_at");
            b.Property(e => e.DecisionDocumentNo).HasColumnName("decision_document_no");
            b.Property(e => e.DestructionReason).HasColumnName("destruction_reason");
            b.Property(e => e.DestroyedAt).HasColumnName("destroyed_at");
            b.Property(e => e.Version).HasColumnName("version").IsConcurrencyToken();
        });

        // V007: lịch sử phiên bản danh mục (chỉ đọc; trigger ghi) và cờ giữ lại mức hồ sơ (chính sách hàng p_rlh_*).
        modelBuilder.Entity<RetentionPolicyVersion>(b =>
        {
            b.ToTable("retention_policy_history");
            b.HasKey(e => e.Id);
            b.Property(e => e.Id).HasColumnName("id");
            b.Property(e => e.PolicyCode).HasColumnName("policy_code");
            b.Property(e => e.PolicyVersion).HasColumnName("policy_version");
            b.Property(e => e.Operation).HasColumnName("operation");
            b.Property(e => e.Name).HasColumnName("name");
            b.Property(e => e.DocumentGroup).HasColumnName("document_group");
            b.Property(e => e.RetentionMonths).HasColumnName("retention_months");
            b.Property(e => e.IsPermanent).HasColumnName("is_permanent");
            b.Property(e => e.StartEvent).HasColumnName("start_event").HasColumnType("document.retention_start_event");
            b.Property(e => e.ActionOnExpiry).HasColumnName("action_on_expiry").HasColumnType("document.retention_expiry_action");
            b.Property(e => e.LegalBasis).HasColumnName("legal_basis");
            b.Property(e => e.EffectiveFrom).HasColumnName("effective_from");
            b.Property(e => e.EffectiveTo).HasColumnName("effective_to");
            b.Property(e => e.ChangedBy).HasColumnName("changed_by");
            b.Property(e => e.ChangedAt).HasColumnName("changed_at");
        });

        modelBuilder.Entity<RetentionLegalHold>(b =>
        {
            b.ToTable("retention_legal_hold");
            b.HasKey(e => e.Id);
            b.Property(e => e.Id).HasColumnName("id").ValueGeneratedNever();
            b.Property(e => e.CaseId).HasColumnName("case_id");
            b.Property(e => e.CaseCode).HasColumnName("case_code");
            b.Property(e => e.AdminUnitCode).HasColumnName("admin_unit_code");
            b.Property(e => e.Reason).HasColumnName("reason");
            b.Property(e => e.BasisDocumentNo).HasColumnName("basis_document_no");
            b.Property(e => e.SetByOfficerId).HasColumnName("set_by_officer_id");
            b.Property(e => e.SetAt).HasColumnName("set_at");
            b.Property(e => e.ReleasedByOfficerId).HasColumnName("released_by_officer_id");
            b.Property(e => e.ReleasedAt).HasColumnName("released_at");
            b.Property(e => e.ReleaseReason).HasColumnName("release_reason");
            b.Property(e => e.Version).HasColumnName("version").IsConcurrencyToken();
            b.Ignore(e => e.IsActive);
        });
    }

    // V001 mục 10.16, 10.17: biểu mẫu là văn bản của cơ quan, không phải nội dung hồ sơ.
    private static void ConfigureTemplates(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<DocumentTemplate>(b =>
        {
            b.ToTable("document_template");
            b.HasKey(e => e.Code);
            b.Property(e => e.Code).HasColumnName("code");
            b.Property(e => e.Name).HasColumnName("name");
            b.Property(e => e.Kind).HasColumnName("kind").HasColumnType("document.document_template_kind");
            b.Property(e => e.Description).HasColumnName("description");
            b.Property(e => e.Status).HasColumnName("status").HasColumnType("common.publishable_content_status");
            b.Property(e => e.PublishedVersionNo).HasColumnName("published_version_no");
            b.Property(e => e.PublishedAt).HasColumnName("published_at");
            b.Property(e => e.Version).HasColumnName("version").IsConcurrencyToken();
        });

        modelBuilder.Entity<DocumentTemplateVersion>(b =>
        {
            b.ToTable("document_template_version");
            b.HasKey(e => e.Id);
            b.Property(e => e.Id).HasColumnName("id").ValueGeneratedNever();
            b.Property(e => e.TemplateCode).HasColumnName("template_code");
            b.Property(e => e.VersionNo).HasColumnName("version_no");
            b.Property(e => e.Body).HasColumnName("body");
            b.Property(e => e.Placeholders).HasColumnName("placeholders");
            b.Property(e => e.SampleData).HasColumnName("sample_data").HasColumnType("jsonb");
            b.Property(e => e.Status).HasColumnName("status").HasColumnType("common.publishable_content_status");
            b.Property(e => e.ChangeNote).HasColumnName("change_note");
            b.Property(e => e.DraftedByOfficerId).HasColumnName("drafted_by_officer_id");
            b.Property(e => e.DraftedAt).HasColumnName("drafted_at");
            b.Property(e => e.PublishedByOfficerId).HasColumnName("published_by_officer_id");
            b.Property(e => e.PublishedAt).HasColumnName("published_at");
            b.Property(e => e.EffectiveFrom).HasColumnName("effective_from");
            b.Property(e => e.WithdrawnByOfficerId).HasColumnName("withdrawn_by_officer_id");
            b.Property(e => e.WithdrawnAt).HasColumnName("withdrawn_at");
            b.Property(e => e.WithdrawReason).HasColumnName("withdraw_reason");
            b.Property(e => e.Version).HasColumnName("version").IsConcurrencyToken();
        });
    }

    // V006: không gắn bộ lọc phạm vi theo địa bàn (hai bảng không mang mã phường, xã); truy vấn lọc theo người ký,
    // chính sách hàng p_sr_*, p_scb_* là lớp 2.
    private static void ConfigureRemoteSigning(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<SignerCertificateBinding>(b =>
        {
            b.ToTable("signer_certificate_binding");
            b.HasKey(e => e.Id);
            b.Property(e => e.Id).HasColumnName("id").ValueGeneratedNever();
            b.Property(e => e.OfficerId).HasColumnName("officer_id");
            b.Property(e => e.ProviderCode).HasColumnName("provider_code");
            b.Property(e => e.ProviderSignerRef).HasColumnName("provider_signer_ref");
            b.Property(e => e.CertificateSerial).HasColumnName("certificate_serial");
            b.Property(e => e.CertificateIssuer).HasColumnName("certificate_issuer");
            b.Property(e => e.CertificateSubject).HasColumnName("certificate_subject");
            b.Property(e => e.CertificateValidFrom).HasColumnName("certificate_valid_from");
            b.Property(e => e.CertificateValidTo).HasColumnName("certificate_valid_to");
            b.Property(e => e.Status).HasColumnName("status");
            b.Property(e => e.DeclaredBy).HasColumnName("declared_by");
            b.Property(e => e.DeclaredAt).HasColumnName("declared_at");
            b.Property(e => e.DeclareReason).HasColumnName("declare_reason");
            b.Property(e => e.RevokedBy).HasColumnName("revoked_by");
            b.Property(e => e.RevokedAt).HasColumnName("revoked_at");
            b.Property(e => e.RevokeReason).HasColumnName("revoke_reason");
            b.Property(e => e.Version).HasColumnName("version").IsConcurrencyToken();
            b.Ignore(e => e.IsActive);
        });

        modelBuilder.Entity<SigningRequest>(b =>
        {
            b.ToTable("signing_request");
            b.HasKey(e => e.Id);
            b.Property(e => e.Id).HasColumnName("id").ValueGeneratedNever();
            b.Property(e => e.OfficerId).HasColumnName("officer_id");
            b.Property(e => e.CitizenId).HasColumnName("citizen_id");
            b.Property(e => e.BindingId).HasColumnName("binding_id");
            b.Property(e => e.ProviderCode).HasColumnName("provider_code");
            b.Property(e => e.ProviderRequestRef).HasColumnName("provider_request_ref");
            b.Property(e => e.ActionCode).HasColumnName("action_code");
            b.Property(e => e.TargetType).HasColumnName("target_type");
            b.Property(e => e.TargetId).HasColumnName("target_id");
            b.Property(e => e.TargetVersion).HasColumnName("target_version");
            b.Property(e => e.CanonicalJson).HasColumnName("canonical_json");
            b.Property(e => e.SignedDigest).HasColumnName("signed_digest");
            b.Property(e => e.CanonicalizationVersion).HasColumnName("canonicalization_version");
            b.Property(e => e.DisplayText).HasColumnName("display_text");
            b.Property(e => e.Status).HasColumnName("status");
            b.Property(e => e.StatusReason).HasColumnName("status_reason");
            b.Property(e => e.SignatureId).HasColumnName("signature_id");
            b.Property(e => e.CertificateSerial).HasColumnName("certificate_serial");
            b.Property(e => e.SignedAt).HasColumnName("signed_at");
            b.Property(e => e.ExpiresAt).HasColumnName("expires_at");
            b.Property(e => e.CreatedAt).HasColumnName("created_at");
            b.Property(e => e.CompletedAt).HasColumnName("completed_at");
            b.Property(e => e.Version).HasColumnName("version").IsConcurrencyToken();
            b.Ignore(e => e.IsPending);
            b.Ignore(e => e.Signer);
        });
    }
}
