using System.Text.Json.Nodes;
using Gddd.Errors;
using Microsoft.EntityFrameworkCore;
using Transaction.Domain;

namespace Transaction.Application;

/// <summary>Danh mục: ma trận tương thích, mẫu lý do từ chối, gợi ý hình thức còn mở được trên một thửa đất.</summary>
public sealed class CatalogQueries(ITransactionDb db, ActorContext actor)
{
    /// <summary>GET /transaction-type-compatibility và bản quản trị: đủ 25 cặp kèm meta.</summary>
    public async Task<(JsonArray Data, JsonObject Meta)> CompatibilityAsync(CancellationToken cancellationToken)
    {
        var rows = await db.Compatibility.AsNoTracking().OrderBy(r => r.TypeA).ThenBy(r => r.TypeB).ToListAsync(cancellationToken);
        var (loaded, symmetric) = CompatibilityMatrix.Inspect([.. rows.Select(ToRule)]);
        var data = new JsonArray([.. rows.Select(r => (JsonNode)new JsonObject
        {
            ["type_a"] = EnumText.Of(r.TypeA),
            ["type_b"] = EnumText.Of(r.TypeB),
            ["is_compatible"] = r.IsCompatible,
            ["requires_disjoint_area"] = r.RequiresDisjointArea,
            ["reason"] = r.Reason,
            ["legal_basis"] = r.LegalBasis,
            ["approved_by_label"] = r.ApprovedByLabel,
            ["approved_at"] = Json.Day(r.ApprovedAt),
            ["version"] = r.Version,
        })]);
        return (data, new JsonObject { ["total_items"] = rows.Count, ["loaded_pairs"] = loaded, ["matrix_is_symmetric"] = symmetric });
    }

    /// <summary>GET /admin/reject-reasons.</summary>
    public async Task<PageResult> RejectReasonsAsync(int page, int pageSize, CancellationToken cancellationToken)
    {
        actor.Require(Permissions.CaseRead);
        var query = db.RejectReasons.AsNoTracking().Where(r => r.IsActive);
        var total = await query.CountAsync(cancellationToken);
        var rows = await query.OrderBy(r => r.SortOrder).ThenBy(r => r.Code).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken);
        return new PageResult([.. rows.Select(r => (JsonNode)new JsonObject
        {
            ["code"] = r.Code,
            ["name"] = r.Name,
            ["description"] = r.Description,
            ["legal_basis"] = r.LegalBasis,
            ["related_condition"] = r.RelatedCondition is { } rc ? EnumText.Of(rc) : null,
            ["is_appealable"] = r.IsAppealable,
            ["appeal_days"] = r.AppealDays,
            ["remediation_hint"] = r.RemediationHint,
            ["sort_order"] = r.SortOrder,
            ["is_active"] = r.IsActive,
        })], total);
    }

    /// <summary>
    /// GET /case-procedures (task T2.C3, công khai): bước áp dụng theo hình thức và thời hạn đọc từ system_setting
    /// (ngày làm việc). Bước không có khoá thời hạn trả sla_working_days = null, không tự đặt số.
    /// </summary>
    public async Task<JsonObject> ProcedureAsync(CaseType caseType, CancellationToken cancellationToken) =>
        Procedure(caseType, await CaseSettings.LoadAsync(db, cancellationToken));

    /// <summary>Dựng CaseProcedure.</summary>
    public static JsonObject Procedure(CaseType caseType, CaseSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return new JsonObject
        {
            ["case_type"] = EnumText.Of(caseType),
            ["steps"] = new JsonArray([.. CaseProcedure.Steps(caseType).Select(step => (JsonNode)new JsonObject
            {
                ["step_no"] = step.StepNo,
                ["step_label"] = step.StepLabel,
                ["applies"] = step.Applies,
                ["sla_working_days"] = step.Applies ? SlaDays(step.StepNo, settings) : null,
                ["handled_by"] = step.HandledBy,
            })]),
        };
    }

    // docs/01 mục 7.1: chỉ bước 2, 3, 4, 7 có khoá thời hạn theo ngày làm việc.
    private static int? SlaDays(int stepNo, CaseSettings s) => stepNo switch
    {
        2 => s.ReceiveDays,
        3 => s.VerifyDays,
        4 => s.PublishDays,
        7 => s.RegisterDays,
        _ => null,
    };

    /// <summary>
    /// AllowedCaseTypes của thửa <paramref name="parcelId"/> trong phạm vi người gọi (tiến trình hệ thống cho đường
    /// công dân, cán bộ theo phạm vi cho đường quản trị). Thửa ngoài phạm vi thì NOT_FOUND.
    /// </summary>
    public async Task<JsonObject> AllowedCaseTypesAsync(Guid? parcelId, string? parcelCode, CancellationToken cancellationToken)
    {
        var parcels = db.Parcels.AsNoTracking();
        var parcel = parcelId is { } pid
            ? await parcels.FirstOrDefaultAsync(p => p.Id == pid, cancellationToken)
            : await parcels.FirstOrDefaultAsync(p => p.ParcelCode == parcelCode, cancellationToken);
        if (parcel is null)
        {
            throw new GdddException(ErrorCodes.NotFound);
        }

        var closed = CaseStore.ClosedOrDraft;
        var open = await db.Cases.AsNoTracking()
            .Where(c => c.ParcelId == parcel.Id && !closed.Contains(c.State))
            .OrderBy(c => c.SubmittedAt)
            .Select(c => new
            {
                c.CaseCode,
                c.CaseType,
                c.State,
                c.IsPartial,
                c.PartialAreaM2,
                c.PartialDescription,
                // QT-LD5: ngày kết thúc hợp đồng thuê khi đã khai.
                LeaseTo = db.LeaseDetails.Where(l => l.CaseId == c.Id).Select(l => (DateOnly?)l.LeaseTo).FirstOrDefault(),
            })
            .ToListAsync(cancellationToken);
        var rules = await db.Compatibility.AsNoTracking().ToListAsync(cancellationToken);
        var refs = open.Select(o => new OpenCaseRef(o.CaseCode, o.CaseType, o.State, o.IsPartial, o.PartialAreaM2)).ToList();
        var allowed = CompatibilityMatrix.Evaluate([.. rules.Select(ToRule)], refs, parcel.AreaM2);
        var committed = open.Where(o => o.IsPartial).Sum(o => o.PartialAreaM2 ?? 0m);
        return new JsonObject
        {
            ["parcel_code"] = parcel.ParcelCode,
            ["area_m2"] = parcel.AreaM2,
            ["trade_status"] = EnumText.Of(parcel.TradeStatus),
            ["committed_partial_area_m2"] = committed,
            ["remaining_partial_area_m2"] = Math.Max(0m, parcel.AreaM2 - committed),
            ["open_cases"] = new JsonArray([.. open.Select(o => (JsonNode)new JsonObject
            {
                ["case_code"] = o.CaseCode,
                ["case_type"] = EnumText.Of(o.CaseType),
                ["state"] = EnumText.Of(o.State),
                ["is_partial"] = o.IsPartial,
                ["partial_area_m2"] = Json.Number(o.PartialAreaM2),
                ["partial_description"] = o.PartialDescription,
                ["lease_to"] = o.CaseType == CaseType.Lease ? Json.Day(o.LeaseTo) : null,
            })]),
            ["allowed"] = new JsonArray([.. allowed.Select(a => (JsonNode)new JsonObject
            {
                ["case_type"] = EnumText.Of(a.CaseType),
                ["allowed"] = a.Allowed,
                ["requires_partial"] = a.RequiresPartial,
                ["max_partial_area_m2"] = Json.Number(a.MaxPartialAreaM2),
                ["reason"] = a.Reason,
                ["blocking_case_code"] = a.BlockingCaseCode,
            })]),
        };
    }

    /// <summary>
    /// Bản của công dân: bỏ mã hồ sơ đang mở của người khác và phần diện tích đã bị ràng buộc (endpoint quản trị mới
    /// có hai thông tin này, docs/04 GET /admin/parcels/{id}/allowed-case-types).
    /// </summary>
    public static JsonObject ForCitizen(JsonObject view)
    {
        ArgumentNullException.ThrowIfNull(view);
        view.Remove("committed_partial_area_m2");
        if (view["open_cases"] is JsonArray openCases)
        {
            foreach (var item in openCases.OfType<JsonObject>())
            {
                item.Remove("case_code");
            }
        }

        if (view["allowed"] is JsonArray allowed)
        {
            foreach (var item in allowed.OfType<JsonObject>())
            {
                item["blocking_case_code"] = null;
            }
        }

        return view;
    }

    private static CompatibilityRule ToRule(TransactionTypeCompatibility r) => new(r.TypeA, r.TypeB, r.IsCompatible, r.RequiresDisjointArea, r.Reason);
}
