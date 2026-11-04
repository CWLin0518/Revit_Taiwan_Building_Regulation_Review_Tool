using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using BuildingRegulationReview.Application.Checks;
using BuildingRegulationReview.Application.Parameters;
using BuildingRegulationReview.Application.Reviews;
using BuildingRegulationReview.Domain.Reviews;

namespace BuildingRegulationReview.Application.Documentation;

/// <summary>
/// The facts the applicability of a section is decided on (<c>rules/compartment-review-table.md</c>
/// §3.3), read off the stored run's own evidence.
/// </summary>
/// <remarks>
/// <para>
/// The run is the source, not the model as it stands now, and that is the point: the table is
/// printed from a 檢討紀錄 and goes out as a 送審 drawing, so what it says about the case has to be
/// what the review saw. Reading the live model here would let a sheet claim a storey count that no
/// result on it was judged against.
/// </para>
/// <para>
/// Every field read here is one a rule already carries as <c>evidenceFields</c> and the run already
/// stores per result (<see cref="ReviewEvidence"/>): <c>building.fireResistiveConstruction</c>,
/// <c>building.floorsAboveGround</c>, <c>zone.use</c> and <c>zone.floorNumber</c>. Nothing new is
/// read from Revit, so no section's applicability depends on a reader the 圖說 phase does not have.
/// </para>
/// <para>
/// A fact that is absent stays absent. It is never defaulted to false or to zero — a 「地上 0 層」
/// would turn into 「本案不適用緊急用昇降機」 off a parameter nobody filled (spec 11.3, root SPEC §18
/// item 5).
/// </para>
/// </remarks>
public sealed class ReviewTableCaseFacts
{
    /// <summary>Nothing known: every section that needs a fact then reads 資料不足 with the reason.</summary>
    public static readonly ReviewTableCaseFacts None = new ReviewTableCaseFacts(null, null, null, null);

    public ReviewTableCaseFacts(
        bool? isFireResistiveConstruction,
        int? floorsAboveGround,
        IEnumerable<string>? zoneUses = null,
        IEnumerable<int>? zoneFloorNumbers = null)
    {
        IsFireResistiveConstruction = isFireResistiveConstruction;
        FloorsAboveGround = floorsAboveGround;
        ZoneUses = new ReadOnlyCollection<string>((zoneUses ?? Array.Empty<string>())
            .Where(use => !string.IsNullOrWhiteSpace(use))
            .Select(use => use.Trim())
            .Distinct(StringComparer.Ordinal)
            .OrderBy(use => use, StringComparer.Ordinal)
            .ToList());
        ZoneFloorNumbers = new ReadOnlyCollection<int>((zoneFloorNumbers ?? Array.Empty<int>())
            .Distinct()
            .OrderBy(floor => floor)
            .ToList());
    }

    /// <summary>防火構造建築物 — what 第79條、第79條之2 apply to; null when the run never read it.</summary>
    public bool? IsFireResistiveConstruction { get; }

    /// <summary>地上層數 (<c>building.floorsAboveGround</c>); null when the run never read it.</summary>
    public int? FloorsAboveGround { get; }

    /// <summary>
    /// 區劃用途 as the run's results carry it, as typed and never folded
    /// (<c>rules/zone-use-vocabulary.md</c> §2「不做全形／半形或同義詞正規化」).
    /// </summary>
    public IReadOnlyList<string> ZoneUses { get; }

    /// <summary>所在樓層序 of the 區劃 the run judged, 地上為正、地下為負, lowest first.</summary>
    public IReadOnlyList<int> ZoneFloorNumbers { get; }

    /// <summary>The lowest storey the run saw a 區劃 on, or null when none carried the field.</summary>
    public int? LowestZoneFloor => ZoneFloorNumbers.Count > 0 ? ZoneFloorNumbers[0] : (int?)null;

    /// <summary>The highest storey the run saw a 區劃 on, or null when none carried the field.</summary>
    public int? HighestZoneFloor => ZoneFloorNumbers.Count > 0 ? ZoneFloorNumbers[ZoneFloorNumbers.Count - 1] : (int?)null;

    /// <summary>True when a 區劃 of the run carries exactly this 區劃用途, compared the way a rule does.</summary>
    public bool HasZoneUse(string use) => ZoneUses.Contains(use, StringComparer.Ordinal);

    /// <summary>
    /// The 第79條之2第1項 垂直區劃 uses the run actually saw, in the article's own order — the order
    /// <see cref="Parameters.ZoneUses.VerticalCompartments"/> lists them in, so the reason a section
    /// prints reads like the article rather than like the model's iteration order.
    /// </summary>
    public IReadOnlyList<string> VerticalCompartmentUses =>
        Parameters.ZoneUses.VerticalCompartments
            .Where(use => ZoneUses.Contains(use, StringComparer.Ordinal))
            .ToList();

    /// <summary>
    /// The facts of the run this summary was printed from. Evidence is read across every result,
    /// because a building-wide field is recorded on whichever results the rule that reads it produced
    /// — <c>building.floorsAboveGround</c> arrives on the 構件防火時效 results, not on the 區劃面積
    /// ones.
    /// </summary>
    public static ReviewTableCaseFacts Of(ReviewSummary summary)
    {
        if (summary is null) throw new ArgumentNullException(nameof(summary));

        var entries = summary.Table.Entries.Concat(summary.Table.OtherEntries).ToList();

        return new ReviewTableCaseFacts(
            Boolean(entries, "building.fireResistiveConstruction"),
            Integer(entries, "building.floorsAboveGround"),
            entries.Select(entry => Text(entry, "zone.use")).Where(use => use is not null).Select(use => use!),
            entries.Select(entry => Integer(entry, "zone.floorNumber")).Where(floor => floor.HasValue).Select(floor => floor!.Value));
    }

    /// <summary>
    /// The one value every result that recorded this field agrees on, or null. Results that disagree
    /// leave it unknown rather than letting the first one win: two storey counts in one run is itself
    /// something a person has to look at, and picking one would hide it.
    /// </summary>
    private static bool? Boolean(IEnumerable<ReviewTableEntry> entries, string field)
    {
        var values = entries
            .Select(entry => entry.Result.Evidence.Find(field))
            .Where(value => value is { Kind: ReviewValueKind.Boolean })
            .Select(value => value!.Flag)
            .Distinct()
            .ToList();
        return values.Count == 1 ? values[0] : (bool?)null;
    }

    private static int? Integer(IEnumerable<ReviewTableEntry> entries, string field)
    {
        var values = entries.Select(entry => Integer(entry, field))
            .Where(value => value.HasValue)
            .Select(value => value!.Value)
            .Distinct()
            .ToList();
        return values.Count == 1 ? values[0] : (int?)null;
    }

    private static int? Integer(ReviewTableEntry entry, string field)
    {
        var value = entry.Result.Evidence.Find(field);
        if (value is not { Kind: ReviewValueKind.Quantity }) return null;

        var number = value.Number;
        return Math.Abs(number - Math.Round(number)) < 1e-9 ? (int)Math.Round(number) : (int?)null;
    }

    private static string? Text(ReviewTableEntry entry, string field)
    {
        var value = entry.Result.Evidence.Find(field);
        return value is { Kind: ReviewValueKind.Text } ? value.Text : null;
    }

    public override string ToString() => string.Format(
        CultureInfo.InvariantCulture,
        "防火構造 {0}；地上 {1} 層；區劃用途 {2} 種；樓層序 {3} 層",
        IsFireResistiveConstruction?.ToString() ?? "未知",
        FloorsAboveGround?.ToString(CultureInfo.InvariantCulture) ?? "未知",
        ZoneUses.Count,
        ZoneFloorNumbers.Count);
}

/// <summary>
/// Which of the seven sections this case has to satisfy
/// (<c>rules/compartment-review-table.md</c> §3.3), decided from the run's own facts.
/// </summary>
/// <remarks>
/// <para>
/// Nothing here is a 判定. Applicability says whether a section's requirement reaches this case; the
/// requirement itself is still met or not met by the rules (sections one and two) or by a person
/// (sections three to seven). What this class is careful about is the third answer: where the facts
/// do not settle the question it returns <see cref="ReviewTableApplicabilityKind.Undetermined"/> with
/// what is missing, and never a 不適用 — 「沒有這筆資料」 and 「這條不管本案」 are different findings
/// (root SPEC §18 item 5).
/// </para>
/// <para>
/// Three of the conditions are decided against the statutes the sections are not themselves about,
/// so they are quoted here rather than paraphrased: 第五十五條第一款 ties 緊急用昇降機 to 建築物高度
/// 超過十層樓, 第一百零六條第二款 exempts some of those buildings anyway, and 第九十六條第二款 requires
/// 「戶外安全梯<em>或</em>特別安全梯」 with a proviso of its own. A tool that read the first of each
/// pair and not the second would print 本案適用 where the case may be exempt — which is why those
/// two sections come out 資料不足 with the reason rather than 適用.
/// (Articles checked against the <c>taiwan-building-code</c> MCP on 2026-11-04.)
/// </para>
/// </remarks>
public static class ReviewTableApplicabilityRules
{
    /// <summary>第五十五條第一款、第一百零六條's threshold: 建築物高度超過十層樓.</summary>
    public const int EmergencyElevatorFloorThreshold = 10;

    /// <summary>第九十六條第二款's upper threshold: 通達十五層以上之各樓層.</summary>
    public const int SpecialStairFloorThreshold = 15;

    /// <summary>第九十六條第二款's lower threshold: 通達地下三層以下之各樓層.</summary>
    public const int SpecialStairBasementThreshold = -3;

    /// <summary>The applicability of every section, in the order the table prints them.</summary>
    public static IReadOnlyDictionary<ReviewTableSectionKind, ReviewTableApplicability> Derive(
        ReviewSummary summary,
        ReviewTableCaseFacts? facts = null)
    {
        if (summary is null) throw new ArgumentNullException(nameof(summary));

        var known = facts ?? ReviewTableCaseFacts.Of(summary);

        return new Dictionary<ReviewTableSectionKind, ReviewTableApplicability>
        {
            [ReviewTableSectionKind.CompartmentArea] = CompartmentArea(summary, known),
            [ReviewTableSectionKind.VerticalShaft] = VerticalShaft(summary, known),
            [ReviewTableSectionKind.SpecialStairSmokeRoom] = SpecialStairSmokeRoom(known),
            [ReviewTableSectionKind.SmokeExhaust] = SmokeExhaust(),
            [ReviewTableSectionKind.ElevatorShaft] = ElevatorShaft(known),
            [ReviewTableSectionKind.EmergencyElevatorShaft] = EmergencyElevatorShaft(known),
            [ReviewTableSectionKind.SmokeExhaustExemption] = SmokeExhaustExemption()
        };
    }

    /// <summary>What a section says when the review itself produced its results.</summary>
    public const string ReviewedReason = "本次檢討已就本節產生結果";

    /// <summary>
    /// 一、面積區劃. 第七十九條第一項 and 第八十三條 both open with 防火構造建築物, so a case that is
    /// not one is outside both and the section says so rather than printing a blank conclusion. Where
    /// the case is one — or where that was never recorded but the rules produced results anyway —
    /// what the run found is what the section prints.
    /// </summary>
    private static ReviewTableApplicability CompartmentArea(ReviewSummary summary, ReviewTableCaseFacts facts)
    {
        if (facts.IsFireResistiveConstruction == false)
        {
            return ReviewTableApplicability.NotApplicable(
                "本案非防火構造建築物，第七十九條第一項、第七十九條之一、第八十三條均以防火構造建築物為適用對象");
        }

        var rows = Rows(summary, ReviewCheckTypes.CompartmentArea) + Rows(summary, ReviewCheckTypes.AreaExemption);
        if (rows > 0) return ReviewTableApplicability.Applicable(ReviewedReason);

        return ReviewTableApplicability.Undetermined(
            "本次檢討未產生區劃面積結果，無法判斷本節是否適用；請確認檢討套件已設定區劃並重新執行檢討");
    }

    /// <summary>
    /// 二、豎道區劃. 第七十九條之二第一項 is likewise 防火構造建築物 only. A run that produced 豎道
    /// results has settled it; otherwise the 區劃用途 the run recorded is looked at, because the five
    /// agreed spellings are the very words the article lists
    /// (<c>rules/zone-use-vocabulary.md</c> §2.1).
    /// </summary>
    private static ReviewTableApplicability VerticalShaft(ReviewSummary summary, ReviewTableCaseFacts facts)
    {
        if (facts.IsFireResistiveConstruction == false)
        {
            return ReviewTableApplicability.NotApplicable(
                "本案非防火構造建築物，第七十九條之二第一項以防火構造建築物為適用對象");
        }

        if (Rows(summary, ReviewCheckTypes.VerticalCompartment) > 0)
            return ReviewTableApplicability.Applicable(ReviewedReason);

        var uses = facts.VerticalCompartmentUses;
        if (uses.Count > 0)
        {
            return ReviewTableApplicability.Applicable(string.Format(
                CultureInfo.InvariantCulture,
                "本案區劃用途有「{0}」，屬第七十九條之二第一項列舉之垂直區劃",
                string.Join("」、「", uses)));
        }

        return ReviewTableApplicability.Undetermined(string.Format(
            CultureInfo.InvariantCulture,
            "本案區劃用途未出現第七十九條之二第一項之用字（{0}），本次亦未產生豎道區劃結果；" +
            "「防火檢討_區劃用途」為自由文字欄位，未填不等於本案沒有挑空或豎道，請人工確認",
            string.Join("、", Parameters.ZoneUses.VerticalCompartments)));
    }

    /// <summary>
    /// 三、特別安全梯排煙室區劃. 第九十六條第二款 requires 「戶外安全梯<em>或</em>特別安全梯」 at
    /// 十五層以上 or 地下三層以下, and its proviso lets even those be 一般安全梯 where the storey is
    /// under 一百平方公尺. So the storey count can say the case is <em>in</em> that bracket but never
    /// that a 特別安全梯 was the one chosen — and a 特別安全梯 may be provided voluntarily in any
    /// building. Either way the answer is 資料不足 with what has to be confirmed, which is the open
    /// question of table spec §8 Q-2.
    /// </summary>
    private static ReviewTableApplicability SpecialStairSmokeRoom(ReviewTableCaseFacts facts)
    {
        var above = facts.FloorsAboveGround;
        var lowest = facts.LowestZoneFloor;

        if (above is null && lowest is null)
        {
            return ReviewTableApplicability.Undetermined(
                "模型未提供地上層數與區劃所在樓層序，無法判斷本案是否達第九十六條第二款應設戶外安全梯或" +
                "特別安全梯之樓層；本案是否設有特別安全梯請人工確認");
        }

        var inBracket = above >= SpecialStairFloorThreshold || lowest <= SpecialStairBasementThreshold;

        return ReviewTableApplicability.Undetermined(inBracket
            ? string.Format(
                CultureInfo.InvariantCulture,
                "本案{0}，達第九十六條第二款「通達十五層以上或地下三層以下之各樓層，應設置戶外安全梯或" +
                "特別安全梯」之樓層；該款得就戶外安全梯與特別安全梯擇一，但書並另有改設一般安全梯之情形，" +
                "本工具無法判斷本案採用何者，請人工確認",
                Storeys(above, lowest))
            : string.Format(
                CultureInfo.InvariantCulture,
                "本案{0}，未達第九十六條第二款應設戶外安全梯或特別安全梯之樓層；惟特別安全梯仍得自行設置，" +
                "且同條第三款另有應設情形，本工具未檢討，請人工確認",
                Storeys(above, lowest)));
    }

    /// <summary>
    /// 四、排煙設備與防煙壁區劃. 第一百條第一項第一款 reaches 「本編第六十九條第一類、第四類…第二類」,
    /// but 第六十九條 has been amended to 建築物使用類組（Ａ類至Ｉ類） and no longer has a 第一類 to
    /// 第四類 at all. Until that reading is settled (table spec §8 Q-1) nothing decides this section,
    /// and the tool states the dangling reference rather than picking one of the readings for the
    /// designer. The section's own <see cref="ReviewTableSection.Notes"/> prints the same finding
    /// against the statute.
    /// </summary>
    private static ReviewTableApplicability SmokeExhaust() => ReviewTableApplicability.Undetermined(
        "第一百條第一項第一款引「本編第六十九條第一類、第四類…第二類」，現行第六十九條已改用建築物" +
        "使用類組，條文無第一類至第四類之分類（見本節※），適用範圍須由設計者認定，本工具未判斷");

    /// <summary>
    /// 五、昇降機道區劃. 「昇降機道」 is one of the five agreed spellings of 防火檢討_區劃用途
    /// (<c>rules/zone-use-vocabulary.md</c> §2.1), so a 區劃 carrying it settles that the case has one.
    /// Its absence settles nothing: the field is free text and a 昇降機道 nobody labelled is still a
    /// 昇降機道.
    /// </summary>
    private static ReviewTableApplicability ElevatorShaft(ReviewTableCaseFacts facts) =>
        facts.HasZoneUse(Parameters.ZoneUses.ElevatorShaft)
            ? ReviewTableApplicability.Applicable(string.Format(
                CultureInfo.InvariantCulture,
                "本案區劃用途有「{0}」",
                Parameters.ZoneUses.ElevatorShaft))
            : ReviewTableApplicability.Undetermined(string.Format(
                CultureInfo.InvariantCulture,
                "本案區劃用途未出現「{0}」；「防火檢討_區劃用途」為自由文字欄位，未填不等於本案沒有昇降機道，" +
                "請人工確認",
                Parameters.ZoneUses.ElevatorShaft));

    /// <summary>
    /// 六、緊急用昇降機道區劃. 第五十五條第一款 ties 緊急用昇降機 to 建築物高度超過十層樓, so a case
    /// whose storeys are known and are not over ten is outside 第一百零七條 — the one section whose
    /// 不適用 the facts can actually establish. Over ten, 第一百零六條第二款 still exempts a building
    /// whose part above ten storeys is only 樓梯間、昇降機間、機械室… or whose storeys above ten total
    /// under 五○○平方公尺, and this tool checks neither, so that case is 資料不足 naming that 款.
    /// </summary>
    private static ReviewTableApplicability EmergencyElevatorShaft(ReviewTableCaseFacts facts)
    {
        if (facts.FloorsAboveGround is not int floors)
        {
            return ReviewTableApplicability.Undetermined(
                "模型未提供地上層數（專案資訊「防火檢討_地上層數」），無法判斷本案是否依第五十五條第一款、" +
                "第一百零六條應設緊急用昇降機，請人工確認");
        }

        if (floors <= EmergencyElevatorFloorThreshold)
        {
            return ReviewTableApplicability.NotApplicable(string.Format(
                CultureInfo.InvariantCulture,
                "本案地上 {0} 層，未超過十層樓，依第五十五條第一款、第一百零六條無應設緊急用昇降機之情形",
                floors));
        }

        return ReviewTableApplicability.Undetermined(string.Format(
            CultureInfo.InvariantCulture,
            "本案地上 {0} 層，超過十層樓，依第五十五條第一款、第一百零六條原則上應設緊急用昇降機；" +
            "惟第一百零六條第二款另有免設情形（超過十層樓之部分僅為樓梯間、昇降機間、機械室、裝飾塔、" +
            "屋頂窗及其他類似用途者，或超過十層樓各層樓地板面積之和未達五○○平方公尺者），本工具未檢討，" +
            "請人工確認",
            floors));
    }

    /// <summary>
    /// 七、免設排煙設備規定. 各類場所消防安全設備設置標準第一百九十條 is outside the data this tool
    /// checks statutes against (table spec §8 Q-4), so neither its words nor its conditions are
    /// available and the section prints the heading, the remark and the blank.
    /// </summary>
    private static ReviewTableApplicability SmokeExhaustExemption() => ReviewTableApplicability.Undetermined(
        "本節法源為各類場所消防安全設備設置標準第一百九十條，不在本工具法規核對範圍（見本節※），" +
        "條文與適用條件均未取得，請人工確認");

    private static int Rows(ReviewSummary summary, string checkType) =>
        summary.Sections
            .Where(section => string.Equals(section.CheckType, checkType, StringComparison.Ordinal))
            .Sum(section => section.Rows.Count);

    /// <summary>本案地上 N 層、最低樓層序 M — said only of what was actually recorded.</summary>
    private static string Storeys(int? above, int? lowest)
    {
        var parts = new List<string>();
        if (above is int floors)
            parts.Add(string.Format(CultureInfo.InvariantCulture, "地上 {0} 層", floors));
        if (lowest is int floor)
            parts.Add(string.Format(CultureInfo.InvariantCulture, "區劃最低樓層序 {0}", floor));
        return parts.Count == 0 ? "樓層不明" : string.Join("、", parts);
    }
}
