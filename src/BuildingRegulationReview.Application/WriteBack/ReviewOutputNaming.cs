using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace BuildingRegulationReview.Application.WriteBack;

/// <summary>
/// The default name of the views and schemes this tool creates (spec 10.5 item 5:
/// <c>{AreaScheme}_{SourceFloorPlan}_防火區劃</c>).
/// </summary>
/// <remarks>
/// The name is only ever a starting point. What ties a package to its Drafting View is the
/// UniqueId kept on the package, which is why the same spec clause asks for a 唯一識別: a user who
/// renames the view keeps it, and a re-run finds it by identity and leaves the new name alone.
/// Nothing here reads or writes a document, so the sanitising rule and the uniquing rule are both
/// testable without Revit.
/// </remarks>
public static class ReviewOutputNaming
{
    /// <summary>The trailing part of every generated name, so the outputs sort together.</summary>
    public const string Suffix = "防火區劃";

    private const char Separator = '_';
    private const string Unnamed = "未命名";

    /// <summary>
    /// Characters Revit refuses in a view or scheme name. A name is assembled from whatever the
    /// project called its Area Scheme and its floor plan, so it can contain anything at all; a
    /// prohibited character is replaced rather than left to make the creation fail.
    /// </summary>
    private static readonly char[] Prohibited = { '\\', ':', '{', '}', '[', ']', '|', ';', '<', '>', '?', '`', '~' };

    /// <summary>The trailing part of the dedicated review view's name (spec 11.4 item 4).</summary>
    public const string ReviewViewSuffix = "防火檢討";

    /// <summary>Builds <c>{AreaScheme}_{SourceFloorPlan}_防火檢討</c>, the default name of the review view.</summary>
    public static string ReviewView(string? areaSchemeName, string? sourceFloorPlanName) => string.Join(
        Separator.ToString(),
        Clean(areaSchemeName),
        Clean(sourceFloorPlanName),
        ReviewViewSuffix);

    /// <summary>The trailing part of a 帷幕牆 elevation's name (帷幕牆規格 §7.1).</summary>
    public const string CurtainWallElevationSuffix = "帷幕牆立面";

    /// <summary>
    /// Builds <c>{ReviewView}_{圖號}_{CurtainWall}_帷幕牆立面</c>, the default name of the elevation a
    /// 層間帶 is drawn red in. It is named after the review view rather than the Area Scheme because that
    /// is what it belongs to: one review view, one elevation per curtain wall that failed.
    /// <para>
    /// The 圖號 is what the 檢討表 row and the note on the plan also say
    /// (<c>CurtainWallMarkNumbers</c>), and it comes before the wall's name because that is what a
    /// reviewer holding a 未符合 row is looking for in the project browser. Left out only when the
    /// caller has no number to give.
    /// </para>
    /// </summary>
    /// <remarks>
    /// The review view's name is kept whole, separators and all. It is a name the user has already seen
    /// and may have chosen, not a part assembled here, and the pieces that follow are enough to see
    /// where it ends.
    /// </remarks>
    public static string CurtainWallElevation(string? reviewViewName, string? curtainWallLabel, string? markNumbers = null)
    {
        var parts = new List<string> { Clean(reviewViewName, keepSeparator: true) };
        if (!string.IsNullOrWhiteSpace(markNumbers)) parts.Add(Clean(markNumbers));
        parts.Add(Clean(curtainWallLabel));
        parts.Add(CurtainWallElevationSuffix);
        return string.Join(Separator.ToString(), parts);
    }

    /// <summary>The trailing part of the 圖說 sheet's name (spec 12.3).</summary>
    public const string SheetSuffix = "防火檢討圖說";

    /// <summary>Builds <c>{AreaScheme}_{SourceFloorPlan}_防火檢討圖說</c>, the sheet's default name.</summary>
    public static string Sheet(string? areaSchemeName, string? sourceFloorPlanName) => string.Join(
        Separator.ToString(),
        Clean(areaSchemeName),
        Clean(sourceFloorPlanName),
        SheetSuffix);

    /// <summary>The trailing part of a Legend view's name (spec 12.2).</summary>
    public const string LegendSuffix = "防火檢討圖例";

    /// <summary>Builds <c>{AreaScheme}_{SourceFloorPlan}_防火檢討圖例</c>, the legend view's default name.</summary>
    public static string Legend(string? areaSchemeName, string? sourceFloorPlanName) => string.Join(
        Separator.ToString(),
        Clean(areaSchemeName),
        Clean(sourceFloorPlanName),
        LegendSuffix);

    /// <summary>
    /// Builds <c>{prefix}-{Level}</c>, the sheet number — <c>FR-3F</c>. A sheet number is not a name:
    /// Revit refuses a duplicate outright, so the caller passes this through
    /// <see cref="MakeUnique"/> against the numbers already in the project. The prefix comes from
    /// <c>DocumentationSettings.SheetNumberPrefix</c>, which is never blank; a blank one here falls
    /// back to 未命名 like every other name in this class rather than throwing.
    /// </summary>
    public static string SheetNumber(string? prefix, string? levelName) => string.Join(
        "-",
        Clean(prefix),
        Clean(levelName));

    /// <summary>Builds <c>{AreaScheme}_{SourceFloorPlan}_防火區劃</c>.</summary>
    public static string Default(string? areaSchemeName, string? sourceFloorPlanName) => string.Join(
        Separator.ToString(),
        Clean(areaSchemeName),
        Clean(sourceFloorPlanName),
        Suffix);

    /// <summary>
    /// The first name in the <c>name</c>, <c>name (2)</c>, <c>name (3)</c> series that
    /// <paramref name="isTaken"/> does not reject. Used only when creating something new: an
    /// existing output is found by its UniqueId and keeps whatever it is called now.
    /// </summary>
    public static string MakeUnique(string baseName, Func<string, bool> isTaken)
    {
        if (string.IsNullOrWhiteSpace(baseName)) throw new ArgumentException("A base name is required.", nameof(baseName));
        if (isTaken is null) throw new ArgumentNullException(nameof(isTaken));

        var trimmed = baseName.Trim();
        if (!isTaken(trimmed)) return trimmed;

        for (var suffix = 2; suffix < 1000; suffix++)
        {
            var candidate = string.Format(CultureInfo.InvariantCulture, "{0} ({1})", trimmed, suffix);
            if (!isTaken(candidate)) return candidate;
        }

        // A thousand views of the same name is not a naming problem any more, so the caller gets a
        // name that cannot collide instead of a loop that never ends.
        return string.Format(CultureInfo.InvariantCulture, "{0} ({1:N})", trimmed, Guid.NewGuid());
    }

    /// <summary>
    /// One part of a name: trimmed, with prohibited characters and the separator itself replaced, so
    /// a floor plan called "1F|東棟" cannot break the name into pieces that no longer parse by eye.
    /// </summary>
    private static string Clean(string? part, bool keepSeparator = false)
    {
        if (string.IsNullOrWhiteSpace(part)) return Unnamed;

        var cleaned = new string(part!.Trim()
            .Select(c => Prohibited.Contains(c) || (c == Separator && !keepSeparator) ? '-' : c)
            .ToArray())
            .Trim();

        return cleaned.Length == 0 ? Unnamed : cleaned;
    }
}
