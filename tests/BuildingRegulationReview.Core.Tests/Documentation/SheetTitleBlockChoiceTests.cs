using System;
using System.Linq;
using BuildingRegulationReview.Application.Documentation;
using BuildingRegulationReview.Application.WriteBack;
using Xunit;

namespace BuildingRegulationReview.Core.Tests.Documentation;

/// <summary>
/// P4-T04 spec 12.3「Title Block 與自訂圖紙參數」: which Title Block the sheet is created with. The
/// rule the class exists for is <c>DocumentationSettings</c>'s own — a Title Block named in the
/// settings but missing from the project is a warning, never a silent substitution — and the one
/// difference from <see cref="LegendTemplateChoice"/>: nothing here ever stops the sheet.
/// </summary>
public sealed class SheetTitleBlockChoiceTests
{
    private const string Wanted = "A1 公制";
    private const string Other = "A3 公制";

    private static SheetTitleBlockOption[] Project(params string[] names) =>
        names.Select(name => new SheetTitleBlockOption(name)).ToArray();

    [Fact]
    public void The_named_title_block_is_used_and_nothing_is_reported()
    {
        var choice = SheetTitleBlockChoice.Decide(Wanted, Project(Wanted, Other));

        Assert.Equal(SheetTitleBlockResolution.Named, choice.Resolution);
        Assert.Equal(Wanted, choice.TypeName);
        Assert.True(choice.HasTitleBlock);
        Assert.False(choice.AdapterPicks);
        Assert.False(choice.HasWarnings);
    }

    [Fact]
    public void Naming_no_title_block_is_what_the_setting_means_and_is_not_a_warning()
    {
        // DocumentationSettings.TitleBlockTypeName: "null lets the adapter choose and report which
        // one it used". A warning here would make the documented default look like a mistake.
        var choice = SheetTitleBlockChoice.Decide(null, Project(Wanted));

        Assert.Equal(SheetTitleBlockResolution.ProjectDefault, choice.Resolution);
        Assert.Null(choice.TypeName);
        Assert.True(choice.HasTitleBlock);
        Assert.True(choice.AdapterPicks);
        Assert.False(choice.HasWarnings);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void A_blank_setting_reads_as_no_setting(string requested)
    {
        var choice = SheetTitleBlockChoice.Decide(requested, Project(Wanted));

        Assert.Equal(SheetTitleBlockResolution.ProjectDefault, choice.Resolution);
        Assert.False(choice.HasWarnings);
    }

    [Fact]
    public void A_setting_with_stray_spaces_still_matches_the_project()
    {
        var choice = SheetTitleBlockChoice.Decide("  " + Wanted + "  ", Project(Wanted));

        Assert.Equal(SheetTitleBlockResolution.Named, choice.Resolution);
        Assert.Equal(Wanted, choice.TypeName);
        Assert.False(choice.HasWarnings);
    }

    [Fact]
    public void A_project_with_no_title_block_still_gets_a_sheet_and_is_told_why_it_has_no_frame()
    {
        var choice = SheetTitleBlockChoice.Decide(Wanted, Array.Empty<SheetTitleBlockOption>());

        Assert.Equal(SheetTitleBlockResolution.None, choice.Resolution);
        Assert.Null(choice.TypeName);
        Assert.False(choice.HasTitleBlock);
        Assert.False(choice.AdapterPicks);

        // One warning, the one that can be acted on: which name was asked for is beside the point
        // when there is nothing at all to match it against.
        var warning = Assert.Single(choice.Warnings);
        Assert.Equal(SheetTitleBlockChoice.Subject, warning.Subject);
        Assert.Contains("沒有載入任何圖框", warning.Reason);
        Assert.Contains("載入一個圖框族群", warning.Suggestion);
        Assert.DoesNotContain(Wanted, warning.Reason);
    }

    [Fact]
    public void A_name_differing_only_in_case_is_used_and_said_out_loud()
    {
        var choice = SheetTitleBlockChoice.Decide("a1 公制", Project(Wanted));

        Assert.Equal(SheetTitleBlockResolution.Named, choice.Resolution);
        Assert.Equal(Wanted, choice.TypeName);

        var warning = Assert.Single(choice.Warnings);
        Assert.Contains("只有大小寫不同", warning.Reason);
        Assert.Contains(Wanted, warning.Reason);
        Assert.Contains("a1 公制", warning.Reason);
    }

    [Fact]
    public void Several_names_differing_only_in_case_are_not_guessed_between()
    {
        var choice = SheetTitleBlockChoice.Decide("a1 metric", Project("A1 Metric", "A1 METRIC"));

        Assert.Equal(SheetTitleBlockResolution.ProjectDefault, choice.Resolution);
        Assert.Null(choice.TypeName);

        var warning = Assert.Single(choice.Warnings);
        Assert.Contains("不猜要用哪一個", warning.Reason);
        Assert.Contains("A1 METRIC", warning.Reason);
        Assert.Contains("A1 Metric", warning.Reason);
    }

    [Fact]
    public void The_candidates_in_a_warning_do_not_depend_on_the_order_the_project_was_read_in()
    {
        var one = SheetTitleBlockChoice.Decide("a1 metric", Project("A1 Metric", "A1 METRIC"));
        var other = SheetTitleBlockChoice.Decide("a1 metric", Project("A1 METRIC", "A1 Metric"));

        Assert.Equal(one.Warnings[0].Reason, other.Warnings[0].Reason);
    }

    [Fact]
    public void A_name_the_project_does_not_have_falls_back_and_lists_what_it_does_have()
    {
        var choice = SheetTitleBlockChoice.Decide("A0 公制", Project(Other, Wanted));

        Assert.Equal(SheetTitleBlockResolution.ProjectDefault, choice.Resolution);
        Assert.Null(choice.TypeName);

        var warning = Assert.Single(choice.Warnings);
        Assert.Contains("不在這個專案裡", warning.Reason);
        Assert.Contains("A0 公制", warning.Reason);

        // Sorted, not in the order the project was enumerated, for the same reason as above.
        Assert.Contains(Wanted + "、" + Other, warning.Suggestion);
    }

    [Fact]
    public void A_repeated_title_block_name_is_listed_once()
    {
        var choice = SheetTitleBlockChoice.Decide("A0 公制", Project(Wanted, Wanted));

        var warning = Assert.Single(choice.Warnings);
        Assert.Equal(
            warning.Suggestion.IndexOf(Wanted, StringComparison.Ordinal),
            warning.Suggestion.LastIndexOf(Wanted, StringComparison.Ordinal));
    }

    [Fact]
    public void Every_resolution_describes_itself_and_summarises_itself()
    {
        var resolutions = (SheetTitleBlockResolution[])Enum.GetValues(typeof(SheetTitleBlockResolution));
        Assert.NotEmpty(resolutions);

        foreach (var resolution in resolutions)
            Assert.False(string.IsNullOrWhiteSpace(SheetTitleBlockResolutionText.Describe(resolution)));

        var choices = new[]
        {
            SheetTitleBlockChoice.Decide(Wanted, Project(Wanted)),
            SheetTitleBlockChoice.Decide(null, Project(Wanted)),
            SheetTitleBlockChoice.Decide(null, Array.Empty<SheetTitleBlockOption>())
        };

        Assert.Equal(
            resolutions.Length,
            choices.Select(choice => choice.Resolution).Distinct().Count());

        foreach (var choice in choices)
        {
            Assert.False(string.IsNullOrWhiteSpace(choice.Summary));
            Assert.Equal(choice.Summary, choice.ToString());
        }
    }

    [Fact]
    public void The_warnings_are_all_about_the_sheet_the_user_sees()
    {
        // The subject is the sheet's own managed name, so a warning from here and one from the
        // legend are never filed under the same heading (ManagedOutputKind.Sheet, P4-T04).
        Assert.Equal(ManagedOutputKey.Describe(ManagedOutputKind.Sheet), SheetTitleBlockChoice.Subject);
        Assert.NotEqual(LegendTemplateChoice.Subject, SheetTitleBlockChoice.Subject);

        var choice = SheetTitleBlockChoice.Decide("A0 公制", Project(Wanted));
        Assert.All(choice.Warnings, warning => Assert.Equal(SheetTitleBlockChoice.Subject, warning.Subject));
    }

    [Fact]
    public void An_option_needs_a_name()
    {
        Assert.Throws<ArgumentException>(() => new SheetTitleBlockOption(" "));
        Assert.Equal(Wanted, new SheetTitleBlockOption("  " + Wanted + " ").Name);
    }
}
