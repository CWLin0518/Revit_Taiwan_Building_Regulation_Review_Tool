using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using BuildingRegulationReview.Application.WriteBack;

namespace BuildingRegulationReview.Application.Documentation;

/// <summary>Where the Title Block the sheet is created with came from (spec 12.3 Title Block).</summary>
public enum SheetTitleBlockResolution
{
    /// <summary>The settings named one and the project has it.</summary>
    Named,

    /// <summary>
    /// The project has Title Blocks but this class did not pick one: the settings named none, or
    /// named one that cannot be resolved without guessing. The adapter picks and reports which one
    /// it used, which is what <see cref="DocumentationSettings.TitleBlockTypeName"/> being null
    /// already means.
    /// </summary>
    ProjectDefault,

    /// <summary>
    /// The project holds no Title Block type at all. Revit still creates the sheet — a sheet with no
    /// title block is legal — but nobody can issue it as a drawing, so it is said out loud.
    /// </summary>
    None
}

public static class SheetTitleBlockResolutionText
{
    public static string Describe(SheetTitleBlockResolution resolution) => resolution switch
    {
        SheetTitleBlockResolution.Named => "設定指定的圖框",
        SheetTitleBlockResolution.ProjectDefault => "由專案決定的圖框",
        SheetTitleBlockResolution.None => "沒有圖框",
        _ => throw new ArgumentOutOfRangeException(nameof(resolution))
    };
}

/// <summary>One Title Block type the project holds, as the adapter read it.</summary>
/// <remarks>
/// The name is one string because the setting is one string. A Revit Title Block is a
/// <c>FamilySymbol</c> with a family name and a type name, and which of the two — or which
/// combination — a project's users call "the A1 title block" is a project convention, not something
/// this layer can decide. The adapter spells the name the same way here and in
/// <see cref="DocumentationSettings.TitleBlockTypeName"/>, and the warnings below quote back
/// exactly what it spelled, so a mismatch is visible rather than mysterious.
/// <para>
/// No paper size travels with the option on purpose: the sheet's extent comes off the real family
/// and belongs with the adapter that measures it, which then hands it to
/// <see cref="SheetLayoutTemplate.WithPaper"/> and <see cref="SheetLayoutTemplate.WithReserved"/>
/// together. Half a measurement — paper size from here, title block strip from there — is how
/// content ends up laid out over the title block.
/// </para>
/// </remarks>
public sealed class SheetTitleBlockOption
{
    public SheetTitleBlockOption(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("A title block type has a name.", nameof(name));
        Name = name.Trim();
    }

    public string Name { get; }

    public override string ToString() => Name;
}

/// <summary>
/// Which Title Block the sheet is created with (spec 12.3「Title Block 與自訂圖紙參數」). Pure data,
/// the same shape as <see cref="LegendTemplateChoice"/>: the inputs are the setting and what the
/// adapter found in the project, the output is the decision plus the warnings that go with it, so
/// every branch is testable with no document open.
/// </summary>
/// <remarks>
/// <para>
/// The rule is the one <see cref="DocumentationSettings"/> states: a Title Block named in the
/// settings but missing from the project is a warning, never a silent substitution. Naming none is
/// not a warning — that is what the setting means when it is left out, and the adapter then says
/// which one it used.
/// </para>
/// <para>
/// Nothing here blocks the sheet. Unlike a legend, which has nowhere to be drawn when the project
/// can host neither kind of view, a sheet is created with or without a title block; the user is
/// told what they got instead of being stopped. That is why there is no <c>CanCreate</c>.
/// </para>
/// </remarks>
public sealed class SheetTitleBlockChoice
{
    private SheetTitleBlockChoice(
        SheetTitleBlockResolution resolution,
        string? typeName,
        IEnumerable<ManualAction> warnings)
    {
        Resolution = resolution;
        TypeName = typeName;
        Warnings = new ReadOnlyCollection<ManualAction>(warnings.ToList());
    }

    public SheetTitleBlockResolution Resolution { get; }

    /// <summary>
    /// The Title Block to create the sheet with; non-null only on
    /// <see cref="SheetTitleBlockResolution.Named"/>. On the other two the adapter decides — and on
    /// <see cref="SheetTitleBlockResolution.None"/> there is nothing to decide between.
    /// </summary>
    public string? TypeName { get; }

    /// <summary>True when the sheet will have no title block at all.</summary>
    public bool HasTitleBlock => Resolution != SheetTitleBlockResolution.None;

    /// <summary>True when the adapter still has to pick one and report which.</summary>
    public bool AdapterPicks => Resolution == SheetTitleBlockResolution.ProjectDefault;

    /// <summary>
    /// What the user is told. Empty on the two paths that are nobody's mistake: the named Title
    /// Block found, and no Title Block asked for in a project that has some.
    /// </summary>
    public IReadOnlyList<ManualAction> Warnings { get; }

    public bool HasWarnings => Warnings.Count > 0;

    /// <summary>The subject every warning here shares, and the name the user knows the sheet by.</summary>
    public static string Subject => ManagedOutputKey.Describe(ManagedOutputKind.Sheet);

    public string Summary => Resolution switch
    {
        SheetTitleBlockResolution.Named => "以圖框「" + TypeName + "」建立圖紙。",
        SheetTitleBlockResolution.ProjectDefault => "圖框由專案決定，建立時再回報實際使用的圖框。",
        SheetTitleBlockResolution.None => "這個專案沒有圖框可用，建立的圖紙不會有圖框。",
        _ => throw new InvalidOperationException("Unknown title block resolution.")
    };

    public override string ToString() => Summary;

    /// <summary>
    /// Decides. There is no overload taking the whole <see cref="DocumentationSettings"/>, for the
    /// reason <see cref="LegendTemplateChoice.Decide"/> gives: the caller passing
    /// <c>settings.TitleBlockTypeName</c> is what says where the name came from.
    /// </summary>
    /// <param name="requestedTypeName">
    /// <c>DocumentationSettings.TitleBlockTypeName</c>: the Title Block the settings ask for, or
    /// null to let the adapter choose.
    /// </param>
    /// <param name="available">The Title Block types the project holds.</param>
    public static SheetTitleBlockChoice Decide(
        string? requestedTypeName,
        IEnumerable<SheetTitleBlockOption>? available = null)
    {
        var requested = string.IsNullOrWhiteSpace(requestedTypeName) ? null : requestedTypeName!.Trim();
        var options = (available ?? Array.Empty<SheetTitleBlockOption>())
            .Where(option => option is not null)
            .ToList();

        var warnings = new List<ManualAction>();

        if (options.Count == 0)
        {
            // One warning, the one the user can act on: which name the settings asked for does not
            // matter in a project that has no title block to match it against.
            warnings.Add(new ManualAction(
                Subject,
                "這個專案沒有載入任何圖框（Title Block）族群，本次建立的圖紙不會有圖框，也讀不到圖紙尺寸",
                "請先載入一個圖框族群，再重新產生圖說；若只是要看排版結果，可以先產生再自行指定圖框"));

            return new SheetTitleBlockChoice(SheetTitleBlockResolution.None, null, warnings);
        }

        if (requested is null) return new SheetTitleBlockChoice(SheetTitleBlockResolution.ProjectDefault, null, warnings);

        var exact = options.FirstOrDefault(option => string.Equals(option.Name, requested, StringComparison.Ordinal));
        if (exact is not null) return new SheetTitleBlockChoice(SheetTitleBlockResolution.Named, exact.Name, warnings);

        var sameLetters = options
            .Where(option => string.Equals(option.Name, requested, StringComparison.OrdinalIgnoreCase))
            .Select(option => option.Name)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToList();

        if (sameLetters.Count == 1)
        {
            // Used, and said out loud: a title block the user can see is theirs, spelled
            // differently. Silence here would be the substitution the settings forbid.
            warnings.Add(new ManualAction(
                Subject,
                string.Format(
                    CultureInfo.InvariantCulture,
                    "設定指定的圖框「{0}」與專案裡的「{1}」只有大小寫不同，本次使用「{1}」",
                    requested,
                    sameLetters[0]),
                "若這不是你要的圖框，請把設定的圖框名稱改成專案裡的名稱"));

            return new SheetTitleBlockChoice(SheetTitleBlockResolution.Named, sameLetters[0], warnings);
        }

        if (sameLetters.Count > 1)
        {
            warnings.Add(new ManualAction(
                Subject,
                string.Format(
                    CultureInfo.InvariantCulture,
                    "設定指定的圖框「{0}」在專案裡有數個只差大小寫的同名圖框（{1}），工具不猜要用哪一個，本次的圖框改由專案決定",
                    requested,
                    string.Join("、", sameLetters)),
                "請把設定的圖框名稱改成與專案裡完全一致的名稱"));

            return new SheetTitleBlockChoice(SheetTitleBlockResolution.ProjectDefault, null, warnings);
        }

        warnings.Add(new ManualAction(
            Subject,
            string.Format(
                CultureInfo.InvariantCulture,
                "設定指定的圖框「{0}」不在這個專案裡，本次的圖框改由專案決定",
                requested),
            string.Format(
                CultureInfo.InvariantCulture,
                "請確認名稱（專案目前的圖框：{0}），或把設定的圖框名稱留空以由專案決定",
                // Shortened: the point of the list is to let the user spot the name they meant, and
                // a project with dozens of title block families would otherwise put every one of
                // them on one line of a 處理建議.
                DocumentationNotes.Abbreviate(options
                    .Select(option => option.Name)
                    .Distinct(StringComparer.Ordinal)
                    .OrderBy(name => name, StringComparer.Ordinal)))));

        return new SheetTitleBlockChoice(SheetTitleBlockResolution.ProjectDefault, null, warnings);
    }
}
