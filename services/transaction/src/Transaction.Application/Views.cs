using System.Text.Json.Nodes;
using Transaction.Domain;

namespace Transaction.Application;

/// <summary>Dựng thân phản hồi theo lược đồ trong contracts/openapi/transaction-service.openapi.yaml và common.yaml.</summary>
public static class Views
{
    /// <summary>OfficerRef: chỉ có mã; identity-service chưa có RPC tra họ tên cán bộ (ghi ở báo cáo).</summary>
    public static JsonNode? OfficerRef(Guid? id) => id is { } g ? new JsonObject { ["id"] = g.ToString("D") } : null;

    /// <summary>AdminUnitRef.</summary>
    public static JsonObject AdminUnitRef(string code, AdminUnitInfo? unit = null)
    {
        var node = new JsonObject { ["code"] = code, ["name"] = unit?.Name };
        if (unit is not null)
        {
            node["level"] = unit.Level;
            node["legacy_province_code"] = unit.LegacyProvinceCode;
        }

        return node;
    }

    /// <summary>VerificationCheck.</summary>
    public static JsonNode VerificationCheck(VerificationCheck v)
    {
        ArgumentNullException.ThrowIfNull(v);
        var node = new JsonObject
        {
            ["condition_code"] = EnumText.Of(v.ConditionCode),
            ["legal_clause"] = v.LegalClause,
            ["result"] = EnumText.Of(v.Result),
            ["source_reference"] = v.SourceReference,
            ["is_preliminary"] = v.IsPreliminary,
            ["data_source"] = EnumText.Of(v.DataSource),
            ["evidence_note"] = v.EvidenceNote,
            ["related_restriction_id"] = Json.Id(v.RelatedRestrictionId),
            ["checked_at"] = Json.Time(v.CheckedAt),
            ["version"] = v.Version,
        };
        if (v.Id != Guid.Empty)
        {
            node["id"] = v.Id.ToString("D");
        }

        if (v.CheckedBy is { } by)
        {
            node["checked_by"] = OfficerRef(by);
        }

        return node;
    }

    /// <summary>VerificationCheckPublic (không nguồn nội bộ, không người kiểm).</summary>
    public static JsonNode VerificationCheckPublic(VerificationCheck v)
    {
        ArgumentNullException.ThrowIfNull(v);
        return new JsonObject
        {
            ["condition_code"] = EnumText.Of(v.ConditionCode),
            ["legal_clause"] = v.LegalClause,
            ["result"] = EnumText.Of(v.Result),
            ["source_reference"] = v.SourceReference,
        };
    }

    /// <summary>SupplementaryCheck.</summary>
    public static JsonNode Supplementary(SupplementaryOutcome s)
    {
        ArgumentNullException.ThrowIfNull(s);
        return new JsonObject
        {
            ["check_code"] = s.CheckCode,
            ["legal_clause"] = s.LegalClause,
            ["result"] = EnumText.Of(s.Result),
            ["data_source"] = EnumText.Of(s.DataSource),
            ["source_reference"] = s.SourceReference,
            ["evidence_note"] = null,
            ["checked_at"] = null,
        };
    }

    /// <summary>SupplementaryCheck từ bản đã lưu (transaction.supplementary_check).</summary>
    public static JsonNode Supplementary(SupplementaryCheck s)
    {
        ArgumentNullException.ThrowIfNull(s);
        var node = new JsonObject
        {
            ["check_code"] = EnumText.Of(s.CheckCode),
            ["legal_clause"] = s.LegalClause,
            ["result"] = EnumText.Of(s.Result),
            ["data_source"] = EnumText.Of(s.DataSource),
            ["source_reference"] = s.SourceReference,
            ["evidence_note"] = s.EvidenceNote,
            ["checked_at"] = Json.Time(s.CheckedAt),
        };
        if (s.CheckedBy is { } by)
        {
            node["checked_by"] = OfficerRef(by);
        }

        return node;
    }

    /// <summary>SupplementaryCheckPublic.</summary>
    public static JsonNode SupplementaryPublic(SupplementaryOutcome s, DateTimeOffset checkedAt)
    {
        ArgumentNullException.ThrowIfNull(s);
        return new JsonObject
        {
            ["check_code"] = s.CheckCode,
            ["legal_clause"] = s.LegalClause,
            ["result"] = EnumText.Of(s.Result),
            ["source_reference"] = s.SourceReference,
            ["checked_at"] = Json.Time(checkedAt),
        };
    }

    /// <summary>CaseParty (chỉ số định danh đã che), phía cán bộ: is_me luôn false.</summary>
    public static JsonNode Party(CaseParty p) => Party(p, null);

    /// <summary>CaseParty; <paramref name="me"/> là công dân đang đăng nhập (is_me, QT-ID6b).</summary>
    public static JsonNode Party(CaseParty p, Guid? me)
    {
        ArgumentNullException.ThrowIfNull(p);
        var node = new JsonObject
        {
            ["id"] = p.Id.ToString("D"),
            ["role"] = EnumText.Of(p.Role),
            ["party_kind"] = EnumText.Of(p.PartyKind),
            ["full_name"] = p.FullName,
            ["national_id_masked"] = p.NationalIdMasked,
            ["phone_masked"] = p.PhoneMasked,
            ["vneid_verified"] = p.VneidVerified,
            ["vneid_verified_at"] = Json.Time(p.VneidVerifiedAt),
            ["owner_match_status"] = p.OwnerMatchStatus,
            ["share_pct"] = Json.Number(p.SharePct),
            ["share_area_m2"] = Json.Number(p.ShareAreaM2),
            ["relation_to_subject"] = p.RelationToSubject,
            ["signed_at"] = Json.Time(p.SignedAt),
            ["is_me"] = me is not null && p.CitizenId == me,
            ["is_minor"] = p.IsMinor,
            ["resides_abroad"] = p.ResidesAbroad,
            ["tax_code"] = p.TaxCode,
            ["representative_name"] = p.RepresentativeName,
            ["head_office_address"] = p.HeadOfficeAddress,
        };
        if (p.ResidenceAdminUnitCode is { } unit)
        {
            node["residence_admin_unit"] = AdminUnitRef(unit);
        }

        return node;
    }

    /// <summary>SupplementRequest.</summary>
    public static JsonObject Supplement(SupplementRequest s, CaseState caseState)
    {
        ArgumentNullException.ThrowIfNull(s);
        return new JsonObject
        {
            ["id"] = s.Id.ToString("D"),
            ["case_id"] = s.CaseId.ToString("D"),
            ["requested_by"] = OfficerRef(s.RequestedBy),
            ["requested_document_types"] = Json.Strings(s.RequestedDocumentTypes),
            ["reason_text"] = s.ReasonText,
            ["requested_at"] = Json.Time(s.RequestedAt),
            ["due_at"] = Json.Time(s.DueAt),
            ["status"] = EnumText.Of(s.Status),
            ["fulfilled_at"] = Json.Time(s.FulfilledAt),
            ["sla_paused"] = s.Status == SupplementStatus.Open,
            ["case_state"] = EnumText.Of(caseState),
            ["version"] = s.Version,
        };
    }

    /// <summary>CaseTimelineEntry.</summary>
    public static JsonNode Timeline(CaseStateHistory h, RejectReason? reason)
    {
        ArgumentNullException.ThrowIfNull(h);
        return new JsonObject
        {
            ["id"] = h.Id.ToString("D"),
            ["from_state"] = h.FromState is { } f ? EnumText.Of(f) : null,
            ["to_state"] = EnumText.Of(h.ToState),
            ["action_code"] = h.ActionCode,
            ["actor_kind"] = h.ActorKind,
            ["actor_label"] = h.ActorKind switch
            {
                "officer" => "Cán bộ",
                "citizen" => "Công dân",
                _ => "Hệ thống",
            },
            ["actor_role_code"] = h.ActorRoleCode,
            ["reason_text"] = h.ReasonText,
            ["reject_reason"] = h.RejectReasonCode is { } code
                ? new JsonObject { ["code"] = code, ["name"] = reason?.Name ?? code, ["legal_basis"] = h.LegalBasisSnapshot ?? reason?.LegalBasis ?? string.Empty }
                : null,
            ["changed_fields"] = null,
            ["is_internal_note"] = h.IsInternalNote,
            ["occurred_at"] = Json.Time(h.OccurredAt),
        };
    }

    /// <summary>CaseRiskFlag.</summary>
    public static JsonNode RiskFlag(CaseRiskFlag f)
    {
        ArgumentNullException.ThrowIfNull(f);
        return new JsonObject
        {
            ["id"] = f.Id.ToString("D"),
            ["flag_code"] = EnumText.Of(f.FlagCode),
            ["severity"] = f.Severity,
            ["message"] = f.Message,
            ["detected_value"] = Json.ParseObject(f.DetectedValue),
            ["threshold_value"] = Json.ParseObject(f.ThresholdValue),
            ["status"] = EnumText.Of(f.Status),
            ["detected_at"] = Json.Time(f.DetectedAt),
        };
    }

    /// <summary>CaseStateResult.</summary>
    public static JsonObject StateResult(TransactionCase c, Guid? auditLogId) => new()
    {
        ["id"] = c.Id.ToString("D"),
        ["case_code"] = c.CaseCode,
        ["state"] = EnumText.Of(c.State),
        ["step_no"] = (int)c.StepNo,
        ["current_step_due_at"] = Json.Time(c.CurrentStepDueAt),
        ["sla_paused"] = CaseStateMachine.PausesSla(c.State),
        ["audit_log_id"] = Json.Id(auditLogId),
        ["version"] = c.Version,
    };

    /// <summary>ParcelRestriction.</summary>
    public static JsonNode Restriction(RestrictionInfo r)
    {
        ArgumentNullException.ThrowIfNull(r);
        return new JsonObject
        {
            ["id"] = r.Id.ToString("D"),
            ["document_no"] = r.DocumentNo,
            ["restriction_type"] = r.RestrictionType,
            ["issuing_authority"] = r.IssuingAuthority,
            ["issued_date"] = Json.Day(r.IssuedDate),
            ["effective_from"] = Json.Day(r.EffectiveFrom),
            ["effective_to"] = Json.Day(r.EffectiveTo),
            ["status"] = r.Status,
            ["impact"] = r.Impact,
            ["affected_area_m2"] = Json.Number(r.AffectedAreaM2),
            ["affects_condition"] = Json.Strings(r.AffectsCondition.Select(EnumText.Of)),
            ["source"] = r.Source,
            ["last_checked_at"] = Json.Time(r.LastCheckedAt),
        };
    }

    /// <summary>CaseDocument.</summary>
    public static JsonNode Document(CaseDocumentInfo d)
    {
        ArgumentNullException.ThrowIfNull(d);
        return new JsonObject
        {
            ["id"] = d.Id.ToString("D"),
            ["document_type"] = new JsonObject { ["code"] = d.DocumentTypeCode },
            ["file_name"] = d.FileName,
            ["version_no"] = d.VersionNo,
            ["size_bytes"] = d.SizeBytes,
            ["mime_type"] = d.MimeType,
            ["signature_status"] = d.SignatureStatus,
            ["review_status"] = d.ReviewStatus,
            ["review_note"] = d.ReviewNote,
            // QT-RT11 (G-04 V4 lần 2): destroyed_at luôn có mặt (null khi chưa tiêu huỷ); tệp đã tiêu huỷ không có
            // đường tải. transaction-service không giữ khoá lưu và không xin URL cho giấy tờ hồ sơ nên download_url null.
            ["download_url"] = null,
            ["destroyed_at"] = Json.Time(d.DestroyedAt),
            ["uploaded_at"] = Json.Time(d.UploadedAt),
            ["version"] = d.Version,
        };
    }
}
