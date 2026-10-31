using System.Linq;
using BuildingRegulationReview.Application.Documentation;
using Xunit;

namespace BuildingRegulationReview.Core.Tests.Documentation;

/// <summary>
/// P4-T03「Legend Template fallback；fallback 有明確警告」: which view the legend is created in and
/// which View Template it gets. The rule the class exists for is that a template named in the
/// settings but missing from the project is a warning, never a silent substitution
/// (<c>DocumentationSettings.LegendTemplateName</c>).
/// </summary>
public sealed class LegendTemplateChoiceTests
{
    private const string Wanted = "防火檢討圖例樣板";

    [Fact]
    public void The_named_template_is_applied_and_nothing_is_reported()
    {
        var choice = LegendTemplateChoice.Decide(
            Wanted,
            LegendHostAvailability.WithLegend(),
            new[] { LegendTemplateOption.Legend(Wanted), LegendTemplateOption.Legend("其他樣板") });

        Assert.Equal(LegendHostKind.Legend, choice.Host);
        Assert.Equal(Wanted, choice.TemplateName);
        Assert.False(choice.UsesDefaults);
        Assert.False(choice.HasWarnings);
        Assert.False(choice.IsFallbackHost);
    }

    [Fact]
    public void Naming_no_template_is_what_the_setting_means_and_is_not_a_warning()
    {
        var choice = LegendTemplateChoice.Decide(
            null,
            LegendHostAvailability.WithLegend(),
            new[] { LegendTemplateOption.Legend(Wanted) });

        Assert.Equal(LegendHostKind.Legend, choice.Host);
        Assert.Null(choice.TemplateName);
        Assert.True(choice.UsesDefaults);
        Assert.False(choice.HasWarnings);
    }

    [Fact]
    public void A_blank_template_name_is_read_as_naming_none()
    {
        var choice = LegendTemplateChoice.Decide("   ", LegendHostAvailability.WithLegend());

        Assert.True(choice.UsesDefaults);
        Assert.False(choice.HasWarnings);
    }

    [Fact]
    public void A_named_template_the_project_does_not_have_is_said_out_loud_and_never_substituted()
    {
        var choice = LegendTemplateChoice.Decide(
            Wanted,
            LegendHostAvailability.WithLegend(),
            new[] { LegendTemplateOption.Legend("建築圖例"), LegendTemplateOption.Legend("結構圖例") });

        Assert.Equal(LegendHostKind.Legend, choice.Host);
        Assert.Null(choice.TemplateName);

        var warning = Assert.Single(choice.Warnings);
        Assert.Equal(LegendTemplateChoice.Subject, warning.Subject);
        Assert.Contains(Wanted, warning.Reason);
        Assert.Contains("不在這個專案裡", warning.Reason);

        // The user cannot fix a name without being told what the project does have.
        Assert.Contains("建築圖例", warning.Suggestion);
        Assert.Contains("結構圖例", warning.Suggestion);
    }

    [Fact]
    public void With_no_template_of_the_right_kind_at_all_the_suggestion_says_so_instead_of_listing_none()
    {
        var choice = LegendTemplateChoice.Decide(Wanted, LegendHostAvailability.WithLegend());

        var warning = Assert.Single(choice.Warnings);
        Assert.Contains("沒有任何圖例視圖樣板", warning.Suggestion);
    }

    [Fact]
    public void A_name_that_differs_only_in_case_is_applied_and_flagged()
    {
        var choice = LegendTemplateChoice.Decide(
            "fire legend",
            LegendHostAvailability.WithLegend(),
            new[] { LegendTemplateOption.Legend("Fire Legend") });

        Assert.Equal("Fire Legend", choice.TemplateName);

        var warning = Assert.Single(choice.Warnings);
        Assert.Contains("只有大小寫不同", warning.Reason);
        Assert.Contains("Fire Legend", warning.Reason);
    }

    [Fact]
    public void Several_names_that_differ_only_in_case_are_not_guessed_between()
    {
        var choice = LegendTemplateChoice.Decide(
            "fire legend",
            LegendHostAvailability.WithLegend(),
            new[] { LegendTemplateOption.Legend("Fire Legend"), LegendTemplateOption.Legend("FIRE LEGEND") });

        Assert.Null(choice.TemplateName);

        var warning = Assert.Single(choice.Warnings);
        Assert.Contains("不猜", warning.Reason);
        Assert.Contains("Fire Legend", warning.Reason);
        Assert.Contains("FIRE LEGEND", warning.Reason);
    }

    [Fact]
    public void A_project_with_no_legend_view_falls_back_to_a_drafting_view_with_an_explicit_warning()
    {
        var choice = LegendTemplateChoice.Decide(null, LegendHostAvailability.DraftingOnly);

        Assert.Equal(LegendHostKind.DraftingView, choice.Host);
        Assert.True(choice.CanCreate);
        Assert.True(choice.IsFallbackHost);

        var warning = Assert.Single(choice.Warnings);
        Assert.Equal(LegendTemplateChoice.Subject, warning.Subject);
        Assert.Contains("沒有任何圖例視圖", warning.Reason);
        Assert.Contains("改用繪圖視圖", warning.Reason);
        Assert.Contains("建立一個圖例視圖", warning.Suggestion);
    }

    [Fact]
    public void A_drafting_template_is_applied_to_the_fallback_without_a_second_complaint()
    {
        var choice = LegendTemplateChoice.Decide(
            "繪圖視圖樣板",
            LegendHostAvailability.DraftingOnly,
            new[] { LegendTemplateOption.Drafting("繪圖視圖樣板"), LegendTemplateOption.Legend("圖例樣板") });

        Assert.Equal(LegendHostKind.DraftingView, choice.Host);
        Assert.Equal("繪圖視圖樣板", choice.TemplateName);

        // Only the fallback itself is reported: the template was found.
        var warning = Assert.Single(choice.Warnings);
        Assert.Contains("改用繪圖視圖", warning.Reason);
    }

    [Fact]
    public void A_legend_template_cannot_be_applied_to_the_drafting_view_the_legend_fell_back_to()
    {
        var choice = LegendTemplateChoice.Decide(
            Wanted,
            LegendHostAvailability.DraftingOnly,
            new[] { LegendTemplateOption.Legend(Wanted) });

        Assert.Equal(LegendHostKind.DraftingView, choice.Host);
        Assert.Null(choice.TemplateName);
        Assert.Equal(2, choice.Warnings.Count);

        var kind = choice.Warnings.Last();
        Assert.Contains(Wanted, kind.Reason);
        Assert.Contains("是圖例視圖樣板", kind.Reason);
        Assert.Contains("Revit 不接受", kind.Reason);
        Assert.Contains("繪圖視圖樣板", kind.Suggestion);
    }

    [Fact]
    public void A_drafting_template_is_not_offered_to_a_legend_view_either()
    {
        var choice = LegendTemplateChoice.Decide(
            Wanted,
            LegendHostAvailability.WithLegend(),
            new[] { LegendTemplateOption.Drafting(Wanted) });

        Assert.Equal(LegendHostKind.Legend, choice.Host);
        Assert.Null(choice.TemplateName);

        var warning = Assert.Single(choice.Warnings);
        Assert.Contains("是繪圖視圖樣板", warning.Reason);
        Assert.Contains("圖例視圖樣板", warning.Suggestion);
    }

    [Fact]
    public void With_neither_a_legend_view_nor_a_drafting_view_type_the_legend_cannot_be_created()
    {
        var choice = LegendTemplateChoice.Decide(Wanted, LegendHostAvailability.None);

        Assert.Null(choice.Host);
        Assert.False(choice.CanCreate);
        Assert.Null(choice.TemplateName);

        // One warning, the one the user can act on — not a second one about a template for a view
        // that cannot exist.
        var warning = Assert.Single(choice.Warnings);
        Assert.Contains("沒有任何圖例視圖", warning.Reason);
        Assert.Contains("沒有任何繪圖視圖", warning.Reason);
        Assert.Contains("再重新產生圖說", warning.Suggestion);
        Assert.Contains("無法建立圖例", choice.Summary);
    }

    [Fact]
    public void The_settings_are_where_the_wanted_name_comes_from()
    {
        var settings = DocumentationSettings.Default.WithLegendTemplate(Wanted);

        var choice = LegendTemplateChoice.Decide(
            settings.LegendTemplateName,
            LegendHostAvailability.WithLegend(),
            new[] { LegendTemplateOption.Legend(Wanted) });

        Assert.Equal(Wanted, choice.TemplateName);
        Assert.False(choice.HasWarnings);
        Assert.Contains(Wanted, choice.Summary);
    }

    [Fact]
    public void The_warnings_are_all_about_the_legend_by_the_name_the_user_knows_it_by()
    {
        var choice = LegendTemplateChoice.Decide(Wanted, LegendHostAvailability.DraftingOnly);

        Assert.Equal("防火檢討圖例", LegendTemplateChoice.Subject);
        Assert.All(choice.Warnings, warning => Assert.Equal("防火檢討圖例", warning.Subject));
        Assert.All(choice.Warnings, warning => Assert.Contains("建議：", warning.Text));
    }
}
