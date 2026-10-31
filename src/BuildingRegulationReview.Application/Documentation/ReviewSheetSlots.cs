using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace BuildingRegulationReview.Application.Documentation;

/// <summary>
/// The slot keys the 防火檢討圖說 sheet is built from (spec 12.3): the review plan, the legend and the
/// optional 區劃單線圖.
/// </summary>
/// <remarks>
/// <para>
/// These three strings are <em>persisted</em>: every viewport this tool places records the slot it
/// was placed for (<see cref="ViewportPlacementSignature"/>), and the next run reads that record to
/// decide whether the user has moved the viewport since. Changing one of them tells every existing
/// sheet that the viewport it holds belongs to a slot nobody asked for — the record stops matching,
/// so the position counts as manual and the new slot is laid out on top of it. They are therefore
/// treated like the <c>ManagedOutputKey</c> tokens: fixed for ever, with a verbatim test holding
/// each one.
/// </para>
/// <para>
/// They live here rather than on the use case because the record outlives the run that wrote it, and
/// because the layout, the plan and the preview all have to name the same slot without one of them
/// reaching into the Revit side to ask.
/// </para>
/// </remarks>
public static class ReviewSheetSlots
{
    /// <summary>The 檢討平面圖 — the Area Plan or the dedicated review plan (spec 12.3).</summary>
    public const string Plan = "plan";

    /// <summary>The 防火檢討圖例 of spec 12.2.</summary>
    public const string Legend = "legend";

    /// <summary>The Drafting View holding the 區劃單線圖; optional (spec 12.3「選填」).</summary>
    public const string Diagram = "diagram";

    /// <summary>The three keys, in the order the sheet is laid out in.</summary>
    public static IReadOnlyList<string> All { get; } = new ReadOnlyCollection<string>(new[] { Plan, Legend, Diagram });

    /// <summary>
    /// Whether a key is one of this tool's own slots. A viewport recorded under anything else was
    /// written by a version that knew a slot this one does not, and is not claimed.
    /// </summary>
    public static bool IsKnown(string key)
    {
        if (key is null) return false;

        foreach (var known in All)
            if (string.Equals(key, known, StringComparison.Ordinal)) return true;

        return false;
    }
}
