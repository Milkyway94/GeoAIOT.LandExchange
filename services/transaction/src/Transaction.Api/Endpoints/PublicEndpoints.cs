using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.DependencyInjection;
using System.Security.Claims;
using Transaction.Api.Auth;
using Transaction.Application;
using Transaction.Domain;
using Transaction.Infrastructure.Integration;

namespace Transaction.Api.Endpoints;

/// <summary>Đường công khai không đăng nhập (AC-004): tin rao bán và ma trận tương thích.</summary>
internal static class PublicEndpoints
{
    public static void MapPublicEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/v1").AsPublic();

        g.MapGet("/listings", async (HttpContext http, PublicQueries q) =>
        {
            var (page, size) = Http.Paging(http);
            var filter = new ListingFilter
            {
                Q = Http.QueryStr(http, "q"),
                AdminUnitCodes = Http.QueryList(http, "admin_unit_code"),
                LandTypeCodes = Http.QueryList(http, "land_type_code"),
                PriceMin = Http.QueryLong(http, "price_min"),
                PriceMax = Http.QueryLong(http, "price_max"),
                AreaMin = Http.QueryDecimal(http, "area_min"),
                AreaMax = Http.QueryDecimal(http, "area_max"),
                Statuses = Http.QueryEnums<ListingStatus>(http, "status"),
                Article55PassedOnly = Http.QueryBool(http, "article55_passed_only") ?? false,
                Sort = Http.QueryStr(http, "sort") ?? "-published_at",
            };

            // legacy_province_code và bbox chưa lọc được: view công khai không có tỉnh cũ, svc_transaction không đọc
            // được hình học (ghi ở báo cáo T2.6).
            return Http.Page(await q.ListAsync(filter, page, size, http.RequestAborted), page, size);
        });

        g.MapGet("/listings/{id:guid}", async (Guid id, HttpContext http, PublicQueries q) => Http.Data(await q.DetailAsync(id, http.RequestAborted)));

        g.MapGet("/listings/{id:guid}/similar", async (Guid id, HttpContext http, PublicQueries q) =>
        {
            var (page, size) = Http.Paging(http);
            return Http.Page(await q.SimilarAsync(id, page, size, http.RequestAborted), page, size);
        });

        g.MapPost("/listings/{id:guid}/views", async (Guid id, HttpContext http, PublicQueries q, ICitizenDirectory citizens) =>
        {
            var body = await Http.BodyAsync(http, allowEmpty: true);
            Http.RequireOnly(body, "source");
            var source = Http.Str(body, "source");
            if (source is not null and not ("search" or "map" or "direct" or "saved"))
            {
                throw Http.Invalid("source");
            }

            Guid? citizenId = null;
            var auth = await http.AuthenticateAsync(AuthOptions.CitizenScheme).ConfigureAwait(false);
            if (auth.Succeeded && auth.Principal?.FindFirstValue("vneid_subject_id") is { Length: > 0 } subject)
            {
                var citizen = await citizens.ResolveAsync(subject, http.RequestAborted).ConfigureAwait(false);
                if (citizen is { IsActive: true })
                {
                    citizenId = citizen.CitizenId;
                }
            }

            await q.RecordViewAsync(id, source, citizenId, http.RequestAborted).ConfigureAwait(false);
            return Results.NoContent();
        });

        g.MapGet("/case-procedures", async (HttpContext http, ISystemScope system) =>
        {
            var caseType = Http.Enum<CaseType>(Http.QueryStr(http, "case_type"), "case_type") ?? throw CitizenEndpoints.Required("case_type");

            // system_setting không cấp cho gddd_public_read; đọc thời hạn dưới tài khoản dịch vụ, chỉ là dữ liệu công khai.
            var data = await system.RunAsync("transaction-case-procedures",
                sp => sp.GetRequiredService<CatalogQueries>().ProcedureAsync(caseType, CancellationToken.None));
            return Http.Data(data);
        });

        g.MapGet("/transaction-type-compatibility", async (HttpContext http, ISystemScope system) =>
        {
            // Bảng ma trận không cấp cho gddd_public_read; đọc dưới tài khoản dịch vụ, chỉ là dữ liệu tra cứu công khai.
            var (data, meta) = await system.RunAsync("transaction-compatibility",
                sp => sp.GetRequiredService<CatalogQueries>().CompatibilityAsync(CancellationToken.None));
            http.Response.Headers.CacheControl = "public, max-age=3600";
            return Http.Envelope(data, meta);
        });
    }
}
