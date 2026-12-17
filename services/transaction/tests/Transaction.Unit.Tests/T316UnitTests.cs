using Gddd.DataMasking;
using Transaction.Domain;

namespace Transaction.Unit.Tests;

/// <summary>Task T3.16 (G-14): che số định danh cùng mẫu docs/09 (0920•••••417). Dữ liệu giả lập.</summary>
public sealed class T316UnitTests
{
    [Theory]
    [InlineData("092012345417", "0920•••••417")]
    [InlineData(" 092012345417 ", "0920•••••417")]
    [InlineData("1234567", "•••••••")]
    [InlineData("123", "•••")]
    public void NationalId_KeepsFourHeadAndThreeTail_WithDots(string input, string expected) =>
        Assert.Equal(expected, Masking.NationalId(input));

    [Fact]
    public void NationalId_RejectsBlank() => Assert.ThrowsAny<ArgumentException>(() => Masking.NationalId(" "));
}
