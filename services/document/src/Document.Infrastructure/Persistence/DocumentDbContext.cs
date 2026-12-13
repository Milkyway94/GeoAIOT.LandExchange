using Gddd.DataScope;
using Gddd.Document.Domain;
using Gddd.Outbox;
using Microsoft.EntityFrameworkCore;
using Npgsql.EntityFrameworkCore.PostgreSQL.Infrastructure;

namespace Gddd.Document.Infrastructure.Persistence;

/// <summary>
/// DbContext của document-service, đúng tên bảng, cột của db/document/migrations/V001__init.sql, V003__version_head_withdraw.sql, V004__officer_signature_verification.sql. Không sinh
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

    /// <summary>Ánh xạ enum Postgres (đúng schema của db/).</summary>
    public static void ConfigureNpgsql(NpgsqlDbContextOptionsBuilder npgsql)
    {
        ArgumentNullException.ThrowIfNull(npgsql);
        npgsql.MapEnum<CaseType>("case_type", "common");
        npgsql.MapEnum<DocumentSignatureStatus>("document_signature_status", "common");
        npgsql.MapEnum<DocumentReviewStatus>("document_review_status", Schema);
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
            b.Ignore(e => e.IsWithdrawn);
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

        modelBuilder.ConfigureOutbox(Schema);
    }
}
