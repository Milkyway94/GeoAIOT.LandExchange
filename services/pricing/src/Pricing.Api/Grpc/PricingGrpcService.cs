using Gddd.Common.V1;
using Gddd.Errors;
using Gddd.Pricing.Application.Queries;
using Gddd.Pricing.V1;
using Gddd.Time;
using Grpc.Core;
using Grpc.Core.Interceptors;
using DomainPosition = Gddd.Pricing.Domain.LandPricePosition;

namespace Gddd.Pricing.Api.Grpc;

/// <summary>
/// Server <c>gddd.pricing.v1.PricingService</c>. CẦN CHỐT: CC-106 (T0.5-INTERNAL-AUTH) — cách xác thực
/// lời gọi gRPC nội bộ chưa chốt; cổng gRPC chỉ mở trong mạng nội bộ cụm.
/// </summary>
public sealed class PricingGrpcService(GetParcelReferencePriceHandler handler) : PricingService.PricingServiceBase
{
    /// <inheritdoc />
    public override async Task<GetParcelReferencePriceResponse> GetParcelReferencePrice(GetParcelReferencePriceRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        var errors = new List<ErrorDetail>();
        if (!Guid.TryParse(request.ParcelId, out var parcelId))
        {
            errors.Add(new ErrorDetail("parcel_id", "invalid_uuid"));
        }

        Guid? periodId = null;
        DateOnly? effectiveOn = null;
        switch (request.PeriodSelectorCase)
        {
            case GetParcelReferencePriceRequest.PeriodSelectorOneofCase.PeriodId:
                if (Guid.TryParse(request.PeriodId, out var id))
                {
                    periodId = id;
                }
                else
                {
                    errors.Add(new ErrorDetail("period_id", "invalid_uuid"));
                }

                break;
            case GetParcelReferencePriceRequest.PeriodSelectorOneofCase.EffectiveOn:
                effectiveOn = ToDate(request.EffectiveOn);
                if (effectiveOn is null)
                {
                    errors.Add(new ErrorDetail("effective_on", "invalid_date"));
                }

                break;
        }

        MoneyVnd? declared = null;
        if (request.HasDeclaredPriceVnd)
        {
            if (request.DeclaredPriceVnd <= 0 || request.DeclaredPriceVnd > MoneyVnd.MaxDong)
            {
                errors.Add(new ErrorDetail("declared_price_vnd", "must_be_positive"));
            }
            else
            {
                declared = MoneyVnd.FromDong(request.DeclaredPriceVnd);
            }
        }

        if (errors.Count > 0)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: errors);
        }

        var result = await handler.HandleAsync(new GetParcelReferencePriceQuery(parcelId, periodId, effectiveOn, declared), context.CancellationToken)
            .ConfigureAwait(false);
        var response = new GetParcelReferencePriceResponse
        {
            ParcelId = result.Parcel.Id.ToString("D"),
            PeriodId = result.Period.PeriodId.ToString("D"),
            PeriodName = result.Period.PeriodName,
            ValidFrom = ToCalendar(result.Period.ValidFrom),
            ZoneId = result.Zone.Id.ToString("D"),
            ZoneCode = result.Zone.ZoneCode,
            LandTypeCode = result.Row.LandTypeCode,
            PositionCode = ToProto(result.Row.Position),
            PricePerM2Vnd = result.Price.PricePerM2.Dong,
            KCoefficient = result.Price.KCoefficientText,
            PriceAfterKPerM2Vnd = result.Price.PriceAfterKPerM2.Dong,
            AreaM2 = result.Price.Area.ToString(),
            ReferencePriceVnd = result.Price.ReferencePrice.Dong,
        };
        if (result.Period.ValidTo is { } validTo)
        {
            response.ValidTo = ToCalendar(validTo);
        }

        if (result.DeviationPercent is { } pct)
        {
            response.PriceDeviationPct = Domain.ReferencePriceCalculator.FormatPercent(pct);
        }

        if (result.Row.LegalBasis is { } basis)
        {
            response.LegalBasis = basis;
        }

        return response;
    }

    private static LandPricePosition ToProto(DomainPosition position) => position switch
    {
        DomainPosition.Position1 => LandPricePosition.Position1,
        DomainPosition.Position2 => LandPricePosition.Position2,
        DomainPosition.Position3 => LandPricePosition.Position3,
        DomainPosition.Position4 => LandPricePosition.Position4,
        _ => throw new ArgumentOutOfRangeException(nameof(position)),
    };

    private static CalendarDate ToCalendar(DateOnly day) => new() { Year = day.Year, Month = day.Month, Day = day.Day };

    private static DateOnly? ToDate(CalendarDate? date)
    {
        if (date is null || date.Year < 1 || date.Month is < 1 or > 12 || date.Day < 1 || date.Year > 9999
            || date.Day > DateTime.DaysInMonth(date.Year, date.Month))
        {
            return null;
        }

        return new DateOnly(date.Year, date.Month, date.Day);
    }
}

/// <summary>Đổi <see cref="GdddException"/> thành lỗi gRPC theo contracts/proto/LOI.md (Gddd.Errors.GrpcErrors).</summary>
public sealed class GdddGrpcExceptionInterceptor : Interceptor
{
    /// <inheritdoc />
    public override async Task<TResponse> UnaryServerHandler<TRequest, TResponse>(
        TRequest request, ServerCallContext context, UnaryServerMethod<TRequest, TResponse> continuation)
    {
        ArgumentNullException.ThrowIfNull(continuation);
        try
        {
            return await continuation(request, context).ConfigureAwait(false);
        }
        catch (GdddException ex)
        {
            throw GrpcErrors.ToRpcException(ex);
        }
    }
}
