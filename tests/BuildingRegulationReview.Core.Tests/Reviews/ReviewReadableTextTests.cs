using System;
using BuildingRegulationReview.Application.Candidates;
using BuildingRegulationReview.Application.Reviews;
using BuildingRegulationReview.Domain.Reviews;
using BuildingRegulationReview.Domain.Rules;
using Xunit;

namespace BuildingRegulationReview.Core.Tests.Reviews;

/// <summary>
/// 檢討面板可讀性：the panel names an element by the id 依 ID 選取 takes, writes a value in the units of
/// the 條文, and puts a Chinese name to every evidence field — the UniqueIds, enum names and rule
/// field names the checks store are never what the user is asked to read.
/// </summary>
public sealed class ReviewReadableTextTests
{
    /// <summary>Element 282773: the tail of a UniqueId is the element id in hexadecimal (0x45095).</summary>
    private const string CurtainWall = "0a1b2c3d-4e5f-6789-abcd-ef0123456789-00045095";

    /// <summary>Element 282774.</summary>
    private const string Panel = "0a1b2c3d-4e5f-6789-abcd-ef0123456789-00045096";

    [Fact]
    public void A_UniqueId_reads_as_the_element_id_Revit_shows()
    {
        Assert.Equal("282773", ReviewElementReference.ElementIdOf(CurtainWall));
        Assert.Equal("282773", ReviewElementReference.Describe(CurtainWall));
    }

    [Fact]
    public void A_short_tail_is_still_an_element_id()
    {
        Assert.Equal("282773", ReviewElementReference.ElementIdOf("0a1b2c3d-4e5f-6789-abcd-ef0123456789-45095"));
    }

    /// <summary>A zone id is a plain GUID, not a UniqueId: it must never be read as an element.</summary>
    [Fact]
    public void A_plain_guid_is_not_an_element_id()
    {
        const string zone = "0a1b2c3d-4e5f-6789-abcd-ef0123456789";
        Assert.Null(ReviewElementReference.ElementIdOf(zone));
        Assert.Equal(zone, ReviewElementReference.Describe(zone));
        Assert.Equal(zone, ReviewElementReference.InText(zone));
    }

    [Fact]
    public void A_list_of_ids_is_cut_short_but_still_says_how_many_there_are()
    {
        var many = new string[ReviewElementReference.ListLimit + 5];
        for (var i = 0; i < many.Length; i++) many[i] = $"0a1b2c3d-4e5f-6789-abcd-ef0123456789-{i + 1:x8}";

        var text = ReviewElementReference.DescribeMany(many);
        Assert.StartsWith("1、2、3", text);
        Assert.Contains($"共 {many.Length} 個", text);
        Assert.DoesNotContain("0a1b2c3d", text);
    }

    [Fact]
    public void No_ids_reads_as_a_dash() => Assert.Equal("—", ReviewElementReference.DescribeMany(null));

    [Fact]
    public void A_comma_separated_list_reads_as_element_ids() =>
        Assert.Equal("282773、282774", ReviewElementReference.DescribeList(CurtainWall + "," + Panel));

    [Fact]
    public void A_UniqueId_inside_a_sentence_is_replaced_by_its_element_id() =>
        Assert.Equal("區劃牆（Id 282773）不是直線牆",
            ReviewElementReference.InText($"區劃牆（Id {CurtainWall}）不是直線牆"));

    [Fact]
    public void A_quantity_reads_in_the_unit_of_the_clause()
    {
        Assert.Equal("1,500 ㎡", ReviewValueText.Format(ReviewValue.Quantity(1500, ReviewUnit.SquareMeter)));
        Assert.Equal("120 分鐘", ReviewValueText.Format(ReviewValue.Quantity(120, ReviewUnit.Minute)));
        Assert.Equal("0.9 m", ReviewValueText.Format(ReviewValue.Quantity(0.1 + 0.2 + 0.6, ReviewUnit.Meter)));
        Assert.Equal("7 個", ReviewValueText.Format(ReviewValue.Quantity(7, ReviewUnit.Count)));
        Assert.Equal("9", ReviewValueText.Format(ReviewValue.Quantity(9, ReviewUnit.None)));
    }

    /// <summary>
    /// Four decimals, so a length that misses the 900 mm 但書 by a millimetre still reads as a miss
    /// rather than being rounded up into a pass.
    /// </summary>
    [Fact]
    public void A_length_keeps_enough_decimals_to_show_a_near_miss() =>
        Assert.Equal("0.8996 m", ReviewValueText.Format(ReviewValue.Quantity(0.8996, ReviewUnit.Meter)));

    [Fact]
    public void A_flag_and_an_absent_value_read_as_words()
    {
        Assert.Equal("是", ReviewValueText.Format(ReviewValue.OfBoolean(true)));
        Assert.Equal("否", ReviewValueText.Format(ReviewValue.OfBoolean(false)));
        Assert.Equal("—", ReviewValueText.Format(null));
        Assert.Equal("（空白）", ReviewValueText.Format(ReviewValue.OfText(string.Empty)));
    }

    [Fact]
    public void An_evidence_field_the_checks_record_has_a_Chinese_name()
    {
        Assert.Equal("交接帶內嵌板數", ReviewFieldText.Label("junction.panelCount"));
        Assert.Equal("讀取的參數", ReviewFieldText.Label("provided.parameter"));
        Assert.Equal("Revit 標示面積", ReviewFieldText.Label("area.revit"));
    }

    /// <summary>
    /// B-06: 相關元素 shows ElementIds, so no label in that section may promise a UniqueId. The rule
    /// authors' own names still say UniqueId — they are read in <c>RuleFieldCatalog</c>, not here.
    /// </summary>
    [Theory]
    [InlineData("opening.hostUniqueId", "Host 牆")]
    [InlineData("junction.curtainWallUniqueId", "帷幕牆")]
    [InlineData("junction.hostUniqueId", "區劃牆或區劃樓地板")]
    [InlineData("shaft.elementUniqueId", "受檢防火設備（門窗或嵌板）")]
    public void An_element_field_is_labelled_without_the_words_UniqueId(string field, string label)
    {
        Assert.Equal(label, ReviewFieldText.Label(field));
        Assert.DoesNotContain("UniqueId", ReviewFieldText.Label(field));
        Assert.Contains("UniqueId", RuleFieldCatalog.Default.Find(field)!.Description);
    }

    /// <summary>A rule field describes itself in the catalog, so the panel never repeats the wording.</summary>
    [Fact]
    public void A_rule_field_is_named_by_the_catalog()
    {
        Assert.Equal("設計／認證防火時效", ReviewFieldText.Label("element.providedFireRating"));
        Assert.Equal("區劃面積", ReviewFieldText.Label("zone.area"));
    }

    [Fact]
    public void A_source_field_says_which_field_it_answers_for() =>
        Assert.Equal("區劃用途（來源）", ReviewFieldText.Label("source[zone.use]"));

    [Fact]
    public void An_Area_part_names_the_Area_by_its_element_id() =>
        Assert.Equal("Area 282773 的Revit 標示面積", ReviewFieldText.Label($"area.part[{CurtainWall}].revit"));

    /// <summary>A field nobody knows stays visible, unlabelled rather than hidden.</summary>
    [Fact]
    public void An_unknown_field_is_shown_as_it_is()
    {
        Assert.Equal("future.thing", ReviewFieldText.Label("future.thing"));
        Assert.False(ReviewFieldText.IsKnown("future.thing"));
    }

    [Fact]
    public void An_enum_name_stored_as_evidence_reads_as_words()
    {
        Assert.Equal("參數未填寫", ReviewFieldText.Value("provided.kind", ReviewValue.OfText("Missing")));
        Assert.Equal("牆", ReviewFieldText.Value("source.category", ReviewValue.OfText("Walls")));
        Assert.Equal("區劃牆與帷幕牆交接（水平）", ReviewFieldText.Value("junction.kind", ReviewValue.OfText("WallToCurtainWall")));
        Assert.Equal("管道間維修門之防火時效", ReviewFieldText.Value("shaft.requirement", ReviewValue.OfText("ShaftDoorRating")));
    }

    /// <summary>
    /// C-18、C-15：空間關係與它的疑義都是存進證據的 enum 名字，每一個都要有中文。少一個就是在明細
    /// 的「無法判定空間關係的原因」那一行印出 <c>BoundaryCrossed</c>。
    /// </summary>
    [Fact]
    public void Every_spatial_relation_and_ambiguity_reads_as_words()
    {
        Assert.Equal("跨越區劃邊界", ReviewFieldText.Value("candidate.relation", ReviewValue.OfText("Crossing")));
        Assert.Equal("構件中心線跨越區劃邊界，區劃內外各有一段",
            ReviewFieldText.Value("candidate.ambiguity", ReviewValue.OfText("BoundaryCrossed")));

        foreach (var name in Enum.GetNames(typeof(CandidateAmbiguityKind)))
            Assert.NotEqual(name, ReviewFieldText.Value("candidate.ambiguity", ReviewValue.OfText(name)));
        foreach (var name in Enum.GetNames(typeof(ZoneRelationKind)))
            Assert.NotEqual(name, ReviewFieldText.Value("candidate.relation", ReviewValue.OfText(name)));
    }

    [Fact]
    public void A_flags_enum_reads_as_a_list_of_what_is_missing() =>
        Assert.Equal("無法區劃分隔（防火檢討_無法區劃分隔）、區劃用途類組（防火檢討_用途類組）",
            ReviewFieldText.Value("article79_1.gaps", ReviewValue.OfText("CannotBeSubdivided, UseGroup")));

    /// <summary>A result stored before 用途類組 moved to the 區劃 still reads.</summary>
    [Fact]
    public void A_gap_stored_under_the_old_name_still_reads() =>
        Assert.Equal("建築物使用類組",
            ReviewFieldText.Value("article79_1.gaps", ReviewValue.OfText("BuildingUse")));

    [Fact]
    public void An_evidence_list_of_elements_reads_as_element_ids() =>
        Assert.Equal("282773、282774", ReviewFieldText.Value("junction.panels", ReviewValue.OfText(CurtainWall + "," + Panel)));

    /// <summary>The six numbers of <c>junction.placement</c> are where the junction is, not a CSV row.</summary>
    [Fact]
    public void A_junction_placement_reads_as_a_position()
    {
        Assert.Equal("交點 (12.5, 4.79)，高程 28～31.5 m",
            ReviewFieldText.Value("junction.placement", ReviewValue.OfText("12.5,4.79,12.5,4.79,28,31.5")));
        Assert.Equal("平面 (12.5, 4.79)～(18.5, 4.79)，高程 28～31.5 m",
            ReviewFieldText.Value("junction.placement", ReviewValue.OfText("12.5,4.79,18.5,4.79,28,31.5")));
    }

    /// <summary>A gap list is written in field names; the panel answers in the words of the 條文.</summary>
    [Fact]
    public void A_rule_gap_names_the_field_in_Chinese() =>
        Assert.Equal("設計／認證防火時效 未設定、區劃用途 未設定",
            ReviewFieldText.Value("rule.gaps", ReviewValue.OfText("element.providedFireRating 未設定、zone.use 未設定")));

    [Fact]
    public void Humanize_leaves_a_name_nobody_knows_alone() =>
        Assert.Equal("讀不到 future.thing", ReviewFieldText.Humanize("讀不到 future.thing"));

    /// <summary>
    /// Spec 12.1 統一精度: a 圖說 prints every area to the same number of decimals, trailing zeros and
    /// all, where the 檢討表 keeps the value as measured.
    /// </summary>
    [Fact]
    public void A_drawing_prints_a_fixed_number_of_decimals()
    {
        Assert.Equal("150.00", ReviewValueText.Fixed(150, 2));
        Assert.Equal("150.00", ReviewValueText.Fixed(149.99834, 2));
        Assert.Equal("1,480", ReviewValueText.Fixed(1480.456, 0));
        Assert.Equal("1,480.5", ReviewValueText.Fixed(1480.456, 1));
    }

    [Fact]
    public void The_table_still_shows_the_value_as_measured()
    {
        // The two rules sit side by side on purpose: on screen a column can be widened, on paper it
        // cannot.
        Assert.Equal("149.9983", ReviewValueText.Number(149.99834));
        Assert.Equal("150.00", ReviewValueText.Fixed(149.99834, 2));
    }

    [Fact]
    public void A_fixed_quantity_keeps_its_unit()
    {
        Assert.Equal("1,500.00 ㎡", ReviewValueText.Format(ReviewValue.Quantity(1500, ReviewUnit.SquareMeter), 2));
        Assert.Equal("60.0 分鐘", ReviewValueText.Format(ReviewValue.Quantity(60, ReviewUnit.Minute), 1));
    }

    [Fact]
    public void Nothing_but_a_quantity_has_a_precision_to_unify()
    {
        Assert.Equal("是", ReviewValueText.Format(ReviewValue.OfBoolean(true), 2));
        Assert.Equal("RC-200", ReviewValueText.Format(ReviewValue.OfText("RC-200"), 2));
        Assert.Equal(ReviewValueText.None, ReviewValueText.Format(null, 2));
    }

    [Fact]
    public void More_decimals_than_a_drawing_can_mean_are_refused() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => ReviewValueText.Fixed(150, ReviewValueText.MaxFixedDecimals + 1));

    /// <summary>
    /// <see cref="ReviewValueText.Fixed"/> exists because a sheet cannot be corrected once it is
    /// issued, which makes it the last place NaN or ∞ should be allowed to print.
    /// </summary>
    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void ADrawingNeverPrintsANumberThatIsNotFinite(double number)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => ReviewValueText.Fixed(number, 2));
    }
}
