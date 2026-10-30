using System;
using BuildingRegulationReview.Application.Documentation;
using BuildingRegulationReview.Domain.Reviews;
using BuildingRegulationReview.Domain.Rules.Expressions;
using Xunit;

namespace BuildingRegulationReview.Core.Tests.Documentation;

/// <summary>
/// Spec 12.1: every 區劃 prints <c>{區劃名稱}：{實際面積} ≦ {規定面積} — {結果}（{條文}）</c>, and anything
/// short of a pass says why instead of printing a bare <c>...ok</c>.
/// </summary>
public class ReviewSummaryRowTests
{
    private static ReviewValue Area(double squareMeters) => ReviewValue.Quantity(squareMeters, ReviewUnit.SquareMeter);

    [Fact]
    public void APassReadsTheWayTheClauseAsks()
    {
        var row = new ReviewSummaryRow(
            "甲區",
            ReviewStatus.Pass,
            "建築技術規則建築設計施工編第79條第1項",
            Area(1480),
            Area(1500),
            RuleComparator.LessOrEqual);

        Assert.Equal(
            "甲區：1,480.00 ㎡ ≦ 1,500.00 ㎡ — 符合（建築技術規則建築設計施工編第79條第1項）",
            row.Text);
    }

    [Fact]
    public void AFailCarriesItsReasonOntoThePaper()
    {
        var row = new ReviewSummaryRow(
            "乙區",
            ReviewStatus.Fail,
            "第79條第1項",
            Area(1680.5),
            Area(1500),
            RuleComparator.LessOrEqual,
            reason: "超出規定面積 180.50 ㎡，需增設防火區劃");

        Assert.Equal(
            "乙區：1,680.50 ㎡ ≦ 1,500.00 ㎡ — 未符合：超出規定面積 180.50 ㎡，需增設防火區劃（第79條第1項）",
            row.Text);
    }

    [Fact]
    public void EveryAreaOnTheSheetIsPrintedToTheSamePrecision()
    {
        // Spec 12.1 統一精度: a column where one row says 150 and the next says 149.9983 is a column
        // nobody can scan.
        var exact = new ReviewSummaryRow("甲區", ReviewStatus.Pass, "第79條", Area(150), Area(1500), RuleComparator.LessOrEqual);
        var noisy = new ReviewSummaryRow("乙區", ReviewStatus.Pass, "第79條", Area(149.99834), Area(1500), RuleComparator.LessOrEqual);

        Assert.Contains("150.00 ㎡", exact.ComparisonText);
        Assert.Contains("150.00 ㎡", noisy.ComparisonText);
    }

    [Fact]
    public void ThePrecisionCanBeSetAndIsHonoured()
    {
        var row = new ReviewSummaryRow(
            "甲區", ReviewStatus.Pass, "第79條", Area(1480.456), Area(1500), RuleComparator.LessOrEqual, decimals: 0);

        Assert.Equal("1,480 ㎡ ≦ 1,500 ㎡", row.ComparisonText);
    }

    [Fact]
    public void AnUntraceableReasonIsRefused()
    {
        // The whole of spec 12.1's complaint: a reader years later has only what is printed.
        foreach (var reason in new[] { "ok", "...ok", "OK.", "（ok）", "符合", "通過" })
            Assert.Throws<ArgumentException>(() => new ReviewSummaryRow(
                "甲區", ReviewStatus.Fail, "第79條", Area(1680), Area(1500), RuleComparator.LessOrEqual, reason));
    }

    [Fact]
    public void AFailWithNoReasonAtAllIsRefused()
    {
        Assert.Throws<ArgumentException>(() => new ReviewSummaryRow(
            "甲區", ReviewStatus.Fail, "第79條", Area(1680), Area(1500), RuleComparator.LessOrEqual));
        Assert.Throws<ArgumentException>(() => new ReviewSummaryRow(
            "甲區", ReviewStatus.InsufficientData, "第79條", reason: "   "));
        Assert.Throws<ArgumentException>(() => new ReviewSummaryRow(
            "甲區", ReviewStatus.ManualReview, "第79條"));
    }

    [Fact]
    public void AReasonThatSaysSomethingIsKeptEvenWhenItMentionsCompliance()
    {
        var row = new ReviewSummaryRow(
            "甲區",
            ReviewStatus.ManualReview,
            "第79條之1第2項",
            reason: "須確認防火設備是否具一小時以上阻熱性，確認符合後以人工覆寫放行");

        Assert.Contains("阻熱性", row.Text);
    }

    [Fact]
    public void AnUnmeasuredRowPrintsNoComparison()
    {
        var row = new ReviewSummaryRow(
            "丙區", ReviewStatus.InsufficientData, "第79條第1項", reason: "區劃未填用途類組，無法決定規定面積");

        Assert.Equal("—", row.ComparisonText);
        Assert.Equal("丙區：— — 資料不足：區劃未填用途類組，無法決定規定面積（第79條第1項）", row.Text);
    }

    [Fact]
    public void APassOrAFailCannotBePrintedWithoutBothValues()
    {
        // The same rule ReviewResult enforces: a verdict that was not measured has no business
        // looking like one (spec 18 item 5).
        Assert.Throws<ArgumentException>(() => new ReviewSummaryRow("甲區", ReviewStatus.Pass, "第79條", Area(1480)));
        Assert.Throws<ArgumentException>(() => new ReviewSummaryRow(
            "甲區", ReviewStatus.Fail, "第79條", requiredValue: Area(1500), reason: "量不到實際面積"));
    }

    [Fact]
    public void WithoutAComparatorTheRowStillNamesWhichValueIsWhich()
    {
        var row = new ReviewSummaryRow("甲區", ReviewStatus.Pass, "第79條", Area(1480), Area(1500));

        Assert.Equal("1,480.00 ㎡／規定1,500.00 ㎡", row.ComparisonText);
    }

    [Fact]
    public void AGreaterOrEqualRequirementPrintsTheOtherSign()
    {
        var row = new ReviewSummaryRow(
            "RC牆 W1",
            ReviewStatus.Pass,
            "第79條第1項",
            ReviewValue.Quantity(120, ReviewUnit.Minute),
            ReviewValue.Quantity(60, ReviewUnit.Minute),
            RuleComparator.GreaterOrEqual);

        Assert.Equal("RC牆 W1：120.00 分鐘 ≧ 60.00 分鐘 — 符合（第79條第1項）", row.Text);
    }

    [Fact]
    public void ARowAlwaysNamesWhatItIsAboutAndWhichClauseJudgedIt()
    {
        Assert.Throws<ArgumentException>(() => new ReviewSummaryRow(" ", ReviewStatus.NotRun, "第79條"));
        Assert.Throws<ArgumentException>(() => new ReviewSummaryRow("甲區", ReviewStatus.NotRun, " "));
    }

    [Fact]
    public void TheResultIdTravelsWithTheRowSoTheSheetStaysTraceable()
    {
        var resultId = Guid.NewGuid();

        var row = new ReviewSummaryRow(
            "甲區", ReviewStatus.Pass, "第79條", Area(1480), Area(1500), RuleComparator.LessOrEqual, resultId: resultId);

        Assert.Equal(resultId, row.ResultId);
        Assert.Throws<ArgumentException>(() => new ReviewSummaryRow(
            "甲區", ReviewStatus.NotRun, "第79條", resultId: Guid.Empty));
    }

    [Fact]
    public void MoreDecimalsThanADrawingCanMeanAreRefused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new ReviewSummaryRow(
            "甲區", ReviewStatus.NotRun, "第79條", decimals: 5));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ReviewSummaryRow(
            "甲區", ReviewStatus.NotRun, "第79條", decimals: -1));
    }

    /// <summary>
    /// Spec 12.1's guard has to catch the 全形 form too: a Chinese IME in its default mode types
    /// <c>ＯＫ</c>, not <c>OK</c>, so 全形 is the likeliest way a bare verdict actually reaches a sheet.
    /// </summary>
    [Theory]
    [InlineData("ＯＫ")]
    [InlineData("Ｏｋ")]
    [InlineData("ｏｋ")]
    [InlineData("ｐａｓｓ")]
    [InlineData("ｏｋａｙ")]
    [InlineData("（ＯＫ）")]
    [InlineData("通过")]
    public void AFullWidthRestatementOfTheVerdictIsStillNoReason(string reason)
    {
        Assert.Throws<ArgumentException>(() => new ReviewSummaryRow(
            "甲區", ReviewStatus.ManualReview, "第79條之1第2項", reason: reason));
    }

    /// <summary>
    /// Spec 13.1 / 12.4: a line that can no longer be relied on carries the same 〔需更新〕 the 檢討表
    /// puts on it, so the one mark means one thing on screen and on paper.
    /// </summary>
    [Fact]
    public void AStaleLineSaysSoWhereTheStatusIs()
    {
        var row = new ReviewSummaryRow(
            "甲區", ReviewStatus.Pass, "第79條", Area(1480), Area(1500), RuleComparator.LessOrEqual, isStale: true);

        Assert.True(row.IsStale);
        Assert.Equal("符合〔需更新〕", row.StatusLabel);
        Assert.Equal("甲區：1,480.00 ㎡ ≦ 1,500.00 ㎡ — 符合〔需更新〕（第79條）", row.Text);
        Assert.False(new ReviewSummaryRow("甲區", ReviewStatus.Pass, "第79條", Area(1480), Area(1500)).IsStale);
    }

    /// <summary>
    /// A sign worked out from the check type rather than read off the result is the one thing on the
    /// line that is not evidence, so the line says which it is — in the 條文 bracket, where a reader
    /// who has only the paper will see it without a footnote.
    /// </summary>
    [Fact]
    public void AnInferredSignIsDeclaredOnTheLineItself()
    {
        var row = new ReviewSummaryRow(
            "甲區", ReviewStatus.Pass, "第79條第1項", Area(1480), Area(1500), RuleComparator.LessOrEqual,
            comparatorIsInferred: true);

        Assert.True(row.ComparatorIsInferred);
        Assert.Equal("第79條第1項；比較符號依檢討項目推定", row.ReferenceText);
        Assert.Contains("（第79條第1項；比較符號依檢討項目推定）", row.Text);

        // There is no sign to call inferred when none is printed.
        Assert.Throws<ArgumentException>(() => new ReviewSummaryRow(
            "甲區", ReviewStatus.Pass, "第79條", Area(1480), Area(1500), comparatorIsInferred: true));
    }

    /// <summary>
    /// Spec 11.8: an override can make 符合 out of a result that measured nothing — which is usually
    /// why it was overridden. The guard that stops an unmeasured verdict from looking measured has to
    /// make room for that, and it makes room only because the line then names who decided and why.
    /// </summary>
    [Fact]
    public void AVerdictAPersonMadeMayPrintWithoutNumbersButNeverWithoutAReason()
    {
        var row = new ReviewSummaryRow(
            "甲區", ReviewStatus.Pass, "第79條第1項",
            reason: "人工覆寫（原為資料不足；王技師，2026-10-31）：現場已確認為一小時防火構造",
            verdictIsManual: true);

        Assert.True(row.VerdictIsManual);
        Assert.Equal("—", row.ComparisonText);
        Assert.Contains("符合：人工覆寫（原為資料不足；王技師，2026-10-31）", row.Text);

        Assert.Throws<ArgumentException>(() => new ReviewSummaryRow(
            "甲區", ReviewStatus.Pass, "第79條", verdictIsManual: true));
        Assert.Throws<ArgumentException>(() => new ReviewSummaryRow(
            "甲區", ReviewStatus.Pass, "第79條", reason: "ok", verdictIsManual: true));
    }

    /// <summary>
    /// The two guards a builder has to be able to ask about before it hands the constructor text it
    /// did not write — a stored 說明 or a 覆寫原因 — rather than letting a sheet fail to build.
    /// </summary>
    [Fact]
    public void TheGuardsCanBeAskedWithoutBuildingARow()
    {
        Assert.True(ReviewSummaryRow.RequiresReason(ReviewStatus.Fail));
        Assert.True(ReviewSummaryRow.RequiresReason(ReviewStatus.InsufficientData));
        Assert.True(ReviewSummaryRow.RequiresReason(ReviewStatus.ManualReview));
        Assert.False(ReviewSummaryRow.RequiresReason(ReviewStatus.Pass));
        Assert.False(ReviewSummaryRow.RequiresReason(ReviewStatus.NotRun));
        Assert.False(ReviewSummaryRow.RequiresReason(ReviewStatus.NotApplicable));

        Assert.True(ReviewSummaryRow.IsReasonUntraceable(" ＯＫ "));
        Assert.True(ReviewSummaryRow.IsReasonUntraceable("通过"));
        Assert.False(ReviewSummaryRow.IsReasonUntraceable("牆體防火時效不符合規定"));
        Assert.False(ReviewSummaryRow.IsReasonUntraceable(null));
        Assert.False(ReviewSummaryRow.IsReasonUntraceable(string.Empty));
    }

    /// <summary>The normalisation must not start swallowing reasons that do say something.</summary>
    [Theory]
    [InlineData("合格")]
    [InlineData("無異常")]
    [InlineData("牆體防火時效不符合規定")]
    [InlineData("ＯＫ，但管道間維修門時效待補")]
    public void NormalisingTheReasonDoesNotStartRejectingRealOnes(string reason)
    {
        var row = new ReviewSummaryRow("甲區", ReviewStatus.ManualReview, "第79條之2", reason: reason);

        Assert.Equal(reason, row.Reason);
    }
}
