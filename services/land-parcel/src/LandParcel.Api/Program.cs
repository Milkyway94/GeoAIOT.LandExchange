using System.Text.Json;
using System.Text.Json.Serialization;
using Gddd.Errors;
using Gddd.Observability;
using LandParcel.Api;
using LandParcel.Api.Auth;
using LandParcel.Api.Endpoints;
using LandParcel.Api.Grpc;
using LandParcel.Application;
using LandParcel.Infrastructure;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
var cliCommand = CatalogCli.Detect(args);

builder.AddGdddObservability("land-parcel-service", o =>
    o.UseOtlpExporter = builder.Configuration.GetValue("Observability:UseOtlpExporter", true));
// Trước AddGdddErrors: bộ xử lý lỗi chạy theo thứ tự đăng ký.
builder.Services.AddExceptionHandler<SignatureInvalidExceptionHandler>();
builder.Services.AddGdddErrors();
builder.Services.AddLandParcel(builder.Configuration);
builder.Services.Configure<AuthOptions>(builder.Configuration.GetSection(AuthOptions.SectionName));
builder.Services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower;
    o.SerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
});

var auth = builder.Configuration.GetSection(AuthOptions.SectionName).Get<AuthOptions>() ?? new AuthOptions();
builder.Services.AddAuthentication()
    .AddJwtBearer(AuthOptions.OfficerScheme, o => ConfigureRealm(o, auth.Officer))
    .AddJwtBearer(AuthOptions.CitizenScheme, o => ConfigureRealm(o, auth.Citizen));
builder.Services.AddAuthorizationBuilder()
    .AddPolicy(AuthOptions.OfficerScheme, p => p.AddAuthenticationSchemes(AuthOptions.OfficerScheme).RequireAuthenticatedUser())
    .AddPolicy(AuthOptions.CitizenScheme, p => p.AddAuthenticationSchemes(AuthOptions.CitizenScheme).RequireAuthenticatedUser());
builder.Services.AddGrpc(o => o.Interceptors.Add<InternalCallInterceptor>());

if (cliCommand is not null)
{
    // Tiến trình dòng lệnh (nạp danh mục) không chạy bộ tiêu thụ Kafka.
    builder.Services.Configure<LandParcel.Infrastructure.Messaging.ConsumerOptions>(o => o.Enabled = false);
    builder.Services.Configure<LandParcel.Infrastructure.Messaging.RestrictionOptions>(o => o.ExpiryJobEnabled = false);
}

var app = builder.Build();

if (cliCommand is not null)
{
    return await cliCommand.RunAsync(app.Services, app.Lifetime.ApplicationStopping);
}

app.UseGdddRequestId();
app.UseExceptionHandler();
app.UseStatusCodePages(async ctx => await AuthErrors.WriteAsync(ctx.HttpContext));
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/healthz", () => Results.Ok(new { status = "ok" })).AllowAnonymous();
app.MapGet("/readyz", async (IServiceScopeFactory scopes, CancellationToken ct) =>
{
    await using var scope = SystemScopes.Create(scopes, "readiness");
    var db = scope.ServiceProvider.GetRequiredService<ILandParcelDb>();
    return await db.Context.Database.CanConnectAsync(ct)
        ? Results.Ok(new { status = "ready" })
        : Results.Json(new { status = "not_ready" }, statusCode: StatusCodes.Status503ServiceUnavailable);
}).AllowAnonymous();

app.MapParcelEndpoints();
app.MapAdminUnitEndpoints();
app.MapRestrictionEndpoints();
app.MapGrpcService<LandParcelGrpcService>();

await app.RunAsync();
return 0;

static void ConfigureRealm(JwtBearerOptions o, RealmOptions realm)
{
    o.Authority = realm.Authority;
    o.Audience = realm.Audience;
    o.MapInboundClaims = false;
    o.RequireHttpsMetadata = realm.Authority?.StartsWith("https://", StringComparison.Ordinal) ?? true;
}

/// <summary>Điểm vào cho kiểm thử tích hợp (WebApplicationFactory).</summary>
public partial class Program;
