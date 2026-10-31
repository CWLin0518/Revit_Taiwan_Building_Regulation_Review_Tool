using System;
using System.Linq;
using BuildingRegulationReview.Application.Documentation;
using Xunit;

namespace BuildingRegulationReview.Core.Tests.Documentation;

/// <summary>
/// Spec 12.3「Title Block 與自訂圖紙參數」／「Legend Template」: what a project offers the two settings
/// that name something in it — the contents of the panel's two dropdowns and of
/// <c>fire_review_document_check</c>'s <c>choices</c>.
/// </summary>
public class DocumentationChoicesTests
{
    [Fact]
    public void AnEmptyProjectOffersNothingAndCanHostNoLegend()
    {
        var choices = DocumentationChoices.Empty;

        Assert.Empty(choices.TitleBlocks);
        Assert.Empty(choices.LegendTemplates);
        Assert.Empty(choices.ForHost);
        Assert.Null(choices.LegendHost);
        Assert.False(choices.LegendHosts.HasLegendView);
        Assert.False(choices.LegendHosts.HasDraftingViewType);
    }

    [Fact]
    public void TheListsKeepTheOrderTheAdapterReadThem()
    {
        var choices = new DocumentationChoices(
            new[]
            {
                new SheetTitleBlockOption("A1 公制 : 標題欄"),
                new SheetTitleBlockOption("A3 公制 : 標題欄")
            },
            new[]
            {
                LegendTemplateOption.Legend("圖例-細"),
                LegendTemplateOption.Legend("圖例-粗")
            },
            LegendHostAvailability.WithLegend());

        Assert.Equal(
            new[] { "A1 公制 : 標題欄", "A3 公制 : 標題欄" },
            choices.TitleBlocks.Select(option => option.Name));
        Assert.Equal(
            new[] { "圖例-細", "圖例-粗" },
            choices.ForHost.Select(option => option.Name));
    }

    [Fact]
    public void AProjectWithALegendViewOffersOnlyLegendTemplates()
    {
        var choices = new DocumentationChoices(
            null,
            new[]
            {
                LegendTemplateOption.Legend("圖例樣板"),
                LegendTemplateOption.Drafting("繪圖樣板")
            },
            LegendHostAvailability.WithLegend());

        Assert.Equal(LegendHostKind.Legend, choices.LegendHost);
        Assert.Equal(new[] { "圖例樣板" }, choices.ForHost.Select(option => option.Name));

        // The whole list stays available: the warning for a Drafting template named in the settings
        // is LegendTemplateChoice's to write, and it needs the templates it cannot offer.
        Assert.Equal(2, choices.LegendTemplates.Count);
    }

    [Fact]
    public void AProjectWithNoLegendViewOffersOnlyDraftingTemplates()
    {
        var choices = new DocumentationChoices(
            null,
            new[]
            {
                LegendTemplateOption.Legend("圖例樣板"),
                LegendTemplateOption.Drafting("繪圖樣板")
            },
            LegendHostAvailability.DraftingOnly);

        Assert.Equal(LegendHostKind.DraftingView, choices.LegendHost);
        Assert.Equal(new[] { "繪圖樣板" }, choices.ForHost.Select(option => option.Name));
    }

    /// <summary>
    /// The host the dropdown filters by is the host the run will use, because both come from
    /// <see cref="LegendTemplateChoice"/>: offering a template the run would then refuse is the one
    /// way this list can lie.
    /// </summary>
    [Fact]
    public void TheHostIsTheOneTheRunWouldUse()
    {
        foreach (var availability in new[]
                 {
                     LegendHostAvailability.WithLegend(),
                     LegendHostAvailability.WithLegend(hasDraftingViewType: false),
                     LegendHostAvailability.DraftingOnly,
                     LegendHostAvailability.None
                 })
        {
            var choices = new DocumentationChoices(null, null, availability);
            Assert.Equal(LegendTemplateChoice.Decide(null, availability).Host, choices.LegendHost);
        }
    }

    [Fact]
    public void AProjectThatCanHostNoLegendOffersNoTemplateEvenWhenItHasSome()
    {
        var choices = new DocumentationChoices(
            null,
            new[] { LegendTemplateOption.Legend("圖例樣板"), LegendTemplateOption.Drafting("繪圖樣板") },
            LegendHostAvailability.None);

        Assert.Null(choices.LegendHost);
        Assert.Empty(choices.ForHost);
    }

    [Fact]
    public void NullsInTheListsAreDropped()
    {
        var choices = new DocumentationChoices(
            new SheetTitleBlockOption[] { null!, new SheetTitleBlockOption("A1 : 標題欄"), null! },
            new LegendTemplateOption[] { null!, LegendTemplateOption.Legend("圖例樣板") },
            LegendHostAvailability.WithLegend());

        Assert.Equal("A1 : 標題欄", Assert.Single(choices.TitleBlocks).Name);
        Assert.Equal("圖例樣板", Assert.Single(choices.LegendTemplates).Name);
    }

    [Fact]
    public void ItSaysHowManyOfEachThereAre()
    {
        var choices = new DocumentationChoices(
            new[] { new SheetTitleBlockOption("A1 : 標題欄") },
            new[] { LegendTemplateOption.Legend("圖例樣板"), LegendTemplateOption.Drafting("繪圖樣板") },
            LegendHostAvailability.DraftingOnly);

        var text = choices.ToString();

        Assert.Contains("圖框 1 種", text);
        Assert.Contains("圖例樣板 2 種", text);
        Assert.Contains("繪圖視圖", text);
    }
}
