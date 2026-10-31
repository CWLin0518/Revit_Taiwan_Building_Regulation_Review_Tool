using BuildingRegulationReview.Domain.Regions;

namespace BuildingRegulationReview.Application.Reviews;

/// <summary>
/// The colour the review view paints 未符合 with (spec 11.4 item 4, 11.5 item 6, 11.6 item 4:
/// 紅色 Filled Region、紅色 By Element Override).
/// </summary>
/// <remarks>
/// It lives here rather than in the Revit adapter because the legend of spec 12.2 has to say what the
/// colours on the drawing mean, and a legend that names a colour the adapter does not actually paint
/// is worse than no legend. One value, read by the adapter that paints it and by the legend that
/// explains it.
/// </remarks>
public static class ReviewMarkupColors
{
    /// <summary>未符合 — the only colour this tool puts on a plan of its own accord.</summary>
    public static readonly ZoneColor Fail = ZoneColor.FromHex("#FF0000");
}
