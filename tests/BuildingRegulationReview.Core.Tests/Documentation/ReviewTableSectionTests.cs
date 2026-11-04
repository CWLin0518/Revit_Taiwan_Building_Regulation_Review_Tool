using System;
using System.Linq;
using BuildingRegulationReview.Application.Documentation;
using BuildingRegulationReview.Domain.Reviews;
using Xunit;

namespace BuildingRegulationReview.Core.Tests.Documentation;

/// <summary>
/// SPEC §12.2 and <c>rules/compartment-review-table.md</c>: the 送審 table has seven sections, every
/// one of them printed, every one quoting the current statute verbatim, and the five manual ones
/// never printing anything that reads like a verdict.
/// </summary>
public class ReviewTableSectionTests
{
    private static readonly ReviewTableSectionKind[] InPrintingOrder =
    {
        ReviewTableSectionKind.CompartmentArea,
        ReviewTableSectionKind.VerticalShaft,
        ReviewTableSectionKind.SpecialStairSmokeRoom,
        ReviewTableSectionKind.SmokeExhaust,
        ReviewTableSectionKind.ElevatorShaft,
        ReviewTableSectionKind.EmergencyElevatorShaft,
        ReviewTableSectionKind.SmokeExhaustExemption
    };

    [Fact]
    public void TheTableHasSevenSectionsInOneFixedOrder()
    {
        Assert.Equal(ReviewTableSections.Count, ReviewTableSections.All.Count);
        Assert.Equal(InPrintingOrder, ReviewTableSections.All.Select(definition => definition.Kind).ToArray());
        Assert.Equal(Enumerable.Range(1, 7), ReviewTableSections.All.Select(definition => definition.Ordinal));
    }

    [Fact]
    public void EachSectionIsNumberedTheWayTheTablePrintsIt()
    {
        Assert.Equal(
            new[] { "一、", "二、", "三、", "四、", "五、", "六、", "七、" },
            ReviewTableSections.All.Select(definition => definition.OrdinalText).ToArray());
    }

    [Fact]
    public void OnlyTheFirstTwoSectionsAreDecidedByTheTool()
    {
        Assert.Equal(
            new[] { ReviewTableSectionKind.CompartmentArea, ReviewTableSectionKind.VerticalShaft },
            ReviewTableSections.AutomaticKinds.ToArray());

        Assert.All(
            ReviewTableSections.All.Where(definition => definition.Ordinal >= 3),
            definition => Assert.Equal(ReviewTableSectionSource.Manual, definition.Source));
    }

    /// <summary>
    /// 第一節 folds 第七十九條, 第七十九條之一 and 第八十三條 together (table spec §3.2): the tool has a
    /// rule for all three, and splitting them would read as though 十一層以上 was never checked.
    /// </summary>
    [Fact]
    public void TheAreaSectionQuotesAllThreeArticlesTheToolHasRulesFor()
    {
        var clauses = ReviewTableSections.Definition(ReviewTableSectionKind.CompartmentArea).Clauses;

        Assert.Contains(clauses, clause => clause.Citation == "第七十九條第一項");
        Assert.Contains(clauses, clause => clause.Citation == "第七十九條之一第一項");
        Assert.Contains(clauses, clause => clause.Citation.StartsWith("第八十三條", StringComparison.Ordinal));

        // 第八十三條第一款至第五款 plus the 本文 that introduces them.
        Assert.Equal(6, clauses.Count(clause => clause.Citation.StartsWith("第八十三條", StringComparison.Ordinal)));
    }

    /// <summary>
    /// D-2 of the difference list: the draft carried the pre-amendment wording. Quoting it would make
    /// the table wrong on its face, so the words are asserted against.
    /// </summary>
    [Fact]
    public void NoClauseCarriesThePreAmendmentWordingOfArticle79()
    {
        var bodies = ReviewTableSections.All.SelectMany(definition => definition.Clauses).Select(clause => clause.Body).ToList();

        Assert.DoesNotContain(bodies, body => body.Contains("甲種防火門窗"));
        Assert.DoesNotContain(bodies, body => body.Contains("防火牆、防火樓板"));
        Assert.DoesNotContain(bodies, body => body.Contains("防火建築物"));

        var article79 = ReviewTableSections.Definition(ReviewTableSectionKind.CompartmentArea).Clauses
            .Single(clause => clause.Citation == "第七十九條第一項");

        Assert.Contains("以具有一小時以上防火時效之牆壁、防火門窗等防火設備", article79.Body);
        Assert.Contains("防火設備並應具有一小時以上之阻熱性。", article79.Body);
    }

    /// <summary>
    /// D-6: 第一條第四十六款 defines 昇降機道 and 第四十七款 defines 昇降機間 as different spaces, and it
    /// is the 機道 that has to be compartmented. The draft wrote 機間, which is a different claim.
    /// </summary>
    [Fact]
    public void TheShaftSectionCompartmentsTheHoistwayNotTheLobby()
    {
        var first = ReviewTableSections.Definition(ReviewTableSectionKind.VerticalShaft).Clauses
            .Single(clause => clause.Citation == "第一項");

        Assert.Contains("昇降機道", first.Body);
        Assert.DoesNotContain("昇降機間", first.Body);

        // D-9: the two 遮煙 sentences are the tool's only verdicts on a shaft, so they are quoted.
        Assert.Contains("昇降機道裝設之防火設備應具有遮煙性能。", first.Body);
        Assert.Contains("管道間之維修門並應具有一小時以上防火時效及遮煙性能。", first.Body);
        Assert.Contains("垂直貫穿樓板之管道間", first.Body);
    }

    /// <summary>D-8: the 連跨樓層數 exemption is 第三項第二款, not 第二款 of the first paragraph.</summary>
    [Fact]
    public void TheShaftExemptionIsCitedToTheThirdParagraph()
    {
        var clause = ReviewTableSections.Definition(ReviewTableSectionKind.VerticalShaft).Clauses
            .Single(clause => clause.Body.StartsWith("連跨樓層數在三層以下", StringComparison.Ordinal));

        Assert.Equal("第三項第二款", clause.Citation);
    }

    /// <summary>D-16/D-17: 第一百零七條第三款 requires every two lifts to be separated; the draft's
    /// 「一般用與緊急用升降路應區劃」 was a reading of it, not the statute.</summary>
    [Fact]
    public void TheEmergencyLiftSectionQuotesTheEveryTwoLiftsRule()
    {
        var definition = ReviewTableSections.Definition(ReviewTableSectionKind.EmergencyElevatorShaft);

        Assert.Equal("緊急用昇降機道區劃", definition.Title);
        Assert.Contains(
            definition.Clauses,
            clause => clause.Citation == "第三款" && clause.Body.StartsWith("昇降機道應每二部昇降機", StringComparison.Ordinal));
        Assert.DoesNotContain(definition.Clauses, clause => clause.Body.Contains("升降路"));
    }

    /// <summary>D-10/D-11: 第九十七條第三款第一目 keeps 「除外牆依前章規定外」 and the 維修孔 sentence.</summary>
    [Fact]
    public void TheSpecialStairSectionKeepsTheClausesTheDraftDropped()
    {
        var clause = ReviewTableSections.Definition(ReviewTableSectionKind.SpecialStairSmokeRoom).Clauses
            .Single(clause => clause.Citation == "第三款第一目");

        Assert.Contains("四週牆壁除外牆依前章規定外", clause.Body);
        Assert.Contains("管道間之維修孔，並不得開向樓梯間。", clause.Body);
    }

    /// <summary>D-13: 第一百條 is about when 排煙設備 is required; 防煙壁 is the proviso's way out.</summary>
    [Fact]
    public void TheSmokeExhaustSectionIsTitledAfterWhatTheArticleRequires()
    {
        var definition = ReviewTableSections.Definition(ReviewTableSectionKind.SmokeExhaust);

        Assert.Equal("排煙設備與防煙壁區劃", definition.Title);
        Assert.Contains(definition.Clauses, clause => clause.Body.Contains("應設置排煙設備"));
        Assert.Contains(definition.Clauses, clause => clause.Body.Contains("以分間牆或以防煙壁區劃分隔者"));

        // Q-1: the article's cross-reference to 第六十九條第一類 no longer exists in that article, so
        // the section says so instead of guessing a reading.
        Assert.Contains(definition.Notes, note => note.Contains("第六十九條"));
    }

    /// <summary>
    /// Code review I-4/I-3: an obligation is not quoted without the paragraph that lets a building
    /// out of it, and a 「左列…：」 is not quoted with only the first of its two 款. Both were printed
    /// half-quoted, which reads as a requirement with no way out and a list with one item.
    /// </summary>
    [Fact]
    public void AnObligationIsQuotedTogetherWithTheParagraphThatExemptsIt()
    {
        // 第七十九條之二第二項 is, in full, the two ways out of the 遮煙性能 sentence quoted in 第一項.
        var shaft = ReviewTableSections.Definition(ReviewTableSectionKind.VerticalShaft).Clauses
            .Single(clause => clause.Citation == "第二項");

        Assert.StartsWith("前項昇降機道前設有昇降機間且併同區劃者", shaft.Body, StringComparison.Ordinal);
        Assert.Contains("昇降機道出入口得免受應裝設具遮煙性能防火設備之限制", shaft.Body);
        Assert.Contains("開啟後能自動關閉且具有遮煙性能時", shaft.Body);
        Assert.EndsWith("昇降機道出入口之防火設備得免受應具遮煙性能之限制。", shaft.Body, StringComparison.Ordinal);

        // 第一百條第一項 has two 款, and the 本文's colon promises both.
        var smoke = ReviewTableSections.Definition(ReviewTableSectionKind.SmokeExhaust);
        var secondItem = smoke.Clauses.Single(clause => clause.Citation == "第一項第二款");

        Assert.Equal("本編第一條第三十一款第三目所規定之無窗戶居室。", secondItem.Body);
        Assert.Equal("建築設計施工編第一百條第一項、第二項", smoke.LegalReference);

        // The second 款 is itself a dangling cross-reference: 第一條第三十一款 is 防火時效 today and
        // 無窗戶居室 sits at 第三十五款第三目. Said in a ※ rather than silently corrected.
        Assert.Contains(smoke.Notes, note => note.Contains("第三十五款第三目"));
    }

    /// <summary>D-18/D-19/D-20: 編 not 篇, 昇降 not 升降, 區劃 not 區畫, full-width punctuation.</summary>
    [Fact]
    public void TheStatuteTextUsesTheWordsAndPunctuationTheStatuteUses()
    {
        foreach (var definition in ReviewTableSections.All)
        {
            Assert.DoesNotContain("篇", definition.LegalReference);

            foreach (var clause in definition.Clauses)
            {
                Assert.DoesNotContain("升降", clause.Body);
                Assert.DoesNotContain("區畫", clause.Body);
                Assert.DoesNotContain(",", clause.Body);
                Assert.DoesNotContain(";", clause.Body);
                Assert.True(
                    clause.Body.EndsWith("。", StringComparison.Ordinal) || clause.Body.EndsWith("：", StringComparison.Ordinal),
                    definition.OrdinalText + clause.Citation + " 的條文沒有收尾，可能被截斷了。");
            }
        }
    }

    [Fact]
    public void AHeadingNamesTheSectionAndTheStatuteItRestsOn()
    {
        Assert.Equal(
            "一、面積區劃［建築設計施工編第七十九條、第七十九條之一、第八十三條］",
            ReviewTableSections.Definition(ReviewTableSectionKind.CompartmentArea).HeadingText);
    }

    /// <summary>
    /// Table spec §4: the seventh section has no counterpart on the plan, and says so rather than
    /// leaving the 圖式 column blank.
    /// </summary>
    [Fact]
    public void OnlyTheSeventhSectionHasNoSymbol()
    {
        var withoutSymbol = ReviewTableSections.All.Where(definition => definition.Symbol.IsNone).ToList();

        Assert.Single(withoutSymbol);
        Assert.Equal(ReviewTableSectionKind.SmokeExhaustExemption, withoutSymbol[0].Kind);
        Assert.Equal("圖式：無圖式", withoutSymbol[0].Symbol.Text);
    }

    /// <summary>
    /// Q-4: 各類場所消防安全設備設置標準 is outside what this tool can quote, so the section prints a
    /// note saying so. A section with neither statute nor explanation would read as an oversight.
    /// </summary>
    [Fact]
    public void TheSeventhSectionSaysWhyItQuotesNoStatute()
    {
        var definition = ReviewTableSections.Definition(ReviewTableSectionKind.SmokeExhaustExemption);

        Assert.Empty(definition.Clauses);
        Assert.Single(definition.Notes);
        Assert.Contains("條文未核對", definition.Notes[0]);
    }

    [Fact]
    public void ASymbolCannotBeGivenToOrTakenFromASectionByTheCaller()
    {
        Assert.Throws<ArgumentException>(() => new ReviewTableSection(
            ReviewTableSectionKind.SmokeExhaustExemption,
            ReviewTableApplicability.Applicable(),
            symbol: ReviewTableSymbol.Named("斜線網")));

        Assert.Throws<ArgumentException>(() => new ReviewTableSection(
            ReviewTableSectionKind.CompartmentArea,
            ReviewTableApplicability.Applicable(),
            symbol: ReviewTableSymbol.None));

        Assert.Throws<InvalidOperationException>(() => ReviewTableSymbol.None.WithFillPattern("實心"));
    }

    [Fact]
    public void ASymbolKeepsItsNameWhenTheSettingsGiveItAFillPattern()
    {
        var symbol = ReviewTableSymbol.Named("斜線網").WithFillPattern(" 對角交叉線 ");

        Assert.Equal("斜線網", symbol.Name);
        Assert.Equal("對角交叉線", symbol.FillPatternName);
        Assert.Equal("圖式：斜線網", symbol.Text);

        // The pattern the settings named is what the adapter resolves the sample from; the name on
        // the paper is unchanged, so a project with its own hatch does not rename the 圖式 column.
        Assert.Equal("對角交叉線", symbol.StyleKey);
    }

    /// <summary>
    /// Table spec §8 Q-5 (decided 2026-11-04): the tool owns the styles and names them after the
    /// symbol, so a symbol nobody gave a pattern to is still drawn with a sample — keyed by its own
    /// name — instead of waiting for a settings file.
    /// </summary>
    [Fact]
    public void ASymbolWithNoPatternIsKeyedByItsOwnName()
    {
        Assert.Equal("斜線網", ReviewTableSymbol.Named("斜線網").StyleKey);
        Assert.Null(ReviewTableSymbol.None.StyleKey);

        foreach (var definition in ReviewTableSections.All)
            Assert.Equal(definition.Symbol.IsNone ? null : definition.Symbol.Name, definition.Symbol.StyleKey);
    }

    [Fact]
    public void EverySectionWithASymbolAsksForTheSwatchColumn()
    {
        foreach (var definition in ReviewTableSections.All)
        {
            var section = new ReviewTableSection(definition.Kind, ReviewTableApplicability.Applicable());

            // 「斜線網」 with nothing drawn beside it tells a reader nothing about which hatch on the
            // plan the section is about; 「無圖式」 has nothing to draw (table spec §4).
            Assert.Equal(!definition.Symbol.IsNone, section.HasSwatches);

            var symbolLine = section.PrintedLines.Single(line => line.Text == definition.Symbol.Text);
            Assert.Equal(!definition.Symbol.IsNone, symbolLine.HasSample);
            Assert.Equal(definition.Symbol.StyleKey, symbolLine.FillPatternName);
        }
    }

    /// <summary>
    /// Root SPEC §18 item 5: a 不適用 with nothing after it leaves the reader unable to tell whether
    /// the condition was tested or the section was skipped.
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void NotApplicableAndUndeterminedBothNeedAReason(string? reason)
    {
        Assert.Throws<ArgumentException>(() => ReviewTableApplicability.NotApplicable(reason!));
        Assert.Throws<ArgumentException>(() => ReviewTableApplicability.Undetermined(reason!));
    }

    [Fact]
    public void ApplicabilityPrintsItsStateAndItsReason()
    {
        Assert.Equal("本案適用", ReviewTableApplicability.Applicable().Text);
        Assert.Equal("本案適用：總樓地板面積 2,400 ㎡", ReviewTableApplicability.Applicable("總樓地板面積 2,400 ㎡").Text);
        Assert.Equal("本案不適用：本案未設特別安全梯", ReviewTableApplicability.NotApplicable("本案未設特別安全梯").Text);
        Assert.Equal("本案資料不足：區劃用途未填", ReviewTableApplicability.Undetermined("區劃用途未填").Text);
    }

    /// <summary>
    /// Table spec §5.2: a manual section prints a blank, never a word that reads like a verdict —
    /// an agent reading 「OK」 off a section nobody checked is the failure this guards.
    /// </summary>
    [Fact]
    public void AManualSectionPrintsABlankAndNothingThatReadsLikeAVerdict()
    {
        var section = ReviewTableSection.Manual(
            ReviewTableSectionKind.ElevatorShaft,
            ReviewTableApplicability.Applicable("本案設有昇降機道"));

        Assert.Equal(ReviewTableSectionSource.Manual, section.Source);
        Assert.Equal("◎本案人工確認：________", Assert.Single(section.Verdict).Text);
        Assert.DoesNotContain("OK", ReviewTableSections.ManualVerdictText);
        Assert.DoesNotContain("符合", ReviewTableSections.ManualVerdictText);
    }

    [Fact]
    public void AToolDecidedSectionCannotBePrintedAsAManualOne()
    {
        Assert.Throws<ArgumentException>(() => ReviewTableSection.Manual(
            ReviewTableSectionKind.CompartmentArea,
            ReviewTableApplicability.Applicable()));
    }

    /// <summary>
    /// A section that does not apply still prints its statute and its symbol — that it was
    /// considered and ruled out is what a submitted table has to show — but it prints no conclusion:
    /// a blank to confirm under 「本案不適用」 asks for a confirmation nobody owes.
    /// </summary>
    [Fact]
    public void ASectionThatDoesNotApplyPrintsTheStatuteAndTheReasonButNoConclusion()
    {
        var section = ReviewTableSection.Manual(
            ReviewTableSectionKind.SpecialStairSmokeRoom,
            ReviewTableApplicability.NotApplicable("本案未設特別安全梯"));

        var lines = section.Lines.ToList();

        Assert.Equal("三、特別安全梯排煙室區劃［建築設計施工編第九十七條第三款第一目］", lines[0]);
        Assert.Contains(lines, line => line.Contains("樓梯間及排煙室之四週牆壁"));
        Assert.Contains("圖式：交叉網", lines);
        Assert.Equal("本案不適用：本案未設特別安全梯", lines[lines.Count - 1]);
        Assert.DoesNotContain(lines, line => line.Contains(ReviewTableSections.ManualVerdictText));
    }

    /// <summary>
    /// Root SPEC §18 item 5: 不適用 is derived from the model's facts, while a result's effective
    /// status can have been overridden by hand — so the two can disagree, and the 未符合 wins the
    /// right to be printed. A 送審 sheet that answered 「本案不適用」 and dropped a 未符合 standing
    /// against it would be hiding the one thing the reader is there to find.
    /// </summary>
    [Fact]
    public void ASectionThatDoesNotApplyStillPrintsAFailStandingAgainstIt()
    {
        var resultId = Guid.NewGuid();
        var section = new ReviewTableSection(
            ReviewTableSectionKind.CompartmentArea,
            ReviewTableApplicability.NotApplicable("本案非防火構造建築物"),
            new[]
            {
                new LegendRow("◎區劃面積 共 3 處，其中 1 處未符合→未符合", status: ReviewStatus.Fail),
                new LegendRow("FL2-A", "520.0 ㎡ 超過 500 ㎡", status: ReviewStatus.Fail, resultId: resultId)
            });

        var lines = section.Lines.ToList();

        // The ruling-out comes first, then the note that says why a conclusion follows it anyway,
        // then the finding itself — in that order, so neither statement reads as a contradiction.
        var reason = lines.IndexOf("本案不適用：本案非防火構造建築物");
        var note = lines.IndexOf(ReviewTableSection.NotePrefix + ReviewTableSection.NotApplicableFindingsNote);
        Assert.True(reason >= 0 && note == reason + 1);
        Assert.Contains("◎區劃面積 共 3 處，其中 1 處未符合→未符合", lines);
        Assert.Contains(lines, line => line.Contains("520.0 ㎡ 超過 500 ㎡"));

        Assert.Equal(2, section.Findings.Count);
        Assert.Equal(
            "一、面積區劃（工具判定）：本案不適用：本案非防火構造建築物；◎區劃面積 共 3 處，其中 1 處未符合→未符合（另 1 列明細）",
            section.SummaryText);
    }

    /// <summary>
    /// The one 待確認 line that is not a finding: the placeholder for a section no results came back
    /// for says what the applicability line above it already says. Counting it would make a section
    /// nothing ran for print more than one that ran and passed.
    /// </summary>
    [Fact]
    public void TheNoResultsPlaceholderIsNotAFindingToReprintUnderANotApplicable()
    {
        var section = new ReviewTableSection(
            ReviewTableSectionKind.CompartmentArea,
            ReviewTableApplicability.NotApplicable("本案非防火構造建築物"),
            ReviewTableVerdict.Of("區劃面積"));

        Assert.Empty(section.Findings);
        Assert.DoesNotContain(
            section.Lines,
            line => line.Contains(ReviewTableSection.NotApplicableFindingsNote));
        Assert.Equal(
            "一、面積區劃（工具判定）：本案不適用：本案非防火構造建築物",
            section.SummaryText);
    }

    [Fact]
    public void AnApplicableSectionPrintsTheHeadingStatuteSymbolConclusionAndReason()
    {
        var section = ReviewTableSection.Manual(
            ReviewTableSectionKind.ElevatorShaft,
            ReviewTableApplicability.Applicable("本案設有昇降機道"));

        var lines = section.Lines.ToList();

        Assert.Equal("五、昇降機道區劃［建築設備編第一百十條第二款、第三款］", lines[0]);
        Assert.Equal("圖式：實心", lines[lines.Count - 3]);
        Assert.Equal("◎本案人工確認：________", lines[lines.Count - 2]);
        Assert.Equal("本案適用：本案設有昇降機道", lines[lines.Count - 1]);
    }

    /// <summary>A note belongs to the statute, so it is printed with it and marked as a remark.</summary>
    [Fact]
    public void ANoteIsPrintedAfterTheStatuteAndMarkedAsARemark()
    {
        var section = ReviewTableSection.Manual(
            ReviewTableSectionKind.SmokeExhaust,
            ReviewTableApplicability.Undetermined("第一百條引用之第六十九條分類已不存在"));

        Assert.Contains(section.Lines, line => line.StartsWith(ReviewTableSection.NotePrefix, StringComparison.Ordinal));
    }

    [Fact]
    public void AnUnknownSectionKindIsRefusedRatherThanPrintedBlank()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => ReviewTableSections.Definition((ReviewTableSectionKind)8));
        Assert.Throws<ArgumentOutOfRangeException>(() => ReviewTableSections.OrdinalText((ReviewTableSectionKind)0));
    }

    [Fact]
    public void ASectionNeedsAnApplicability()
    {
        Assert.Throws<ArgumentNullException>(() => new ReviewTableSection(ReviewTableSectionKind.CompartmentArea, null!));
    }

    /// <summary>
    /// The one line <c>fire_review_document_*</c> hands an agent beside the structured fields. It has
    /// to name who decided the section, because an agent that could not tell 工具判定 from 人工確認
    /// would report 七節全部檢討完畢 off a table where five were left for a person (table spec §5.2).
    /// </summary>
    [Fact]
    public void TheOneLineSummaryNamesWhoDecidedTheSectionAndWhetherItApplies()
    {
        var automatic = new ReviewTableSection(
            ReviewTableSectionKind.CompartmentArea,
            ReviewTableApplicability.Applicable(),
            new[] { new LegendRow("◎區劃面積 共 3 處，皆符合規定→OK") });

        Assert.Equal(
            "一、面積區劃（工具判定）：本案適用；◎區劃面積 共 3 處，皆符合規定→OK",
            automatic.SummaryText);

        var manual = ReviewTableSection.Manual(
            ReviewTableSectionKind.ElevatorShaft,
            ReviewTableApplicability.Applicable("本案設有昇降機道"));

        Assert.Equal(
            "五、昇降機道區劃（人工確認）：本案適用：本案設有昇降機道；◎本案人工確認：________",
            manual.SummaryText);
    }

    /// <summary>
    /// 「3 處未符合」 with nothing after it cannot be checked (table spec §5.1), so the summary says
    /// the rows are there rather than letting one line read as the whole conclusion.
    /// </summary>
    [Fact]
    public void TheOneLineSummarySaysHowManyDetailRowsTheConclusionListsUnderIt()
    {
        var section = new ReviewTableSection(
            ReviewTableSectionKind.VerticalShaft,
            ReviewTableApplicability.Applicable(),
            new[]
            {
                new LegendRow("◎豎道區劃 共 4 處，其中 2 處未符合→未符合"),
                new LegendRow("梯廳 B1", "面積 120 ㎡ — 未符合"),
                new LegendRow("管道間 3F", "維修門無遮煙性能 — 未符合")
            });

        Assert.StartsWith(
            "二、豎道區劃（工具判定）：本案適用；◎豎道區劃 共 4 處，其中 2 處未符合→未符合",
            section.SummaryText);
        Assert.EndsWith(
            string.Format(System.Globalization.CultureInfo.InvariantCulture,
                ReviewTableSection.VerdictDetailSuffixFormat, 2),
            section.SummaryText);
    }

    /// <summary>
    /// A section that does not apply has no conclusion to summarise, exactly as it has none to print:
    /// a 「◎本案人工確認：________」 reported under 「本案不適用」 asks for a confirmation nobody owes.
    /// </summary>
    [Fact]
    public void TheOneLineSummaryOfASectionThatDoesNotApplyCarriesNoConclusion()
    {
        var section = ReviewTableSection.Manual(
            ReviewTableSectionKind.EmergencyElevatorShaft,
            ReviewTableApplicability.NotApplicable("地上層數 6 層，未達第五十五條第一款之十層"));

        Assert.Equal(
            "六、緊急用昇降機道區劃（人工確認）：本案不適用：地上層數 6 層，未達第五十五條第一款之十層",
            section.SummaryText);
        Assert.DoesNotContain(ReviewTableSections.ManualVerdictText, section.SummaryText);

        // 未產生 is the same shape: the statute is still there, the conclusion is not.
        var notProduced = ReviewTableSection.NotProduced(ReviewTableSectionKind.CompartmentArea);
        Assert.Contains(ReviewTableApplicability.UndeterminedPrefix, notProduced.SummaryText);
        Assert.Contains(
            ReviewTableSectionSourceText.Label(ReviewTableSectionSource.Automatic),
            notProduced.SummaryText);
    }
}
