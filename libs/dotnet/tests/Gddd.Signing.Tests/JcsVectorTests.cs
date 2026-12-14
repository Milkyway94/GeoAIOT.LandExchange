using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Gddd.Testing;

namespace Gddd.Signing.Tests;

/// <summary>
/// Kiểm trên tệp vector dùng chung libs/testdata/jcs/vectors.json; libs/go/jcs đọc cùng tệp, nên đạt cả hai
/// phía nghĩa là bản .NET và bản Go cho cùng chuỗi byte (kiểm chéo, task T2.15).
/// </summary>
public sealed class JcsVectorTests
{
    private static readonly Lazy<JsonDocument> Vectors = new(() =>
        JsonDocument.Parse(File.ReadAllBytes(Path.Combine(RepoPaths.Root, "libs", "testdata", "jcs", "vectors.json"))));

    public static TheoryData<string> CanonicalizeNames() => Names("canonicalize");

    public static TheoryData<string> InvalidNames() => Names("invalid");

    public static TheoryData<string> SignedActionNames() => Names("signed_action");

    public static TheoryData<string, string> NumberVectors()
    {
        var data = new TheoryData<string, string>();
        foreach (var item in Section("numbers").EnumerateArray())
        {
            data.Add(item.GetProperty("ieee_hex").GetString()!, item.GetProperty("expected").GetString()!);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(CanonicalizeNames))]
    public void Canonicalize_matches_vector(string name)
    {
        var vector = Find("canonicalize", name);
        var output = JsonCanonicalizer.Canonicalize(Utf8(vector, "input"));
        Assert.Equal(Utf8(vector, "expected").ToArray(), output);
    }

    [Theory]
    [MemberData(nameof(CanonicalizeNames))]
    public void Canonicalize_from_node_matches_vector(string name)
    {
        var vector = Find("canonicalize", name);
        var node = JsonNode.Parse(vector.GetProperty("input").GetString()!);
        Assert.Equal(Utf8(vector, "expected").ToArray(), JsonCanonicalizer.Canonicalize(node));
    }

    [Theory]
    [MemberData(nameof(CanonicalizeNames))]
    public void Canonical_output_is_a_fixed_point(string name)
    {
        var expected = Utf8(Find("canonicalize", name), "expected");
        Assert.Equal(expected.ToArray(), JsonCanonicalizer.Canonicalize(expected));
    }

    [Theory]
    [MemberData(nameof(NumberVectors))]
    public void Numbers_follow_rfc8785_appendix_b(string ieeeHex, string expected)
    {
        var value = BitConverter.Int64BitsToDouble(long.Parse(ieeeHex, NumberStyles.HexNumber, CultureInfo.InvariantCulture));
        Assert.Equal(expected, JsonCanonicalizer.FormatNumber(value));
    }

    [Theory]
    [MemberData(nameof(InvalidNames))]
    public void Input_outside_i_json_is_rejected(string name)
    {
        var input = Utf8(Find("invalid", name), "input");
        Assert.ThrowsAny<ArgumentException>(() => JsonCanonicalizer.Canonicalize(input));
    }

    [Fact]
    public void Depth_limit_allows_sixty_four_levels()
    {
        var vector = Section("depth_ok");
        Assert.Equal(Utf8(vector, "expected").ToArray(), JsonCanonicalizer.Canonicalize(Utf8(vector, "input")));
    }

    [Theory]
    [MemberData(nameof(SignedActionNames))]
    public void Signed_action_matches_vector(string name)
    {
        var vector = Find("signed_action", name);
        var bodyText = vector.GetProperty("body").GetString();
        var body = bodyText is null ? null : JsonNode.Parse(bodyText)!.AsObject();
        var action = SignedAction.FromIfMatch(
            vector.GetProperty("action_code").GetString()!,
            vector.GetProperty("target_type").GetString()!,
            vector.GetProperty("target_id").GetString()!,
            vector.GetProperty("if_match").GetString(),
            body);

        Assert.Equal(vector.GetProperty("expected").GetString(), Encoding.UTF8.GetString(action.ToCanonicalJson()));
        Assert.Equal(vector.GetProperty("sha256").GetString(), Convert.ToHexStringLower(action.Digest()));
        Assert.Equal(SHA256.HashData(action.ToCanonicalJson()), action.Digest());
    }

    [Fact]
    public void Target_version_normalisation_matches_vectors()
    {
        var section = Section("target_version");
        foreach (var item in section.GetProperty("valid").EnumerateArray())
        {
            Assert.Equal(item.GetProperty("expected").GetString(), SignedAction.NormalizeTargetVersion(item.GetProperty("if_match").GetString()));
        }

        foreach (var item in section.GetProperty("invalid").EnumerateArray())
        {
            var value = item.GetString();
            Assert.Throws<ArgumentException>(() => SignedAction.NormalizeTargetVersion(value));
        }

        Assert.Null(SignedAction.NormalizeTargetVersion(null));
    }

    private static TheoryData<string> Names(string section)
    {
        var data = new TheoryData<string>();
        foreach (var item in Section(section).EnumerateArray())
        {
            data.Add(item.GetProperty("name").GetString()!);
        }

        return data;
    }

    private static JsonElement Section(string name) => Vectors.Value.RootElement.GetProperty(name);

    private static JsonElement Find(string section, string name) =>
        Section(section).EnumerateArray().Single(v => v.GetProperty("name").GetString() == name);

    private static ReadOnlyMemory<byte> Utf8(JsonElement vector, string property) =>
        Encoding.UTF8.GetBytes(vector.GetProperty(property).GetString()!);
}
