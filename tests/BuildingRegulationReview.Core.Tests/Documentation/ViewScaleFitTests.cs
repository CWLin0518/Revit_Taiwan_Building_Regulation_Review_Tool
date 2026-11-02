using System.Linq;
using BuildingRegulationReview.Application.Documentation;
using Xunit;

namespace BuildingRegulationReview.Core.Tests.Documentation;

/// <summary>
/// 驗證清單 C-26: a viewport's size on the sheet is the view's extent divided by the view's scale,
/// so the layout only gets what it reserved if the scale is chosen to match. These hold the choice
/// of scale — the rung, the rounding direction, and the two cases where the tool has to speak up
/// instead of silently drawing something that does not fit.
/// </summary>
public class ViewScaleFitTests
{
    private static SheetRegion Slot(double widthMm, double heightMm) => new SheetRegion(10, 10, widthMm, heightMm);

    [Fact]
    public void TheLadderIsAscendingAndEveryRungIsAUsableScale()
    {
        Assert.NotEmpty(ViewScaleFit.Ladder);
        Assert.All(ViewScaleFit.Ladder, rung => Assert.True(rung >= 1));
        Assert.Equal(ViewScaleFit.Ladder.OrderBy(rung => rung), ViewScaleFit.Ladder);
        Assert.Equal(ViewScaleFit.Ladder.Distinct(), ViewScaleFit.Ladder);
    }

    [Fact]
    public void ADrawingTooBigForItsSlotIsTakenToTheNextCoarserRung()
    {
        // 45 m of building printed at 1:100 is 450 mm; the slot is 405 mm.
        var fit = ViewScaleFit.Of(100, 450, 350, Slot(405, 574));

        Assert.NotNull(fit);
        Assert.True(fit!.IsChange);
        Assert.Equal(125, fit.Scale);
        Assert.True(fit.Fits);
        Assert.True(fit.PredictedWidthMm <= 405);
        Assert.True(fit.PredictedHeightMm <= 574);
    }

    [Fact]
    public void ADrawingWellInsideItsSlotIsTakenToTheFinestRungThatStillFits()
    {
        // The same 45 m at 1:500 is 90 mm in a 405 mm slot: the paper is there to be used.
        var fit = ViewScaleFit.Of(500, 90, 70, Slot(405, 574));

        Assert.NotNull(fit);
        Assert.Equal(125, fit!.Scale);
        Assert.True(fit.Fits);
    }

    [Fact]
    public void TheHeightDecidesWhenItIsTheTighterDirection()
    {
        // 455 m × 346 m of 單線圖 at 1:10 — the sheet it actually produced (C-26) — in the side
        // column, which is short rather than narrow.
        var fit = ViewScaleFit.Of(10, 4551, 3463, Slot(248, 81));

        Assert.NotNull(fit);
        Assert.Equal(500, fit!.Scale);
        Assert.True(fit.Fits);
        Assert.True(fit.PredictedHeightMm <= 81 + SheetRegion.TouchToleranceMm);
    }

    [Fact]
    public void TheAnswerDoesNotDependOnTheScaleTheViewHappensToBeAtNow()
    {
        // The same content and the same slot, read at three different scales: a fit that moved with
        // the scale it was read at would oscillate between two rungs on every re-run.
        var slot = Slot(405, 574);
        var first = ViewScaleFit.Of(50, 900, 700, slot);
        var second = ViewScaleFit.Of(100, 450, 350, slot);
        var third = ViewScaleFit.Of(200, 225, 175, slot);

        Assert.Equal(first!.Scale, second!.Scale);
        Assert.Equal(second.Scale, third!.Scale);
    }

    [Fact]
    public void FittingAViewTwiceChangesItOnlyTheFirstTime()
    {
        var slot = Slot(405, 574);
        var first = ViewScaleFit.Of(100, 450, 350, slot)!;
        var again = ViewScaleFit.Of(first.Scale, first.PredictedWidthMm, first.PredictedHeightMm, slot)!;

        Assert.True(first.IsChange);
        Assert.False(again.IsChange);
        Assert.Equal(first.Scale, again.Scale);
    }

    [Fact]
    public void AViewAlreadyAtTheRightScaleIsLeftAlone()
    {
        // Content that fills the slot's width exactly at the rung the view is already on.
        var fit = ViewScaleFit.Of(200, 405, 287, Slot(405, 574));

        Assert.NotNull(fit);
        Assert.Equal(200, fit!.Scale);
        Assert.False(fit.IsChange);
        Assert.True(fit.Fits);
    }

    [Fact]
    public void ContentPastTheLastRungIsReportedRatherThanRoundedAway()
    {
        var fit = ViewScaleFit.Of(1, 90_000_000, 1000, Slot(100, 100));

        Assert.NotNull(fit);
        Assert.Equal(ViewScaleFit.Ladder[ViewScaleFit.Ladder.Count - 1], fit!.Scale);
        Assert.False(fit.Fits);

        var action = fit.TooLargeFor("FL2 檢討平面");
        Assert.Equal(ViewScaleFit.Subject, action.Subject);
        Assert.Contains("FL2 檢討平面", action.Reason);
        Assert.False(string.IsNullOrWhiteSpace(action.Suggestion));
    }

    [Theory]
    [InlineData(0, 100, 100)]
    [InlineData(100, 0, 100)]
    [InlineData(100, 100, 0)]
    [InlineData(100, double.NaN, 100)]
    public void NothingToDecideComesBackAsNoFitRatherThanAGuess(int scale, double widthMm, double heightMm)
    {
        Assert.Null(ViewScaleFit.Of(scale, widthMm, heightMm, Slot(405, 574)));
    }

    [Fact]
    public void AnEmptySlotIsNotSomethingToFitInto()
    {
        Assert.Null(ViewScaleFit.Of(100, 450, 350, SheetRegion.Empty));
    }

    [Fact]
    public void TheNoteSaysWhichViewChangedAndFromWhatToWhat()
    {
        var note = ViewScaleFit.Of(100, 450, 350, Slot(405, 574))!.NoteFor("FL2 檢討平面");

        Assert.Contains("FL2 檢討平面", note);
        Assert.Contains("1:100", note);
        Assert.Contains("1:125", note);
    }

    /// <summary>
    /// 驗證清單 C-30 的 (a): a rescale is a change this run made to the model, so it is also one line
    /// of the ledger — short, and a noun phrase, because the step puts 已更新 in front of it.
    /// </summary>
    [Fact]
    public void TheStepIsOneCountableChangeAndNotTheWholeExplanation()
    {
        var fit = ViewScaleFit.Of(100, 450, 350, Slot(405, 574))!;
        var step = fit.StepFor("FL2 檢討平面");

        Assert.Equal("視圖「FL2 檢討平面」的比例（1:100 → 1:125）", step);
        Assert.Equal(
            "已更新視圖「FL2 檢討平面」的比例（1:100 → 1:125）",
            new SheetAssemblyResultItem(SheetChange.Update, step).Text);

        // Why it was done and what else it affects stay in the note: the ledger counts, the note
        // explains, and printing the explanation twice reads as two findings.
        Assert.DoesNotContain("放得進", step);
        Assert.DoesNotContain("其他用到同一個視圖", step);
    }

    [Fact]
    public void ALockedScaleIsSaidWithTheScaleTheViewStillReports()
    {
        var action = ViewScaleFit.Of(100, 450, 350, Slot(405, 574))!.LockedFor("FL2 檢討平面", 100);

        Assert.Equal(ViewScaleFit.Subject, action.Subject);
        Assert.Contains("1:100", action.Reason);
        Assert.Contains("1:125", action.Suggestion);
    }
}
