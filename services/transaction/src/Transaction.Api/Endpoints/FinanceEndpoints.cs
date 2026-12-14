using System.Globalization;
using System.Text.Json.Nodes;
using Gddd.Errors;
using Microsoft.Extensions.Caching.Distributed;
using Transaction.Api.Auth;
using Transaction.Application;
using Transaction.Domain;

namespace Transaction.Api.Endpoints;

/// <summary>
/// Tài chính và đặt cọc (docs/04 mục 3.9, contracts/openapi/transaction-service.openapi.yaml). Quyền chi tiết kiểm trong
/// tầng ứng dụng (FinanceQueries, PaymentCommands, EscrowCommands, ReconciliationService), không trông vào gateway.
/// </summary>
internal static class FinanceEndpoints
{
    public static void MapFinanceEndpoints(this IEndpointRouteBuilder app)
    {
        MapCitizen(app.MapGroup("/api/v1").AsCitizen());
        MapOfficer(app.MapGroup("/api/v1/admin").AsOfficer());
    }

    private static void MapCitizen(RouteGroupBuilder g)
    {
        g.MapGet("/cases/{id:guid}/fees", async (Guid id, HttpContext http, FinanceQueries q) => Http.Data(await q.FeesAsync(id, http.RequestAborted)));

        g.MapGet("/cases/{id:guid}/fee-estimate", async (Guid id, HttpContext http, FinanceQueries q) => Http.Data(await q.FeeEstimateAsync(id, http.RequestAborted)));

        g.MapPost("/payment-orders", async (HttpContext http, PaymentCommands commands, ActorContext actor, IDistributedCache cache) =>
        {
            var key = IdempotencyGuard.RequireKey(http);
            var body = await Http.BodyAsync(http);
            var guard = new IdempotencyGuard(cache);
            var scope = actor.Label + ":payment-order";
            if (await guard.ReplayAsync(http, scope, key, body) is { } replay)
            {
                return replay;
            }

            Http.RequireOnly(body, "case_id", "fee_item_ids", "method");
            var ids = Http.Strings(body, "fee_item_ids") ?? throw Required("fee_item_ids");
            if (ids.Count == 0)
            {
                throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("fee_item_ids", "min_items")]);
            }

            var input = new CreateOrderInput(
                Http.Uuid(body, "case_id") ?? throw Required("case_id"),
                [.. ids.Select(s => Guid.TryParse(s, out var g) ? g : throw Http.Invalid("fee_item_ids"))],
                Http.Enum<PaymentMethod>(Http.Str(body, "method"), "method") ?? throw Required("method"),
                key);
            var result = await commands.CreateOrderAsync(input, http.RequestAborted);
            var data = FinanceViews.Order(result.Order, result.RedirectUrl);
            await guard.StoreAsync(http, scope, key, body, data);
            return Http.Data(data, StatusCodes.Status201Created, Http.ETag(result.Order.Version));
        });

        g.MapGet("/payment-orders/{id:guid}", async (Guid id, HttpContext http, FinanceQueries q) => Http.Data(await q.OrderAsync(id, http.RequestAborted)));

        g.MapPost("/payment-orders/{id:guid}/transactions", async (Guid id, HttpContext http, PaymentCommands commands, ActorContext actor, IDistributedCache cache) =>
        {
            var key = IdempotencyGuard.RequireKey(http);
            var body = await Http.BodyAsync(http);
            var guard = new IdempotencyGuard(cache);
            var scope = actor.Label + ":payment-transaction:" + id.ToString("N");
            if (await guard.ReplayAsync(http, scope, key, body) is { } replay)
            {
                return replay;
            }

            Http.RequireOnly(body, "channel_name", "return_url");
            var returnUrl = Http.Str(body, "return_url");
            if (returnUrl is not null && !Uri.TryCreate(returnUrl, UriKind.Absolute, out _))
            {
                throw Http.Invalid("return_url");
            }

            var result = await commands.StartTransactionAsync(id, Http.RequiredStr(body, "channel_name"), returnUrl, key, http.RequestAborted);
            var data = FinanceViews.Transaction(result.Transaction, result.RedirectUrl);
            await guard.StoreAsync(http, scope, key, body, data);
            return Http.Data(data, StatusCodes.Status201Created, Http.ETag(result.Transaction.Version));
        });

        g.MapGet("/cases/{id:guid}/escrow", async (Guid id, HttpContext http, FinanceQueries q) => Http.Data(await q.CitizenEscrowAsync(id, http.RequestAborted)));

        g.MapPost("/cases/{id:guid}/escrow", async (Guid id, HttpContext http, EscrowCommands commands, ActorContext actor, IDistributedCache cache) =>
        {
            var key = IdempotencyGuard.RequireKey(http);
            var body = await Http.BodyAsync(http);
            var guard = new IdempotencyGuard(cache);
            var scope = actor.Label + ":escrow:" + id.ToString("N");
            if (await guard.ReplayAsync(http, scope, key, body) is { } replay)
            {
                return replay;
            }

            Http.RequireOnly(body, "amount_vnd", "method");
            var amount = Http.Long(body, "amount_vnd") ?? throw Required("amount_vnd");
            var method = Http.Enum<PaymentMethod>(Http.Str(body, "method"), "method") ?? throw Required("method");
            var (c, order, depositor) = await commands.CreateDepositOrderAsync(id, amount, method, key, http.RequestAborted);
            var data = FinanceViews.PendingDeposit(c, order, depositor.FullName, EscrowRules.MaskAccount(order.BeneficiaryAccount));
            await guard.StoreAsync(http, scope, key, body, data);
            return Http.Data(data, StatusCodes.Status201Created);
        });

        g.MapGet("/me/receipts", async (HttpContext http, FinanceQueries q) =>
        {
            var (page, size) = Http.Paging(http);
            return Http.Page(await q.ReceiptsAsync(page, size, http.RequestAborted), page, size);
        });

        g.MapGet("/me/receipts/{id:guid}/download", async (Guid id, HttpContext http, FinanceQueries q) => Http.Data(await q.ReceiptDownloadAsync(id, http.RequestAborted)));
    }

    private static void MapOfficer(RouteGroupBuilder g)
    {
        g.MapGet("/escrow", async (HttpContext http, FinanceQueries q) =>
        {
            var (page, size) = Http.Paging(http);
            return Http.Page(await q.AdminEscrowAsync(Http.QueryEnums<EscrowStatus>(http, "status"), page, size, http.RequestAborted), page, size);
        });

        g.MapGet("/escrow/summary", async (HttpContext http, FinanceQueries q, TimeProvider time) =>
            Http.Data(await q.AdminEscrowSummaryAsync(Http.QueryDate(http, "from"), Http.QueryDate(http, "to"), time.GetUtcNow(), http.RequestAborted)));

        g.MapPost("/escrow/{id:guid}/movements", async (Guid id, HttpContext http, EscrowCommands commands, ActorContext actor, IDistributedCache cache) =>
        {
            var key = IdempotencyGuard.RequireKey(http);
            var body = await Http.BodyAsync(http);
            var guard = new IdempotencyGuard(cache);
            var scope = actor.Label + ":escrow-movement:" + id.ToString("N");
            if (await guard.ReplayAsync(http, scope, key, body) is { } replay)
            {
                return replay;
            }

            Http.RequireOnly(body, "movement_type", "amount_vnd", "treasury_ref", "occurred_at", "legal_basis", "note");
            var occurred = Http.Str(body, "occurred_at") is { } text
                ? (DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var at) && text.Contains('T', StringComparison.Ordinal) ? at : throw Http.Invalid("occurred_at"))
                : throw Required("occurred_at");
            var input = new MovementInput(
                Http.Enum<EscrowMovementType>(Http.Str(body, "movement_type"), "movement_type") ?? throw Required("movement_type"),
                Http.Long(body, "amount_vnd") ?? throw Required("amount_vnd"),
                Http.RequiredStr(body, "treasury_ref"),
                occurred,
                Http.Str(body, "legal_basis"),
                Http.Str(body, "note"));
            var movement = await commands.RecordMovementAsync(id, input, http.RequestAborted);
            var data = FinanceViews.Movement(movement);
            await guard.StoreAsync(http, scope, key, body, data);
            return Http.Data(data, StatusCodes.Status201Created);
        });

        g.MapGet("/reconciliations", async (HttpContext http, FinanceQueries q) =>
        {
            var (page, size) = Http.Paging(http);
            return Http.Page(await q.ReconciliationsAsync(Http.QueryEnums<ReconciliationStatus>(http, "status"),
                Http.QueryDate(http, "reconciled_from"), Http.QueryDate(http, "reconciled_to"), page, size, http.RequestAborted), page, size);
        });

        g.MapPost("/reconciliations/{id:guid}/resolve", async (Guid id, HttpContext http, ReconciliationService service) =>
        {
            var body = await Http.BodyAsync(http);
            Http.RequireOnly(body, "resolution_action", "payment_transaction_id", "case_id", "resolution_note");
            var input = new ResolveInput(
                Http.RequiredStr(body, "resolution_action"),
                Http.Uuid(body, "payment_transaction_id"),
                Http.Uuid(body, "case_id"),
                Http.RequiredStr(body, "resolution_note"));
            var row = await service.ResolveAsync(id, input, Http.IfMatchOptional(http), http.RequestAborted);
            return Http.Data(FinanceViews.Reconciliation(row, await CaseCodeAsync(http, row.CaseId)), StatusCodes.Status200OK, Http.ETag(row.Version));
        });

        g.MapPost("/reconciliations/run", async (HttpContext http, ReconciliationService service) =>
        {
            // Thân chưa định nghĩa trong hợp đồng (báo cáo T3.2): nhận đối tượng rỗng, không có tham số.
            var body = await Http.BodyAsync(http, allowEmpty: true);
            Http.RequireOnly(body);
            var summary = await service.RunNowAsync(http.RequestAborted);
            return Http.Data(summary.ToJson());
        });
    }

    private static async Task<string?> CaseCodeAsync(HttpContext http, Guid? caseId)
    {
        if (caseId is not { } id)
        {
            return null;
        }

        var db = http.RequestServices.GetRequiredService<ITransactionDb>();
        return await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.FirstOrDefaultAsync(
            db.Cases.Where(c => c.Id == id).Select(c => c.CaseCode), http.RequestAborted);
    }

    private static GdddException Required(string name) => new(ErrorCodes.ValidationFailed, details: [new ErrorDetail(name, "required")]);
}
