using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Gddd.Errors;
using Gddd.Testing;
using LandParcel.Application;
using LandParcel.Application.Commands;

namespace LandParcel.UnitTests;

/// <summary>
/// Kiểm chéo mã băm land-parcel tính ra với vector dùng chung libs/testdata/jcs/vectors.json (task T2.15): cùng tệp
/// mà libs/dotnet Gddd.Signing và libs/go/jcs kiểm, nên đạt ở đây nghĩa là land-parcel băm như client và
/// document-service (docs/09 mục 9.4a).
/// </summary>
public sealed class SigningVectorTests
{
    private static readonly Lazy<JsonDocument> Vectors = new(() =>
        JsonDocument.Parse(File.ReadAllBytes(Path.Combine(RepoPaths.Root, "libs", "testdata", "jcs", "vectors.json"))));

    public static TheoryData<string> SignedActionNames()
    {
        var data = new TheoryData<string>();
        foreach (var item in Vectors.Value.RootElement.GetProperty("signed_action").EnumerateArray())
        {
            data.Add(item.GetProperty("name").GetString()!);
        }

        return data;
    }

    public static TheoryData<string, string> ValidTargetVersions()
    {
        var data = new TheoryData<string, string>();
        foreach (var item in Vectors.Value.RootElement.GetProperty("target_version").GetProperty("valid").EnumerateArray())
        {
            if (item.GetProperty("expected").ValueKind == JsonValueKind.String)
            {
                data.Add(item.GetProperty("if_match").GetString()!, item.GetProperty("expected").GetString()!);
            }
        }

        return data;
    }

    public static TheoryData<string> InvalidTargetVersions()
    {
        var data = new TheoryData<string>();
        foreach (var item in Vectors.Value.RootElement.GetProperty("target_version").GetProperty("invalid").EnumerateArray())
        {
            data.Add(item.GetString()!);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(SignedActionNames))]
    public void Land_parcel_signed_action_digest_matches_shared_vector(string name)
    {
        var v = Vectors.Value.RootElement.GetProperty("signed_action").EnumerateArray()
            .Single(e => e.GetProperty("name").GetString() == name);
        var body = v.GetProperty("body").ValueKind == JsonValueKind.Null
            ? null
            : JsonNode.Parse(v.GetProperty("body").GetString()!)!.AsObject();
        var ifMatch = v.GetProperty("if_match").ValueKind == JsonValueKind.Null ? null : v.GetProperty("if_match").GetString();

        var signed = SignedActionDigest.Create(
            v.GetProperty("action_code").GetString()!, v.GetProperty("target_type").GetString()!, v.GetProperty("target_id").GetString()!, ifMatch, body);

        Assert.Equal(v.GetProperty("expected").GetString(), signed.Canonical);
        Assert.Equal(v.GetProperty("sha256").GetString(), signed.DigestHex);
        Assert.Equal(Encoding.UTF8.GetBytes(signed.Canonical), signed.Action.ToCanonicalJson());
    }

    [Fact]
    public void Release_digest_uses_the_shared_signed_action_and_strips_only_top_level_signature()
    {
        var id = Guid.Parse("0195f000-0000-7000-8000-00000000c002");
        var body = new JsonObject
        {
            ["release_note"] = "Giải chấp (giả lập).",
            ["signature"] = new JsonObject { ["signature_id"] = "SIG-1", ["certificate_serial"] = "CERT-1" },
        };

        var release = RestrictionCommands.ReleaseDigest(id, "W/\"5\"", body);
        var direct = new Gddd.Signing.SignedAction("restriction.release", "parcel_restriction", id.ToString("D"), "5", body);

        Assert.Equal(direct.Digest(), release.Digest);
        Assert.Equal("5", release.Action.TargetVersion);
        Assert.Equal("{\"release_note\":\"Giải chấp (giả lập).\"}", release.BodyJson());
        Assert.Equal("jcs-v1", SignedActionDigest.Canonicalization);
        Assert.NotNull(body["signature"]); // thân gốc không bị đổi
    }

    [Theory]
    [MemberData(nameof(ValidTargetVersions))]
    public void If_match_is_normalized_like_shared_vector(string ifMatch, string expected)
    {
        var parsed = VersionPrecondition.Parse(ifMatch);
        Assert.Equal(expected, parsed.TargetVersion);
        Assert.Equal(int.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), parsed.Version);
    }

    [Theory]
    [MemberData(nameof(InvalidTargetVersions))]
    public void Invalid_if_match_is_validation_failed(string ifMatch)
    {
        var ex = Assert.Throws<GdddException>(() => VersionPrecondition.Parse(ifMatch));
        Assert.Equal(ErrorCodes.ValidationFailed, ex.Code);
        Assert.Contains(ex.Details!, d => d.Field == "If-Match" && d.Issue == "invalid_format");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Missing_if_match_is_required(string? ifMatch)
    {
        var ex = Assert.Throws<GdddException>(() => VersionPrecondition.Parse(ifMatch));
        Assert.Contains(ex.Details!, d => d.Field == "If-Match" && d.Issue == "required");
    }

    [Fact]
    public void Version_beyond_int_range_is_invalid_format()
    {
        var ex = Assert.Throws<GdddException>(() => VersionPrecondition.Parse("\"99999999999\""));
        Assert.Contains(ex.Details!, d => d.Issue == "invalid_format");
    }

    [Fact]
    public void Reconcile_payload_hash_is_sha256_of_jcs_with_absent_optional_fields()
    {
        var input = ReconcileRequestCommands.Parse(new JsonObject
        {
            ["note"] = " Địa chỉ cũ (giả lập) ",
            ["certificate_no"] = " CS 1 ",
            ["map_sheet_no"] = null,
        });
        var expected = System.Security.Cryptography.SHA256.HashData(
            Encoding.UTF8.GetBytes("{\"certificate_no\":\"CS 1\",\"note\":\"Địa chỉ cũ (giả lập)\"}"));
        Assert.Equal(expected, ReconcileRequestCommands.PayloadSha256(input));
        Assert.Equal(32, ReconcileRequestCommands.PayloadSha256(input).Length);
    }
}
