using System;
using BuildingRegulationReview.Application.Documentation;
using Xunit;

namespace BuildingRegulationReview.Core.Tests.Documentation;

/// <summary>
/// P4-T04「若人工移動過 Viewport，更新時應保留位置，除非選擇『重新排版』」(spec 12.3). The record the
/// tool writes on a viewport it places, and the one question it exists to answer: is the viewport
/// where the tool left it, or where somebody moved it?
/// </summary>
/// <remarks>
/// The adapter that reads these records cannot be unit tested — it needs a sheet open in Revit — so
/// the format and the decision are asserted here, which is the only coverage they can get. The
/// decision's bias is asserted too (a record that cannot be read keeps the user's position), because
/// it is a deliberate choice and not a fallback: of the two ways to be wrong, moving a viewport the
/// user positioned is the one that loses work.
/// </remarks>
public sealed class ViewportPlacementSignatureTests
{
    private const string SlotKey = "legend.summary";

    [Fact]
    public void A_record_round_trips_the_slot_it_is_for_and_the_centre_the_tool_placed_it_at()
    {
        var signature = ViewportPlacementSignature.Format(SlotKey, 123.5, -47.25);

        Assert.True(
            ViewportPlacementSignature.TryParse(signature, out var slotKey, out var x, out var y),
            "工具自己寫出來的位置記錄必須讀得回來");
        Assert.Equal(SlotKey, slotKey);
        Assert.Equal(123.5, x);
        Assert.Equal(-47.25, y);
    }

    [Fact]
    public void A_record_carries_the_prefix_and_version_that_say_what_shape_it_is()
    {
        var signature = ViewportPlacementSignature.Format(SlotKey, 10, 20);

        Assert.StartsWith(
            ViewportPlacementSignature.Prefix + "/" + ViewportPlacementSignature.CurrentVersion + "/",
            signature,
            StringComparison.Ordinal);
    }

    [Fact]
    public void A_record_is_written_with_invariant_numbers_so_it_reads_back_on_any_machine()
    {
        // The project runs on machines whose decimal separator is not a dot. A record written with a
        // comma would be parsed as a different number, or not at all, and the viewport would move.
        var signature = ViewportPlacementSignature.Format(SlotKey, 1234.125, 0.5);

        Assert.Equal("BCRVP/1/legend.summary/1234.125/0.5", signature);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void A_record_always_names_the_slot_it_is_for(string? slotKey)
    {
        Assert.Throws<ArgumentException>(() => ViewportPlacementSignature.Format(slotKey!, 10, 20));
    }

    [Fact]
    public void A_slot_key_holding_the_separator_is_refused_rather_than_written_unreadably()
    {
        // Allowing it would make a five-field record out of six fields, and TryParse would reject the
        // tool's own record — which reads as「使用者移動過」and pins the viewport forever.
        Assert.Throws<ArgumentException>(() => ViewportPlacementSignature.Format("legend/summary", 10, 20));
    }

    [Theory]
    [InlineData(double.NaN, 0d)]
    [InlineData(double.PositiveInfinity, 0d)]
    [InlineData(0d, double.NaN)]
    [InlineData(0d, double.NegativeInfinity)]
    public void A_centre_that_is_not_a_finite_number_is_refused(double x, double y)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => ViewportPlacementSignature.Format(SlotKey, x, y));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("1F 防火區劃檢討")]                    // the sheet's own mark, not a placement record
    [InlineData("BCRVP/1/plan/10")]                   // too few fields
    [InlineData("BCRVP/1/plan/10/20/30")]             // too many
    [InlineData("OTHER/1/plan/10/20")]                // somebody else's prefix
    [InlineData("BCRVP/2/plan/10/20")]                // written by a later build
    [InlineData("BCRVP/1//10/20")]                    // no slot
    [InlineData("BCRVP/1/plan/ten/20")]               // not a number
    [InlineData("BCRVP/1/plan/NaN/20")]               // a number, but not a position
    [InlineData("BCRVP/1/plan/10/Infinity")]
    public void Anything_that_is_not_a_record_of_this_shape_is_not_read_as_one(string? signature)
    {
        Assert.False(
            ViewportPlacementSignature.TryParse(signature, out var slotKey, out var x, out var y),
            "半讀得懂的記錄不得被當成位置：這裡猜錯會把使用者排好的視埠移走");
        Assert.Equal(string.Empty, slotKey);
        Assert.Equal(0, x);
        Assert.Equal(0, y);
    }

    [Fact]
    public void A_viewport_sitting_where_the_record_says_the_tool_left_it_is_not_a_manual_position()
    {
        var signature = ViewportPlacementSignature.Format(SlotKey, 400, 300);

        Assert.False(
            ViewportPlacementSignature.IsManualPosition(signature, 400, 300),
            "位置與記錄相符就是工具自己放的，自動排版可以重新安排");
    }

    [Theory]
    [InlineData(412, 300)]
    [InlineData(400, 288)]
    [InlineData(412, 288)]
    public void A_viewport_moved_away_from_where_the_record_says_is_the_users_position(double x, double y)
    {
        var signature = ViewportPlacementSignature.Format(SlotKey, 400, 300);

        Assert.True(
            ViewportPlacementSignature.IsManualPosition(signature, x, y),
            "位置與記錄對不上代表使用者移動過，更新時要保留");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("1F 防火區劃檢討")]
    [InlineData("BCRVP/2/plan/400/300")]
    public void A_viewport_with_no_readable_record_counts_as_the_users_position(string? signature)
    {
        // Deliberate: the tool does not know who placed it — an older build wrote no record, and a
        // viewport somebody made themselves has none either. 「重新排版」is the way out, and the
        // adapter says so rather than leaving the user to notice.
        Assert.True(
            ViewportPlacementSignature.IsManualPosition(signature, 400, 300),
            "沒有記錄或讀不懂的一律算人工位置，保留現況");

        // At the sheet's own origin too: a viewport there must not read as the tool's just because an
        // unreadable record leaves the compared centre at zero as well.
        Assert.True(
            ViewportPlacementSignature.IsManualPosition(signature, 0, 0),
            "原點上的視埠同樣算人工位置，這條規則與座標值無關");
    }

    [Fact]
    public void A_move_no_larger_than_the_touch_tolerance_is_not_a_move()
    {
        var signature = ViewportPlacementSignature.Format(SlotKey, 400, 300);

        Assert.False(
            ViewportPlacementSignature.IsManualPosition(
                signature,
                400 + SheetRegion.TouchToleranceMm,
                300 - SheetRegion.TouchToleranceMm),
            "剛好容差之內不算移動：圖紙座標在 Revit 是 feet，換回 mm 會有尾差");

        Assert.True(
            ViewportPlacementSignature.IsManualPosition(
                signature,
                400 + (SheetRegion.TouchToleranceMm * 3),
                300),
            "超過容差才算移動");
    }

    [Fact]
    public void A_slot_key_that_cannot_be_recorded_is_refused_where_the_key_is_made()
    {
        // The separator divides the record's fields, so a key containing it has no record. Refused by
        // the slot request, which is built while the layout is: left to Format, the run would lay
        // out, preview and plan without complaint and then throw inside the assembly transaction,
        // rolling everything back with a developer's English sentence shown as the reason.
        var exception = Assert.Throws<ArgumentException>(() => new SheetSlotRequest(
            "legend" + ViewportPlacementSignature.Separator + "colors",
            SheetSlotKind.Legend));

        Assert.Equal("key", exception.ParamName);

        // The same rule, still enforced at the far end: Format is the reason the rule exists.
        Assert.Throws<ArgumentException>(() => ViewportPlacementSignature.Format("legend/colors", 0, 0));

        // And a key that can be recorded round-trips through a slot request untouched.
        var slot = new SheetSlotRequest("legend.summary", SheetSlotKind.Legend);
        Assert.True(ViewportPlacementSignature.TryParse(
            ViewportPlacementSignature.Format(slot.Key, 120, 80),
            out var readBack,
            out _,
            out _));
        Assert.Equal("legend.summary", readBack);
    }
}
