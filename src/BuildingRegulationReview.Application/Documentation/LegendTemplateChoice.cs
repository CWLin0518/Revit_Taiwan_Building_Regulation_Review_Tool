using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using BuildingRegulationReview.Application.WriteBack;

namespace BuildingRegulationReview.Application.Documentation;

/// <summary>What kind of view the legend is drawn in.</summary>
/// <remarks>
/// There are two because the Revit API cannot create a Legend view from nothing — it can only
/// duplicate one that already exists. A project with no Legend view at all is therefore a real
/// case, and the user's decision (2026-10-31) is to fall back to a Drafting View and say so out
/// loud rather than leave the sheet without a legend.
/// </remarks>
public enum LegendHostKind
{
    /// <summary>A Legend view — what spec 12.3「一個或多個 Legend／Schedule」asks for.</summary>
    Legend,

    /// <summary>A Drafting View, used when the project has no Legend view to duplicate.</summary>
    DraftingView
}

public static class LegendHostKindText
{
    public static string Describe(LegendHostKind kind) => kind switch
    {
        LegendHostKind.Legend => "圖例視圖",
        LegendHostKind.DraftingView => "繪圖視圖",
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };
}

/// <summary>
/// One View Template the project holds, as the adapter read it: its name and the kind of view it
/// can be applied to.
/// </summary>
/// <remarks>
/// The kind travels with the name because a Revit view template belongs to one view type: a Legend
/// template cannot be applied to a Drafting View. Without it, a project that fell back to a
/// Drafting View would look as though the named template was found and then fail at the moment of
/// applying it, which is the one place a warning is of no use any more.
/// </remarks>
public sealed class LegendTemplateOption
{
    public LegendTemplateOption(string name, LegendHostKind host)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("A view template has a name.", nameof(name));
        if (!Enum.IsDefined(typeof(LegendHostKind), host)) throw new ArgumentOutOfRangeException(nameof(host));

        Name = name.Trim();
        Host = host;
    }

    public string Name { get; }

    /// <summary>The view type this template applies to.</summary>
    public LegendHostKind Host { get; }

    public static LegendTemplateOption Legend(string name) => new LegendTemplateOption(name, LegendHostKind.Legend);

    public static LegendTemplateOption Drafting(string name) => new LegendTemplateOption(name, LegendHostKind.DraftingView);

    public override string ToString() => Name + "（" + LegendHostKindText.Describe(Host) + "）";
}

/// <summary>
/// What the project can host a legend in, as the adapter read it.
/// </summary>
public readonly struct LegendHostAvailability
{
    public LegendHostAvailability(bool hasLegendView, bool hasDraftingViewType)
    {
        HasLegendView = hasLegendView;
        HasDraftingViewType = hasDraftingViewType;
    }

    /// <summary>Whether there is a Legend view to duplicate — the API offers no other way to make one.</summary>
    public bool HasLegendView { get; }

    /// <summary>
    /// Whether the project has a Drafting <c>ViewFamilyType</c>, which is what the fallback needs.
    /// <c>RevitDraftingViewWriter</c> already reports the same condition for the 單線圖 view.
    /// </summary>
    public bool HasDraftingViewType { get; }

    public static LegendHostAvailability WithLegend(bool hasDraftingViewType = true) =>
        new LegendHostAvailability(true, hasDraftingViewType);

    /// <summary>No Legend view to duplicate, but a Drafting View can be made: the fallback case.</summary>
    public static readonly LegendHostAvailability DraftingOnly = new LegendHostAvailability(false, true);

    /// <summary>Neither — the legend cannot be created at all.</summary>
    public static readonly LegendHostAvailability None = new LegendHostAvailability(false, false);

    public override string ToString() => string.Format(
        CultureInfo.InvariantCulture,
        "圖例視圖{0}；繪圖視圖類型{1}",
        HasLegendView ? "有" : "無",
        HasDraftingViewType ? "有" : "無");
}

/// <summary>
/// Which view the legend is created in and which View Template is applied to it (P4-T03
/// 「Legend Template fallback；fallback 有明確警告」). Pure data: the inputs are the setting and what
/// the adapter found in the project, the output is the decision plus the warnings that go with it,
/// so every branch is testable with no document open.
/// </summary>
/// <remarks>
/// <para>
/// The rule the whole class exists for: a template named in the settings but missing from the
/// project is a warning, never a silent substitution (<see cref="DocumentationSettings"/>). Naming
/// no template is not a warning — that is what the setting means when it is left out.
/// </para>
/// <para>
/// Warnings are <see cref="ManualAction"/> because that is what they are: the tool carried on and
/// the user is told what is left to click (AGENT.md 原則 4). A fallback that only said 「不支援」
/// would be a dead end.
/// </para>
/// </remarks>
public sealed class LegendTemplateChoice
{
    private LegendTemplateChoice(LegendHostKind? host, string? templateName, IEnumerable<ManualAction> warnings)
    {
        Host = host;
        TemplateName = templateName;
        Warnings = new ReadOnlyCollection<ManualAction>(warnings.ToList());
    }

    /// <summary>What the legend is drawn in; null when the project can host neither kind.</summary>
    public LegendHostKind? Host { get; }

    /// <summary>True when there is somewhere to put the legend at all.</summary>
    public bool CanCreate => Host.HasValue;

    /// <summary>True when the legend had to go in a Drafting View because there was no Legend view.</summary>
    public bool IsFallbackHost => Host == LegendHostKind.DraftingView;

    /// <summary>The View Template to apply; null means create with the defaults.</summary>
    public string? TemplateName { get; }

    public bool UsesDefaults => TemplateName is null;

    /// <summary>What the user is told. Empty on the two paths that are nobody's mistake:
    /// a Legend view with the named template found, and a Legend view with no template asked for.</summary>
    public IReadOnlyList<ManualAction> Warnings { get; }

    public bool HasWarnings => Warnings.Count > 0;

    /// <summary>The subject every warning here shares, and the name the user knows the view by.</summary>
    public static string Subject => ManagedOutputKey.Describe(ManagedOutputKind.Legend);

    public string Summary => Host is null
        ? "無法建立圖例：專案沒有可用的圖例視圖或繪圖視圖類型。"
        : string.Format(
            CultureInfo.InvariantCulture,
            "以{0}建立圖例，{1}。",
            LegendHostKindText.Describe(Host.Value),
            TemplateName is null ? "不套用視圖樣板" : "套用視圖樣板「" + TemplateName + "」");

    public override string ToString() => Summary;

    /// <summary>
    /// Decides. There is no overload taking the whole <see cref="DocumentationSettings"/> on
    /// purpose: the caller passing <c>settings.LegendTemplateName</c> says where the name came from,
    /// and an overload on a nullable string is ambiguous at the one call that matters most — the one
    /// passing no name at all.
    /// </summary>
    /// <param name="requestedTemplateName">
    /// <c>DocumentationSettings.LegendTemplateName</c>: the template the settings ask for, or null
    /// to create with the defaults.
    /// </param>
    /// <param name="availability">What the project can host a legend in.</param>
    /// <param name="templates">The View Templates the project holds, of either kind.</param>
    public static LegendTemplateChoice Decide(
        string? requestedTemplateName,
        LegendHostAvailability availability,
        IEnumerable<LegendTemplateOption>? templates = null)
    {
        var requested = string.IsNullOrWhiteSpace(requestedTemplateName) ? null : requestedTemplateName!.Trim();
        var available = (templates ?? Array.Empty<LegendTemplateOption>())
            .Where(option => option is not null)
            .ToList();

        var warnings = new List<ManualAction>();

        if (!availability.HasLegendView && !availability.HasDraftingViewType)
        {
            // Nothing to say about a template for a view that cannot exist: one warning, the one
            // the user can act on.
            warnings.Add(new ManualAction(
                Subject,
                "這個專案沒有任何圖例視圖（Legend），也沒有任何繪圖視圖（Drafting View）類型，Revit 無法建立圖例視圖",
                "請先在專案中建立一個圖例視圖，或建立／載入一個繪圖視圖類型，再重新產生圖說"));

            return new LegendTemplateChoice(null, null, warnings);
        }

        var host = availability.HasLegendView ? LegendHostKind.Legend : LegendHostKind.DraftingView;

        if (host == LegendHostKind.DraftingView)
        {
            warnings.Add(new ManualAction(
                Subject,
                "這個專案沒有任何圖例視圖（Legend）可供複製，Revit API 無法從零建立圖例視圖，本次改用繪圖視圖（Drafting View）製作圖例",
                "若圖例必須是圖例視圖（例如要放到多張圖紙），請先在專案中建立一個圖例視圖，再重新產生圖說"));
        }

        if (requested is null) return new LegendTemplateChoice(host, null, warnings);

        var forHost = available.Where(option => option.Host == host).ToList();

        var exact = forHost.FirstOrDefault(option => string.Equals(option.Name, requested, StringComparison.Ordinal));
        if (exact is not null) return new LegendTemplateChoice(host, exact.Name, warnings);

        var sameLetters = forHost
            .Where(option => string.Equals(option.Name, requested, StringComparison.OrdinalIgnoreCase))
            .Select(option => option.Name)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToList();

        if (sameLetters.Count == 1)
        {
            // Applied, and said out loud: a template the user can see is theirs, spelled differently.
            // Silence here would be the substitution the settings forbid.
            warnings.Add(new ManualAction(
                Subject,
                string.Format(
                    CultureInfo.InvariantCulture,
                    "設定指定的視圖樣板「{0}」與專案裡的「{1}」只有大小寫不同，本次套用「{1}」",
                    requested,
                    sameLetters[0]),
                "若這不是你要的樣板，請把設定的圖例樣板名稱改成專案裡的名稱"));

            return new LegendTemplateChoice(host, sameLetters[0], warnings);
        }

        if (sameLetters.Count > 1)
        {
            warnings.Add(new ManualAction(
                Subject,
                string.Format(
                    CultureInfo.InvariantCulture,
                    "設定指定的視圖樣板「{0}」在專案裡有數個只差大小寫的同名樣板（{1}），工具不猜要用哪一個，本次以預設設定建立圖例、不套用視圖樣板",
                    requested,
                    string.Join("、", sameLetters)),
                "請把設定的圖例樣板名稱改成與專案裡完全一致的名稱"));

            return new LegendTemplateChoice(host, null, warnings);
        }

        var otherHost = host == LegendHostKind.Legend ? LegendHostKind.DraftingView : LegendHostKind.Legend;

        // Ordered before it is picked, like sameLetters above: when the other kind holds several
        // templates whose names differ only in case, the name quoted in the warning must not depend
        // on the order the caller happened to enumerate the project in.
        var wrongKind = available
            .Where(option => option.Host == otherHost &&
                             string.Equals(option.Name, requested, StringComparison.OrdinalIgnoreCase))
            .OrderBy(option => option.Name, StringComparer.Ordinal)
            .FirstOrDefault();

        warnings.Add(wrongKind is not null
            ? new ManualAction(
                Subject,
                string.Format(
                    CultureInfo.InvariantCulture,
                    "設定指定的視圖樣板「{0}」是{1}樣板，本次的圖例以{2}製作，Revit 不接受把它套用上去，因此以預設設定建立圖例",
                    wrongKind.Name,
                    LegendHostKindText.Describe(otherHost),
                    LegendHostKindText.Describe(host)),
                host == LegendHostKind.DraftingView
                    ? "請改指定一個繪圖視圖樣板，或在專案中建立一個圖例視圖後重新產生圖說"
                    : "請改指定一個圖例視圖樣板，或把設定的圖例樣板留空以使用預設")
            : new ManualAction(
                Subject,
                string.Format(
                    CultureInfo.InvariantCulture,
                    "設定指定的視圖樣板「{0}」不在這個專案裡，本次以預設設定建立圖例、不套用視圖樣板",
                    requested),
                forHost.Count == 0
                    ? string.Format(
                        CultureInfo.InvariantCulture,
                        "這個專案目前沒有任何{0}樣板；請先建立或載入一個，或把設定的圖例樣板留空以使用預設",
                        LegendHostKindText.Describe(host))
                    : string.Format(
                        CultureInfo.InvariantCulture,
                        "請確認名稱（專案目前的{0}樣板：{1}），或把設定的圖例樣板留空以使用預設",
                        LegendHostKindText.Describe(host),
                        string.Join("、", forHost
                            .Select(option => option.Name)
                            .Distinct(StringComparer.Ordinal)
                            .OrderBy(name => name, StringComparer.Ordinal)))));

        return new LegendTemplateChoice(host, null, warnings);
    }
}
