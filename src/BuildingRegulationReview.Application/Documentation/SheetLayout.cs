using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;

namespace BuildingRegulationReview.Application.Documentation;

/// <summary>Whether an update keeps where the user put things.</summary>
public enum SheetLayoutMode
{
    /// <summary>
    /// The default: a viewport the user moved stays where they moved it
    /// (spec 12.3「更新時應保留位置」).
    /// </summary>
    KeepManualPositions,

    /// <summary>「重新排版」: the template decides everything again (spec 12.3).</summary>
    Relayout
}

/// <summary>
/// Where every viewport of one sheet goes, and everything wrong with that (spec 12.3「建立前顯示
/// 視埠位置預覽與碰撞檢查」, spec 12.4).
/// </summary>
/// <remarks>
/// <para>
/// A layout is a pure function of the template, the content's own minimum sizes and the positions
/// the user has moved things to. Nothing here opens a document, so both halves of the P4-T01 exit
/// criterion — the settings schema and the collision rule — are assertable with no Revit running,
/// and the preview window, the sheet builder and the MCP tool all read the same answer.
/// </para>
/// <para>
/// The automatic layout never puts a viewport off the paper or on top of another one: it shrinks a
/// column's slots to share the paper and reports <see cref="SheetLayoutIssueKind.DoesNotFit"/>
/// instead of overflowing. So an overlap or an out-of-bounds slot always came from a position
/// somebody moved — which is exactly when the user needs to be told.
/// </para>
/// </remarks>
public sealed class SheetLayout
{
    private readonly IReadOnlyDictionary<string, ViewportSlot> _byKey;

    /// <summary>
    /// What only the adapter could find out, kept apart from what <see cref="Inspect"/> derives.
    /// The two are added together once, in the constructor: folding them into one list would make
    /// every rebuild of this layout re-add the derived issues on top of the previous rebuild's.
    /// </summary>
    private readonly IReadOnlyList<SheetLayoutIssue> _reported;

    /// <summary><see cref="Regions"/>, once it has been asked for.</summary>
    private IReadOnlyDictionary<string, SheetRegion>? _regions;

    private SheetLayout(
        SheetLayoutTemplate template,
        IEnumerable<ViewportSlot> slots,
        IEnumerable<SheetLayoutIssue>? reported = null,
        bool isMeasured = false)
    {
        Template = template;
        IsMeasured = isMeasured;
        Slots = new ReadOnlyCollection<ViewportSlot>(slots.ToList());
        _byKey = new ReadOnlyDictionary<string, ViewportSlot>(
            Slots.ToDictionary(slot => slot.Key, StringComparer.Ordinal));
        _reported = new ReadOnlyCollection<SheetLayoutIssue>((reported ?? Array.Empty<SheetLayoutIssue>()).ToList());
        Issues = new ReadOnlyCollection<SheetLayoutIssue>(
            Inspect(template, Slots).Concat(_reported).OrderBy(issue => issue.IsBlocking ? 0 : 1).ToList());
    }

    public SheetLayoutTemplate Template { get; }

    /// <summary>
    /// True when the regions are the ones measured off the viewports Revit actually built, rather
    /// than the paper the arrangement reserved for them (<see cref="WithMeasuredRegions"/>).
    /// </summary>
    /// <remarks>
    /// Worth telling apart because the two differ for a reason nobody can see on the arrangement: a
    /// viewport's size is the view's extent divided by the view's scale, so a slot is a reservation
    /// and the viewport that lands in it is whatever size it is (<see cref="ViewScaleFit"/>). Only a
    /// measured layout's <see cref="Issues"/> are about the sheet in the model; an unmeasured one's
    /// are about the plan, which is all there is to go on before anything is built.
    /// </remarks>
    public bool IsMeasured { get; }

    /// <summary>The viewports in the order they were asked for, which is the order the preview lists.</summary>
    public IReadOnlyList<ViewportSlot> Slots { get; }

    /// <summary>Everything wrong, blocking first.</summary>
    public IReadOnlyList<SheetLayoutIssue> Issues { get; }

    public IEnumerable<SheetLayoutIssue> BlockingIssues => Issues.Where(issue => issue.IsBlocking);
    public IEnumerable<SheetLayoutIssue> Warnings => Issues.Where(issue => !issue.IsBlocking);

    /// <summary>
    /// Whether the sheet may be built. A warning does not stop it; spec 12.4 only insists the user
    /// be given something they can act on.
    /// </summary>
    public bool CanBePlaced => !Issues.Any(issue => issue.IsBlocking);

    /// <summary>
    /// What only the adapter could find out, kept so a layout can be arranged again without losing
    /// it: a view Revit will not place does not become placeable because the user dragged a box.
    /// </summary>
    public IReadOnlyList<SheetLayoutIssue> ReportedIssues => _reported;

    /// <summary>
    /// Where every slot ended up, keyed by slot — the shape <see cref="Arrange"/> takes its manual
    /// positions in, so a layout the user has arranged can be handed back to it and come out
    /// unchanged. This is what the preview window returns and what the run is then built from.
    /// </summary>
    /// <remarks>
    /// Built once and kept: a layout never changes after it is constructed (an arrangement is a new
    /// <see cref="SheetLayout"/>), and the preview window reads this on every mouse move while a box
    /// is being dragged.
    /// </remarks>
    public IReadOnlyDictionary<string, SheetRegion> Regions => _regions ??=
        new ReadOnlyDictionary<string, SheetRegion>(
            Slots.ToDictionary(slot => slot.Key, slot => slot.Region, StringComparer.Ordinal));

    public ViewportSlot? Slot(string? key) =>
        key is not null && _byKey.TryGetValue(key.Trim(), out var slot) ? slot : null;

    public IEnumerable<SheetLayoutIssue> IssuesOf(SheetLayoutIssueKind kind) => Issues.Where(issue => issue.Kind == kind);

    /// <summary>True when any viewport sits where the user put it rather than where the template would.</summary>
    public bool HasManualPositions => Slots.Any(slot => slot.Placement == SheetSlotPlacement.Manual);

    /// <summary>What the preview's status line says.</summary>
    public string Summary
    {
        get
        {
            var blocking = Issues.Count(issue => issue.IsBlocking);
            var warnings = Issues.Count - blocking;
            if (Slots.Count == 0) return "這張圖紙沒有要放上去的視圖。";

            var head = string.Format(CultureInfo.InvariantCulture, "圖紙上 {0} 個視埠", Slots.Count);
            if (blocking == 0 && warnings == 0) return head + "，沒有重疊或超出邊界的問題。";
            if (blocking == 0) return string.Format(CultureInfo.InvariantCulture, "{0}，{1} 項提醒。", head, warnings);
            return string.Format(CultureInfo.InvariantCulture, "{0}，{1} 項必須處理、{2} 項提醒。", head, blocking, warnings);
        }
    }

    /// <summary>
    /// The same sheet with one viewport moved, re-checked. This is what dragging a box in the
    /// preview produces, so the preview cannot disagree with the sheet builder about what collides.
    /// </summary>
    public SheetLayout WithSlotMovedTo(string key, double centerXMm, double centerYMm)
    {
        var target = Slot(key) ?? throw new ArgumentException($"這張圖紙沒有「{key}」這個視埠。", nameof(key));

        return new SheetLayout(
            Template,
            Slots.Select(slot => ReferenceEquals(slot, target) ? slot.MovedTo(centerXMm, centerYMm) : slot),
            _reported,
            IsMeasured);
    }

    /// <summary>
    /// The same arrangement with every region replaced by the one measured off the viewport Revit
    /// built, re-checked — so the overlap and 超出邊界 answers are about the sheet in the model
    /// rather than about the paper that was reserved (spec 12.4, 驗證清單 C-26).
    /// </summary>
    /// <remarks>
    /// <para>
    /// This is the half of the fix that <see cref="ViewScaleFit"/> cannot do on its own. Fitting the
    /// scale makes a drawing small enough to fit; it does not make the layout's report true, because
    /// a view's printed extent includes annotation that does not scale with the model, and because
    /// the 圖例 is not rescaled at all. Measuring is what stops the report being a statement about a
    /// sheet nobody built.
    /// </para>
    /// <para>
    /// A slot the dictionary does not mention keeps the region it was given: the viewport was not
    /// built — Revit refused the view, or the step failed — and the reserved paper is the only thing
    /// there is to say about it. Which is why a measured layout is not automatically a clean one:
    /// the issues are recomputed from whatever mixture of the two is true.
    /// </para>
    /// </remarks>
    public SheetLayout WithMeasuredRegions(IReadOnlyDictionary<string, SheetRegion>? measured)
    {
        if (measured is null || measured.Count == 0) return this;

        return new SheetLayout(
            Template,
            Slots.Select(slot => measured.TryGetValue(slot.Key, out var region) && !region.Equals(slot.Region)
                ? new ViewportSlot(slot.Request, region, slot.Placement)
                : slot),
            _reported,
            isMeasured: true);
    }

    /// <summary>
    /// The same sheet arranged again with every automatically placed slot asking for the room its
    /// viewport actually came out needing — the other half of「量回尺寸回饋排版」(驗證清單 C-26,
    /// C-29): measuring a sheet is what makes the report true, and this is what lets the
    /// arrangement act on it instead of only reporting it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Only meaningful on a measured layout, and only for the slots the template placed: a position
    /// the user moved is theirs, and is carried over as a manual position so a second pass cannot
    /// undo a move (spec 12.3「更新時應保留位置」).
    /// </para>
    /// <para>
    /// And only for the slots whose content is not rescaled (<see cref="SheetSlotKinds.IsRescaled"/>).
    /// A plan that came out wider than its slot is a scale that was not coarse enough, and feeding
    /// that width back as a minimum would make the plan demand the paper it overflowed onto — the
    /// slot would be reported as too small for a drawing that the next pass is about to shrink.
    /// </para>
    /// <para>
    /// One pass, by contract — the caller arranges, rebuilds, measures, and does not loop. A slot's
    /// region is a reservation and the viewport inside it is centred, so chasing a fixed point would
    /// oscillate; what one pass does settle is the thing that cannot be settled any other way,
    /// namely a column too narrow for content that is never rescaled.
    /// </para>
    /// </remarks>
    public SheetLayout RearrangedToFitMeasured()
    {
        if (!IsMeasured) return this;

        var requests = new List<SheetSlotRequest>(Slots.Count);
        var raised = false;

        foreach (var slot in Slots)
        {
            var request = CanAskForMoreRoom(slot)
                ? slot.Request.AtLeast(slot.Region.WidthMm, slot.Region.HeightMm)
                : slot.Request;

            if (!ReferenceEquals(request, slot.Request)) raised = true;
            requests.Add(request);
        }

        // Nothing came out needing more room than it asked for, so arranging again could only
        // produce the arrangement the caller already has — and saying so is what lets the caller
        // tell「量過了，排版不必改」apart from「排版改了」without comparing two sets of regions, whose
        // reservations and measurements are never equal anyway (SheetSlotRequest.AtLeast).
        if (!raised) return this;

        var manual = Slots
            .Where(slot => slot.Placement == SheetSlotPlacement.Manual)
            .ToDictionary(slot => slot.Key, slot => slot.Region, StringComparer.Ordinal);

        return Arrange(Template, requests, manual).WithReportedIssues(_reported);
    }

    /// <summary>
    /// Whether measuring this sheet could change its arrangement at all — true when some slot is
    /// placed by the template and holds content that is never rescaled, which is the only kind
    /// <see cref="RearrangedToFitMeasured"/> ever raises a minimum for (驗證清單 C-29).
    /// </summary>
    /// <remarks>
    /// Answerable before anything is built, which is the point: measuring means building the sheet
    /// and rolling it back, and a sheet whose every slot the user positioned has nothing to gain
    /// from it. Placement and kind survive <see cref="WithMeasuredRegions"/> untouched, so the
    /// answer is the same before and after measuring.
    /// </remarks>
    public bool CouldRearrangeToFitMeasured => Slots.Any(CanAskForMoreRoom);

    /// <summary>
    /// Whether a slot's measured size may be fed back as its minimum: the template placed it, and
    /// its content is printed at the size it is rather than scaled to fit
    /// (<see cref="RearrangedToFitMeasured"/>).
    /// </summary>
    private static bool CanAskForMoreRoom(ViewportSlot slot) =>
        slot.Placement == SheetSlotPlacement.Automatic && !SheetSlotKinds.IsRescaled(slot.Kind);

    /// <summary>
    /// Whether the slots whose content is scaled to fit (<see cref="SheetSlotKinds.IsRescaled"/>)
    /// were given different paper here than in <paramref name="other"/> — in other words, whether
    /// rearranging actually cost the 檢討平面圖 any room, and so whether its scale is about to be
    /// worked out again (驗證清單 C-35).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Asked because <see cref="RearrangedToFitMeasured"/> handing back a different layout does not
    /// mean the plan lost anything: the side column widens only as far as still leaves the plan one
    /// legible slot, so a column already at that ceiling takes nothing from the plan even though a
    /// minimum was raised. A run that announced a narrower plan and a recalculated scale in that
    /// case would have the user hunting for a change that never happened.
    /// </para>
    /// <para>
    /// Both sides must be arrangements — what <see cref="Arrange"/> reserved — and never a
    /// measurement: a slot's reservation and the size measured inside it are never equal, which is
    /// why <see cref="RearrangedToFitMeasured"/> answers「要不要重排」by reference instead
    /// (ARCHITECTURE §6.2.17). Comparing two reservations is a different question and a fair one.
    /// </para>
    /// </remarks>
    public bool GivesRescaledContentDifferentRoomThan(SheetLayout? other)
    {
        if (other is null) return true;

        var mine = RescaledRegions(this);
        var theirs = RescaledRegions(other);

        if (mine.Count != theirs.Count) return true;

        foreach (var pair in mine)
            if (!theirs.TryGetValue(pair.Key, out var region) || !region.Equals(pair.Value)) return true;

        return false;
    }

    private static Dictionary<string, SheetRegion> RescaledRegions(SheetLayout layout) => layout.Slots
        .Where(slot => SheetSlotKinds.IsRescaled(slot.Kind))
        .ToDictionary(slot => slot.Key, slot => slot.Region, StringComparer.Ordinal);

    /// <summary>
    /// The same sheet with every slot put back where the template would have it — 「重新排版」 as the
    /// preview window offers it (spec 12.3), without going back to Revit for a second reading.
    /// </summary>
    /// <remarks>
    /// What the adapter reported is kept: dragging a box, or giving up on the dragging, does not
    /// make a view placeable or take it off the sheet it is already on. What is dropped is every
    /// manual position, which is what「重新排版」means.
    /// </remarks>
    public SheetLayout Rearranged() => Arrange(
        Template,
        Slots.Select(slot => slot.Request),
        null,
        SheetLayoutMode.Relayout).WithReportedIssues(_reported);

    /// <summary>
    /// The same layout carrying what only the adapter could find out: a view Revit will not place,
    /// or one that is already on another sheet (spec 12.4).
    /// </summary>
    public SheetLayout WithReportedIssues(IEnumerable<SheetLayoutIssue>? issues)
    {
        var list = (issues ?? Array.Empty<SheetLayoutIssue>()).Where(issue => issue is not null).ToList();
        return list.Count == 0 ? this : new SheetLayout(Template, Slots, _reported.Concat(list), IsMeasured);
    }

    /// <summary>
    /// Works out where everything goes. The plan takes its column, everything else stacks down the
    /// other one in the order it was asked for, and a viewport the user has moved keeps its place
    /// unless <paramref name="mode"/> says to lay the sheet out again.
    /// </summary>
    /// <param name="manualRegions">
    /// Where the user has moved a slot to, keyed by <see cref="SheetSlotRequest.Key"/> — read back
    /// from the sheet, so an update does not undo a move (spec 12.3). A key the requests do not
    /// mention is ignored: the slot is no longer on this sheet.
    /// </param>
    public static SheetLayout Arrange(
        SheetLayoutTemplate template,
        IEnumerable<SheetSlotRequest> requests,
        IReadOnlyDictionary<string, SheetRegion>? manualRegions = null,
        SheetLayoutMode mode = SheetLayoutMode.KeepManualPositions)
    {
        if (template is null) throw new ArgumentNullException(nameof(template));
        if (requests is null) throw new ArgumentNullException(nameof(requests));
        if (!Enum.IsDefined(typeof(SheetLayoutMode), mode)) throw new ArgumentOutOfRangeException(nameof(mode));

        var ordered = requests.Where(request => request is not null).Select(template.Resolve).ToList();
        if (ordered.Select(request => request.Key).Distinct(StringComparer.Ordinal).Count() != ordered.Count)
            throw new ArgumentException("Two viewports cannot share a slot key.", nameof(requests));

        var manual = new Dictionary<string, SheetRegion>(StringComparer.Ordinal);
        if (mode == SheetLayoutMode.KeepManualPositions && manualRegions is not null)
            foreach (var request in ordered)
                if (manualRegions.TryGetValue(request.Key, out var region) && !region.IsEmpty)
                    manual[request.Key] = region;

        var automatic = ordered.Where(request => !manual.ContainsKey(request.Key)).ToList();
        var content = template.ContentRegion;

        var placed = new Dictionary<string, ViewportSlot>(StringComparer.Ordinal);
        foreach (var pair in manual)
        {
            var request = ordered.First(candidate => string.Equals(candidate.Key, pair.Key, StringComparison.Ordinal));
            placed[pair.Key] = new ViewportSlot(request, pair.Value, SheetSlotPlacement.Manual);
        }

        var plans = automatic.Where(request => request.Kind == SheetSlotKind.ReviewPlan).ToList();
        var others = automatic.Where(request => request.Kind != SheetSlotKind.ReviewPlan).ToList();

        // The split is made from everything on the sheet, not just what is being laid out now: a
        // legend the user nudged is still a legend occupying the side column, and the plan must not
        // grow over it (spec 12.3「更新時應保留位置」). A viewport dragged into the other column is a
        // different matter — that overlap is the user's own and is reported, not designed around.
        var (planColumn, sideColumn) = Columns(
            template,
            content,
            ordered.Any(request => request.Kind == SheetSlotKind.ReviewPlan),
            ordered.Where(request => request.Kind != SheetSlotKind.ReviewPlan).ToList());

        foreach (var slot in Stack(planColumn, plans, template.GapMm)) placed[slot.Key] = slot;
        foreach (var slot in Stack(sideColumn, others, template.GapMm)) placed[slot.Key] = slot;

        return new SheetLayout(template, ordered.Select(request => placed[request.Key]));
    }

    /// <summary>
    /// Splits the content into the plan column and the column everything else stacks down. Whichever
    /// of the two has nothing on the sheet at all is not kept back: a sheet with no legend gives the
    /// whole content region to the plan. A legend that is on the sheet but manually placed does keep
    /// its column back, even though it is not the one being stacked into it.
    /// </summary>
    private static (SheetRegion Plan, SheetRegion Side) Columns(
        SheetLayoutTemplate template,
        SheetRegion content,
        bool hasPlan,
        IReadOnlyList<SheetSlotRequest> others)
    {
        if (content.IsEmpty) return (content, content);
        if (others.Count == 0) return (content, SheetRegion.Empty);
        if (!hasPlan) return (SheetRegion.Empty, content);

        var gap = Math.Min(template.GapMm, content.WidthMm);
        var available = content.WidthMm - gap;

        // The side column starts at the template's own answer, so the legend can be sized against
        // the column it will be given before anything is laid out
        // (SheetLayoutTemplate.SideColumnWidthMm). It then widens to whatever the widest thing
        // stacking down it actually needs: a legend is drawn at 1:1 and is never rescaled, so a
        // column narrower than the legend puts the legend across the plan for ever, and no amount
        // of「重新排版」can move it out of the way (驗證清單 C-29). Widening costs the plan paper,
        // which the plan's own scale absorbs; the alternative costs the sheet.
        var widest = others.Max(request => request.MinWidthMm);

        // Never so wide that the plan is left less than one legible slot. A legend that still does
        // not fit is reported (SheetLayoutIssueKind.DoesNotFit), not grown over the plan.
        var ceiling = Math.Max(template.SideColumnWidthMm, available - template.MinSlotWidthMm);
        var sideWidth = Math.Min(Math.Max(template.SideColumnWidthMm, widest), ceiling);
        var planWidth = available - sideWidth;

        return (
            new SheetRegion(content.LeftMm, content.BottomMm, planWidth, content.HeightMm),
            new SheetRegion(content.LeftMm + planWidth + gap, content.BottomMm, sideWidth, content.HeightMm));
    }

    /// <summary>
    /// Fills one column from the top down. Each slot gets the height its content asked for plus a
    /// share of whatever is left over; when the column cannot even give every slot its minimum, the
    /// slots share the column in proportion to what they asked for and the layout reports
    /// <see cref="SheetLayoutIssueKind.DoesNotFit"/> for the ones that came out too small.
    /// </summary>
    /// <remarks>
    /// Shrinking rather than overflowing is what keeps the automatic layout honest: everything stays
    /// inside the content region, so an overlap or an off-paper viewport can only have come from a
    /// manual position, and the one real problem — not enough paper — is reported once per slot
    /// instead of three times in three different words.
    /// </remarks>
    private static IEnumerable<ViewportSlot> Stack(SheetRegion column, IReadOnlyList<SheetSlotRequest> requests, double gapMm)
    {
        if (requests.Count == 0) yield break;

        if (column.IsEmpty)
        {
            foreach (var request in requests)
                yield return new ViewportSlot(request, new SheetRegion(column.LeftMm, column.BottomMm, 0, 0));
            yield break;
        }

        // A column too short for the gaps themselves gets no gaps: a readable stack is already out
        // of the question, and spilling off the bottom of the paper would hide the real problem.
        var totalGap = gapMm * (requests.Count - 1);
        var gap = totalGap < column.HeightMm ? gapMm : 0;
        var available = column.HeightMm - (gap * (requests.Count - 1));

        // Every weight is positive — SheetLayoutTemplate.Resolve has already floored the minimums,
        // and the tolerance floor here means even a caller that skipped that cannot turn a share
        // into a division by zero or hand a slot a strip of nothing.
        var minimums = requests
            .Select(request => Math.Max(SheetRegion.TouchToleranceMm, request.MinHeightMm))
            .ToList();
        var minimumSum = minimums.Sum();
        var slack = Math.Max(0, available - minimumSum);
        var heights = new double[requests.Count];

        for (var i = 0; i < requests.Count; i++)
            heights[i] = minimumSum <= available
                ? minimums[i] + (slack * (minimums[i] / minimumSum))
                : available * (minimums[i] / minimumSum);

        var top = column.TopMm;
        for (var i = 0; i < requests.Count; i++)
        {
            // The last slot is closed off on the column's own edge so rounding cannot leave a sliver
            // of paper unused — or, worse, push the stack a hair past the bottom.
            var bottom = i == requests.Count - 1 ? column.BottomMm : top - heights[i];
            yield return new ViewportSlot(
                requests[i],
                new SheetRegion(column.LeftMm, bottom, column.WidthMm, Math.Max(0, top - bottom)));
            top = bottom - gap;
        }
    }

    /// <summary>
    /// Everything wrong with a set of placed slots, whoever placed them, in a fixed order so the
    /// same layout always reports the same list. The constructor is what sorts blocking first,
    /// across these and the adapter's reported issues together.
    /// </summary>
    private static IEnumerable<SheetLayoutIssue> Inspect(SheetLayoutTemplate template, IReadOnlyList<ViewportSlot> slots)
    {
        var issues = new List<SheetLayoutIssue>();
        var optional = slots.Where(slot => slot.IsOptional).ToList();

        // A sheet with nowhere to lay anything out is one problem, not one per viewport: it is
        // reported on its own, and the slots it left with no region are not then also reported as
        // too small. Every other slot that came out below its minimum is.
        var noContentRegion = template.ContentRegion.IsEmpty &&
            slots.Any(slot => slot.Placement == SheetSlotPlacement.Automatic);
        if (noContentRegion) issues.Add(SheetLayoutIssue.NoContentRegion(template));

        foreach (var slot in slots.Where(slot =>
                     slot.IsBelowMinimum && !(noContentRegion && slot.Region.IsEmpty)))
            issues.Add(SheetLayoutIssue.DoesNotFit(slot, optional));

        foreach (var slot in slots.Where(slot => !template.Paper.Contains(slot.Region) && !slot.Region.IsEmpty))
            issues.Add(SheetLayoutIssue.OutsidePaper(slot, template));

        for (var i = 0; i < slots.Count; i++)
            for (var j = i + 1; j < slots.Count; j++)
                if (slots[i].Region.Overlaps(slots[j].Region))
                    issues.Add(SheetLayoutIssue.Overlap(slots[i], slots[j]));

        foreach (var slot in slots)
            foreach (var reserved in template.ReservedRegions.Where(reserved => slot.Region.Overlaps(reserved)))
                issues.Add(SheetLayoutIssue.TitleBlockReserved(slot, reserved));

        return issues;
    }

    public override string ToString() => Summary;
}
