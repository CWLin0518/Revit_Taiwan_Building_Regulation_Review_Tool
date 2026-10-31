using System;
using System.Globalization;

namespace BuildingRegulationReview.Application.Documentation;

/// <summary>
/// What the tool records on a viewport it places, so the next run can tell its own placement from a
/// position somebody moved (spec 12.3「若人工移動過 Viewport，更新時應保留位置，除非選擇『重新排版』」).
/// </summary>
/// <remarks>
/// <para>
/// It goes in the <c>signature</c> half of the viewport's ownership mark, beside the
/// <see cref="WriteBack.ManagedOutputKind.Sheet"/> token that says whose it is. The two answer
/// different questions and the signature is the one this class is about: which slot the viewport
/// fills, and where the tool put it.
/// </para>
/// <para>
/// Recording where the tool put it is what makes「使用者有沒有移動過」answerable at all. Without it the
/// adapter has only the viewport's current position, and every position looks equally like the
/// user's: hand all of them to <see cref="SheetLayout.Arrange"/> as manual positions and the
/// automatic layout never rearranges anything again, hand none of them over and the first re-run
/// undoes every move the user made. With it the comparison is exact — the centre the tool wrote
/// against the centre the viewport is at now (ARCHITECTURE §6.3's 待實測 item, settled by
/// recording the placement rather than by guessing at it).
/// </para>
/// <para>
/// Nothing here opens a document: the format and the decision are both assertable with no Revit
/// running, which is the only way they can be, since the adapter that uses them cannot be unit
/// tested at all.
/// </para>
/// </remarks>
public static class ViewportPlacementSignature
{
    /// <summary>
    /// Marks the signature as this shape. A signature written by anything else — the sheet's own
    /// mark carries its name, older builds carried nothing — is simply not a placement record, and
    /// is read as「不知道是誰放的」rather than as a position of the tool's.
    /// </summary>
    public const string Prefix = "BCRVP";

    /// <summary>
    /// The version of this shape. A record written by a later build is not read with today's
    /// meaning; it is treated as unreadable, which keeps the user's position.
    /// </summary>
    public const string CurrentVersion = "1";

    /// <summary>
    /// What divides the record's fields, and therefore the one character a
    /// <see cref="SheetSlotRequest.Key"/> may not contain. Public because that rule has to be
    /// enforced where the key is made — a key that cannot be recorded must be refused while the
    /// layout is still being built, not when <see cref="Format"/> is reached halfway through a
    /// transaction.
    /// </summary>
    public const char Separator = '/';

    /// <summary>Millimetres to three decimals: far finer than a plotter resolves, and round-trips.</summary>
    private const string NumberFormat = "0.###";

    /// <summary>
    /// The record to write when the tool places or moves a viewport. Written only then: a viewport
    /// the tool merely found and left alone keeps whatever record it had, because overwriting it
    /// with today's position would erase the evidence that the user moved it.
    /// </summary>
    public static string Format(string slotKey, double centerXMm, double centerYMm)
    {
        if (string.IsNullOrWhiteSpace(slotKey)) throw new ArgumentException("A placement record names the slot it is for.", nameof(slotKey));
        if (!IsFinite(centerXMm)) throw new ArgumentOutOfRangeException(nameof(centerXMm), "A paper coordinate must be a finite number.");
        if (!IsFinite(centerYMm)) throw new ArgumentOutOfRangeException(nameof(centerYMm), "A paper coordinate must be a finite number.");

        var key = slotKey.Trim();
        if (key.IndexOf(Separator) >= 0) throw new ArgumentException($"A slot key cannot contain '{Separator}'.", nameof(slotKey));

        return string.Join(
            Separator.ToString(),
            Prefix,
            CurrentVersion,
            key,
            centerXMm.ToString(NumberFormat, CultureInfo.InvariantCulture),
            centerYMm.ToString(NumberFormat, CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// Reads a record back. False for everything that is not one of this shape and version —
    /// nothing is salvaged from a half-readable record, because a wrong position here is a viewport
    /// moved out from under the user.
    /// </summary>
    public static bool TryParse(string? signature, out string slotKey, out double centerXMm, out double centerYMm)
    {
        slotKey = string.Empty;
        centerXMm = 0;
        centerYMm = 0;
        if (string.IsNullOrWhiteSpace(signature)) return false;

        var parts = signature!.Trim().Split(Separator);
        if (parts.Length != 5) return false;
        if (!string.Equals(parts[0], Prefix, StringComparison.Ordinal)) return false;
        if (!string.Equals(parts[1], CurrentVersion, StringComparison.Ordinal)) return false;
        if (string.IsNullOrWhiteSpace(parts[2])) return false;

        if (!double.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var x) || !IsFinite(x)) return false;
        if (!double.TryParse(parts[4], NumberStyles.Float, CultureInfo.InvariantCulture, out var y) || !IsFinite(y)) return false;

        slotKey = parts[2].Trim();
        centerXMm = x;
        centerYMm = y;
        return true;
    }

    /// <summary>
    /// Whether the viewport now centred at <paramref name="centerXMm"/>, <paramref name="centerYMm"/>
    /// is where somebody put it rather than where the tool left it — which is exactly the set of
    /// positions <see cref="SheetLayout.Arrange"/> has to be told to keep.
    /// </summary>
    /// <remarks>
    /// A viewport with no readable record counts as the user's. The tool does not know who placed it
    /// — it may be from a build before this record existed, or a viewport somebody made themselves
    /// that happens to show this package's view — and of the two ways to be wrong, moving a viewport
    /// the user positioned is the one that loses work. The cost is that such a viewport is never
    /// rearranged automatically, which「重新排版」(<see cref="SheetLayoutMode.Relayout"/>) clears,
    /// and which the adapter says out loud rather than leaving the user to notice.
    /// </remarks>
    public static bool IsManualPosition(string? signature, double centerXMm, double centerYMm) =>
        !TryParse(signature, out _, out var placedX, out var placedY) ||
        Math.Abs(placedX - centerXMm) > SheetRegion.TouchToleranceMm ||
        Math.Abs(placedY - centerYMm) > SheetRegion.TouchToleranceMm;

    private static bool IsFinite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
}
