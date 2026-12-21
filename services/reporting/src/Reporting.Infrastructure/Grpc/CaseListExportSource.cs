using Gddd.Errors;
using Gddd.Reporting.Application;
using Gddd.Transaction.V1;
using Grpc.Core;
using Microsoft.Extensions.Options;
using Google.Protobuf;

namespace Gddd.Reporting.Infrastructure.Grpc;

/// <summary>Gọi CaseExportService.ExportCaseList của transaction-service cho kết xuất case_list.</summary>
public sealed class GrpcCaseListExportSource(CaseExportService.CaseExportServiceClient client, IOptions<GrpcEndpointsOptions> options)
    : ICaseListExportSource
{
    /// <inheritdoc />
    public async Task<int> CountAsync(Guid officerId, Guid exportRequestId, string format, string filtersJson, CancellationToken cancellationToken)
    {
        var response = await CallAsync(officerId, exportRequestId, format, filtersJson, countOnly: true, cancellationToken);
        return response.RowCount;
    }

    /// <inheritdoc />
    public async Task<CaseListExportFile> ExportAsync(Guid officerId, Guid exportRequestId, string format, string filtersJson, CancellationToken cancellationToken)
    {
        var response = await CallAsync(officerId, exportRequestId, format, filtersJson, countOnly: false, cancellationToken);
        if (response.File.IsEmpty || response.RowCount < 0)
        {
            throw new GdddException(ErrorCodes.IntegrationUnavailable, "transaction-service không trả được tệp kết xuất danh sách hồ sơ.");
        }

        return new CaseListExportFile(
            response.File.ToByteArray(),
            response.FileName,
            response.ContentType,
            response.RowCount);
    }

    private async Task<ExportCaseListResponse> CallAsync(
        Guid officerId, Guid exportRequestId, string format, string filtersJson, bool countOnly, CancellationToken cancellationToken)
    {
        var request = new ExportCaseListRequest
        {
            RequestingOfficerId = officerId.ToString("D"),
            ExportRequestId = exportRequestId.ToString("D"),
            Format = format,
            FiltersJson = filtersJson,
            CountOnly = countOnly,
        };
        var callOptions = new CallOptions(deadline: DateTime.UtcNow.Add(options.Value.Timeout), cancellationToken: cancellationToken);
        try
        {
            return await client.ExportCaseListAsync(request, callOptions).ResponseAsync;
        }
        catch (RpcException ex) when (ex.StatusCode is StatusCode.Unavailable or StatusCode.DeadlineExceeded)
        {
            throw new GdddException(ErrorCodes.IntegrationUnavailable, "Không gọi được transaction-service để kết xuất danh sách hồ sơ.", innerException: ex);
        }
        catch (RpcException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (RpcException ex)
        {
            throw GrpcErrors.FromRpcException(ex);
        }
    }
}
