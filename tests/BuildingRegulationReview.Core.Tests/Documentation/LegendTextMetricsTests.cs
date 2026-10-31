using System;
using System.Linq;
using BuildingRegulationReview.Application.Documentation;
using Xunit;

namespace BuildingRegulationReview.Core.Tests.Documentation;

/// <summary>
/// ARCHITECTURE §6.2.12: a reason that runs to several hundred characters is broken onto as many
/// lines as the paper allows rather than deciding the width of the whole sheet, and nothing of it is
/// left off unless the user asked for a short sheet.
/// </summary>
public class LegendTextMetricsTests
{
    private const double Ems = 20;

    [Fact]
    public void AFullWidthGlyphIsCountedAsOneEmAndAHalfWidthOneAsRatherLess()
    {
        Assert.Equal(4, LegendTextMetrics.EmWidth("甲乙丙丁"), 6);
        Assert.Equal(4 * 0.55, LegendTextMetrics.EmWidth("1500"), 6);

        // The normal case here is both at once: 「甲區：1,480.00 ㎡」.
        Assert.Equal(1 + 1 + (4 * 0.55), LegendTextMetrics.EmWidth("甲區1500"), 6);
    }

    [Fact]
    public void ALineThatAlreadyFitsComesBackAsTheOneLineItWas()
    {
        var lines = LegendTextMetrics.Wrap("甲區：未符合", Ems);

        Assert.Equal(new[] { "甲區：未符合" }, lines);
    }

    [Fact]
    public void NoLimitLeavesEvenAVeryLongLineAlone()
    {
        var text = new string('甲', 400);

        Assert.Equal(new[] { text }, LegendTextMetrics.Wrap(text, 0));
        Assert.Equal(new[] { text }, LegendTextMetrics.Wrap(text, double.NaN));
    }

    [Fact]
    public void EveryLineOfAWrappedReasonStaysInsideTheWidthAndNothingIsLost()
    {
        // The shape of a 第79條之4 外牆 reason: several hundred full-width characters in one sentence.
        var text = string.Concat(Enumerable.Range(0, 60).Select(index => "外牆開口未符合" + (index % 10)));

        var lines = LegendTextMetrics.Wrap(text, Ems);

        Assert.True(lines.Count > 1);
        Assert.All(lines, line => Assert.True(
            LegendTextMetrics.EmWidth(line) <= Ems,
            $"「{line}」是 {LegendTextMetrics.EmWidth(line)} em，超過 {Ems} em"));

        // Broken, not cut: the text a reader needs is all still on the drawing.
        Assert.Equal(text, string.Concat(lines));
    }

    [Fact]
    public void ARunOfHalfWidthTextIsBrokenWhereAReaderWouldBreakItRatherThanBetweenTwoLetters()
    {
        // 14 em of 全形 then a hyphenated half-width run: the character that just fits lands inside
        // 「ghijkl」, so the break has to be backed up to the hyphen.
        var lines = LegendTextMetrics.Wrap(new string('甲', 14) + " abcdef-ghijkl", Ems);

        Assert.Equal(2, lines.Count);
        Assert.EndsWith("abcdef-", lines[0], StringComparison.Ordinal);
        Assert.Equal("ghijkl", lines[1]);
    }

    [Fact]
    public void NoContinuationLineStartsWithWhitespaceOfAnyKind()
    {
        // An unbroken half-width run that fills the line exactly, then a tab, then text that runs
        // past the next line too: the first break lands on the tab, so the second piece starts on
        // it, and because that piece ends on 全形 text it is not backed up to a break point and the
        // tab stays at its front. A continuation line that began with whitespace would differ from
        // the line LegendContent.Of reads back (it trims both ends), and every re-run would rewrite
        // a legend that already said the right thing.
        var run = new string('a', (int)(Ems / 0.55));
        var lines = LegendTextMetrics.Wrap(
            run + "\t" + new string('b', 20) + new string('甲', 10), Ems);

        Assert.True(lines.Count > 1);
        Assert.All(lines, line => Assert.Equal(line.Trim(), line));
    }

    [Fact]
    public void OneUnbrokenRunWiderThanTheWholeLineIsSplitRatherThanAllowedToOverflow()
    {
        var id = new string('a', 80);

        var lines = LegendTextMetrics.Wrap(id, Ems);

        Assert.True(lines.Count > 1);
        Assert.All(lines, line => Assert.True(LegendTextMetrics.EmWidth(line) <= Ems));
        Assert.Equal(id, string.Concat(lines));
    }

    [Fact]
    public void ALimitTooNarrowToFitAnythingIsHeldToTheReadableFloor()
    {
        var lines = LegendTextMetrics.Wrap(new string('甲', 20), 0.5);

        // Below the floor the legend comes out wider than asked for and reports itself through its
        // slot; one glyph a line would make it unreadable and enormously tall instead.
        Assert.All(lines, line => Assert.True(LegendTextMetrics.EmWidth(line) <= LegendTextMetrics.MinLineEms));
        Assert.Equal(LegendTextMetrics.MinLineEms, LegendTextMetrics.EmWidth(lines[0]), 6);
    }

    [Fact]
    public void NothingIsCappedWhenNoCapWasAskedFor()
    {
        var lines = LegendTextMetrics.Wrap(new string('甲', 200), Ems);

        Assert.Same(lines, LegendTextMetrics.Cap(lines, Ems, 0));
    }

    [Fact]
    public void ACappedRowKeepsTheLinesItWasAllowedAndSaysWhereTheRestWent()
    {
        var lines = LegendTextMetrics.Wrap(new string('甲', 200), Ems);

        var capped = LegendTextMetrics.Cap(lines, Ems, 3);

        Assert.Equal(3, capped.Count);
        Assert.Equal(lines.Take(2), capped.Take(2));
        Assert.EndsWith(LegendTextMetrics.Continuation, capped[2], StringComparison.Ordinal);

        // The marker goes inside the width, not past it: the legend was sized for these lines.
        Assert.All(capped, line => Assert.True(LegendTextMetrics.EmWidth(line) <= Ems));
    }

    [Fact]
    public void ARowShorterThanTheCapIsLeftExactlyAsItWas()
    {
        var lines = LegendTextMetrics.Wrap("甲區：未符合", Ems);

        Assert.Same(lines, LegendTextMetrics.Cap(lines, Ems, 3));
    }

    [Fact]
    public void ALimitTooNarrowToHoldTheMarkerKeepsTheMarkerRatherThanHidingThatSomethingWasLeftOut()
    {
        var lines = LegendTextMetrics.Wrap(new string('甲', 40), LegendTextMetrics.MinLineEms);

        var capped = LegendTextMetrics.Cap(lines, LegendTextMetrics.MinLineEms, 1);

        Assert.Single(capped);
        Assert.EndsWith(LegendTextMetrics.Continuation, capped[0], StringComparison.Ordinal);
    }

    [Fact]
    public void BlankTextPrintsNoLineAtAll()
    {
        Assert.Empty(LegendTextMetrics.Wrap(null, Ems));
        Assert.Empty(LegendTextMetrics.Wrap("   ", Ems));
    }
}
