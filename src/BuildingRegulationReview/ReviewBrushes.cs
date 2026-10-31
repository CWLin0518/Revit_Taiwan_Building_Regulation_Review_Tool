using System.Windows.Media;

namespace BuildingRegulationReview
{
    /// <summary>
    /// The one set of brushes every review window paints with (DESIGN.md §2.6「新視窗沿用同一組色彩，
    /// 不另訂主題」, §4.1).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Here rather than once per window: the same six were copied into four windows, and a status
    /// colour that means 未符合 in one window and something else in the next is the kind of drift a
    /// user reads as a bug in the review, not in the palette (AGENT.md 原則 4).
    /// </para>
    /// <para>
    /// <see cref="Muted"/>, <see cref="Heading"/> and <see cref="Panel"/> are the panel's own colours
    /// from DESIGN.md §2.6, so a window and the panel behind it agree. The three status colours are
    /// not in §2.6 — it names no 未符合／待確認／符合 colour — and are the ones the windows have always
    /// used. Nothing here is the colour of anything written into the model: 未符合 on a drawing comes
    /// from <c>ReviewMarkupColors.Fail</c> and only from there.
    /// </para>
    /// <para>
    /// Frozen, because they are shared static resources painted by several windows at once.
    /// </para>
    /// </remarks>
    internal static class ReviewBrushes
    {
        /// <summary>未符合, and anything that stopped the tool from doing what was asked.</summary>
        public static readonly Brush Fail = Frozen(0xC0, 0x39, 0x2B);

        /// <summary>待確認／需更新 — something the user has to look at, which is not a failure.</summary>
        public static readonly Brush Pending = Frozen(0xB8, 0x6E, 0x00);

        /// <summary>符合.</summary>
        public static readonly Brush Pass = Frozen(0x1E, 0x7B, 0x34);

        /// <summary>Secondary text: hints, counts, and a status line with nothing wrong to say.</summary>
        public static readonly Brush Muted = Frozen(0x62, 0x66, 0x6A);

        /// <summary>Section headings and the accent colour (DESIGN.md §2.6 強調色).</summary>
        public static readonly Brush Heading = Frozen(0x24, 0x6B, 0xCE);

        /// <summary>The window background behind the white cards (DESIGN.md §2.6 底色).</summary>
        public static readonly Brush Panel = Frozen(0xF5, 0xF6, 0xF7);

        private static Brush Frozen(byte red, byte green, byte blue)
        {
            var brush = new SolidColorBrush(Color.FromRgb(red, green, blue));
            brush.Freeze();
            return brush;
        }
    }
}
