using System.Text;
using System.Text.Json.Nodes;

namespace Gddd.Signing.Tests;

public sealed class SignedActionTests
{
    [Fact]
    public void Canonical_form_has_exactly_five_keys_and_drops_top_level_signature()
    {
        var body = new JsonObject { ["reason_code"] = "R01", ["signature"] = new JsonObject { ["value"] = "x" } };
        var action = SignedAction.FromIfMatch("case.reject", "transaction_case", "id-1", "\"4\"", body);

        var keys = JsonNode.Parse(action.ToCanonicalJson())!.AsObject().Select(p => p.Key).ToList();

        Assert.Equal(["action_code", "body", "target_id", "target_type", "target_version"], keys);
        Assert.DoesNotContain("signature", Encoding.UTF8.GetString(action.ToCanonicalJson()), StringComparison.Ordinal);
        Assert.True(body.ContainsKey("signature"), "Không được sửa thân yêu cầu của bên gọi.");
    }

    [Fact]
    public void Missing_if_match_gives_null_target_version()
    {
        var action = SignedAction.FromIfMatch("restriction.lift", "land_parcel", "id-2", null, null);
        Assert.Equal(
            """{"action_code":"restriction.lift","body":{},"target_id":"id-2","target_type":"land_parcel","target_version":null}""",
            Encoding.UTF8.GetString(action.ToCanonicalJson()));
    }

    [Theory]
    [InlineData("\"3\"")]
    [InlineData("W/3")]
    [InlineData("abc")]
    [InlineData("007")]
    [InlineData("00")]
    public void Unnormalised_target_version_is_rejected(string version)
    {
        var action = new SignedAction("case.reject", "transaction_case", "id-3", version, null);
        Assert.Throws<ArgumentException>(() => action.ToCanonicalJson());
    }

    [Theory]
    [InlineData("", "t", "i")]
    [InlineData("a", " ", "i")]
    [InlineData("a", "t", "")]
    public void Blank_identifiers_are_rejected(string actionCode, string targetType, string targetId)
    {
        var action = new SignedAction(actionCode, targetType, targetId, null, null);
        Assert.Throws<ArgumentException>(() => action.ToCanonicalJson());
    }

    [Fact]
    public void Digest_is_32_bytes_and_changes_with_version()
    {
        var a = SignedAction.FromIfMatch("case.approve", "transaction_case", "id-4", "\"1\"", null).Digest();
        var b = SignedAction.FromIfMatch("case.approve", "transaction_case", "id-4", "\"2\"", null).Digest();
        Assert.Equal(32, a.Length);
        Assert.NotEqual(a, b);
    }

    [Fact]
    public void Non_finite_numbers_and_lone_surrogates_are_rejected()
    {
        Assert.Throws<ArgumentException>(() => JsonCanonicalizer.FormatNumber(double.NaN));
        Assert.Throws<ArgumentException>(() => JsonCanonicalizer.FormatNumber(double.NegativeInfinity));
        Assert.ThrowsAny<ArgumentException>(() => JsonCanonicalizer.Canonicalize(JsonValue.Create("\ud800x")));
    }

    [Fact]
    public void Invalid_utf8_bytes_are_rejected()
    {
        Assert.ThrowsAny<ArgumentException>(() => JsonCanonicalizer.Canonicalize(new byte[] { 0x22, 0xC3, 0x28, 0x22 }));
    }
}
