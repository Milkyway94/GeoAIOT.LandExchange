using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Gddd.Errors;
using LandParcel.Api.Auth;
using LandParcel.Application;
using LandParcel.Application.Commands;
using LandParcel.Application.Queries;
using Microsoft.AspNetCore.Mvc;

namespace LandParcel.Api.Endpoints;

/// <summary>Thân POST /admin/restrictions/{id}/release.</summary>
/// <param name="ReleaseNote">release_note.</param>
/// <param name="Signature">signature.</param>
public sealed record ReleaseRestrictionRequest(string? ReleaseNote, SignatureBody? Signature);

/// <summary>common.yaml Signature.</summary>
/// <param name="SignatureId">signature_id.</param>
/// <param name="CertificateSerial">certificate_serial.</param>
/// <param name="SignedAt">signed_at.</param>
public sealed record SignatureBody(string? SignatureId, string? CertificateSerial, DateTimeOffset? SignedAt);

/// <summary>Đường dẫn REST của M-06 ngăn chặn và hạn chế quyền (tag restrictions; docs/04 mục 3.8).</summary>
internal static class RestrictionEndpoints
{
    public static void MapRestrictionEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/v1/admin/restrictions").AsOfficer();

        g.MapGet(string.Empty, async (HttpRequest request, RestrictionQueries q, CancellationToken ct) =>
        {
            var query = request.Query;
            var filter = new RestrictionFilter
            {
                RestrictionTypes = Input.Csv(query["restriction_type"]),
                Statuses = Input.Csv(query["status"]),
                Sources = Input.Csv(query["source"]),
                IssuingAuthority = query["issuing_authority"],
                ParcelCode = query["parcel_code"],
                ExpiringWithinDays = QueryArgs.Int(query["expiring_within_days"], "expiring_within_days"),
            };
            var (page, summary) = await q.ListAsync(filter, QueryArgs.Page(query["page"], query["page_size"]), ct);
            return Results.Ok(new
            {
                data = page.Items,
                meta = new
                {
                    page = page.Meta.Page,
                    page_size = page.Meta.PageSize,
                    total_items = page.Meta.TotalItems,
                    total_pages = page.Meta.TotalPages,
                    active_count = summary.ActiveCount,
                    affected_parcel_count = summary.AffectedParcelCount,
                    new_last_7d = summary.NewLast7d,
                    expiring_in_30d = summary.ExpiringIn30d,
                    by_source = summary.BySource,
                },
            });
        });

        g.MapPost(string.Empty, async (HttpRequest request, RestrictionCommands commands, CancellationToken ct) =>
        {
            var key = request.Headers["Idempotency-Key"].ToString();
            if (string.IsNullOrWhiteSpace(key))
            {
                throw new GdddException(ErrorCodes.IdempotencyKeyRequired);
            }

            if (key.Length > 64)
            {
                throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("Idempotency-Key", "max_length_64")]);
            }

            var (body, scan) = await ReadCreateAsync(request, ct);
            var outcome = await commands.CreateAsync(body, key, scan, ct);
            var data = Flatten(outcome.Result);
            if (outcome.Replayed)
            {
                request.HttpContext.Response.Headers["Idempotent-Replay"] = "true";
                return Results.Ok(new { data });
            }

            return Results.Created($"/api/v1/admin/restrictions/{outcome.Result.Restriction.Id:D}", new { data });
        });

        g.MapGet("/summary", async (RestrictionQueries q, CancellationToken ct) =>
            Results.Ok(new { data = await q.SummaryAsync(ct) }));

        g.MapGet("/sources", async ([FromQuery] string? page, [FromQuery(Name = "page_size")] string? pageSize, RestrictionQueries q, CancellationToken ct) =>
        {
            var result = await q.SourcesAsync(QueryArgs.Page(page, pageSize), ct);
            return Results.Ok(new { data = result.Items, meta = result.Meta });
        });

        g.MapGet("/{id:guid}", async (Guid id, RestrictionQueries q, CancellationToken ct) =>
            Results.Ok(new { data = await q.GetAsync(id, ct) }));

        g.MapPatch("/{id:guid}", async (Guid id, HttpRequest request, RestrictionCommands commands, CancellationToken ct) =>
        {
            var version = IfMatch(request);
            var body = await ReadJsonObjectAsync(request, ct);
            return Results.Ok(new { data = await commands.UpdateAsync(id, body, version, ct) });
        });

        g.MapPost("/{id:guid}/release", async (Guid id, HttpRequest request, ReleaseRestrictionRequest? body, RestrictionCommands commands, CancellationToken ct) =>
        {
            var version = IfMatch(request);
            if (body is null)
            {
                throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("body", "required")]);
            }

            var signature = body.Signature is { } s ? new SignatureInput(s.SignatureId, s.CertificateSerial, s.SignedAt) : null;
            return Results.Ok(new { data = await commands.ReleaseAsync(id, body.ReleaseNote, signature, version, ct) });
        });
    }

    /// <summary>Header If-Match: "&lt;version&gt;" (docs/04 mục 1.8). Thiếu thì VALIDATION_FAILED.</summary>
    internal static int IfMatch(HttpRequest request)
    {
        var raw = request.Headers.IfMatch.ToString().Trim();
        if (raw.StartsWith("W/", StringComparison.Ordinal))
        {
            raw = raw[2..];
        }

        return int.TryParse(raw.Trim('"'), NumberStyles.None, CultureInfo.InvariantCulture, out var v)
            ? v
            : throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("If-Match", "required")]);
    }

    // RestrictionCreateResult = allOf(ParcelRestriction, {side_effects}): các trường của văn bản ở cùng cấp.
    private static JsonObject Flatten(RestrictionCreateResultDto result)
    {
        var options = JsonOptions();
        var node = JsonSerializer.SerializeToNode(result.Restriction, options)!.AsObject();
        node["side_effects"] = JsonSerializer.SerializeToNode(result.SideEffects, options);
        return node;
    }

    private static JsonSerializerOptions JsonOptions() => new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver(),
    };

    private static async Task<(CreateRestrictionRequest Body, ScanUpload? Scan)> ReadCreateAsync(HttpRequest request, CancellationToken ct)
    {
        if (request.HasFormContentType)
        {
            var form = await request.ReadFormAsync(ct);
            string? F(string name) => form.TryGetValue(name, out var v) && !string.IsNullOrEmpty(v.ToString()) ? v.ToString() : null;
            var conditions = form.TryGetValue("affects_condition", out var c)
                ? c.SelectMany(x => Input.Csv(x)).ToList()
                : [];
            ScanUpload? scan = null;
            if (form.Files.GetFile("scanned_file") is { Length: > 0 } file)
            {
                using var buffer = new MemoryStream();
                await file.CopyToAsync(buffer, ct);
                scan = new ScanUpload(file.FileName, string.IsNullOrWhiteSpace(file.ContentType) ? "application/octet-stream" : file.ContentType, buffer.ToArray());
            }

            return (new CreateRestrictionRequest
            {
                ParcelCode = F("parcel_code"),
                DocumentNo = F("document_no"),
                RestrictionType = F("restriction_type"),
                IssuingAuthority = F("issuing_authority"),
                IssuedDate = F("issued_date"),
                EffectiveFrom = F("effective_from"),
                EffectiveTo = F("effective_to"),
                EffectiveToNote = F("effective_to_note"),
                Impact = F("impact"),
                AffectedAreaM2 = F("affected_area_m2"),
                AffectsCondition = conditions,
                Source = F("source"),
            }, scan);
        }

        // application/json: không mang được tệp (scanned_file là nhị phân), nên nguồn nhập tay bị từ chối ở
        // tầng miền vì thiếu bản scan.
        var json = await ReadJsonObjectAsync(request, ct);
        string? J(string name) => json[name] is JsonValue v && v.GetValueKind() is JsonValueKind.String or JsonValueKind.Number ? v.ToString() : null;
        var list = json["affects_condition"] is JsonArray array
            ? array.Select(x => x is JsonValue v && v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : string.Empty).ToList()
            : [];
        return (new CreateRestrictionRequest
        {
            ParcelCode = J("parcel_code"),
            DocumentNo = J("document_no"),
            RestrictionType = J("restriction_type"),
            IssuingAuthority = J("issuing_authority"),
            IssuedDate = J("issued_date"),
            EffectiveFrom = J("effective_from"),
            EffectiveTo = J("effective_to"),
            EffectiveToNote = J("effective_to_note"),
            Impact = J("impact"),
            AffectedAreaM2 = J("affected_area_m2"),
            AffectsCondition = list,
            Source = J("source"),
        }, null);
    }

    private static async Task<JsonObject> ReadJsonObjectAsync(HttpRequest request, CancellationToken ct)
    {
        try
        {
            return await JsonNode.ParseAsync(request.Body, cancellationToken: ct) as JsonObject
                ?? throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("body", "must_be_object")]);
        }
        catch (JsonException ex)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("body", "invalid_json")], innerException: ex);
        }
    }
}
