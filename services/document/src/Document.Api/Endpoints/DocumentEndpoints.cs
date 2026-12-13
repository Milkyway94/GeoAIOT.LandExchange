using Gddd.Document.Api.Auth;
using Gddd.Document.Api.Contracts;
using Gddd.Document.Application;
using Gddd.Document.Application.Commands;
using Gddd.Document.Application.Queries;
using Gddd.Errors;
using Microsoft.AspNetCore.Http.Features;

namespace Gddd.Document.Api.Endpoints;

/// <summary>Đường dẫn REST của document-service (tiền tố /api/v1 giữ nguyên khi qua gateway).</summary>
public static class DocumentEndpoints
{
    /// <summary>
    /// Giới hạn thân yêu cầu tải lên: trần max_file_size_mb của lược đồ (100 MB) cộng phần bao multipart.
    /// Giới hạn đúng của từng loại giấy tờ kiểm trong lệnh.
    /// </summary>
    public const long MaxUploadRequestBytes = (100L * 1024 * 1024) + (1024 * 1024);

    /// <summary>Gắn đường dẫn.</summary>
    public static IEndpointRouteBuilder MapDocumentEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var api = app.MapGroup("/api/v1");

        // Kiểm soát lưu lượng (429) ở API Gateway theo docs/04 mục 1.8; service không tự đếm.
        var cases = api.MapGroup("/cases").AsCitizen();
        cases.MapPost("/{id:guid}/documents", UploadAsync);
        cases.MapDelete("/{id}/documents/{doc_id}", WithdrawAsync);
        api.MapGroup("/admin").AsOfficer().MapGet("/document-types", ListDocumentTypesAsync);

        // Công khai (security: [] trong hợp đồng): không đọc token, không gắn người gọi, không chạm nội dung hồ sơ.
        api.MapGet("/document-types", ListPublicDocumentTypesAsync).AllowAnonymous();
        return app;
    }

    private static async Task<IResult> UploadAsync(Guid id, HttpContext http, UploadCaseDocumentHandler handler, CancellationToken ct)
    {
        if (http.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
        {
            limit.MaxRequestBodySize = MaxUploadRequestBytes;
        }

        if (!http.Request.HasFormContentType)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("file", "multipart_required")]);
        }

        var form = await http.Request.ReadFormAsync(ct);
        var file = form.Files.GetFile("file");
        if (file is null)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("file", "required")]);
        }

        Guid? supplementRequestId = null;
        var supplement = form["supplement_request_id"].ToString();
        if (!string.IsNullOrWhiteSpace(supplement))
        {
            supplementRequestId = Guid.TryParse(supplement, out var parsed)
                ? parsed
                : throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("supplement_request_id", "invalid_uuid")]);
        }

        var view = await handler.HandleAsync(
            new UploadCaseDocumentCommand(id, form["document_type_code"].ToString(), supplementRequestId, file.FileName, file.Length, file.OpenReadStream),
            ct);
        return Results.Json(new DataEnvelope<CaseDocumentDto>(CaseDocumentDto.From(view)),
            DocumentJsonContext.Default.DataEnvelopeCaseDocumentDto, statusCode: StatusCodes.Status201Created);
    }

    // Mã không phải UUID: 404 như giấy tờ không có (hợp đồng không khai 400 cho đường này).
    private static async Task<IResult> WithdrawAsync(string id, [Microsoft.AspNetCore.Mvc.FromRoute(Name = "doc_id")] string docId, WithdrawCaseDocumentHandler handler, CancellationToken ct)
    {
        if (!Guid.TryParse(id, out var caseId) || !Guid.TryParse(docId, out var documentId))
        {
            throw new GdddException(ErrorCodes.NotFound);
        }

        var result = await handler.HandleAsync(new WithdrawCaseDocumentCommand(caseId, documentId), ct);
        return Results.Json(new DataEnvelope<WithdrawnDocumentDto>(new WithdrawnDocumentDto(result.DocumentId, result.WithdrawnAt)),
            DocumentJsonContext.Default.DataEnvelopeWithdrawnDocumentDto);
    }

    private static async Task<IResult> ListPublicDocumentTypesAsync(
        [Microsoft.AspNetCore.Mvc.FromQuery(Name = "case_type")] string? caseType, DocumentQueries queries, CancellationToken ct)
    {
        var types = await queries.ListPublicDocumentTypesAsync(caseType, ct);
        return Results.Json(
            new DataEnvelope<IReadOnlyList<DocumentTypeDto>>([.. types.Select(DocumentTypeDto.From)]),
            DocumentJsonContext.Default.DataEnvelopeIReadOnlyListDocumentTypeDto);
    }

    private static async Task<IResult> ListDocumentTypesAsync(int? page, [Microsoft.AspNetCore.Mvc.FromQuery(Name = "page_size")] int? pageSize, DocumentQueries queries, CancellationToken ct)
    {
        var request = PageRequest.From(page, pageSize);
        var result = await queries.ListDocumentTypesAsync(request, ct);
        return Results.Json(
            new PageEnvelope<DocumentTypeDto>([.. result.Items.Select(DocumentTypeDto.From)], PageMeta.From(request, result.TotalItems)),
            DocumentJsonContext.Default.PageEnvelopeDocumentTypeDto);
    }
}
