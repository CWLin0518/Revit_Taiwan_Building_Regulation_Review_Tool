using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using BuildingRegulationReview.Application.WriteBack;

namespace BuildingRegulationReview.Application.Documentation;

/// <summary>
/// Somewhere for the 圖說 phase to say what it had to decide for itself, before there is a result to
/// say it in.
/// </summary>
/// <remarks>
/// <para>
/// The adapter learns things in an order the result cannot follow. The paper is measured off the
/// title block and the sheet is read back <em>before</em> a <see cref="SheetAssemblyPlan"/> exists —
/// the plan is built from the measured layout — while
/// <see cref="SheetAssemblyResult.Builder"/> cannot exist before the plan, because it is seeded from
/// it. Anything those two steps have to tell the user (which paper size they fell back to, which
/// viewports they kept without knowing who placed them) would have nowhere to go, and a fallback
/// nobody is told about is the same to the user as a fallback that did not happen.
/// </para>
/// <para>
/// So the collecting is separated from the result: the caller carries one of these through
/// measuring and reading, and hands it to <see cref="SheetAssemblyResult.Builder"/>, which keeps it
/// and goes on writing into it. Nothing here touches a document.
/// </para>
/// </remarks>
public sealed class DocumentationNotes
{
    private readonly List<string> _notes = new List<string>();
    private readonly List<ManualAction> _manual = new List<ManualAction>();

    /// <summary>What the run has to say that needs no action: what it measured, what it fell back to.</summary>
    public IReadOnlyList<string> Notes => new ReadOnlyCollection<string>(_notes);

    /// <summary>What the user has to deal with themselves, each with its 處理建議.</summary>
    public IReadOnlyList<ManualAction> ManualActions => new ReadOnlyCollection<ManualAction>(_manual);

    public bool IsEmpty => _notes.Count == 0 && _manual.Count == 0;

    /// <summary>Blank lines are dropped rather than printed, so a caller need not check first.</summary>
    public void Note(string? line)
    {
        if (!string.IsNullOrWhiteSpace(line)) _notes.Add(line!.Trim());
    }

    public void Manual(ManualAction? action)
    {
        if (action is not null) _manual.Add(action);
    }

    public void Manual(string subject, string reason, string suggestion) =>
        Manual(new ManualAction(subject, reason, suggestion));

    /// <summary>
    /// Takes everything another collector gathered, in the order it was gathered. Used where one
    /// stage hands its notes to the next rather than the caller remembering to copy them across.
    /// </summary>
    public void Carry(DocumentationNotes? other)
    {
        if (other is null || ReferenceEquals(other, this)) return;

        _notes.AddRange(other._notes);
        _manual.AddRange(other._manual);
    }

    /// <summary>
    /// Shortens a list of names for a message: a project with dozens of title blocks should not put
    /// all of them on one line. Says how many were left out rather than trailing off.
    /// </summary>
    public static string Abbreviate(IEnumerable<string> names, int limit = 8, string separator = "、")
    {
        if (names is null) throw new ArgumentNullException(nameof(names));
        if (limit < 1) throw new ArgumentOutOfRangeException(nameof(limit), "A list has to show at least one name.");

        var all = names.Where(name => !string.IsNullOrWhiteSpace(name)).Select(name => name.Trim()).ToList();
        if (all.Count <= limit) return string.Join(separator, all);

        return string.Join(separator, all.Take(limit)) + separator + "等共 " + all.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) + " 個";
    }
}
