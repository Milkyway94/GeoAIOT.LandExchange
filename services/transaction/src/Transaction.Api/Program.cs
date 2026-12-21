using Gddd.Errors;
using Gddd.Observability;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Transaction.Api.Auth;
using Transaction.Api.Endpoints;
using Transaction.Api.Grpc;
using Transaction.Application;
using Transaction.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

builder.AddGdddObservability("transaction-service", o =>
    o.UseOtlpExporter = builder.Configuration.GetValue("Observability:UseOtlpExporter", true));
builder.Services.AddGdddErrors();
builder.Services.AddTransactionService(builder.Configuration);

builder.Services.Configure<AuthOptions>(builder.Configuration.GetSection(AuthOptions.SectionName));

var auth = builder.Configuration.GetSection(AuthOptions.SectionName).Get<AuthOptions>() ?? new AuthOptions();
builder.Services.AddAuthentication()
    .AddJwtBearer(AuthOptions.OfficerScheme, o => ConfigureRealm(o, auth.Officer))
    .AddJwtBearer(AuthOptions.CitizenScheme, o => ConfigureRealm(o, auth.Citizen));
builder.Services.AddAuthorizationBuilder()
    .AddPolicy(AuthOptions.OfficerScheme, p => p.AddAuthenticationSchemes(AuthOptions.OfficerScheme).RequireAuthenticatedUser())
    .AddPolicy(AuthOptions.CitizenScheme, p => p.AddAuthenticationSchemes(AuthOptions.CitizenScheme).RequireAuthenticatedUser());
builder.Services.AddGrpc(o => o.Interceptors.Add<InternalCallInterceptor>());

var app = builder.Build();

app.UseGdddRequestId();
app.UseExceptionHandler();
app.UseStatusCodePages(async ctx => await AuthErrors.WriteAsync(ctx.HttpContext));
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/healthz", () => Results.Ok(new { status = "ok" })).AllowAnonymous();
app.MapGet("/readyz", async (IServiceScopeFactory scopes, CancellationToken ct) =>
{
    await using var scope = SystemScopes.Create(scopes, "readiness");
    var db = scope.ServiceProvider.GetRequiredService<ITransactionDb>();
    return await db.Context.Database.CanConnectAsync(ct)
        ? Results.Ok(new { status = "ready" })
        : Results.Json(new { status = "not_ready" }, statusCode: StatusCodes.Status503ServiceUnavailable);
}).AllowAnonymous();

app.MapCitizenEndpoints();
app.MapCaseDetailEndpoints();
app.MapOfficerEndpoints();
app.MapFinanceEndpoints();
app.MapPublicEndpoints();
app.MapSettingEndpoints();
app.MapComplaintEndpoints();
app.MapGrpcService<CaseAccessGrpcService>();
app.MapGrpcService<CaseExportGrpcService>();
app.MapGrpcService<SettingGrpcService>();

await app.RunAsync();

static void ConfigureRealm(JwtBearerOptions o, RealmOptions realm)
{
    // Kiểm aud bắt buộc (docs/04 mục 2.3, KC-01): hai realm chung một Keycloak, client khác cũng xin được token đúng iss.
    if (string.IsNullOrWhiteSpace(realm.Audience))
    {
        throw new InvalidOperationException("Thiếu Auth:<realm>:Audience: service phải kiểm aud của token.");
    }

    o.Authority = realm.Authority;
    o.Audience = realm.Audience;
    o.MapInboundClaims = false;
    o.RequireHttpsMetadata = realm.Authority?.StartsWith("https://", StringComparison.Ordinal) ?? true;
    o.TokenValidationParameters.ValidateAudience = true;
    o.TokenValidationParameters.ValidAudience = realm.Audience;
}

/// <summary>Điểm vào cho kiểm thử tích hợp (WebApplicationFactory).</summary>
public partial class Program;

/// <summary>Thân lỗi chuẩn cho 401, 403, 404 do khung trả (không qua trình xử lý).</summary>
internal static class AuthErrors
{
    public static async Task WriteAsync(HttpContext context)
    {
        var code = context.Response.StatusCode switch
        {
            StatusCodes.Status401Unauthorized => ErrorCodes.AuthRequired,
            StatusCodes.Status403Forbidden => ErrorCodes.PermissionDenied,
            StatusCodes.Status404NotFound => ErrorCodes.NotFound,
            StatusCodes.Status405MethodNotAllowed => ErrorCodes.NotFound,
            _ => null,
        };
        if (code is null)
        {
            return;
        }

        var now = context.RequestServices.GetRequiredService<TimeProvider>().GetUtcNow();
        await context.Response.WriteAsJsonAsync(
            ErrorResponses.Create(code, context.TraceIdentifier, now), ErrorJsonContext.Default.ErrorResponse, cancellationToken: context.RequestAborted);
    }
}
