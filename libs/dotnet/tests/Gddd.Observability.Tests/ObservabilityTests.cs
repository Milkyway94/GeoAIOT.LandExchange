using System.Diagnostics;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using OpenTelemetry.Logs;
using OpenTelemetry.Trace;

namespace Gddd.Observability.Tests;

public sealed class PiiRedactorTests
{
    [Theory]
    [InlineData("Công dân 001088012345 nộp hồ sơ", "Công dân [da-che:cccd] nộp hồ sơ")]
    [InlineData("CCCD 001 088 012 345", "CCCD [da-che:cccd]")]
    [InlineData("gọi 0903123456 hoặc +84903123456", "gọi [da-che:sdt] hoặc [da-che:sdt]")]
    [InlineData("sđt 0903.123.456", "sđt [da-che:sdt]")]
    [InlineData("email nguyen.van.a@example.vn", "email [da-che:email]")]
    public void Redacts_national_id_phone_and_email(string input, string expected)
    {
        Assert.Equal(expected, PiiRedactor.Redact(input));
    }

    [Theory]
    [InlineData("Hồ sơ CT-NK-025-148 chuyển sang verifying")]
    [InlineData("request_id 0193b7c2-0000-7000-8000-000000000001")]
    [InlineData("thửa 148 tờ 25, diện tích 120.50 m2")]
    public void Keeps_non_personal_text(string input)
    {
        Assert.Equal(input, PiiRedactor.Redact(input));
    }

    [Fact]
    public void Redacts_jwt_in_text()
    {
        const string jwt = "eyJhbGciOiJSUzI1NiJ9.eyJzdWIiOiJhYmMxMjMifQ.c2lnbmF0dXJlLWdpYS1sYXA";
        Assert.Equal("Bearer " + PiiRedactor.TokenMask + " hết hạn", PiiRedactor.Redact("Bearer " + jwt + " hết hạn"));
    }

    [Theory]
    [InlineData("national_id")]
    [InlineData("CitizenPhone")]
    [InlineData("email")]
    [InlineData("authorization")]
    public void Sensitive_attribute_names_are_fully_masked(string key)
    {
        Assert.Equal(PiiRedactor.ValueMask, PiiRedactor.RedactAttribute(key, "bất kỳ"));
    }

    [Fact]
    public void Numeric_national_id_attribute_is_masked()
    {
        Assert.Equal(PiiRedactor.NationalIdMask, PiiRedactor.RedactAttribute("value", 1088012345L * 100 + 1));
        Assert.Equal(42, PiiRedactor.RedactAttribute("count", 42));
    }
}

public sealed class ObservabilityPipelineTests
{
    private static readonly Dictionary<string, object> Scope = new() { ["CaseCode"] = "CT-NK-025-148", ["Phone"] = "0903123456" };

    private static async Task<(WebApplication App, List<LogRecord> Logs, List<Activity> Spans)> StartAppAsync(TextWriter? console = null)
    {
        var logs = new List<LogRecord>();
        var spans = new List<Activity>();
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.AddGdddObservability("kiem-thu-service", o =>
        {
            o.UseOtlpExporter = false;
            o.UseConsoleExporter = console is not null;
            o.ConsoleOutput = console;
            o.AdditionalSources.Add("Gddd.KiemThu");
            o.ConfigureLogging = l => l.AddInMemoryExporter(logs);
            o.ConfigureTracing = t => t.AddInMemoryExporter(spans);
        });
        var app = builder.Build();
        app.UseGdddRequestId();
        app.MapGet("/rid", (HttpContext ctx) => Results.Text(ctx.TraceIdentifier + "|" + RequestId.Current));
        app.MapGet("/log", (ILogger<ObservabilityPipelineTests> logger) =>
        {
            logger.LogWarning("Tra cứu công dân {NationalId} số {Phone} thư {Mail}", "001088012345", "0903123456", "a.b@example.vn");
            logger.LogError(new InvalidOperationException("không tìm thấy 001088012345 / a.b@example.vn"), "Lỗi khi xử lý {Ghi}", "liên hệ 0912345678");
            using (logger.BeginScope(Scope))
            {
                if (logger.IsEnabled(LogLevel.Information))
                {
                    logger.LogInformation("Token {Value} của hồ sơ", "eyJhbGciOiJSUzI1NiJ9.eyJzdWIiOiJhYmMxMjMifQ.c2lnbmF0dXJlLWdpYS1sYXA");
                }
            }

            using (var activity = new ActivitySource("Gddd.KiemThu").StartActivity("tra cuu a.b@example.vn"))
            {
                activity?.SetTag("query", "sdt=0903123456");
            }

            return Results.Ok();
        });
        await app.StartAsync(TestContext.Current.CancellationToken);
        return (app, logs, spans);
    }

    [Fact]
    public async Task Request_id_from_header_is_reused_and_echoed()
    {
        var (app, _, _) = await StartAppAsync();
        await using var _app = app;
        var client = app.GetTestClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/rid");
        request.Headers.Add(RequestId.HeaderName, "01JF8K2M4QX7V9ZB3N6T5R8W1A");

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.Equal("01JF8K2M4QX7V9ZB3N6T5R8W1A|01JF8K2M4QX7V9ZB3N6T5R8W1A", body);
        Assert.Equal("01JF8K2M4QX7V9ZB3N6T5R8W1A", response.Headers.GetValues(RequestId.HeaderName).Single());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("có dấu và khoảng trắng")]
    [InlineData("0123456789012345678901234567890123456789012345678901234567890123456789")]
    public async Task Missing_or_unsafe_request_id_is_replaced(string? incoming)
    {
        var (app, _, _) = await StartAppAsync();
        await using var _app = app;
        var client = app.GetTestClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/rid");
        if (incoming is not null)
        {
            request.Headers.TryAddWithoutValidation(RequestId.HeaderName, incoming);
        }

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        var echoed = response.Headers.GetValues(RequestId.HeaderName).Single();

        Assert.NotEqual(incoming, echoed);
        Assert.True(RequestId.IsAcceptable(echoed));
        Assert.Equal(echoed + "|" + echoed, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Logs_and_spans_reaching_exporter_contain_no_personal_data()
    {
        var (app, logs, spans) = await StartAppAsync();
        await using (app)
        {
            var client = app.GetTestClient();
            using var response = await client.GetAsync("/log", TestContext.Current.CancellationToken);
            response.EnsureSuccessStatusCode();
            await app.StopAsync(TestContext.Current.CancellationToken);
        }

        var exported = logs.Where(l => l.CategoryName == typeof(ObservabilityPipelineTests).FullName).ToArray();
        Assert.Equal(3, exported.Length);
        var everything = string.Join("\n", exported.SelectMany(l =>
            new[] { l.FormattedMessage, l.Body, l.Exception?.ToString() }
                .Concat((l.Attributes ?? []).Select(a => a.Key + "=" + a.Value))));
        everything += "\n" + string.Join("\n", spans.SelectMany(s => s.TagObjects.Select(t => t.Key + "=" + t.Value).Append(s.DisplayName)));

        Assert.DoesNotContain("001088012345", everything, StringComparison.Ordinal);
        Assert.DoesNotContain("0903123456", everything, StringComparison.Ordinal);
        Assert.DoesNotContain("0912345678", everything, StringComparison.Ordinal);
        Assert.DoesNotContain("a.b@example.vn", everything, StringComparison.Ordinal);
        Assert.Contains(PiiRedactor.NationalIdMask, everything, StringComparison.Ordinal);
        Assert.Contains(spans, s => s.DisplayName.Contains(PiiRedactor.EmailMask, StringComparison.Ordinal));
        Assert.Contains(exported, l => l.Attributes!.Any(a => a.Key == "exception.type"));
    }

    [Fact]
    public async Task Only_open_telemetry_logger_provider_is_registered()
    {
        var (app, _, _) = await StartAppAsync();
        await using var _app = app;

        var providers = app.Services.GetServices<ILoggerProvider>().ToArray();

        Assert.Single(providers);
        Assert.Contains("OpenTelemetry", providers[0].GetType().FullName, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Console_exporter_writes_redacted_json_lines_to_stdout()
    {
        using var console = new StringWriter();
        var (app, _, _) = await StartAppAsync(console);
        await using (app)
        {
            var client = app.GetTestClient();
            using var response = await client.GetAsync("/log", TestContext.Current.CancellationToken);
            response.EnsureSuccessStatusCode();
            await app.StopAsync(TestContext.Current.CancellationToken);
        }

        var lines = console.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(l => System.Text.Json.JsonDocument.Parse(l).RootElement)
            .Where(e => e.GetProperty("category").GetString() == typeof(ObservabilityPipelineTests).FullName)
            .ToArray();
        var text = console.ToString();

        Assert.Equal(3, lines.Length);
        Assert.All(lines, l => Assert.Equal("kiem-thu-service", l.GetProperty("service").GetString()));
        Assert.Equal("warn", lines[0].GetProperty("level").GetString());
        Assert.Equal("error", lines[1].GetProperty("level").GetString());
        Assert.True(lines[1].GetProperty("attributes").TryGetProperty("exception.stacktrace", out _));
        Assert.Equal("CT-NK-025-148", lines[2].GetProperty("scopes").GetProperty("CaseCode").GetString());
        Assert.Equal(PiiRedactor.ValueMask, lines[2].GetProperty("scopes").GetProperty("Phone").GetString());
        Assert.DoesNotContain("001088012345", text, StringComparison.Ordinal);
        Assert.DoesNotContain("0903123456", text, StringComparison.Ordinal);
        Assert.DoesNotContain("0912345678", text, StringComparison.Ordinal);
        Assert.DoesNotContain("a.b@example.vn", text, StringComparison.Ordinal);
        Assert.DoesNotContain("eyJhbGciOiJSUzI1NiJ9", text, StringComparison.Ordinal);
        Assert.Contains(PiiRedactor.TokenMask, text, StringComparison.Ordinal);
    }
}
