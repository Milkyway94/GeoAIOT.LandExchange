using System.Text.RegularExpressions;
using Gddd.Identity.V1;
using Gddd.Testing;
using Google.Protobuf;

namespace Gddd.Contracts.Grpc.Tests;

public sealed partial class GeneratedCodeTests
{
    [Fact]
    public void Every_service_in_contracts_proto_has_generated_client_and_server()
    {
        // Đọc trực tiếp các tệp .proto để kiểm build đã sinh đủ, không bỏ sót service nào.
        var declared = Directory.EnumerateFiles(Path.Combine(RepoPaths.Contracts, "proto", "gddd"), "*.proto", SearchOption.AllDirectories)
            .SelectMany(file =>
            {
                var text = File.ReadAllText(file);
                var package = PackagePattern().Match(text).Groups[1].Value;
                return ServicePattern().Matches(text).Select(m => package + "." + m.Groups[1].Value);
            })
            .Order()
            .ToArray();

        Assert.NotEmpty(declared);
        Assert.Equal(declared, ProtoContracts.ServiceNames.Order());
    }

    [Fact]
    public void Access_service_client_and_base_are_generated()
    {
        Assert.True(typeof(AccessService.AccessServiceClient).IsSubclassOf(typeof(global::Grpc.Core.ClientBase<AccessService.AccessServiceClient>)));
        Assert.True(typeof(AccessService.AccessServiceBase).IsAbstract);
    }

    [Fact]
    public void Messages_round_trip_through_protobuf()
    {
        var original = new GetOfficerAccessContextResponse
        {
            OfficerId = "0193b7c2-0000-7000-8000-000000000001",
            AccountStatus = AccountStatus.Active,
            IsCityWide = false,
            CanViewCaseContent = true,
        };
        original.EffectiveAdminUnitCodes.Add("TEST-A");

        var bytes = original.ToByteArray();
        var parsed = GetOfficerAccessContextResponse.Parser.ParseFrom(bytes);

        Assert.Equal(original, parsed);
    }

    [GeneratedRegex(@"^package\s+([a-z0-9_.]+);", RegexOptions.Multiline)]
    private static partial Regex PackagePattern();

    [GeneratedRegex(@"^service\s+(\w+)\s*\{", RegexOptions.Multiline)]
    private static partial Regex ServicePattern();
}
