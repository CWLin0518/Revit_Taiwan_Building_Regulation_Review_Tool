using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using BuildingRegulationReview.Application.WriteBack;

namespace BuildingRegulationReview.Application.Documentation;

/// <summary>What a re-run does to one legend view (spec 12.3「既有 Sheet 預設更新受管理內容，而非重新建立」).</summary>
public enum LegendChange
{
    /// <summary>The package has no legend yet, or the one it had is gone.</summary>
    Create,

    /// <summary>The legend is there and says something else.</summary>
    Update,

    /// <summary>The legend already says exactly this — what a second run with no new results reports.</summary>
    Unchanged,

    /// <summary>A legend of this package's own that is no longer needed: one package prints one legend.</summary>
    Remove
}

/// <summary>A legend view the package remembers, as the adapter read it back.</summary>
/// <remarks>
/// Found by UniqueId, never by name: that is what spec 10.5 item 5's 用唯一識別防止名稱變更造成失聯
/// asks for, and it decides the other half too — a user who renamed the legend keeps the name, and
/// <see cref="ReviewOutputNaming.Legend"/> is only ever used at the moment of creation.
/// </remarks>
public sealed class ExistingLegendView
{
    public ExistingLegendView(
        string uniqueId,
        string name,
        LegendContent? content = null,
        LegendHostKind host = LegendHostKind.Legend,
        string? otherSheetName = null)
    {
        if (string.IsNullOrWhiteSpace(uniqueId)) throw new ArgumentException("A legend view is identified by its UniqueId.", nameof(uniqueId));
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("A legend view has a name.", nameof(name));
        if (!Enum.IsDefined(typeof(LegendHostKind), host)) throw new ArgumentOutOfRangeException(nameof(host));

        UniqueId = uniqueId.Trim();
        Name = name.Trim();
        Content = content ?? LegendContent.Empty;
        Host = host;
        OtherSheetName = string.IsNullOrWhiteSpace(otherSheetName) ? null : otherSheetName!.Trim();
    }

    public string UniqueId { get; }

    /// <summary>What it is called now, which is what it stays called.</summary>
    public string Name { get; }

    /// <summary>What it says now; <see cref="LegendContent.Empty"/> when the adapter could not read it.</summary>
    public LegendContent Content { get; }

    public LegendHostKind Host { get; }

    /// <summary>
    /// The sheet it is placed on, when that sheet is not this package's — null otherwise. A spare
    /// legend somebody put on another sheet is not deleted: deleting the view would take the
    /// viewport on that sheet with it, and the same reasoning keeps
    /// <see cref="ColorSchemePlan"/> from removing a colour entry that is in use.
    /// </summary>
    public string? OtherSheetName { get; }

    public override string ToString() => Name + "（" + UniqueId + "）";
}

/// <summary>One thing the update does, ready for the adapter to carry out.</summary>
public sealed class LegendUpdateStep
{
    public LegendUpdateStep(LegendChange change, string name, LegendHostKind host, string? uniqueId = null)
    {
        if (!Enum.IsDefined(typeof(LegendChange), change)) throw new ArgumentOutOfRangeException(nameof(change));
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("A legend step needs a name.", nameof(name));
        if (!Enum.IsDefined(typeof(LegendHostKind), host)) throw new ArgumentOutOfRangeException(nameof(host));

        var id = uniqueId?.Trim();
        if (change == LegendChange.Create)
        {
            if (!string.IsNullOrEmpty(id))
                throw new ArgumentException("A legend that does not exist yet has no UniqueId.", nameof(uniqueId));
        }
        else if (string.IsNullOrEmpty(id))
        {
            throw new ArgumentException($"A {change} step is about a legend that exists, so it needs its UniqueId.", nameof(uniqueId));
        }

        Change = change;
        Name = name.Trim();
        Host = host;
        UniqueId = string.IsNullOrEmpty(id) ? null : id;
    }

    public LegendChange Change { get; }

    /// <summary>The name to create it with, or the name it already has.</summary>
    public string Name { get; }

    public LegendHostKind Host { get; }

    /// <summary>Which view this is about; null only on <see cref="LegendChange.Create"/>.</summary>
    public string? UniqueId { get; }

    public string Description => string.Format(
        CultureInfo.InvariantCulture,
        "{0}「{1}」",
        LegendHostKindText.Describe(Host),
        Name);

    public string Text => ChangeText(Change) + " " + Description;

    public static string ChangeText(LegendChange change) => change switch
    {
        LegendChange.Create => "新增",
        LegendChange.Update => "更新",
        LegendChange.Unchanged => "不變",
        LegendChange.Remove => "刪除",
        _ => throw new ArgumentOutOfRangeException(nameof(change))
    };

    public override string ToString() => Text;
}

/// <summary>
/// The difference between the legend this run wants and the legend the package already has
/// (P4-T03「重跑更新既有內容，不重複建立」). Pure data, the same shape as
/// <see cref="ColorSchemePlan"/>: the adapter turns the steps into duplicate／rewrite／delete calls,
/// so the rule about what may be deleted is testable with no document open.
/// </summary>
/// <remarks>
/// <para>
/// One package prints one legend, so of the views the package remembers the first one that is still
/// there is the one updated, and the rest are its own leftovers. Leftovers happen: a run that was
/// cancelled between creating the view and saving the package, or a package whose legend was
/// duplicated by hand. They are removed rather than left to accumulate — but never when they are
/// placed on a sheet that is not this package's, which is somebody else's drawing.
/// </para>
/// <para>
/// Nothing here is found by name and nothing here renames anything. A legend the user renamed is
/// still the package's legend, and the name is read from what is there rather than rewritten to
/// what this run would have called it.
/// </para>
/// </remarks>
public sealed class LegendUpdatePlan
{
    private LegendUpdatePlan(
        IEnumerable<LegendUpdateStep> steps,
        IEnumerable<ManualAction> manualActions,
        IEnumerable<string> forgottenUniqueIds,
        bool blockedByHost)
    {
        Steps = new ReadOnlyCollection<LegendUpdateStep>(steps.ToList());
        ManualActions = new ReadOnlyCollection<ManualAction>(manualActions.ToList());
        ForgottenUniqueIds = new ReadOnlyCollection<string>(forgottenUniqueIds.ToList());
        BlockedByHost = blockedByHost;
    }

    /// <summary>The steps: the one legend this run prints first, then any leftovers to remove.</summary>
    public IReadOnlyList<LegendUpdateStep> Steps { get; }

    public IReadOnlyList<ManualAction> ManualActions { get; }

    /// <summary>
    /// UniqueIds the package remembers that are not in the project any more — the user deleted the
    /// view. Not a warning: the legend is simply created again. They are reported so the package can
    /// stop remembering them instead of carrying dead ids for ever.
    /// </summary>
    public IReadOnlyList<string> ForgottenUniqueIds { get; }

    /// <summary>
    /// True when there is no legend because the project can host neither kind of view
    /// (<see cref="LegendTemplateChoice.CanCreate"/> was false). The reason is that choice's
    /// warning, said once, where the user can act on it.
    /// </summary>
    /// <remarks>
    /// The reason is therefore not in <see cref="ManualActions"/>: it would be the same sentence
    /// twice over for a caller that reports the choice's warnings as well, which it has to — the
    /// template fallbacks are only ever said there. A caller shows
    /// <c>choice.Warnings</c> together with <see cref="ManualActions"/>, never one alone. What this
    /// flag does owe is <see cref="IsEmpty"/>: a blocked plan has no steps, and "no steps" must not
    /// read as "the project already says the right thing".
    /// </remarks>
    public bool BlockedByHost { get; }

    /// <summary>The step about the legend this run prints; null when nothing could be planned.</summary>
    public LegendUpdateStep? Target => Steps.FirstOrDefault(step => step.Change != LegendChange.Remove);

    public IReadOnlyList<LegendUpdateStep> Removals =>
        new ReadOnlyCollection<LegendUpdateStep>(Steps.Where(step => step.Change == LegendChange.Remove).ToList());

    /// <summary>
    /// True when the project already holds exactly this legend and nothing else to tidy — the one
    /// case a caller may report nothing at all. A <see cref="BlockedByHost"/> plan is never empty:
    /// it has no steps either, and a caller that took that for "nothing to do" would print a sheet
    /// with no legend and no word about why.
    /// </summary>
    public bool IsEmpty =>
        !BlockedByHost &&
        Steps.Count > 0 &&
        Steps.All(step => step.Change == LegendChange.Unchanged) &&
        ForgottenUniqueIds.Count == 0;

    /// <summary>
    /// Whether the package's <c>LegendViewUniqueIds</c> has to be written back: a legend was created,
    /// one was removed, or one it remembered is gone.
    /// </summary>
    public bool RequiresPackageUpdate =>
        ForgottenUniqueIds.Count > 0 ||
        Steps.Any(step => step.Change == LegendChange.Create || step.Change == LegendChange.Remove);

    public int CountOf(LegendChange change) => Steps.Count(step => step.Change == change);

    /// <summary>
    /// What <c>ReviewPackage.LegendViewUniqueIds</c> has to hold after the run: the legend this run
    /// printed first, then the package's own views that are still there and were not removed.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The order is the rule, not a tidy-up: <see cref="Build"/> takes the first remembered id that
    /// is still in the project as the legend to update, so the one this run printed has to come
    /// first. Otherwise the next run would update a spare and then plan to delete the legend that is
    /// actually on the sheet.
    /// </para>
    /// <para>
    /// Here rather than in the adapter because every part of it is a decision about the record —
    /// which ids survive, in what order — and the adapter only contributes the two facts it alone
    /// knows: which view ended up on the sheet, and which deletions Revit actually carried out. The
    /// package's own spares that were reported instead of deleted
    /// (<see cref="ExistingLegendView.OtherSheetName"/>) stay in the record, or they would be
    /// orphaned with nothing left that knows they were ever the tool's.
    /// </para>
    /// </remarks>
    /// <param name="rememberedUniqueIds">
    /// <c>ReviewPackage.LegendViewUniqueIds</c> as it was before the run — the same list
    /// <see cref="Build"/> was given.
    /// </param>
    /// <param name="targetUniqueId">
    /// The legend the run printed, created or updated; null when it produced none, in which case the
    /// record is only pruned.
    /// </param>
    /// <param name="removedUniqueIds">
    /// What was actually deleted. Not read off <see cref="Removals"/>: a deletion Revit refused is
    /// reported as 需人工處理 and that view is still there, so forgetting it would strand it.
    /// </param>
    public IReadOnlyList<string> Remember(
        IEnumerable<string>? rememberedUniqueIds,
        string? targetUniqueId = null,
        IEnumerable<string>? removedUniqueIds = null)
    {
        var dropped = new HashSet<string>(ForgottenUniqueIds, StringComparer.Ordinal);
        foreach (var id in Clean(removedUniqueIds)) dropped.Add(id);

        var kept = new List<string>();
        var target = string.IsNullOrWhiteSpace(targetUniqueId) ? null : targetUniqueId!.Trim();
        if (target is not null) kept.Add(target);

        foreach (var id in Clean(rememberedUniqueIds))
        {
            if (dropped.Contains(id)) continue;
            if (string.Equals(id, target, StringComparison.Ordinal)) continue;
            kept.Add(id);
        }

        return new ReadOnlyCollection<string>(kept);
    }

    /// <summary>Trimmed, blanks dropped, duplicates dropped — as <c>ReviewPackage</c> stores them.</summary>
    private static IEnumerable<string> Clean(IEnumerable<string>? ids) => (ids ?? Array.Empty<string>())
        .Where(id => !string.IsNullOrWhiteSpace(id))
        .Select(id => id!.Trim())
        .Distinct(StringComparer.Ordinal);

    public string Summary
    {
        get
        {
            if (BlockedByHost) return "沒有可用的圖例視圖或繪圖視圖類型，這次不建立圖例。";

            var target = Target;
            var parts = new List<string>
            {
                target is null
                    ? "沒有要處理的圖例"
                    : target.Change switch
                    {
                        LegendChange.Create => "建立圖例「" + target.Name + "」",
                        LegendChange.Update => "更新圖例「" + target.Name + "」的內容",
                        _ => "圖例「" + target.Name + "」內容未變更"
                    }
            };

            var removals = CountOf(LegendChange.Remove);
            if (removals > 0)
                parts.Add(string.Format(CultureInfo.InvariantCulture, "刪除多餘的圖例 {0} 個", removals));
            if (ForgottenUniqueIds.Count > 0)
                parts.Add(string.Format(CultureInfo.InvariantCulture, "工作包記得但已不存在的圖例 {0} 個", ForgottenUniqueIds.Count));
            if (ManualActions.Count > 0)
                parts.Add(string.Format(CultureInfo.InvariantCulture, "需人工處理 {0} 項", ManualActions.Count));

            // A plan, and said to be one: this sentence reaches the report's 註記, where「建立圖例「X」」
            // on its own reads as a view that now exists — and a run whose transaction group was
            // rolled back printed the legend and then lost it (驗證清單 C-33). The BlockedByHost
            // wording above is already in the right voice and keeps it.
            return "本次計畫：" + string.Join("、", parts) + "。";
        }
    }

    public override string ToString() => Summary;

    /// <summary>
    /// Works out what has to change.
    /// </summary>
    /// <param name="legend">The legend this run prints.</param>
    /// <param name="defaultName">
    /// What to call it if it has to be created — <see cref="ReviewOutputNaming.Legend"/>. Only used
    /// then, and only after <see cref="ReviewOutputNaming.MakeUnique"/> has had a look at it.
    /// </param>
    /// <param name="rememberedUniqueIds">
    /// <c>ReviewPackage.LegendViewUniqueIds</c>, in the order the package holds them. Nothing outside
    /// this list is ever touched: a legend the tool did not make is not the tool's to rewrite.
    /// </param>
    /// <param name="existing">The remembered views the adapter found, with what they say now.</param>
    /// <param name="isNameTaken">
    /// Whether a view name is already used in the project, for the creation name only. Left out, the
    /// default name is taken as free.
    /// </param>
    /// <param name="host">
    /// Where a new legend would go and which template it gets
    /// (<see cref="LegendTemplateChoice"/>). Left out, a Legend view is assumed — the normal case.
    /// </param>
    /// <param name="drawing">
    /// The legend as it will be drawn (<see cref="ReviewLegendModel.Draw(DocumentationSettings)"/>),
    /// when the caller has it. Left out, the comparison is made against the rows as they stand.
    /// </param>
    /// <remarks>
    /// <paramref name="drawing"/> matters as soon as a line is wide enough to be broken: the adapter
    /// draws the drawing's lines and reads those same lines back, so comparing the read-back against
    /// the unwrapped rows would come out different every time and re-write a legend that already
    /// said the right thing (<see cref="LegendTextMetrics"/>). Every caller that is about to draw
    /// passes it; the ones that only want to know whether a legend is missing need not.
    /// </remarks>
    public static LegendUpdatePlan Build(
        ReviewLegendModel legend,
        string defaultName,
        IEnumerable<string>? rememberedUniqueIds = null,
        IEnumerable<ExistingLegendView>? existing = null,
        Func<string, bool>? isNameTaken = null,
        LegendTemplateChoice? host = null,
        LegendDrawing? drawing = null)
    {
        if (legend is null) throw new ArgumentNullException(nameof(legend));
        if (string.IsNullOrWhiteSpace(defaultName)) throw new ArgumentException("A legend needs a default name to be created with.", nameof(defaultName));

        var wanted = drawing is null ? LegendContent.From(legend) : drawing.Content;
        var manual = new List<ManualAction>();
        var steps = new List<LegendUpdateStep>();

        var found = new Dictionary<string, ExistingLegendView>(StringComparer.Ordinal);
        foreach (var view in (existing ?? Array.Empty<ExistingLegendView>()).Where(view => view is not null))
        {
            // The first reading of a UniqueId wins; a second one is the same view read twice.
            if (!found.ContainsKey(view.UniqueId)) found[view.UniqueId] = view;
        }

        var remembered = (rememberedUniqueIds ?? Array.Empty<string>())
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id!.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToList();

        var mine = remembered.Where(found.ContainsKey).Select(id => found[id]).ToList();
        var forgotten = remembered.Where(id => !found.ContainsKey(id)).ToList();

        var target = mine.FirstOrDefault();
        var hostKind = host?.Host ?? LegendHostKind.Legend;
        var blockedByHost = false;

        if (target is not null)
        {
            steps.Add(new LegendUpdateStep(
                target.Content.SameAs(wanted) ? LegendChange.Unchanged : LegendChange.Update,
                target.Name,
                target.Host,
                target.UniqueId));

            if (host is not null && host.Host == LegendHostKind.Legend && target.Host == LegendHostKind.DraftingView)
            {
                // The fallback is sticky on purpose: re-creating the legend because the project
                // gained a Legend view would throw away the viewport the user has already placed.
                manual.Add(new ManualAction(
                    LegendTemplateChoice.Subject,
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "既有的圖例「{0}」是繪圖視圖（上次執行時專案沒有圖例視圖可供複製），本次沿用它、沒有改成圖例視圖",
                        target.Name),
                    "若要改用圖例視圖，請先刪除這個繪圖視圖，再重新產生圖說"));
            }
        }
        else if (host is not null && !host.CanCreate)
        {
            blockedByHost = true;
        }
        else
        {
            steps.Add(new LegendUpdateStep(
                LegendChange.Create,
                ReviewOutputNaming.MakeUnique(defaultName, isNameTaken ?? (_ => false)),
                hostKind));
        }

        foreach (var spare in mine.Skip(1))
        {
            if (spare.OtherSheetName is not null)
            {
                manual.Add(new ManualAction(
                    LegendTemplateChoice.Subject,
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "這個工作包有多餘的圖例「{0}」，但它已經放在圖紙「{1}」上，刪除視圖會連那張圖紙上的視埠一起刪掉",
                        spare.Name,
                        spare.OtherSheetName),
                    "請先確認那張圖紙是否還需要這個圖例，再自行刪除視圖或把它從圖紙上移除"));
                continue;
            }

            steps.Add(new LegendUpdateStep(LegendChange.Remove, spare.Name, spare.Host, spare.UniqueId));
        }

        return new LegendUpdatePlan(steps, manual, forgotten, blockedByHost);
    }
}
