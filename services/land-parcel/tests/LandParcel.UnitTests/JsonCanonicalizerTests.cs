using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using LandParcel.Application;

namespace LandParcel.UnitTests;

/// <summary>RFC 8785 (JCS): ví dụ mục 3.2.2, 3.2.3 và bảng số của Phụ lục B.</summary>
public sealed class JsonCanonicalizerTests
{
    [Theory]
    [InlineData("0000000000000000", "0")]
    [InlineData("8000000000000000", "0")]
    [InlineData("0000000000000001", "5e-324")]
    [InlineData("8000000000000001", "-5e-324")]
    [InlineData("7fefffffffffffff", "1.7976931348623157e+308")]
    [InlineData("ffefffffffffffff", "-1.7976931348623157e+308")]
    [InlineData("4340000000000000", "9007199254740992")]
    [InlineData("c340000000000000", "-9007199254740992")]
    [InlineData("4430000000000000", "295147905179352830000")]
    [InlineData("44b52d02c7e14af5", "9.999999999999997e+22")]
    [InlineData("44b52d02c7e14af6", "1e+23")]
    [InlineData("44b52d02c7e14af7", "1.0000000000000001e+23")]
    [InlineData("444b1ae4d6e2ef4e", "999999999999999700000")]
    [InlineData("444b1ae4d6e2ef4f", "999999999999999900000")]
    [InlineData("444b1ae4d6e2ef50", "1e+21")]
    [InlineData("3eb0c6f7a0b5ed8c", "9.999999999999997e-7")]
    [InlineData("3eb0c6f7a0b5ed8d", "0.000001")]
    [InlineData("41b3de4355555553", "333333333.3333332")]
    [InlineData("41b3de4355555554", "333333333.33333325")]
    [InlineData("41b3de4355555555", "333333333.3333333")]
    [InlineData("41b3de4355555556", "333333333.3333334")]
    [InlineData("41b3de4355555557", "333333333.33333343")]
    [InlineData("becbf647612f3696", "-0.0000033333333333333333")]
    [InlineData("43143ff3c1cb0959", "1424953923781206.2")]
    public void Numbers_follow_appendix_b(string ieeeHex, string expected)
    {
        var value = BitConverter.Int64BitsToDouble(long.Parse(ieeeHex, NumberStyles.HexNumber, CultureInfo.InvariantCulture));
        Assert.Equal(expected, JsonCanonicalizer.FormatNumber(value));
    }

    [Fact]
    public void Example_of_section_3_2_2_is_reproduced()
    {
        const string input = """
            {
              "numbers": [333333333.33333329, 1E30, 4.50, 2e-3, 0.000000000000000000000000001],
              "string": "\u20ac$\u000F\u000aA'\u0042\u0022\u005c\\\"\/",
              "literals": [null, true, false]
            }
            """;
        const string expected = "{\"literals\":[null,true,false],\"numbers\":[333333333.3333333,1e+30,4.5,0.002,1e-27],\"string\":\"€$\\u000f\\nA'B\\\"\\\\\\\\\\\"/\"}";
        Assert.Equal(expected, JsonCanonicalizer.Serialize(JsonNode.Parse(input)));
    }

    [Fact]
    public void Properties_are_sorted_by_utf16_code_units_as_in_section_3_2_3()
    {
        const string input = """
            {
              "\u20ac": "Euro Sign",
              "\r": "Carriage Return",
              "\ufb33": "Hebrew Letter Dalet With Dagesh",
              "1": "One",
              "\ud83d\ude00": "Emoji: Grinning Face",
              "\u0080": "Control",
              "\u00f6": "Latin Small Letter O With Diaeresis"
            }
            """;
        var output = JsonCanonicalizer.Serialize(JsonNode.Parse(input));
        Assert.Equal(
            "{\"\\r\":\"Carriage Return\",\"1\":\"One\",\"\u0080\":\"Control\",\"ö\":\"Latin Small Letter O With Diaeresis\","
            + "\"€\":\"Euro Sign\",\"😀\":\"Emoji: Grinning Face\",\"\ufb33\":\"Hebrew Letter Dalet With Dagesh\"}",
            output);

        // Mục 3.2.4: chuỗi byte UTF-8 của khoá \u0080 là C2 80.
        var bytes = JsonCanonicalizer.SerializeUtf8(JsonNode.Parse(input));
        Assert.True(bytes.AsSpan().IndexOf(new byte[] { 0x22, 0xC2, 0x80, 0x22 }) >= 0);
    }

    [Fact]
    public void Nested_whitespace_and_unicode_are_normalised()
    {
        var node = JsonNode.Parse("{ \"b\" : [ 1.0 , {\"z\":1,\"a\":\"Cần Thơ\"} ], \"a\" : \"\\u0041\" }");
        Assert.Equal("{\"a\":\"A\",\"b\":[1,{\"a\":\"Cần Thơ\",\"z\":1}]}", JsonCanonicalizer.Serialize(node));
        Assert.Equal(Encoding.UTF8.GetBytes(JsonCanonicalizer.Serialize(node)), JsonCanonicalizer.SerializeUtf8(node));
    }

    [Fact]
    public void Non_finite_numbers_and_lone_surrogates_are_rejected()
    {
        Assert.Throws<ArgumentException>(() => JsonCanonicalizer.FormatNumber(double.NaN));
        Assert.Throws<ArgumentException>(() => JsonCanonicalizer.FormatNumber(double.PositiveInfinity));
        Assert.Throws<ArgumentException>(() => JsonCanonicalizer.Serialize(JsonValue.Create("\ud800x")));
    }
}
