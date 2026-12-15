using System.Text.Json;
using Gddd.Testing;

namespace Gddd.DataMasking.Tests;

/// <summary>
/// Kiểm trên tệp vector dùng chung libs/testdata/masking/national_id.json; libs/go/masking đọc cùng tệp, nên đạt cả hai
/// phía nghĩa là bản .NET và bản Go che giống nhau (docs/09 mục 9.4, task T4.15).
/// </summary>
public sealed class MaskingTests
{
    private static readonly Lazy<JsonDocument> Vectors = new(() =>
        JsonDocument.Parse(File.ReadAllBytes(Path.Combine(RepoPaths.Root, "libs", "testdata", "masking", "national_id.json"))));

    public static TheoryData<string, string> MaskVectors()
    {
        var data = new TheoryData<string, string>();
        foreach (var item in Vectors.Value.RootElement.GetProperty("mask").EnumerateArray())
        {
            data.Add(item.GetProperty("input").GetString()!, item.GetProperty("expected").GetString()!);
        }

        return data;
    }

    public static TheoryData<string, string?> NormalizeVectors()
    {
        var data = new TheoryData<string, string?>();
        foreach (var item in Vectors.Value.RootElement.GetProperty("normalize").EnumerateArray())
        {
            data.Add(item.GetProperty("input").GetString()!, item.GetProperty("expected").GetString());
        }

        return data;
    }

    [Fact]
    public void Parameters_match_shared_vector_file()
    {
        var root = Vectors.Value.RootElement;
        Assert.Equal(Masking.NationalIdHead, root.GetProperty("head").GetInt32());
        Assert.Equal(Masking.NationalIdTail, root.GetProperty("tail").GetInt32());
        Assert.Equal(Masking.MaskChar.ToString(), root.GetProperty("mask_char").GetString());
    }

    [Theory]
    [MemberData(nameof(MaskVectors))]
    public void NationalId_matches_shared_vector(string input, string expected)
    {
        Assert.Equal(expected, Masking.NationalId(input));
    }

    [Theory]
    [MemberData(nameof(NormalizeVectors))]
    public void NormalizeMaskedNationalId_matches_shared_vector(string input, string? expected)
    {
        Assert.Equal(expected, Masking.NormalizeMaskedNationalId(input));
    }

    [Fact]
    public void NormalizeMaskedNationalId_returns_null_for_null()
    {
        Assert.Null(Masking.NormalizeMaskedNationalId(null));
    }

    [Theory]
    [InlineData("092012345417", 3, 2, "092•••••••17")]
    [InlineData("1234", 0, 0, "••••")]
    public void NationalId_with_parameters_keeps_requested_ends(string input, int head, int tail, string expected)
    {
        Assert.Equal(expected, Masking.NationalId(input, head, tail));
    }

    [Fact]
    public void NationalId_rejects_blank_and_negative_parameters()
    {
        Assert.Throws<ArgumentException>(() => Masking.NationalId("   "));
        Assert.Throws<ArgumentOutOfRangeException>(() => Masking.NationalId("092012345417", -1, 3));
        Assert.Throws<ArgumentOutOfRangeException>(() => Masking.NationalId("092012345417", 4, -1));
    }
}
