using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;

namespace BuildingRegulationReview.Application.Documentation;

/// <summary>
/// The seven sections of the 防火區劃檢討表, in the order the submitted table prints them
/// (SPEC §12.2, <c>rules/compartment-review-table.md</c> §3.2). The value is the section number.
/// </summary>
public enum ReviewTableSectionKind
{
    /// <summary>一、面積區劃 — 第七十九條、第七十九條之一、第八十三條.</summary>
    CompartmentArea = 1,

    /// <summary>二、豎道區劃 — 第七十九條之二.</summary>
    VerticalShaft = 2,

    /// <summary>三、特別安全梯排煙室區劃 — 第九十七條第三款第一目.</summary>
    SpecialStairSmokeRoom = 3,

    /// <summary>四、排煙設備與防煙壁區劃 — 第一百條第一款.</summary>
    SmokeExhaust = 4,

    /// <summary>五、昇降機道區劃 — 建築設備編第一百十條第二、三款.</summary>
    ElevatorShaft = 5,

    /// <summary>六、緊急用昇降機道區劃 — 第一百零七條第一款第二目、第三款.</summary>
    EmergencyElevatorShaft = 6,

    /// <summary>七、免設排煙設備規定 — 各類場所消防安全設備設置標準第一百九十條.</summary>
    SmokeExhaustExemption = 7
}

/// <summary>
/// The fixed half of a section: what it is called, what statute it rests on, that statute's own
/// words, the symbol the plan draws it with, and whether the tool decides it. None of this depends
/// on a run, so it is one shared instance per section rather than rebuilt per sheet.
/// </summary>
public sealed class ReviewTableSectionDefinition
{
    internal ReviewTableSectionDefinition(
        ReviewTableSectionKind kind,
        string title,
        string legalReference,
        ReviewTableSectionSource source,
        ReviewTableSymbol symbol,
        IEnumerable<ReviewTableClause> clauses,
        IEnumerable<string>? notes = null)
    {
        Kind = kind;
        Title = title;
        LegalReference = legalReference;
        Source = source;
        Symbol = symbol;
        Clauses = new ReadOnlyCollection<ReviewTableClause>(clauses.ToList());
        Notes = new ReadOnlyCollection<string>((notes ?? Array.Empty<string>()).ToList());
    }

    public ReviewTableSectionKind Kind { get; }

    public int Ordinal => (int)Kind;

    /// <summary>「一、」…「七、」.</summary>
    public string OrdinalText => ReviewTableSections.OrdinalText(Kind);

    public string Title { get; }

    /// <summary>The statute, spelled the way the submitted table spells it.</summary>
    public string LegalReference { get; }

    public ReviewTableSectionSource Source { get; }

    /// <summary>The section's default symbol; the settings may give it a fill pattern.</summary>
    public ReviewTableSymbol Symbol { get; }

    /// <summary>The statute's own words, verbatim, clause by clause.</summary>
    public IReadOnlyList<ReviewTableClause> Clauses { get; }

    /// <summary>
    /// What the table has to say about the statute itself rather than about this case — the seventh
    /// section's 條文 is outside what this tool can quote, and saying so beats printing nothing.
    /// </summary>
    public IReadOnlyList<string> Notes { get; }

    public string HeadingText => OrdinalText + Title + "［" + LegalReference + "］";

    public override string ToString() => HeadingText;
}

/// <summary>
/// The seven sections' fixed text: titles, statutes and the statutes' own words.
/// </summary>
/// <remarks>
/// <para>
/// Every <c>Clause</c> body here is the current statute <em>verbatim</em>, taken from the
/// <c>taiwan-building-code</c> MCP and checked against it on 2026-11-04 (the differences from the
/// draft Excel are listed in <c>rules/compartment-review-table.md</c> §2, twenty-one of them). Two
/// of those differences are the reason this is a table of constants and not a paraphrase: the draft
/// carried the pre-amendment wording of 第七十九條 (「防火牆、防火樓板及甲種防火門窗」), and it wrote
/// 第七十九條之二's 「昇降機道」 as 「昇降機間」 — 第一條第四十六款 and 第四十七款 define those as
/// different spaces, and it is the 機道 that has to be compartmented.
/// </para>
/// <para>
/// Nothing here may be reworded to read better, abbreviated, or re-punctuated: a 送審 table whose
/// statute does not match the statute is wrong on its face. Where a 款 cannot be read without the
/// 本文 that introduces it, the 本文 is quoted as its own clause rather than spliced into the 款.
/// </para>
/// </remarks>
public static class ReviewTableSections
{
    /// <summary>How many sections the table has — always all of them (table spec §3.3).</summary>
    public const int Count = 7;

    /// <summary>What a manual section prints instead of a conclusion (table spec §5.2).</summary>
    public const string ManualVerdictText = "◎本案人工確認：________";

    private static readonly string[] Ordinals = { "一、", "二、", "三、", "四、", "五、", "六、", "七、" };

    public static string OrdinalText(ReviewTableSectionKind kind)
    {
        if (!Enum.IsDefined(typeof(ReviewTableSectionKind), kind)) throw new ArgumentOutOfRangeException(nameof(kind));

        return Ordinals[(int)kind - 1];
    }

    private static readonly IReadOnlyList<ReviewTableSectionDefinition> Definitions = Build();

    /// <summary>The seven sections in printing order.</summary>
    public static IReadOnlyList<ReviewTableSectionDefinition> All => Definitions;

    public static ReviewTableSectionDefinition Definition(ReviewTableSectionKind kind)
    {
        if (!Enum.IsDefined(typeof(ReviewTableSectionKind), kind)) throw new ArgumentOutOfRangeException(nameof(kind));

        return Definitions[(int)kind - 1];
    }

    /// <summary>The kinds the tool decides itself — the first two sections (table spec §3.2).</summary>
    public static IEnumerable<ReviewTableSectionKind> AutomaticKinds => All
        .Where(definition => definition.Source == ReviewTableSectionSource.Automatic)
        .Select(definition => definition.Kind);

    private static IReadOnlyList<ReviewTableSectionDefinition> Build()
    {
        var definitions = new[]
        {
            new ReviewTableSectionDefinition(
                ReviewTableSectionKind.CompartmentArea,
                "面積區劃",
                "建築設計施工編第七十九條、第七十九條之一、第八十三條",
                ReviewTableSectionSource.Automatic,
                ReviewTableSymbol.Named("單線框"),
                new[]
                {
                    new ReviewTableClause(
                        "第七十九條第一項",
                        "防火構造建築物總樓地板面積在一、五○○平方公尺以上者，應按每一、五○○平方公尺，以具有一小時以上防火時效之牆壁、防火門窗等防火設備與該處防火構造之樓地板區劃分隔。防火設備並應具有一小時以上之阻熱性。"),
                    new ReviewTableClause(
                        "第七十九條第二項",
                        "前項應予區劃範圍內，如備有效自動滅火設備者，得免計算其有效範圍樓地面板面積之二分之一。"),
                    new ReviewTableClause(
                        "第七十九條之一第一項",
                        "防火構造建築物供左列用途使用，無法區劃分隔部分，以具有一小時以上防火時效之牆壁、防火門窗等防火設備與該處防火構造之樓地板自成一個區劃者，不受前條第一項之限制：一、建築物使用類組為Ａ－１組或Ｄ－２組之觀眾席部分。二、建築物使用類組為Ｃ類之生產線部分、Ｄ－３組或Ｄ－４組之教室、體育館、零售市場、停車空間及其他類似用途建築物。"),
                    new ReviewTableClause(
                        "第七十九條之一第二項",
                        "前項之防火設備應具有一小時以上之阻熱性。"),
                    new ReviewTableClause(
                        "第八十三條本文",
                        "建築物自第十一層以上部分，除依第七十九條之二規定之垂直區劃外，應依左列規定區劃："),
                    new ReviewTableClause(
                        "第八十三條第一款",
                        "樓地板面積超過一○○平方公尺，應按每一○○平方公尺範圍內，以具有一小時以上防火時效之牆壁、防火門窗等防火設備與各該樓層防火構造之樓地板形成區劃分隔。但建築物使用類組Ｈ–２組使用者，區劃面積得增為二○○平方公尺。"),
                    new ReviewTableClause(
                        "第八十三條第二款",
                        "自地板面起一‧二公尺以上之室內牆面及天花板均使用耐燃一級材料裝修者，得按每二○○平方公尺範圍內，以具有一小時以上防火時效之牆壁、防火門窗等防火設備與各該樓層防火構造之樓地板區劃分隔；供建築物使用類組Ｈ–２組使用者，區劃面積得增為四○○平方公尺。"),
                    new ReviewTableClause(
                        "第八十三條第三款",
                        "室內牆面及天花板（包括底材）均以耐燃一級材料裝修者，得按每五○○平方公尺範圍內，以具有一小時以上防火時效之牆壁、防火門窗等防火設備與各該樓層防火構造之樓地板區劃分隔。"),
                    new ReviewTableClause(
                        "第八十三條第四款",
                        "前三款區劃範圍內，如備有效自動滅火設備者得免計算其有效範圍樓地面板面積之二分之一。"),
                    new ReviewTableClause(
                        "第八十三條第五款",
                        "第一款至第三款之防火門窗等防火設備應具有一小時以上之阻熱性。")
                }),

            new ReviewTableSectionDefinition(
                ReviewTableSectionKind.VerticalShaft,
                "豎道區劃",
                "建築設計施工編第七十九條之二",
                ReviewTableSectionSource.Automatic,
                ReviewTableSymbol.Named("斜線網"),
                new[]
                {
                    new ReviewTableClause(
                        "第一項",
                        "防火構造建築物內之挑空部分、昇降階梯間、安全梯之樓梯間、昇降機道、垂直貫穿樓板之管道間及其他類似部分，應以具有一小時以上防火時效之牆壁、防火門窗等防火設備與該處防火構造之樓地板形成區劃分隔。昇降機道裝設之防火設備應具有遮煙性能。管道間之維修門並應具有一小時以上防火時效及遮煙性能。"),

                    // 第一項末兩句印了義務（昇降機道的防火設備要有遮煙性能），第二項整項就是這句話的
                    // 兩種免除。只印義務不印免除，等於要設計者去證明一件法規已經放寬的事（code review I-4）。
                    new ReviewTableClause(
                        "第二項",
                        "前項昇降機道前設有昇降機間且併同區劃者，昇降機間出入口裝設具有遮煙性能之防火設備時，昇降機道出入口得免受應裝設具遮煙性能防火設備之限制；昇降機間出入口裝設之門非防火設備但開啟後能自動關閉且具有遮煙性能時，昇降機道出入口之防火設備得免受應具遮煙性能之限制。"),
                    new ReviewTableClause(
                        "第三項本文",
                        "挑空符合下列情形之一者，得不受第一項之限制："),
                    new ReviewTableClause(
                        "第三項第一款",
                        "避難層通達直上層或直下層之挑空、樓梯及其他類似部分，其室內牆面與天花板以耐燃一級材料裝修者。"),
                    new ReviewTableClause(
                        "第三項第二款",
                        "連跨樓層數在三層以下，且樓地板面積在一千五百平方公尺以下之挑空、樓梯及其他類似部分。")
                }),

            new ReviewTableSectionDefinition(
                ReviewTableSectionKind.SpecialStairSmokeRoom,
                "特別安全梯排煙室區劃",
                "建築設計施工編第九十七條第三款第一目",
                ReviewTableSectionSource.Manual,
                ReviewTableSymbol.Named("交叉網"),
                new[]
                {
                    new ReviewTableClause("本文", "安全梯之構造，依下列規定："),
                    new ReviewTableClause("第三款", "特別安全梯之構造："),
                    new ReviewTableClause(
                        "第三款第一目",
                        "樓梯間及排煙室之四週牆壁除外牆依前章規定外，應具有一小時以上防火時效，其天花板及牆面之裝修，應為耐燃一級材料。管道間之維修孔，並不得開向樓梯間。")
                }),

            new ReviewTableSectionDefinition(
                ReviewTableSectionKind.SmokeExhaust,
                "排煙設備與防煙壁區劃",
                "建築設計施工編第一百條第一項、第二項",
                ReviewTableSectionSource.Manual,
                ReviewTableSymbol.Named("粗虛線"),
                new[]
                {
                    new ReviewTableClause(
                        "第一項本文",
                        "左列建築物應設置排煙設備。但樓梯間、昇降機間及其他類似部份，不在此限："),
                    new ReviewTableClause(
                        "第一項第一款",
                        "供本編第六十九條第一類、第四類使用及第二類之養老院、兒童福利設施之建築物，其每層樓地板面積超過五○○平方公尺者。但每一○○平方公尺以內以分間牆或以防煙壁區劃分隔者，不在此限。"),
                    new ReviewTableClause(
                        "第一項第二款",
                        "本編第一條第三十一款第三目所規定之無窗戶居室。"),
                    new ReviewTableClause(
                        "第二項",
                        "前項第一款之防煙壁，係指以不燃材料建造之垂壁，自天花板下垂五十公分以上。")
                },
                new[]
                {
                    "本款引「本編第六十九條第一類、第四類…第二類」，惟現行第六十九條已改用建築物使用類組（Ａ類至Ｉ類），條文無第一類至第四類之分類，屬懸空引用，適用範圍須由設計者認定（規格 §8 Q-1）。",
                    "第一項第二款引「本編第一條第三十一款第三目」，惟現行第一條第三十一款為防火時效之定義，無窗戶居室列於第三十五款第三目，亦屬懸空引用，適用範圍須由設計者認定（規格 §8 Q-1）。"
                }),

            new ReviewTableSectionDefinition(
                ReviewTableSectionKind.ElevatorShaft,
                "昇降機道區劃",
                "建築設備編第一百十條第二款、第三款",
                ReviewTableSectionSource.Manual,
                ReviewTableSymbol.Named("實心"),
                new[]
                {
                    new ReviewTableClause("本文", "供昇降機廂上下運轉之昇降機道，應依下列規定："),
                    new ReviewTableClause("第二款", "同一昇降機道內所裝機廂數，不得超過四部。"),
                    new ReviewTableClause(
                        "第三款",
                        "除出入門及通風孔外，昇降機道四周應為防火構造之密閉牆壁，且有足夠強度以支承機廂及平衡錘之導軌。")
                }),

            new ReviewTableSectionDefinition(
                ReviewTableSectionKind.EmergencyElevatorShaft,
                "緊急用昇降機道區劃",
                "建築設計施工編第一百零七條第一款第二目、第三款",
                ReviewTableSectionSource.Manual,
                ReviewTableSymbol.Named("雙線框"),
                new[]
                {
                    new ReviewTableClause(
                        "本文",
                        "緊急用昇降機之構造除本編第二章第十二節及建築設備編對昇降機有關機廂、昇降機道、機械間安全裝置、結構計算等之規定外，並應依下列規定："),
                    new ReviewTableClause("第一款", "機間："),
                    new ReviewTableClause(
                        "第一款第二目",
                        "四周應為具有一小時以上防火時效之牆壁及樓板，其天花板及牆裝修，應使用耐燃一級材料。"),
                    new ReviewTableClause(
                        "第三款",
                        "昇降機道應每二部昇降機以具有一小時以上防火時效之牆壁隔開。但連接機間之出入口部分及連接機械間之鋼索、電線等周圍，不在此限。")
                }),

            new ReviewTableSectionDefinition(
                ReviewTableSectionKind.SmokeExhaustExemption,
                "免設排煙設備規定",
                "各類場所消防安全設備設置標準第一百九十條",
                ReviewTableSectionSource.Manual,
                ReviewTableSymbol.None,
                Array.Empty<ReviewTableClause>(),
                new[]
                {
                    "本條屬各類場所消防安全設備設置標準，不在本工具法規核對範圍（僅含建築技術規則各編），條文未核對，本節僅印標題與人工確認欄位（規格 §8 Q-4）。"
                })
        };

        if (definitions.Length != Count)
            throw new InvalidOperationException("檢討表固定七節。");

        for (var index = 0; index < definitions.Length; index++)
        {
            if (definitions[index].Ordinal != index + 1)
                throw new InvalidOperationException(string.Format(
                    CultureInfo.InvariantCulture,
                    "第 {0} 個定義的節次是 {1}，與印製順序不符。",
                    index + 1,
                    definitions[index].Ordinal));
        }

        return new ReadOnlyCollection<ReviewTableSectionDefinition>(definitions);
    }
}
