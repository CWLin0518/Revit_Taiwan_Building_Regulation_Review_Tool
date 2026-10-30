using System;
using System.Globalization;

namespace BuildingRegulationReview.Application.Documentation;

/// <summary>
/// A rectangle on the paper, measured in millimetres from the sheet's origin with Y pointing up
/// (spec 12.3「建立前顯示視埠位置預覽與碰撞檢查」).
/// </summary>
/// <remarks>
/// Paper is millimetres everywhere in this layer. Revit keeps sheet coordinates in feet like
/// everything else, so the adapter converts once at the boundary (AGENT.md §3「計算在 Revit 邊界用
/// internal feet，顯示與輸入才換成公制」). A layout the user reads as A1 and 170 mm is not worth
/// writing in feet, and the collision rule is then assertable with the numbers the user typed.
/// </remarks>
public readonly struct SheetRegion : IEquatable<SheetRegion>
{
    /// <summary>
    /// How close two edges may come before they are read as the same edge. Two viewports laid out
    /// side by side share an edge exactly, and a sheet drawn to the tenth of a millimetre has no
    /// business reporting that as a collision; anything past this really does cover something up.
    /// </summary>
    public const double TouchToleranceMm = 0.5;

    public SheetRegion(double leftMm, double bottomMm, double widthMm, double heightMm)
    {
        if (!IsFinite(leftMm)) throw new ArgumentOutOfRangeException(nameof(leftMm), "A paper coordinate must be a finite number.");
        if (!IsFinite(bottomMm)) throw new ArgumentOutOfRangeException(nameof(bottomMm), "A paper coordinate must be a finite number.");
        if (!IsFinite(widthMm) || widthMm < 0) throw new ArgumentOutOfRangeException(nameof(widthMm), "A width cannot be negative.");
        if (!IsFinite(heightMm) || heightMm < 0) throw new ArgumentOutOfRangeException(nameof(heightMm), "A height cannot be negative.");

        LeftMm = leftMm;
        BottomMm = bottomMm;
        WidthMm = widthMm;
        HeightMm = heightMm;
    }

    /// <summary>A region with no extent, which nothing collides with.</summary>
    public static readonly SheetRegion Empty = new SheetRegion(0, 0, 0, 0);

    public double LeftMm { get; }
    public double BottomMm { get; }
    public double WidthMm { get; }
    public double HeightMm { get; }

    public double RightMm => LeftMm + WidthMm;
    public double TopMm => BottomMm + HeightMm;
    public double CenterXMm => LeftMm + (WidthMm / 2);
    public double CenterYMm => BottomMm + (HeightMm / 2);

    /// <summary>True when the rectangle has no area, so it can neither hold nor hide anything.</summary>
    public bool IsEmpty => WidthMm <= TouchToleranceMm || HeightMm <= TouchToleranceMm;

    /// <summary>The same rectangle centred on a new point, which is how a viewport is moved.</summary>
    public SheetRegion CenteredAt(double centerXMm, double centerYMm) =>
        new SheetRegion(centerXMm - (WidthMm / 2), centerYMm - (HeightMm / 2), WidthMm, HeightMm);

    /// <summary>The same rectangle grown on every side; a negative amount shrinks it, never past zero.</summary>
    public SheetRegion Inflate(double amountMm)
    {
        var width = WidthMm + (amountMm * 2);
        var height = HeightMm + (amountMm * 2);
        return width <= 0 || height <= 0
            ? new SheetRegion(LeftMm - amountMm, BottomMm - amountMm, 0, 0)
            : new SheetRegion(LeftMm - amountMm, BottomMm - amountMm, width, height);
    }

    /// <summary>
    /// Whether the two rectangles cover any of the same paper. Sharing an edge is not an overlap:
    /// the auto layout butts slots up against each other and against the margin on purpose.
    /// </summary>
    public bool Overlaps(SheetRegion other)
    {
        if (IsEmpty || other.IsEmpty) return false;

        return LeftMm < other.RightMm - TouchToleranceMm &&
               other.LeftMm < RightMm - TouchToleranceMm &&
               BottomMm < other.TopMm - TouchToleranceMm &&
               other.BottomMm < TopMm - TouchToleranceMm;
    }

    /// <summary>
    /// Whether <paramref name="other"/> lies wholly inside this rectangle. An edge exactly on an
    /// edge counts as inside, so a slot filling the content region is not reported as hanging out
    /// of it. By the same tolerance a viewport may hang <see cref="TouchToleranceMm"/> past the
    /// paper without being reported: half a millimetre is below what a plotter resolves, and the
    /// alternative is an error on every sheet laid out to the edge.
    /// </summary>
    public bool Contains(SheetRegion other) =>
        other.LeftMm >= LeftMm - TouchToleranceMm &&
        other.RightMm <= RightMm + TouchToleranceMm &&
        other.BottomMm >= BottomMm - TouchToleranceMm &&
        other.TopMm <= TopMm + TouchToleranceMm;

    /// <summary>The paper the two rectangles share; <see cref="Empty"/> when they share none.</summary>
    public SheetRegion Intersection(SheetRegion other)
    {
        var left = Math.Max(LeftMm, other.LeftMm);
        var bottom = Math.Max(BottomMm, other.BottomMm);
        var right = Math.Min(RightMm, other.RightMm);
        var top = Math.Min(TopMm, other.TopMm);
        return right <= left || top <= bottom ? Empty : new SheetRegion(left, bottom, right - left, top - bottom);
    }

    /// <summary>
    /// The rectangle left after taking an edge strip off this one. Used to keep the content out of
    /// the title block: a strip that spans a whole edge is subtracted exactly, and a reserved block
    /// in the middle of the paper is left to the collision check instead of being guessed at.
    /// </summary>
    public SheetRegion WithoutEdgeStrip(SheetRegion strip)
    {
        if (strip.IsEmpty || !Overlaps(strip)) return this;

        var shared = Intersection(strip);
        var spansHeight = shared.HeightMm >= HeightMm - TouchToleranceMm;
        var spansWidth = shared.WidthMm >= WidthMm - TouchToleranceMm;

        if (spansHeight && !spansWidth)
        {
            // A vertical strip: the content keeps whichever side of it is wider.
            var leftRemainder = shared.LeftMm - LeftMm;
            var rightRemainder = RightMm - shared.RightMm;
            return rightRemainder >= leftRemainder
                ? new SheetRegion(shared.RightMm, BottomMm, Math.Max(0, rightRemainder), HeightMm)
                : new SheetRegion(LeftMm, BottomMm, Math.Max(0, leftRemainder), HeightMm);
        }

        if (spansWidth && !spansHeight)
        {
            var bottomRemainder = shared.BottomMm - BottomMm;
            var topRemainder = TopMm - shared.TopMm;
            return topRemainder >= bottomRemainder
                ? new SheetRegion(LeftMm, shared.TopMm, WidthMm, Math.Max(0, topRemainder))
                : new SheetRegion(LeftMm, BottomMm, WidthMm, Math.Max(0, bottomRemainder));
        }

        // Covers the whole region, or sits in the middle of it: nothing can be subtracted exactly.
        return spansWidth && spansHeight ? Empty : this;
    }

    public bool Equals(SheetRegion other) =>
        LeftMm.Equals(other.LeftMm) &&
        BottomMm.Equals(other.BottomMm) &&
        WidthMm.Equals(other.WidthMm) &&
        HeightMm.Equals(other.HeightMm);

    public override bool Equals(object? obj) => obj is SheetRegion other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            var hash = 17;
            hash = (hash * 31) + LeftMm.GetHashCode();
            hash = (hash * 31) + BottomMm.GetHashCode();
            hash = (hash * 31) + WidthMm.GetHashCode();
            hash = (hash * 31) + HeightMm.GetHashCode();
            return hash;
        }
    }

    /// <summary>What the preview and an error message say about where something is, in millimetres.</summary>
    public string Describe() => string.Format(
        CultureInfo.InvariantCulture,
        "左下 ({0:0.#}, {1:0.#})、{2:0.#} × {3:0.#} mm",
        LeftMm,
        BottomMm,
        WidthMm,
        HeightMm);

    public override string ToString() => Describe();

    private static bool IsFinite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
}
