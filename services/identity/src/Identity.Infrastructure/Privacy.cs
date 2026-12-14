using Gddd.Errors;
using Gddd.Transaction.V1;
using Grpc.Core;
using Grpc.Net.ClientFactory;
using Identity.Application;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Identity.Infrastructure;

/// <summary>CaseAccessService.HasOpenCases của transaction-service (proto gddd.transaction.v1, task T2.C2).</summary>
public sealed class GrpcOpenCaseLookup(GrpcClientFactory factory) : IOpenCaseLookup
{
    /// <inheritdoc />
    public async Task<bool> HasOpenCasesAsync(Guid citizenId, CancellationToken cancellationToken)
    {
        var client = factory.CreateClient<CaseAccessService.CaseAccessServiceClient>(nameof(CaseAccessService.CaseAccessServiceClient));
        try
        {
            var response = await client.HasOpenCasesAsync(new HasOpenCasesRequest { CitizenId = citizenId.ToString("D") }, cancellationToken: cancellationToken)
                .ResponseAsync.ConfigureAwait(false);
            return response.HasOpenCases;
        }
        catch (RpcException ex) when (ex.StatusCode != StatusCode.Cancelled)
        {
            throw new GdddException(ErrorCodes.IntegrationUnavailable, innerException: ex);
        }
    }
}

/// <summary>
/// CaseAccessService.GetCaseAccessContext của transaction-service (QT-PR14, task T4.C0): mã hồ sơ, người lập và các
/// bên là công dân. NOT_FOUND trả null; lỗi khác (trừ huỷ) là INTEGRATION_UNAVAILABLE.
/// </summary>
public sealed class GrpcCaseReferenceLookup(GrpcClientFactory factory) : ICaseReferenceLookup
{
    /// <inheritdoc />
    public async Task<CaseReference?> FindAsync(Guid caseId, CancellationToken cancellationToken)
    {
        var client = factory.CreateClient<CaseAccessService.CaseAccessServiceClient>(nameof(CaseAccessService.CaseAccessServiceClient));
        GetCaseAccessContextResponse response;
        try
        {
            response = await client.GetCaseAccessContextAsync(new GetCaseAccessContextRequest { CaseId = caseId.ToString("D") }, cancellationToken: cancellationToken)
                .ResponseAsync.ConfigureAwait(false);
        }
        catch (RpcException ex) when (ex.StatusCode == StatusCode.NotFound)
        {
            return null;
        }
        catch (RpcException ex) when (ex.StatusCode != StatusCode.Cancelled)
        {
            throw new GdddException(ErrorCodes.IntegrationUnavailable, innerException: ex);
        }

        return ToReference(caseId, response);
    }

    /// <summary>Đổi phản hồi gRPC; id không đọc được thì bỏ qua (không coi là bên của hồ sơ).</summary>
    public static CaseReference ToReference(Guid caseId, GetCaseAccessContextResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        Guid? creator = response.HasCreatedByCitizenId && Guid.TryParse(response.CreatedByCitizenId, out var c) ? c : null;
        var parties = response.Parties
            .Where(p => p.HasCitizenId)
            .Select(p => Guid.TryParse(p.CitizenId, out var id) ? id : (Guid?)null)
            .OfType<Guid>()
            .Distinct()
            .ToList();
        return new CaseReference(caseId, response.CaseCode, creator, parties);
    }
}

/// <summary>Tuỳ chọn tác vụ nhắc hạn (mục <c>Gddd:PrivacyDeadline</c>). Không có tham số nào đổi được thời hạn 72 giờ.</summary>
public sealed class PrivacyDeadlineOptions
{
    /// <summary>Mục cấu hình.</summary>
    public const string SectionName = "Gddd:PrivacyDeadline";

    /// <summary>
    /// Chạy tác vụ định kỳ trong tiến trình. Tắt chỉ dùng cho kiểm thử gọi tác vụ trực tiếp; tắt không đổi due_at, không
    /// bỏ ghi kiểm toán của thao tác nào.
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Chu kỳ quét. Giá trị kỹ thuật của service, không phải số liệu nghiệp vụ.</summary>
    public TimeSpan Interval { get; set; } = TimeSpan.FromMinutes(1);
}

/// <summary>
/// Chạy <see cref="PrivacyDeadlineMonitor"/> định kỳ. Mỗi yêu cầu xét trong một phạm vi DI (DbContext) riêng: xung đột
/// phiên bản ở một yêu cầu (nhiều bản chạy cùng lúc, cán bộ vừa trả lời) không làm hỏng các yêu cầu khác.
/// </summary>
public sealed partial class PrivacyDeadlineWorker(
    IServiceScopeFactory scopes,
    IOptions<PrivacyDeadlineOptions> options,
    ILogger<PrivacyDeadlineWorker> logger) : BackgroundService
{
    /// <summary>Một lượt quét; trả số yêu cầu đã nhắc hoặc đánh dấu quá hạn.</summary>
    public async Task<int> RunOnceAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<Guid> candidates;
        await using (var scope = scopes.CreateAsyncScope())
        {
            candidates = await scope.ServiceProvider.GetRequiredService<PrivacyDeadlineMonitor>().CandidatesAsync(cancellationToken).ConfigureAwait(false);
        }

        var changed = 0;
        foreach (var id in candidates)
        {
            await using var scope = scopes.CreateAsyncScope();
            try
            {
                var outcome = await scope.ServiceProvider.GetRequiredService<PrivacyDeadlineMonitor>().ProcessAsync(id, cancellationToken).ConfigureAwait(false);
                changed += outcome == PrivacyDeadlineOutcome.None ? 0 : 1;
            }
            catch (GdddException ex) when (ex.Code == ErrorCodes.ConflictStaleVersion)
            {
                // Bản ghi vừa đổi ở nơi khác; lượt sau xét lại.
                LogConflict(logger, id);
            }
        }

        return changed;
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enabled)
        {
            return;
        }

        using var timer = new PeriodicTimer(options.Value.Interval);
        do
        {
            try
            {
                await RunOnceAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogFailed(logger, ex);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Yêu cầu {RequestId} vừa đổi ở nơi khác; xét lại ở lượt sau")]
    private static partial void LogConflict(ILogger logger, Guid requestId);

    [LoggerMessage(Level = LogLevel.Error, Message = "Lượt nhắc hạn yêu cầu của chủ thể dữ liệu lỗi; thử lại ở lượt sau")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}
