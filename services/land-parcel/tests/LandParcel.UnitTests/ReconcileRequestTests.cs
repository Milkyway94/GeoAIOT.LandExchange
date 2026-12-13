using System.Text.Json.Nodes;
using Gddd.Errors;
using LandParcel.Application.Commands;

namespace LandParcel.UnitTests;

/// <summary>Thân POST /me/parcels/reconcile-request (task T2.C3); dữ liệu giả lập.</summary>
public sealed class ReconcileRequestTests
{
    private static string[] Fields(GdddException ex) => [.. (ex.Details ?? []).Select(d => d.Field + ":" + d.Issue)];

    [Fact]
    public void Body_is_trimmed_and_blank_optional_fields_become_null()
    {
        var input = ReconcileRequestCommands.Parse(new JsonObject
        {
            ["certificate_no"] = "  CS 000123 (giả lập) ",
            ["map_sheet_no"] = " ",
            ["parcel_no"] = null,
            ["admin_unit_code"] = "92TA",
            ["note"] = "Địa chỉ cũ: xã Giả Lập",
        });
        Assert.Equal(new ReconcileRequestInput("CS 000123 (giả lập)", null, null, "92TA", "Địa chỉ cũ: xã Giả Lập"), input);
    }

    [Fact]
    public void Schema_violations_are_reported_per_field()
    {
        var fields = Fields(Assert.Throws<GdddException>(() => ReconcileRequestCommands.Parse(new JsonObject
        {
            ["certificate_no"] = " ",
            ["national_id_image"] = "x", // không nhận giấy tờ nhân thân (ràng buộc 8)
            ["note"] = new string('a', ReconcileRequestCommands.MaxNoteLength + 1),
            ["parcel_no"] = 5,
        })));
        Assert.Contains("certificate_no:required", fields);
        Assert.Contains("national_id_image:unknown_field", fields);
        Assert.Contains("note:max_length_1000", fields);
        Assert.Contains("parcel_no:must_be_string", fields);
    }

    [Fact]
    public void Request_id_is_per_citizen_and_key()
    {
        var citizen = Guid.CreateVersion7();
        var a = ReconcileRequestCommands.IdFor(citizen, "k-1");
        Assert.Equal(a, ReconcileRequestCommands.IdFor(citizen, "k-1"));
        Assert.NotEqual(a, ReconcileRequestCommands.IdFor(citizen, "k-2"));
        Assert.NotEqual(a, ReconcileRequestCommands.IdFor(Guid.CreateVersion7(), "k-1"));
    }
}
