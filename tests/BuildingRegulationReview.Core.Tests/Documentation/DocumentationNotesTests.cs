using System;
using System.Collections.Generic;
using System.Linq;
using BuildingRegulationReview.Application.Documentation;
using BuildingRegulationReview.Application.WriteBack;
using Xunit;

namespace BuildingRegulationReview.Core.Tests.Documentation;

/// <summary>
/// The way the 圖說 phase says something before there is a result to say it in
/// (<see cref="DocumentationNotes"/>).
/// </summary>
/// <remarks>
/// The reason this type exists is an ordering the result cannot follow: the paper is measured and the
/// sheet is read back before a <see cref="SheetAssemblyPlan"/> exists, and
/// <see cref="SheetAssemblyResult.Builder"/> cannot exist before the plan because it is seeded from
/// it. So what those two steps have to tell the user — which paper size the run fell back to, whose
/// viewport positions it kept — has nowhere to go unless it is collected separately and carried in.
/// The last test here is the one that matters: a fallback nobody is told about is the same to the
/// user as a fallback that did not happen.
/// </remarks>
public sealed class DocumentationNotesTests
{
    private static readonly Guid PackageId = Guid.Parse("8f2e6d41-5a7c-4b19-9e03-2c6d8b1a4f55");

    private static SheetAssemblyPlan Plan() => SheetAssemblyPlan.Build(
        SheetLayout.Arrange(
            SheetLayoutTemplate.Default,
            new[] { new SheetSlotRequest("plan", SheetSlotKind.ReviewPlan, "檢討平面圖") }),
        "面積配置_1F_防火檢討圖說",
        "FR-1F",
        new Dictionary<string, string?>(StringComparer.Ordinal) { ["plan"] = "view-plan" });

    [Fact]
    public void A_blank_line_is_not_a_note()
    {
        var notes = new DocumentationNotes();

        Assert.True(notes.IsEmpty);

        notes.Note(null);
        notes.Note("   ");
        notes.Note(string.Empty);

        Assert.True(notes.IsEmpty);
        Assert.Empty(notes.Notes);

        notes.Note("  圖紙尺寸取自圖框  ");

        Assert.False(notes.IsEmpty);
        Assert.Equal("圖紙尺寸取自圖框", Assert.Single(notes.Notes));
    }

    [Fact]
    public void A_manual_action_keeps_its_suggestion_and_a_null_one_is_dropped()
    {
        var notes = new DocumentationNotes();

        notes.Manual(null);
        Assert.True(notes.IsEmpty);

        notes.Manual("圖框", "量不出紙張尺寸", "請改用帶有圖紙尺寸參數的圖框");

        var action = Assert.Single(notes.ManualActions);
        Assert.Equal("圖框", action.Subject);
        Assert.Contains("請改用帶有圖紙尺寸參數的圖框", action.Text);
    }

    [Fact]
    public void Carrying_keeps_the_order_things_were_said_in()
    {
        var measuring = new DocumentationNotes();
        measuring.Note("圖紙尺寸取自圖框");
        measuring.Manual("圖框", "量不出紙張尺寸", "請改用別的圖框");

        var reading = new DocumentationNotes();
        reading.Note("有 2 個視埠沒有位置記錄");

        var carried = new DocumentationNotes();
        carried.Carry(measuring);
        carried.Carry(reading);

        Assert.Equal(new[] { "圖紙尺寸取自圖框", "有 2 個視埠沒有位置記錄" }, carried.Notes);
        Assert.Single(carried.ManualActions);

        // Carrying a collector into itself would double everything it holds, and a caller that
        // threads one collector through several stages can easily arrive at that.
        carried.Carry(carried);
        Assert.Equal(2, carried.Notes.Count);
        Assert.Single(carried.ManualActions);

        carried.Carry(null);
        Assert.Equal(2, carried.Notes.Count);
    }

    [Fact]
    public void A_list_of_names_in_a_message_has_an_end()
    {
        Assert.Equal(string.Empty, DocumentationNotes.Abbreviate(Array.Empty<string>()));
        Assert.Equal("A1 : 橫式", DocumentationNotes.Abbreviate(new[] { "A1 : 橫式", "   ", null! }));
        Assert.Equal("A1、A2、A3", DocumentationNotes.Abbreviate(new[] { "A1", "A2", "A3" }, limit: 3));

        // A project with dozens of title block families must not put every one of them on one line
        // of a 處理建議.
        var many = Enumerable.Range(1, 30).Select(index => "圖框" + index).ToList();
        var shortened = DocumentationNotes.Abbreviate(many, limit: 4);

        Assert.Equal("圖框1、圖框2、圖框3、圖框4、等共 30 個", shortened);
        Assert.DoesNotContain("圖框30", shortened);
        Assert.Throws<ArgumentOutOfRangeException>(() => DocumentationNotes.Abbreviate(many, limit: 0));
        Assert.Throws<ArgumentNullException>(() => DocumentationNotes.Abbreviate(null!));
    }

    [Fact]
    public void What_was_said_before_the_plan_existed_reaches_the_result()
    {
        var carried = new DocumentationNotes();
        carried.Note("圖紙尺寸取自圖框「A1 : 橫式」：841 × 594 mm。");
        carried.Manual("圖框", "量不出紙張尺寸，本次改用圖說設定的尺寸", "請改用帶有圖紙尺寸參數的圖框");

        var builder = new SheetAssemblyResult.Builder(PackageId, Plan(), carried);

        // And the run goes on saying things into the same place, so a helper handed Said does not
        // need a second way of speaking.
        builder.Said.Note("圖框由專案決定，本次使用「A1 : 橫式」。");
        builder.Note("圖紙上有 1 個視埠沒有本工具的位置記錄");

        var result = builder.Complete();

        Assert.Contains("圖紙尺寸取自圖框「A1 : 橫式」：841 × 594 mm。", result.Notes);
        Assert.Contains("圖框由專案決定，本次使用「A1 : 橫式」。", result.Notes);
        Assert.Contains("圖紙上有 1 個視埠沒有本工具的位置記錄", result.Notes);
        Assert.Contains(result.ManualActions, action => action.Text.Contains("量不出紙張尺寸"));

        // The plan's own summary still leads, with the carried lines after it: the headline is what
        // the run is going to do, not what measuring the paper discovered.
        Assert.StartsWith(Plan().Summary, result.Notes[0], StringComparison.Ordinal);

        // Every ending carries them, not just the finished one — a run that was undone is exactly
        // when the user needs to know what it had already decided for them.
        foreach (var ending in new[]
                 {
                     builder.Preview(),
                     builder.RolledBack("組裝圖說圖紙時發生未預期的錯誤"),
                     builder.Stopped("圖紙排版有必須先處理的問題")
                 })
        {
            Assert.Contains("圖紙尺寸取自圖框「A1 : 橫式」：841 × 594 mm。", ending.Notes);
            Assert.Contains(ending.ManualActions, action => action.Text.Contains("量不出紙張尺寸"));
        }
    }

    [Fact]
    public void A_builder_with_nothing_carried_is_the_plan_alone()
    {
        var result = new SheetAssemblyResult.Builder(PackageId, Plan()).Complete();

        Assert.Equal(Plan().Summary, result.Notes[0]);
        Assert.Equal(Plan().ManualActions.Count, result.ManualActions.Count);
    }
}
