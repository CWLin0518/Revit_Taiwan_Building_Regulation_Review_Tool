using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using BuildingRegulationReview.Application.WriteBack;
using BuildingRegulationReview.Domain.ReviewPackages;

namespace BuildingRegulationReview.Application.Documentation;

/// <summary>One step of the sheet assembly as it actually went.</summary>
/// <remarks>
/// It speaks <see cref="SheetChange"/>, the same four words <see cref="SheetAssemblyPlan"/> planned
/// in, so a result line can be read against the plan line it came from without translating. What it
/// adds is whether it happened: Revit refuses placements the plan could not know about — a view it
/// will not put on a sheet, a sheet number taken since the plan was built — and a run that reports
/// those as done would be the one thing worse than failing.
/// </remarks>
public sealed class SheetAssemblyResultItem
{
    public SheetAssemblyResultItem(SheetChange change, string description, string? problem = null)
    {
        if (!Enum.IsDefined(typeof(SheetChange), change)) throw new ArgumentOutOfRangeException(nameof(change));
        if (string.IsNullOrWhiteSpace(description)) throw new ArgumentException("A result line says what it is about.", nameof(description));

        Change = change;
        Description = description.Trim();
        Problem = string.IsNullOrWhiteSpace(problem) ? null : problem!.Trim();
    }

    public SheetChange Change { get; }

    /// <summary>What it was about: the sheet, or one viewport.</summary>
    public string Description { get; }

    /// <summary>Why it did not happen; null when it did.</summary>
    public string? Problem { get; }

    public bool Succeeded => Problem is null;

    public string Text
    {
        get
        {
            if (!Succeeded) return "無法" + SheetChangeText.Describe(Change) + Description + "：" + Problem;

            // 「已不變」is not a sentence. The other three read as「已新增…」,「已更新…」,「已刪除…」,
            // and this one is the odd one out because nothing was done to it.
            return Change == SheetChange.Unchanged
                ? Description + "未變更"
                : "已" + SheetChangeText.Describe(Change) + Description;
        }
    }

    /// <summary>
    /// The same step, said by a run whose work was undone: what it was going to do, and that the
    /// model kept none of it (驗證清單 C-33).
    /// </summary>
    /// <remarks>
    /// <para>
    /// A rolled-back run still has to list its steps — they are what the user has to read to see
    /// what was attempted — but 已新增 about a sheet that is not in the model is the report telling
    /// them something they can go and find is false. So the rollback is said first, before the step
    /// it undid.
    /// </para>
    /// <para>
    /// Two lines are the same either way. 不變 was never a change, so there was nothing to undo; and
    /// a step Revit refused did not happen in the first place, which is information the rollback does
    /// not take away.
    /// </para>
    /// </remarks>
    public string UndoneText
    {
        get
        {
            if (!Succeeded || Change == SheetChange.Unchanged) return Text;

            return "已復原：原訂" + SheetChangeText.Describe(Change) + Description;
        }
    }

    public override string ToString() => Text;
}

/// <summary>
/// What assembling the 圖說 sheet did to the model (spec 12.3, spec 12.4). The counterpart of
/// <see cref="ApplyResult"/> for the documentation phase, and deliberately its own type: the counts
/// that matter here are sheets and viewports, not 區劃 elements, and
/// <see cref="ApplyResult.Builder"/> is built from an <see cref="ApplyPlan"/> this phase never has.
/// </summary>
/// <remarks>
/// Nothing here touches a document, so the counting, the log and the rule that a preview reports no
/// changes are testable with no Revit open — which is the only coverage the adapter's own code can
/// get (the Revit side is verified on a real model, 驗證清單 V-38).
/// </remarks>
public sealed class SheetAssemblyResult
{
    private SheetAssemblyResult(
        Guid packageId,
        string? sheetUniqueId,
        bool sheetCreated,
        bool requiresPackageUpdate,
        IEnumerable<SheetAssemblyResultItem> items,
        IEnumerable<string> notes,
        IEnumerable<ManualAction> manualActions,
        string? fatalError,
        bool isRolledBack,
        bool isPreview,
        SheetLayout? measuredLayout = null)
    {
        PackageId = packageId;
        MeasuredLayout = measuredLayout;
        SheetUniqueId = string.IsNullOrWhiteSpace(sheetUniqueId) ? null : sheetUniqueId!.Trim();
        SheetCreated = sheetCreated;
        RequiresPackageUpdate = requiresPackageUpdate;
        Items = new ReadOnlyCollection<SheetAssemblyResultItem>(items.ToList());
        Notes = new ReadOnlyCollection<string>(notes.ToList());
        ManualActions = new ReadOnlyCollection<ManualAction>(manualActions.ToList());
        FatalError = string.IsNullOrWhiteSpace(fatalError) ? null : fatalError!.Trim();
        IsRolledBack = isRolledBack;
        IsPreview = isPreview;
    }

    public Guid PackageId { get; }

    /// <summary>
    /// The sheet the run ended up on, for the package to remember (<see cref="Remember"/>). Null
    /// when nothing was assembled, and on a preview — a sheet rolled back has no id that will still
    /// resolve.
    /// </summary>
    public string? SheetUniqueId { get; }

    /// <summary>True when this run made the sheet rather than updating one that was there.</summary>
    public bool SheetCreated { get; }

    /// <summary>
    /// The arrangement as the viewports came out, measured off the sheet before a <c>dryRun</c> was
    /// rolled back (<see cref="SheetLayout.WithMeasuredRegions"/>). Null when the run never reached
    /// a sheet to measure, or was undone — except the rollback that happened <em>because</em> of
    /// what was measured, which keeps it (<see cref="Builder.BlockedByMeasured"/>,
    /// <see cref="BlockedByMeasuredLayout"/>).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Not null is not the same as measured: a run that reached the sheet and got no viewport size
    /// out of it hands back the arrangement it planned from, untouched
    /// (<see cref="SheetLayout.WithMeasuredRegions"/> given nothing to apply). Whether these are
    /// numbers off the paper or the paper that was reserved is <see cref="SheetLayout.IsMeasured"/>,
    /// and anything judging the sheet by them has to ask it — <see cref="BlockedByMeasuredLayout"/>
    /// does (驗證清單 C-37).
    /// </para>
    /// <para>
    /// Beside <see cref="SheetAssemblyPlan.Layout"/> rather than instead of it, because the two
    /// answer different questions and both have to survive the run. The plan's layout is what the
    /// assembly was carried out from, and whether it blocked the run is a judgement about it; this
    /// one is what is now on the paper, and it is the one worth showing the user — a viewport's size
    /// is the view's extent over its scale, so it is only ever known after the fact
    /// (<see cref="ViewScaleFit"/>, 驗證清單 C-26).
    /// </para>
    /// </remarks>
    public SheetLayout? MeasuredLayout { get; }

    /// <summary>
    /// <see cref="SheetAssemblyPlan.RequiresPackageUpdate"/>, carried through so the caller does not
    /// have to keep the plan beside the result to know whether to save the package.
    /// </summary>
    public bool RequiresPackageUpdate { get; }

    public IReadOnlyList<SheetAssemblyResultItem> Items { get; }

    /// <summary>
    /// What the run has to say beside the steps: the plan's summary, the layout's own warnings, and
    /// what the adapter had to decide for itself (which title block it picked, what it could not
    /// measure).
    /// </summary>
    public IReadOnlyList<string> Notes { get; }

    public IReadOnlyList<ManualAction> ManualActions { get; }

    /// <summary>
    /// Why the run did not deliver the sheet; null when it did. Two different things end up here,
    /// and <see cref="IsRolledBack"/> is what tells them apart: a run that got part way and was
    /// undone, and a run that never started because the layout had to be dealt with first.
    /// </summary>
    public string? FatalError { get; }

    /// <summary>
    /// True when work was undone. False for a run that never touched the model — that one needs no
    /// undoing, and saying「已全部復原」about it would have the user looking for changes that were
    /// never made.
    /// </summary>
    public bool IsRolledBack { get; }

    /// <summary>True when there is no sheet to show for this run, whatever the reason.</summary>
    public bool IsStopped => FatalError is not null;

    /// <summary>
    /// True when the arrangement measured off the viewports Revit built has something that must be
    /// dealt with first — an answer only building the sheet could give (驗證清單 C-32).
    /// </summary>
    /// <remarks>
    /// Beside <see cref="SheetAssemblyPlan.BlockedByLayout"/> rather than folded into it, because
    /// the two are found out at different moments and a caller has to be able to tell them apart:
    /// that one is a judgement about paper nobody has used yet and stops the run before it starts,
    /// this one is about a sheet that was built, measured and then refused. A plan can pass and this
    /// still be true — a viewport's size is the view's extent over its scale, so a slot is a
    /// reservation and what lands in it is whatever size it comes out (<see cref="ViewScaleFit"/>).
    /// </remarks>
    public bool BlockedByMeasuredLayout => MeasuredLayout is not null && MeasuredLayout.IsMeasured && !MeasuredLayout.CanBePlaced;

    /// <summary>
    /// True when the model was deliberately left untouched — a <c>dryRun</c>. The steps below are
    /// what would have happened; nothing in the project changed (MCP 原則: dryRun 不得留痕跡).
    /// </summary>
    public bool IsPreview { get; }

    public int CountOf(SheetChange change) => Items.Count(item => item.Change == change && item.Succeeded);

    public int FailedCount => Items.Count(item => !item.Succeeded);

    /// <summary>The lines the user has to act on.</summary>
    public IReadOnlyList<SheetAssemblyResultItem> Problems =>
        new ReadOnlyCollection<SheetAssemblyResultItem>(Items.Where(item => !item.Succeeded).ToList());

    /// <summary>
    /// The steps as this run's own outcome allows them to be read: undone when the model kept none
    /// of them (驗證清單 C-33).
    /// </summary>
    /// <remarks>
    /// Here rather than at each place that shows the steps, because every one of them — the report's
    /// 逐項結果, <see cref="Log"/>, the panel — would otherwise have to remember the rule, and the
    /// one that forgot would be the one that lied. <see cref="IsRolledBack"/> is the whole condition:
    /// a preview says what it is in the headline and in 模型變更, and its steps are what it would
    /// have done, which is the question a preview was asked; a rollback was asked to do the thing.
    /// </remarks>
    public IReadOnlyList<string> StepTexts => new ReadOnlyCollection<string>(
        Items.Select(item => IsRolledBack ? item.UndoneText : item.Text).ToList());

    /// <summary>True when the sheet is now what the plan asked for.</summary>
    public bool IsComplete => !IsStopped && !IsPreview && FailedCount == 0;

    /// <summary>
    /// The package remembering the sheet this run assembled (spec 12.4「每個有效工作包可產生或更新一張 Sheet」). The
    /// same package back when there is nothing to remember: a preview, a rolled-back run, or a run
    /// that never got as far as a sheet. The caller saves the result; this class does not know about
    /// a repository.
    /// </summary>
    public ReviewPackage Remember(ReviewPackage package)
    {
        if (package is null) throw new ArgumentNullException(nameof(package));

        return SheetUniqueId is null || IsStopped || IsPreview
            ? package
            : package.WithSheet(SheetUniqueId);
    }

    /// <summary>
    /// The same assembly, said by a run whose work was undone after this result was built: the sheet
    /// it names is no longer in the model, so the result may not go on naming it (驗證清單 C-33).
    /// </summary>
    /// <remarks>
    /// <para>
    /// <see cref="Builder.Complete"/> is handed back as soon as the viewports are placed, while the
    /// transaction group above the assembly is still open. A commit that group cannot make, or an
    /// exception raised after it, undoes the sheet — and leaves a result still reporting its
    /// <see cref="SheetUniqueId"/>, <see cref="SheetCreated"/> and 已新增 steps for a sheet the user
    /// will not find. The other four outcomes already know they kept nothing
    /// (<see cref="Builder.Preview"/>, <see cref="Builder.RolledBack"/>,
    /// <see cref="Builder.BlockedByMeasured"/>, <see cref="Builder.Stopped"/>), which is why
    /// <see cref="SheetUniqueId"/> being null is the whole test for having nothing to take away: a
    /// preview was asked what <em>would</em> happen and keeps its steps as planned, and this must
    /// not rewrite them (驗證清單 C-36).
    /// </para>
    /// <para>
    /// <see cref="MeasuredLayout"/> is kept, unlike <see cref="Builder.RolledBack"/>: it is sizes
    /// rather than an id a reader can go looking for, the caller has already read its own layout off
    /// it by this point, and dropping it would turn <see cref="BlockedByMeasuredLayout"/> false on a
    /// run that was undone for an unrelated reason.
    /// </para>
    /// </remarks>
    /// <param name="reason">
    /// Why the work was undone, for <see cref="FatalError"/>. Ignored when this result already
    /// carries one — the earlier reason is the more specific of the two.
    /// </param>
    public SheetAssemblyResult AsRolledBack(string? reason)
    {
        if (SheetUniqueId is null) return this;

        return new SheetAssemblyResult(
            PackageId,
            null,
            false,
            false,
            Items,
            Notes,
            ManualActions,
            FatalError ?? (string.IsNullOrWhiteSpace(reason) ? "原因不明" : reason!.Trim()),
            true,
            false,
            MeasuredLayout);
    }

    public string Summary
    {
        get
        {
            if (IsRolledBack) return "圖說圖紙組裝失敗，已全部復原，模型沒有任何變更：" + FatalError;
            if (IsStopped) return "沒有建立也沒有更新圖說圖紙：" + FatalError;

            var parts = new List<string>();
            if (Items.Count == 0) parts.Add("沒有對圖紙做任何變更");
            else
            {
                Append(parts, "建立圖紙與視埠 {0} 項", CountOf(SheetChange.Create));
                Append(parts, "更新 {0} 項", CountOf(SheetChange.Update));
                Append(parts, "刪除多餘的視埠 {0} 項", CountOf(SheetChange.Remove));
                Append(parts, "未變更 {0} 項", CountOf(SheetChange.Unchanged));
                Append(parts, "失敗 {0} 項", FailedCount);
                if (parts.Count == 0) parts.Add("沒有對圖紙做任何變更");
            }

            Append(parts, "需人工處理 {0} 項", ManualActions.Count);

            var head = IsPreview ? "試算結果（模型未變更）：" : string.Empty;
            return head + string.Join("、", parts) + "。";
        }
    }

    /// <summary>The whole log as text, ready to be shown or written to a file.</summary>
    public IReadOnlyList<string> Log
    {
        get
        {
            var lines = new List<string> { Summary };
            lines.AddRange(Notes);
            lines.AddRange(ManualActions.Select(action => action.Text));
            lines.AddRange(StepTexts);
            return new ReadOnlyCollection<string>(lines);
        }
    }

    public override string ToString() => Summary;

    private static void Append(List<string> parts, string format, int count)
    {
        if (count > 0) parts.Add(string.Format(CultureInfo.InvariantCulture, format, count));
    }

    /// <summary>The run that never started, because there was nothing to assemble.</summary>
    public static SheetAssemblyResult Nothing(Guid packageId) => new SheetAssemblyResult(
        packageId,
        null,
        false,
        false,
        Array.Empty<SheetAssemblyResultItem>(),
        Array.Empty<string>(),
        Array.Empty<ManualAction>(),
        null,
        false,
        false);

    /// <summary>
    /// Collects what a run does. The adapter owns one of these and hands back <see cref="Complete"/>,
    /// <see cref="Preview"/> or <see cref="RolledBack"/>.
    /// </summary>
    /// <remarks>
    /// It is seeded from the plan, so the plan's own 需人工處理 items and the layout's warnings are in
    /// the result whether or not the adapter hit anything else — ARCHITECTURE §6.2.4 requires the
    /// plan's <see cref="SheetAssemblyPlan.ManualActions"/> and the layout's issues to be shown
    /// together, and seeding them here is what stops a caller showing one list and not the other.
    /// The title block's own warnings are not seeded: they belong to
    /// <see cref="SheetTitleBlockChoice"/>, which the adapter passes in separately, and the adapter
    /// is what knows whether a title block was involved at all.
    /// </remarks>
    public sealed class Builder
    {
        private readonly List<SheetAssemblyResultItem> _items = new List<SheetAssemblyResultItem>();
        private readonly List<string> _seededNotes = new List<string>();
        private readonly List<ManualAction> _seededManual = new List<ManualAction>();
        private readonly DocumentationNotes _said = new DocumentationNotes();
        private readonly Guid _packageId;
        private readonly bool _requiresPackageUpdate;

        private string? _sheetUniqueId;
        private bool _sheetCreated;
        private SheetLayout? _measuredLayout;

        /// <param name="carried">
        /// What was already said before the plan existed — the paper that could not be measured, the
        /// viewports kept without knowing who placed them (<see cref="DocumentationNotes"/>). Those
        /// stages run before a plan can be built, so there is no other way for them to reach the
        /// result; left out, nothing is lost but nothing is carried either.
        /// </param>
        public Builder(Guid packageId, SheetAssemblyPlan plan, DocumentationNotes? carried = null)
        {
            if (packageId == Guid.Empty) throw new ArgumentException("Package ID cannot be empty.", nameof(packageId));
            if (plan is null) throw new ArgumentNullException(nameof(plan));

            _packageId = packageId;
            _requiresPackageUpdate = plan.RequiresPackageUpdate;
            _seededNotes.Add(plan.Summary);
            _seededNotes.AddRange(plan.Layout.Issues.Select(issue => issue.Text));
            _seededManual.AddRange(plan.ManualActions);
            _said.Carry(carried);
        }

        /// <summary>
        /// Where the run goes on saying things. Handed to the helpers that also run before a plan
        /// exists (<c>RevitTitleBlockCatalog</c>), so one stage does not need a different way of
        /// speaking from the next.
        /// </summary>
        public DocumentationNotes Said => _said;

        public int FailureCount => _items.Count(item => !item.Succeeded);

        public void Note(string? line) => _said.Note(line);

        public void Manual(ManualAction? action) => _said.Manual(action);

        public void Manual(string subject, string reason, string suggestion) =>
            Manual(new ManualAction(subject, reason, suggestion));

        /// <summary>The plan's own lines first, then everything said while the run went on.</summary>
        private IEnumerable<string> AllNotes => _seededNotes.Concat(_said.Notes);

        private IEnumerable<ManualAction> AllManual => _seededManual.Concat(_said.ManualActions);

        /// <summary>Records a step that happened.</summary>
        public void Did(SheetChange change, string description) =>
            _items.Add(new SheetAssemblyResultItem(change, description));

        /// <summary>Records a step Revit refused, with what it said.</summary>
        public void Failed(SheetChange change, string description, string problem) =>
            _items.Add(new SheetAssemblyResultItem(change, description, problem));

        /// <summary>
        /// Records which sheet the run is on. Called as soon as the sheet is in hand, created or
        /// found, because every viewport step after it is about that sheet.
        /// </summary>
        public void Sheet(string uniqueId, bool created)
        {
            if (string.IsNullOrWhiteSpace(uniqueId)) throw new ArgumentException("A sheet is identified by its UniqueId.", nameof(uniqueId));

            _sheetUniqueId = uniqueId.Trim();
            _sheetCreated = created;
        }

        /// <summary>
        /// Records the arrangement as it came out, measured off the viewports on the sheet. Called
        /// once the viewports are placed and before a <c>dryRun</c> rolls them back — which is the
        /// only moment the sizes exist to be read.
        /// </summary>
        /// <remarks>
        /// The measured layout's own issues are deliberately <em>not</em> seeded into
        /// <see cref="Notes"/>: the constructor already seeded the plan's, and adding these would
        /// print every overlap twice in two sets of numbers. They are read off
        /// <see cref="MeasuredLayout"/>, which is where the caller shows them.
        /// </remarks>
        public void Measured(SheetLayout? layout) => _measuredLayout = layout;

        public SheetAssemblyResult Complete() => new SheetAssemblyResult(
            _packageId, _sheetUniqueId, _sheetCreated, _requiresPackageUpdate,
            _items, AllNotes, AllManual, null, false, false, _measuredLayout);

        /// <summary>
        /// A <c>dryRun</c>: the steps are what would have happened and the model was left as it was.
        /// No sheet id travels out of a preview — the sheet it would name was rolled back — and
        /// <see cref="SheetCreated"/> is false for the same reason: a preview made no sheet. That a
        /// sheet <em>would</em> be created is in the 新增 step itself, which is where the user reads
        /// what a preview would do.
        /// </summary>
        public SheetAssemblyResult Preview() => new SheetAssemblyResult(
            _packageId, null, false, _requiresPackageUpdate,
            _items, AllNotes, AllManual, null, false, true, _measuredLayout);

        /// <summary>What was done has been undone, so the model holds nothing of this run.</summary>
        public SheetAssemblyResult RolledBack(string reason) => new SheetAssemblyResult(
            _packageId, null, false, false,
            _items, AllNotes, AllManual, Reason(reason), true, false);

        /// <summary>
        /// The sheet was built, measured, and what came out cannot stand: the measured arrangement
        /// has something that must be dealt with first (驗證清單 C-32). Undone like any other
        /// failure, and the one rollback that keeps its measurement — the numbers the user has to
        /// act on are the measured ones, and the reason given points at them
        /// (<see cref="BlockedByMeasuredLayout"/>).
        /// </summary>
        public SheetAssemblyResult BlockedByMeasured(string reason) => new SheetAssemblyResult(
            _packageId, null, false, false,
            _items, AllNotes, AllManual, Reason(reason), true, false, _measuredLayout);

        /// <summary>
        /// The run never started — the layout has something that must be dealt with first
        /// (<see cref="SheetAssemblyPlan.BlockedByLayout"/>), or the sheet the package points at has
        /// gone. Nothing was touched, so nothing was undone; the reasons are already in
        /// <see cref="Notes"/>, where each carries its 處理建議.
        /// </summary>
        /// <param name="isPreview">
        /// Whether the caller had only asked what would happen. A stop is a stop either way, but a
        /// preview that comes back with <see cref="IsPreview"/> false reads like a real run that
        /// failed, which is the one thing it is not (驗證清單 C-36).
        /// </param>
        public SheetAssemblyResult Stopped(string reason, bool isPreview = false) => new SheetAssemblyResult(
            _packageId, null, false, false,
            _items, AllNotes, AllManual, Reason(reason), false, isPreview);

        private static string Reason(string reason) =>
            string.IsNullOrWhiteSpace(reason) ? "原因不明" : reason.Trim();
    }
}
