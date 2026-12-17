using System.Text.Json;
using Gddd.Errors;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Transaction.Application;
using Transaction.Domain;
using Transaction.Infrastructure.Persistence;

namespace Transaction.Unit.Tests;

/// <summary>
/// Task T4.31: cột seq (transaction V014) khai là cột CSDL sinh, không ghi từ ứng dụng; ngưỡng duyệt hai cấp không có mặc
/// định trong mã (NB-04); appsettings.json của ảnh không mang giá trị riêng của bản triển khai.
/// </summary>
public sealed class T431UnitTests
{
    public static TheoryData<Type> HistoryTypes => [typeof(CaseStateHistory), typeof(SystemSettingHistory), typeof(CaseAssignment), typeof(ComplaintResponse)];

    [Theory]
    [MemberData(nameof(HistoryTypes))]
    public void Seq_IsDatabaseGenerated_NeverSentOnInsertOrUpdate(Type entity)
    {
        var options = new DbContextOptionsBuilder<TransactionDbContext>()
            .UseNpgsql("Host=localhost;Database=khong-ket-noi", Transaction.Infrastructure.DependencyInjection.ConfigureNpgsql).Options;
        using var db = new TransactionDbContext(options, new Gddd.DataScope.DataScopeAccessor());
        var seq = db.Model.FindEntityType(entity)!.FindProperty("Seq")!;
        Assert.Equal("seq", seq.GetColumnName());
        Assert.Equal(ValueGenerated.OnAdd, seq.ValueGenerated);
        Assert.Equal(PropertySaveBehavior.Ignore, seq.GetBeforeSaveBehavior());
        Assert.Equal(PropertySaveBehavior.Ignore, seq.GetAfterSaveBehavior());
    }

    [Fact]
    public void TwoLevelApproval_HasNoBuiltInDefault()
    {
        Assert.Null(new CaseSettings().TwoLevelApprovalVnd);
        var error = Assert.Throws<GdddException>(() => new CaseSettings().RequireTwoLevelApprovalVnd());
        Assert.Equal(ErrorCodes.IntegrationNotConnected, error.Code);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("null", null)]
    [InlineData("0", null)]
    [InlineData("-5", null)]
    [InlineData("1.5", null)]
    [InlineData("\"abc\"", null)]
    [InlineData("không phải json", null)]
    [InlineData("2500000000", 2_500_000_000L)]
    public void TwoLevelApproval_ParsedOnlyAsPositiveInteger(string? raw, long? expected)
    {
        Assert.Equal(expected, CaseSettings.ParseTwoLevelApprovalVnd(raw));
        var settings = new CaseSettings { TwoLevelApprovalVnd = expected };
        if (expected is { } v)
        {
            Assert.Equal(v, settings.RequireTwoLevelApprovalVnd());
        }
    }

    [Fact]
    public void ImageAppSettings_HaveNoDeploymentSpecificValues()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "../../../../../src/Transaction.Api/appsettings.json");
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var root = doc.RootElement;
        Assert.False(root.TryGetProperty("Finance", out var finance) && finance.TryGetProperty("TreasuryName", out _),
            "Finance:TreasuryName là giá trị của bản triển khai, không nằm trong ảnh");
        Assert.Equal(0, root.GetProperty("Payment").GetProperty("AllowedReturnUrlPrefixes").GetArrayLength());
    }
}
