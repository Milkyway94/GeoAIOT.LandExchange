using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Gddd.Document.Application;
using Gddd.Document.Application.Signing;
using Gddd.Document.Domain;
using Gddd.Errors;

namespace Gddd.Document.Tests;

/// <summary>Dạng chuẩn RFC 8785 (docs/09 mục 9.4a).</summary>
public sealed class JsonCanonicalizerTests
{
    private static string Canonical(string json)
    {
        using var document = JsonDocument.Parse(json);
        return Encoding.UTF8.GetString(JsonCanonicalizer.Canonicalize(document.RootElement));
    }

    [Fact]
    public void Rfc8785_section_3_2_3_sample()
    {
        const string input = """
            {
              "numbers": [333333333.33333329, 1E30, 4.50, 2e-3, 0.000000000000000000000000001],
              "string": "\u20ac$\u000F\u000aA'\u0042\u0022\u005c\\\"\/",
              "literals": [null, true, false]
            }
            """;
        Assert.Equal(
            """{"literals":[null,true,false],"numbers":[333333333.3333333,1e+30,4.5,0.002,1e-27],"string":"€$\u000f\nA'B\"\\\\\"/"}""",
            Canonical(input));
    }

    [Fact]
    public void Keys_sort_by_utf16_code_units()
    {
        // RFC 8785 mục 3.2.3: thứ tự theo đơn vị mã UTF-16, không theo điểm mã hay văn hoá.
        var input = new JsonObject
        {
            ["\u20ac"] = "\u20ac",
            ["\r"] = "\r",
            ["\ufb33"] = "\ufb33",
            ["1"] = "1",
            ["\ud83d\ude00"] = "\ud83d\ude00",
            ["\u0080"] = "\u0080",
            ["\u00f6"] = "\u00f6",
        };
        var keys = JsonNode.Parse(Encoding.UTF8.GetString(JsonCanonicalizer.Canonicalize(input)))!.AsObject().Select(p => p.Key).ToList();
        Assert.Equal(["\r", "1", "\u0080", "\u00f6", "\u20ac", "\ud83d\ude00", "\ufb33"], keys);
    }

    [Theory]
    [InlineData(0d, "0")]
    [InlineData(1d, "1")]
    [InlineData(-1.5d, "-1.5")]
    [InlineData(1e21, "1e+21")]
    [InlineData(1e20, "100000000000000000000")]
    [InlineData(123456789012345680000d, "123456789012345680000")]
    [InlineData(0.000001, "0.000001")]
    [InlineData(1e-7, "1e-7")]
    [InlineData(5e-324, "5e-324")]
    [InlineData(1.7976931348623157e308, "1.7976931348623157e+308")]
    [InlineData(9007199254740992d, "9007199254740992")]
    [InlineData(295147905179352830000d, "295147905179352830000")]
    [InlineData(4.5e-15, "4.5e-15")]
    public void Numbers_follow_ecmascript(double value, string expected) =>
        Assert.Equal(expected, JsonCanonicalizer.FormatNumber(value));

    [Fact]
    public void Negative_zero_is_zero() => Assert.Equal("0", JsonCanonicalizer.FormatNumber(-0d));

    [Fact]
    public void Whitespace_is_removed_and_nested_objects_sorted()
    {
        Assert.Equal("""{"a":[1,{"x":true,"y":null}],"b":"c"}""", Canonical("""{ "b" : "c", "a" : [ 1.0 , { "y": null, "x": true } ] }"""));
    }
}

/// <summary>Đối tượng được ký của docs/09 mục 9.4a.</summary>
public sealed class SignedActionTests
{
    private static SignedAction Action(JsonObject body, string? version = "4") =>
        new("case.reject", "transaction_case", "0193b7c2-0000-7000-8000-000000000001", version, body);

    [Fact]
    public void Canonical_form_has_five_keys_and_drops_signature_block()
    {
        var body = new JsonObject
        {
            ["reason_code"] = "R01",
            ["signature"] = new JsonObject { ["signature_id"] = "s", ["certificate_serial"] = "01" },
        };
        Assert.Equal(
            """{"action_code":"case.reject","body":{"reason_code":"R01"},"target_id":"0193b7c2-0000-7000-8000-000000000001","target_type":"transaction_case","target_version":"4"}""",
            Encoding.UTF8.GetString(Action(body).ToCanonicalJson()));
        Assert.True(body.ContainsKey("signature"));
    }

    [Fact]
    public void Null_version_is_written_and_digest_is_sha256_of_jcs()
    {
        var action = Action([], version: null);
        var canonical = action.ToCanonicalJson();
        Assert.Contains("\"target_version\":null", Encoding.UTF8.GetString(canonical), StringComparison.Ordinal);
        Assert.Equal(SHA256.HashData(canonical), action.Digest());
    }

    [Fact]
    public void Same_content_in_other_key_order_and_signature_gives_same_digest()
    {
        var a = Action(new JsonObject { ["x"] = 1, ["y"] = "z", ["signature"] = new JsonObject { ["signature_id"] = "1" } });
        var b = Action(new JsonObject { ["y"] = "z", ["signature"] = new JsonObject { ["signature_id"] = "2" }, ["x"] = 1.0 });
        Assert.Equal(a.Digest(), b.Digest());
        Assert.NotEqual(a.Digest(), Action(new JsonObject { ["x"] = 2, ["y"] = "z" }).Digest());
    }
}

/// <summary>Mã lỗi của kết quả kiểm chữ ký và các lỗi bọc lỗi gốc.</summary>
public sealed class SignatureErrorTests
{
    [Fact]
    public void Invalid_signature_maps_to_auth_signature_invalid()
    {
        var check = new OfficerSignatureCheck(false, "digest_mismatch", null, []);
        Assert.Equal(ErrorCodes.AuthSignatureInvalid, check.ErrorCode);
        var ex = Assert.Throws<GdddException>(check.ThrowIfInvalid);
        Assert.Equal(ErrorCodes.AuthSignatureInvalid, ex.Code);
        Assert.Equal(403, ex.Definition.HttpStatus);
        Assert.Equal("digest_mismatch", Assert.Single(ex.Details!).Issue);
    }

    [Fact]
    public void Valid_signature_has_no_error()
    {
        var check = new OfficerSignatureCheck(true, null, DateTimeOffset.UtcNow, []);
        Assert.Null(check.ErrorCode);
        check.ThrowIfInvalid();
    }

    [Theory]
    [InlineData(ErrorCodes.ConflictDuplicate)]
    [InlineData(ErrorCodes.ConflictStaleVersion)]
    [InlineData(ErrorCodes.IntegrationUnavailable)]
    [InlineData(ErrorCodes.CaseInvalidTransition)]
    public void Code_with_inner_exception_keeps_code(string code)
    {
        // Cách gọi của DocumentStore.SaveChangesAsync, InternalObjects: trước T2.12 rơi vào INTERNAL_ERROR.
        var inner = new InvalidOperationException("goc");
        var ex = new GdddException(code, innerException: inner);
        Assert.Equal(code, ex.Code);
        Assert.Same(inner, ex.InnerException);
        Assert.Equal(ErrorCatalog.Get(code).DefaultMessage, ex.Message);
    }

    [Theory]
    [InlineData("transfer", CaseType.Transfer)]
    [InlineData("inheritance", CaseType.Inheritance)]
    [InlineData("lease", CaseType.Lease)]
    [InlineData("Transfer", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Case_type_text_parses_only_postgres_values(string? text, CaseType? expected) =>
        Assert.Equal(expected, EnumText.TryParseCaseType(text));
}
