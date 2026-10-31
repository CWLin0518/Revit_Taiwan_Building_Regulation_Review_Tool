using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace BuildingRegulationReview.Application.Documentation;

/// <summary>
/// How wide a printed line is and how it is broken when it is wider than the paper allows — the one
/// definition both <see cref="ReviewLegendModel.Draw"/> and the sizes it reserves work from
/// (ARCHITECTURE §6.2.12).
/// </summary>
/// <remarks>
/// <para>
/// Why this exists at all: a 第79條之4 外牆 reason runs to several hundred characters, and a legend
/// sized to its widest line would ask for a slot wider than an A1 sheet. Before this, the width was
/// whatever the longest reason happened to be, so one long sentence decided the whole sheet's layout
/// (ARCHITECTURE §6.3 held the question open through P4-T04).
/// </para>
/// <para>
/// Breaking rather than cutting is the decision. <see cref="ReviewSummaryRow"/> exists because a
/// drawing read years later by somebody who cannot re-run the review has only what is printed on it;
/// cutting the sentence that explains a 未符合 verdict removes exactly what spec 12.1 asks the
/// drawing to be able to answer. So the default loses nothing — the legend grows taller, and if the
/// taller legend no longer fits its slot that is reported (<see cref="SheetLayoutIssueKind"/>)
/// rather than silently swallowed. <see cref="Cap"/> is there for a user who would rather have a
/// short sheet, and it says out loud where the rest went.
/// </para>
/// <para>
/// Widths are in ems — multiples of the printed text height — because that is the only unit the
/// Application layer can measure in: it has no font, and the real width of a text note is known only
/// once Revit has laid the glyphs out. The estimate is the same crude one the layout has always used
/// (a 全形 glyph is very nearly square); what changes is that it is now applied in both directions,
/// to measure a line and to decide where it breaks.
/// </para>
/// </remarks>
public static class LegendTextMetrics
{
    /// <summary>
    /// How wide one full-width character is, as a multiple of the text height. A 全形 Chinese glyph
    /// is very nearly square, which is what makes this estimate usable at all.
    /// </summary>
    public const double FullWidthFactor = 1.0;

    /// <summary>A half-width character — digits, Latin letters, the ASCII punctuation in a UniqueId.</summary>
    public const double HalfWidthFactor = 0.55;

    /// <summary>The first 全形 code point: everything at or above this is counted full width.</summary>
    public const char FullWidthStart = '⺀';

    /// <summary>
    /// What a capped row ends with. It names where the rest of the sentence is rather than trailing
    /// off: the 檢討表 holds the whole 說明, and the row the reader is looking at came from it.
    /// </summary>
    public const string Continuation = "…（詳見檢討表）";

    /// <summary>
    /// The narrowest line <see cref="Wrap"/> will produce. A limit so small that nothing fits is a
    /// setting nobody meant; one or two characters a line would make the legend unreadable and
    /// enormously tall, so the floor is honoured and the resulting legend reports itself as too wide
    /// for its slot instead.
    /// </summary>
    public const double MinLineEms = 4;

    /// <summary>
    /// Where a long run of half-width text may be broken, so a UniqueId or a parameter name is not
    /// split between two letters when there is a sensible place within reach.
    /// </summary>
    private static readonly char[] HalfWidthBreaks = { ' ', '\t', '-', '_', '/', '\\', ',', ';', ':', '.', ')', ']', '}', '=' };

    /// <summary>
    /// The width of a line in ems, counting a 全形 glyph as one and a half-width one as rather less.
    /// Mixing the two is the normal case here: 「甲區：1,480.00 ㎡ ≦ 1,500.00 ㎡」.
    /// </summary>
    public static double EmWidth(string? text) => (text ?? string.Empty).Sum(EmWidth);

    /// <summary>The width of one character, in ems.</summary>
    public static double EmWidth(char character) =>
        character >= FullWidthStart ? FullWidthFactor : HalfWidthFactor;

    /// <summary>
    /// One printed line broken into as many as it takes to stay within <paramref name="maxEms"/>.
    /// Nothing is dropped and nothing is added.
    /// </summary>
    /// <param name="text">The line as it would be printed on one line.</param>
    /// <param name="maxEms">
    /// The widest a line may be, in ems. Not a positive, finite number means no limit — the text
    /// comes back as the one line it was, which is what every caller that does not care about paper
    /// gets.
    /// </param>
    /// <remarks>
    /// Continuation lines are not indented, and that is forced rather than chosen:
    /// <see cref="LegendContent.Of"/> trims every line it reads back out of the model on both sides,
    /// so an indent would be there in what was drawn and gone from what was read, and every re-run
    /// would rewrite a legend that already said the right thing.
    /// </remarks>
    public static IReadOnlyList<string> Wrap(string? text, double maxEms)
    {
        var line = (text ?? string.Empty).Trim();
        if (line.Length == 0) return new ReadOnlyCollection<string>(new List<string>());

        var limit = Limit(maxEms);
        if (double.IsPositiveInfinity(limit) || EmWidth(line) <= limit)
            return new ReadOnlyCollection<string>(new List<string> { line });

        var lines = new List<string>();
        var start = 0;

        while (start < line.Length)
        {
            var taken = Take(line, start, limit);
            lines.Add(line.Substring(start, taken).TrimEnd());
            start += taken;

            // A break that landed on whitespace would otherwise start the next line with it, and the
            // trim that follows would make the line narrower than it measured. Every kind of
            // whitespace has to go, not just the space: a tab is a break too (HalfWidthBreaks), and
            // LegendContent.Of trims both ends of what it reads back — a continuation line that
            // began with a tab would differ from the line read back and every re-run would rewrite
            // a legend that already said the right thing.
            while (start < line.Length && char.IsWhiteSpace(line[start])) start++;
        }

        // Trimming the end of a piece can empty it when the break fell among spaces.
        return new ReadOnlyCollection<string>(lines.Where(piece => piece.Length > 0).ToList());
    }

    /// <summary>
    /// The lines of one row, held to <paramref name="maxLines"/> — the last one ending in
    /// <see cref="Continuation"/> when there was more to say.
    /// </summary>
    /// <param name="lines">The row's lines, already wrapped.</param>
    /// <param name="maxEms">The widest a line may be, so the marker fits inside it rather than past it.</param>
    /// <param name="maxLines">
    /// How many lines one row may print. Zero — the default of
    /// <c>DocumentationSettings.MaxRowLines</c> — means no cap: the whole reason is printed, because
    /// a drawing that is read years later has only what is on it.
    /// </param>
    public static IReadOnlyList<string> Cap(IReadOnlyList<string>? lines, double maxEms, int maxLines)
    {
        var given = lines ?? Array.Empty<string>();
        if (maxLines <= 0 || given.Count <= maxLines) return given;

        var kept = given.Take(maxLines).ToList();
        kept[kept.Count - 1] = WithContinuation(kept[kept.Count - 1], maxEms);
        return new ReadOnlyCollection<string>(kept);
    }

    /// <summary>
    /// A line with the marker on the end, shortened by however much the marker needs so the line
    /// stays inside the width it was wrapped to.
    /// </summary>
    /// <remarks>
    /// A limit too narrow to hold the marker at all keeps the marker and overflows: a reader has to
    /// be able to tell that something was left out, and the legend reports its own width against the
    /// slot in any case.
    /// </remarks>
    private static string WithContinuation(string line, double maxEms)
    {
        var limit = Limit(maxEms);
        var marker = EmWidth(Continuation);
        if (double.IsPositiveInfinity(limit) || limit <= marker) return line + Continuation;

        var room = limit - marker;
        var text = line;
        while (text.Length > 0 && EmWidth(text) > room) text = text.Substring(0, text.Length - 1);

        return text.TrimEnd() + Continuation;
    }

    /// <summary>
    /// How many characters of <paramref name="line"/> from <paramref name="start"/> go on one line:
    /// as many as fit, then backed up to a sensible break when the one that fit would split a run of
    /// half-width text.
    /// </summary>
    private static int Take(string line, int start, double limit)
    {
        var width = 0d;
        var taken = 0;

        for (var index = start; index < line.Length; index++)
        {
            var next = width + EmWidth(line[index]);
            if (taken > 0 && next > limit) break;

            width = next;
            taken++;
        }

        // Always at least one character, or a limit narrower than a single glyph would never advance.
        if (taken == 0) return 1;
        if (start + taken >= line.Length) return taken;

        var breakAt = start + taken;

        // 全形 text breaks anywhere — that is how it is set — so only a half-width run is backed up,
        // and only when the character after the break would continue a word.
        if (!IsHalfWordChar(line[breakAt]) || !IsHalfWordChar(line[breakAt - 1])) return taken;

        for (var index = breakAt - 1; index > start; index--)
        {
            if (!IsHalfWordChar(line[index - 1])) return index - start;
        }

        // One unbroken run wider than the whole line: split it rather than overflow.
        return taken;
    }

    /// <summary>
    /// Whether a character continues a half-width word, so breaking in front of it would split one.
    /// The punctuation in <see cref="HalfWidthBreaks"/> ends a word rather than continuing it: a
    /// UniqueId breaks after a hyphen, which is where a reader would break it too.
    /// </summary>
    private static bool IsHalfWordChar(char character) =>
        character < FullWidthStart && !HalfWidthBreaks.Contains(character);

    /// <summary>
    /// The usable limit: no limit at all when the number is not a positive, finite one, and never
    /// below <see cref="MinLineEms"/>.
    /// </summary>
    private static double Limit(double maxEms) =>
        maxEms <= 0 || double.IsNaN(maxEms) || double.IsInfinity(maxEms)
            ? double.PositiveInfinity
            : Math.Max(MinLineEms, maxEms);
}
