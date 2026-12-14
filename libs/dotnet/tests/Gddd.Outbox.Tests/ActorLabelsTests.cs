namespace Gddd.Outbox.Tests;

public sealed class ActorLabelsTests
{
    [Fact]
    public void Officer_GhepHoTenVaTenVaiTro()
    {
        Assert.Equal("Nguyễn Văn A (Cán bộ xác thực)", ActorLabels.Officer("Nguyễn Văn A", "verification_officer"));
    }

    [Fact]
    public void Officer_ThieuHoTen_ChiTenVaiTro()
    {
        Assert.Equal("Lãnh đạo đơn vị", ActorLabels.Officer(null, "unit_leader"));
        Assert.Equal("Lãnh đạo đơn vị", ActorLabels.Officer("  ", "unit_leader"));
    }

    [Fact]
    public void Officer_VaiTroLa_GhiCanBo()
    {
        Assert.Equal("Cán bộ", ActorLabels.Officer(null, null));
        Assert.Equal("Trần B (Cán bộ)", ActorLabels.Officer("Trần B", "vai_tro_la"));
    }

    [Fact]
    public void Officer_HoTenQuaDai_CatTrongGioiHan()
    {
        var label = ActorLabels.Officer(new string('a', 500), "receiving_officer");
        Assert.Equal(ActorLabels.MaxLength, label.Length);
        Assert.EndsWith("(Cán bộ tiếp nhận)", label, StringComparison.Ordinal);
    }

    [Fact]
    public void Officer_KhongChuaDinhDanhKyThuat()
    {
        Assert.DoesNotContain("officer:", ActorLabels.Officer("Lê C", "receiving_officer"), StringComparison.Ordinal);
    }
}
