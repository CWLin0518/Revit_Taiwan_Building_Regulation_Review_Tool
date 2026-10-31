using System;
using System.Linq;
using BuildingRegulationReview.Application.Documentation;
using Xunit;

namespace BuildingRegulationReview.Core.Tests.Documentation;

/// <summary>
/// P4-T05: the slot keys of the 防火檢討圖說 sheet. They are written into every viewport this tool
/// places (<see cref="ViewportPlacementSignature"/>), so they are held verbatim, like the
/// <c>ManagedOutputKey</c> tokens: changing one makes every existing sheet's viewport look as though
/// it belongs to a slot nobody asked for, and the new slot is then laid out on top of it.
/// </summary>
public sealed class ReviewSheetSlotsTests
{
    [Fact]
    public void The_three_keys_are_these_exact_strings()
    {
        Assert.Equal("plan", ReviewSheetSlots.Plan);
        Assert.Equal("legend", ReviewSheetSlots.Legend);
        Assert.Equal("diagram", ReviewSheetSlots.Diagram);
    }

    [Fact]
    public void All_lists_them_in_the_order_the_sheet_is_laid_out_in()
    {
        Assert.Equal(new[] { "plan", "legend", "diagram" }, ReviewSheetSlots.All);
    }

    /// <summary>
    /// A key carrying the separator would lay out and preview perfectly and then fail inside the
    /// assembly transaction, because the record it goes into is slash-delimited.
    /// </summary>
    [Fact]
    public void Every_key_can_be_recorded_on_a_viewport()
    {
        Assert.All(ReviewSheetSlots.All, key =>
        {
            Assert.DoesNotContain(ViewportPlacementSignature.Separator, key);
            Assert.NotNull(new SheetSlotRequest(key, SheetSlotKind.Legend));
        });
    }

    [Fact]
    public void A_key_this_build_does_not_know_is_not_claimed()
    {
        Assert.All(ReviewSheetSlots.All, key => Assert.True(ReviewSheetSlots.IsKnown(key)));

        Assert.False(ReviewSheetSlots.IsKnown("schedule"));
        Assert.False(ReviewSheetSlots.IsKnown("Plan"));
        Assert.False(ReviewSheetSlots.IsKnown(""));
        Assert.False(ReviewSheetSlots.IsKnown(null!));
    }

    [Fact]
    public void No_two_slots_share_a_key()
    {
        Assert.Equal(ReviewSheetSlots.All.Count, ReviewSheetSlots.All.Distinct(StringComparer.Ordinal).Count());
    }
}
