using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace Gddd.Observability;

/// <summary>Tuỳ chọn của <see cref="ObservabilityExtensions.AddGdddObservability"/>.</summary>
public sealed class GdddObservabilityOptions
{
    /// <summary>Có đẩy OTLP không. Điểm nhận lấy từ biến môi trường chuẩn OTEL_EXPORTER_OTLP_ENDPOINT. Exporter luôn đăng ký sau bộ che dữ liệu cá nhân.</summary>
    public bool UseOtlpExporter { get; set; } = true;

    /// <summary>
    /// Có ghi nhật ký JSON ra stdout không (một dòng mỗi bản ghi, đã che dữ liệu cá nhân; task T2.18). Mặc định
    /// lấy từ cấu hình <c>Gddd:Observability:UseConsoleExporter</c>, không khai thì bật: container đọc nhật ký
    /// bằng <c>docker logs</c>, <c>kubectl logs</c> khi không có bộ thu OTLP.
    /// </summary>
    public bool UseConsoleExporter { get; set; } = true;

    /// <summary>Nơi exporter JSON ghi (mặc định stdout). Kiểm thử đặt bộ ghi trong bộ nhớ.</summary>
    public TextWriter? ConsoleOutput { get; set; }

    /// <summary>Tên các <see cref="System.Diagnostics.ActivitySource"/> thêm (ví dụ "Gddd.Outbox").</summary>
    public IList<string> AdditionalSources { get; } = ["Gddd.Outbox"];

    /// <summary>Tên các <see cref="System.Diagnostics.Metrics.Meter"/> thêm.</summary>
    public IList<string> AdditionalMeters { get; } = [];

    /// <summary>Móc thêm cấu hình truy vết (kiểm thử dùng để gắn exporter trong bộ nhớ).</summary>
    public Action<TracerProviderBuilder>? ConfigureTracing { get; set; }

    /// <summary>Móc thêm cấu hình nhật ký, chạy sau bộ che dữ liệu cá nhân.</summary>
    public Action<LoggerProviderBuilder>? ConfigureLogging { get; set; }
}

/// <summary>Cấu hình quan sát cho service .NET.</summary>
public static class ObservabilityExtensions
{
    /// <summary>Khoá cấu hình bật, tắt nhật ký JSON ra stdout (biến môi trường Gddd__Observability__UseConsoleExporter).</summary>
    public const string ConsoleExporterKey = "Gddd:Observability:UseConsoleExporter";

    /// <summary>
    /// Một dòng cho mỗi service: <c>builder.AddGdddObservability("transaction-service");</c>.
    /// Bật traces (ASP.NET Core, HttpClient), metrics (ASP.NET Core, HttpClient, runtime), logs; mọi
    /// nhật ký và span đi qua bộ che dữ liệu cá nhân trước exporter. Xoá các logging provider khác
    /// (console mặc định) để không có đường ghi nhật ký nào bỏ qua bộ che; nhật ký ra stdout đi qua
    /// <see cref="JsonConsoleLogExporter"/> sau bộ che.
    /// Gọi thêm <c>app.UseGdddRequestId()</c> ở đầu pipeline.
    /// </summary>
    public static TBuilder AddGdddObservability<TBuilder>(
        this TBuilder builder,
        string serviceName,
        Action<GdddObservabilityOptions>? configure = null)
        where TBuilder : IHostApplicationBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(serviceName);
        var options = new GdddObservabilityOptions
        {
            UseConsoleExporter = !bool.TryParse(builder.Configuration[ConsoleExporterKey], out var console) || console,
        };
        configure?.Invoke(options);

        builder.Logging.ClearProviders();
        builder.Logging.AddOpenTelemetry(logging =>
        {
            logging.IncludeFormattedMessage = true;
            logging.IncludeScopes = true;
            logging.ParseStateValues = true;
        });

        builder.Services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService(serviceName))
            .WithTracing(tracing =>
            {
                tracing.AddSource([.. options.AdditionalSources])
                    .AddAspNetCoreInstrumentation()
                    .AddHttpClientInstrumentation()
                    .AddProcessor(new PiiRedactingActivityProcessor());
                options.ConfigureTracing?.Invoke(tracing);
                if (options.UseOtlpExporter)
                {
                    tracing.AddOtlpExporter();
                }
            })
            .WithMetrics(metrics =>
            {
                metrics.AddMeter([.. options.AdditionalMeters])
                    .AddAspNetCoreInstrumentation()
                    .AddHttpClientInstrumentation()
                    .AddRuntimeInstrumentation();
                if (options.UseOtlpExporter)
                {
                    metrics.AddOtlpExporter();
                }
            })
            .WithLogging(logging =>
            {
                logging.AddProcessor(new PiiRedactingLogProcessor());
                options.ConfigureLogging?.Invoke(logging);
                if (options.UseConsoleExporter)
                {
                    // Sau bộ che (processor chạy theo thứ tự đăng ký); xuất đồng bộ để không mất dòng khi tiến trình dừng.
                    logging.AddProcessor(new SimpleLogRecordExportProcessor(new JsonConsoleLogExporter(serviceName, options.ConsoleOutput)));
                }

                if (options.UseOtlpExporter)
                {
                    logging.AddOtlpExporter();
                }
            });

        return builder;
    }

    /// <summary>Gắn middleware X-Request-Id; đặt trước mọi middleware khác.</summary>
    public static IApplicationBuilder UseGdddRequestId(this IApplicationBuilder app) =>
        app.UseMiddleware<RequestIdMiddleware>();
}
