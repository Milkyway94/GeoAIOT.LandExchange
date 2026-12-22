namespace Gddd.Contracts.Grpc;

/// <summary>
/// Danh sách service gRPC sinh từ contracts/proto. Kiểu sinh ra nằm ở namespace theo package
/// .proto, ví dụ <c>gddd.identity.v1</c> thành <c>Gddd.Identity.V1</c>.
/// </summary>
public static class ProtoContracts
{
    /// <summary>Tên đầy đủ của các service gRPC có trong hợp đồng.</summary>
    public static IReadOnlyList<string> ServiceNames { get; } =
    [
        Gddd.Blockchain.V1.AnchorService.Descriptor.FullName,
        Gddd.Document.V1.DocumentService.Descriptor.FullName,
        Gddd.Identity.V1.AccessService.Descriptor.FullName,
        Gddd.Integrationgateway.V1.IlisService.Descriptor.FullName,
        Gddd.Integrationgateway.V1.NotaryService.Descriptor.FullName,
        Gddd.Integrationgateway.V1.PaymentGatewayService.Descriptor.FullName,
        Gddd.Integrationgateway.V1.TaxService.Descriptor.FullName,
        Gddd.Integrationgateway.V1.TreasuryService.Descriptor.FullName,
        Gddd.Landparcel.V1.LandParcelService.Descriptor.FullName,
        Gddd.Pricing.V1.PricingService.Descriptor.FullName,
        Gddd.Transaction.V1.CaseAccessService.Descriptor.FullName,
        Gddd.Transaction.V1.CaseExportService.Descriptor.FullName,
        Gddd.Transaction.V1.SettingService.Descriptor.FullName,
    ];
}
