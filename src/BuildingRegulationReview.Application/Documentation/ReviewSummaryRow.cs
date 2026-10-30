using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using BuildingRegulationReview.Application.Reviews;
using BuildingRegulationReview.Domain.Reviews;
using BuildingRegulationReview.Domain.Rules.Expressions;

namespace BuildingRegulationReview.Application.Documentation;

/// <summary>
/// One line of the 區劃檢討摘要 the sheet prints (spec 12.1):
/// <c>{區劃名稱}：{實際面積} ≦ {規定面積} — {結果}（{條文}）</c>.
/// </summary>
/// <remarks>
/// <para>
/// Spec 12.1 asks for two things at once, and the constructor is where they are enforced rather than
/// hoped for. Anything short of a pass has to say why, and the reason cannot be the bare
/// <c>...ok</c> that clause names: a drawing that is read years later by somebody who cannot re-run
/// the review has only what is printed on it. Every row therefore carries the clause it was judged
/// under and, where one exists, the result it came from.
/// </para>
/// <para>
/// A row is a line of text, not a verdict. The status is handed to it by the run
/// (<see cref="ReviewRun.EffectiveStatus"/>); nothing here decides pass or fail
/// (AGENT.md §3「判定（符合／未符合）只由規則與 use case 決定」).
/// </para>
/// </remarks>
public sealed class ReviewSummaryRow
{
    /// <summary>
    /// How many decimals an area is printed to by default. Two: a 區劃 is compared against a
    /// 1,500 ㎡ 或 500 ㎡ limit, so a centimetre-squared is already past what the model means.
    /// </summary>
    public const int DefaultDecimals = 2;

    /// <summary>What the row reads when there was nothing to compare.</summary>
    public const string NoComparison = ReviewValueText.None;

    /// <summary>
    /// The free text spec 12.1 refuses. A reason that reduces to one of these says nothing a
    /// reader could act on, and a sheet is the last place that can still be fixed.
    /// </summary>
    private static readonly string[] Untraceable = { "ok", "okay", "pass", "符合", "通過", "通过", "正常" };

    public ReviewSummaryRow(
        string subject,
        ReviewStatus status,
        string legalReference,
        ReviewValue? actualValue = null,
        ReviewValue? requiredValue = null,
        RuleComparator? comparator = null,
        string? reason = null,
        Guid? resultId = null,
        int decimals = DefaultDecimals)
    {
        if (string.IsNullOrWhiteSpace(subject)) throw new ArgumentException("A summary row has to say what it is about.", nameof(subject));
        if (!Enum.IsDefined(typeof(ReviewStatus), status)) throw new ArgumentOutOfRangeException(nameof(status));
        if (string.IsNullOrWhiteSpace(legalReference)) throw new ArgumentException("A summary row names the clause it was judged under.", nameof(legalReference));
        if (comparator is not null && !Enum.IsDefined(typeof(RuleComparator), comparator.Value))
            throw new ArgumentOutOfRangeException(nameof(comparator));
        if (decimals < 0 || decimals > ReviewValueText.MaxFixedDecimals)
            throw new ArgumentOutOfRangeException(nameof(decimals), $"A drawing prints 0 to {ReviewValueText.MaxFixedDecimals} decimals.");
        if (resultId is not null && resultId.Value == Guid.Empty)
            throw new ArgumentException("A result ID cannot be empty; leave it out when the row has no result.", nameof(resultId));

        var text = reason?.Trim() ?? string.Empty;
        if (NeedsReason(status))
        {
            if (text.Length == 0)
                throw new ArgumentException($"A {status} row must say why (spec 12.1).", nameof(reason));
            if (IsUntraceable(text))
                throw new ArgumentException(
                    $"「{text}」說不出理由，圖說不能只寫這樣（spec 12.1 不使用只有 ...ok 的自由文字）。",
                    nameof(reason));
        }

        if (ReviewStatusText.IsComparison(status) && (actualValue is null || requiredValue is null))
            throw new ArgumentException(
                $"A {status} row prints what was measured against what was required; without both the state is 資料不足.",
                nameof(status));

        Subject = subject.Trim();
        Status = status;
        LegalReference = legalReference.Trim();
        ActualValue = actualValue;
        RequiredValue = requiredValue;
        Comparator = comparator;
        Reason = text;
        ResultId = resultId;
        Decimals = decimals;
    }

    /// <summary>The 區劃 name, the Type name or whatever else the line is about.</summary>
    public string Subject { get; }

    public ReviewStatus Status { get; }

    /// <summary>顯示條文 — what makes the line traceable years later (spec 18 item 4).</summary>
    public string LegalReference { get; }

    public ReviewValue? ActualValue { get; }
    public ReviewValue? RequiredValue { get; }

    /// <summary>The sign between the two values; null when the row prints no comparison.</summary>
    public RuleComparator? Comparator { get; }

    /// <summary>Why, for everything that is not a plain pass. Empty for a pass.</summary>
    public string Reason { get; }

    /// <summary>The result this came from, so a reader of the sheet can find it in the 檢討表.</summary>
    public Guid? ResultId { get; }

    /// <summary>The decimals every quantity on this row is printed to (spec 12.1 統一精度).</summary>
    public int Decimals { get; }

    public string StatusLabel => ReviewStatusText.Label(Status);

    /// <summary><c>1,480.00 ㎡ ≦ 1,500.00 ㎡</c>, or <c>—</c> when there was nothing to compare.</summary>
    public string ComparisonText
    {
        get
        {
            if (ActualValue is null && RequiredValue is null) return NoComparison;

            var actual = ReviewValueText.Format(ActualValue, Decimals);
            if (RequiredValue is null) return actual;

            var sign = Comparator is null ? "／規定" : " " + RuleComparatorText.Sign(Comparator.Value) + " ";
            return actual + sign + ReviewValueText.Format(RequiredValue, Decimals);
        }
    }

    /// <summary>
    /// The line as it is printed. A pass stops at the status; everything else carries its reason,
    /// because that is the whole of what spec 12.1 asks the drawing to be able to answer.
    /// </summary>
    public string Text
    {
        get
        {
            var verdict = Reason.Length == 0 ? StatusLabel : StatusLabel + "：" + Reason;
            return string.Format(
                CultureInfo.InvariantCulture,
                "{0}：{1} — {2}（{3}）",
                Subject,
                ComparisonText,
                verdict,
                LegalReference);
        }
    }

    public override string ToString() => Text;

    /// <summary>
    /// The three states that owe an explanation, the same three <see cref="ReviewResult"/> demands
    /// one from. 未檢討 is not among them: a row that was never run has nothing to explain beyond
    /// saying so, and 不適用 carries its exemption in the clause it names.
    /// </summary>
    private static bool NeedsReason(ReviewStatus status) =>
        status == ReviewStatus.Fail ||
        status == ReviewStatus.InsufficientData ||
        status == ReviewStatus.ManualReview;

    /// <summary>
    /// Whether a reason is only a restatement of the verdict. The text is folded to its compatibility
    /// form first and then stripped of punctuation, dots and spaces, so <c>...ok</c>, <c>OK.</c>,
    /// <c>（ok）</c> and the 全形 <c>ＯＫ</c> a Chinese IME produces are all caught by the one rule —
    /// 全形 being the likeliest way the text actually arrives here.
    /// </summary>
    private static bool IsUntraceable(string reason)
    {
        var letters = new string(Fold(reason).Where(char.IsLetterOrDigit).ToArray());
        return letters.Length > 0 && Untraceable.Contains(letters, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The text with 全形 letters and digits folded to their ASCII equivalents. Text that cannot be
    /// normalised — a lone surrogate, which no reason a person typed will contain — is judged as it
    /// was typed rather than letting the guard throw on the way to a drawing.
    /// </summary>
    private static string Fold(string text)
    {
        try
        {
            return text.Normalize(NormalizationForm.FormKC);
        }
        catch (ArgumentException)
        {
            return text;
        }
    }
}
