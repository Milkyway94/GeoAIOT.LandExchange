using System.Text.Json;
using Gddd.Errors;
using LandParcel.Application.Commands;
using LandParcel.Infrastructure;

namespace LandParcel.Api;

/// <summary>
/// Lệnh dòng lệnh <c>import-admin-units &lt;tệp.json&gt;</c>: nạp danh mục đơn vị hành chính có phiên bản
/// và bản đồ chuyển đổi (chỉ thêm bản ghi chưa có, không sửa bản ghi đã có). Chạy bằng tiến trình nền
/// "admin-unit-import", có ghi kiểm toán. CẦN CHỐT: T1.6-ADMIN-UNIT-DATA — danh sách 103 phường, xã chính
/// thức kèm mã, ranh giới và bản đồ chuyển đổi chưa có trong kho; tệp mẫu trong data/ là dữ liệu giả lập.
/// </summary>
internal sealed class CatalogCli(string path)
{
    public const string Command = "import-admin-units";

    public static CatalogCli? Detect(string[] args) =>
        args is [Command, var path, ..] ? new CatalogCli(path) : null;

    public async Task<int> RunAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        CatalogFile file;
        await using (var stream = File.OpenRead(path))
        {
            file = await JsonSerializer.DeserializeAsync(stream, CatalogJsonContext.Default.CatalogFile, cancellationToken)
                ?? throw new InvalidOperationException("Tệp danh mục rỗng.");
        }

        await using var scope = SystemScopes.Create(services.GetRequiredService<IServiceScopeFactory>(), "admin-unit-import");
        try
        {
            var result = await scope.ServiceProvider.GetRequiredService<AdminUnitCommands>().ImportAsync(file, cancellationToken);
            await Console.Out.WriteLineAsync(
                $"Đơn vị: thêm {result.UnitsInserted}, đã có {result.UnitsUnchanged}; ánh xạ: thêm {result.MappingsInserted}, đã có {result.MappingsUnchanged}.");
            return 0;
        }
        catch (GdddException ex)
        {
            await Console.Error.WriteLineAsync($"{ex.Code}: {ex.Message}");
            return 1;
        }
    }
}

/// <summary>Thân lỗi chuẩn cho 401, 403, 404 sinh bởi tầng định tuyến và xác thực (không qua trình xử lý).</summary>
internal static class AuthErrors
{
    public static async Task WriteAsync(HttpContext context)
    {
        var code = context.Response.StatusCode switch
        {
            StatusCodes.Status401Unauthorized => ErrorCodes.AuthRequired,
            StatusCodes.Status403Forbidden => ErrorCodes.PermissionDenied,
            StatusCodes.Status404NotFound => ErrorCodes.NotFound,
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
