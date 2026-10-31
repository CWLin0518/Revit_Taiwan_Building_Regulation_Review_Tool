using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;

namespace BuildingRegulationReview.Application.Documentation;

/// <summary>
/// What a project offers the two <see cref="DocumentationSettings"/> fields that are a choice out of
/// the project rather than a number: the Title Blocks and the legend's View Templates, as the
/// adapter read them, together with what the project can host a legend in.
/// </summary>
/// <remarks>
/// <para>
/// This is the dropdown's contents, and the reason it is a type of its own is that both adapters
/// need it: the panel fills two combo boxes from it and <c>fire_review_document_check</c> hands the
/// same two lists to an agent, which otherwise would have to name a Title Block blind (AGENT.md
/// 原則 1). It carries no decision — which one a name resolves to is
/// <see cref="SheetTitleBlockChoice"/>'s and <see cref="LegendTemplateChoice"/>'s answer, and the
/// use case asks them again, so an option offered here is never a promise.
/// </para>
/// <para>
/// <see cref="LegendTemplates"/> is deliberately every template of either kind, not only the ones
/// that apply to the host this project will use: <see cref="ForHost"/> narrows it for the dropdown,
/// and the warning a user needs when they name a Legend template for a Drafting View is
/// <see cref="LegendTemplateChoice"/>'s to write and needs the whole list to write it.
/// </para>
/// </remarks>
public sealed class DocumentationChoices
{
    public DocumentationChoices(
        IEnumerable<SheetTitleBlockOption>? titleBlocks = null,
        IEnumerable<LegendTemplateOption>? legendTemplates = null,
        LegendHostAvailability legendHosts = default)
    {
        TitleBlocks = new ReadOnlyCollection<SheetTitleBlockOption>(
            (titleBlocks ?? Array.Empty<SheetTitleBlockOption>()).Where(option => option is not null).ToList());
        LegendTemplates = new ReadOnlyCollection<LegendTemplateOption>(
            (legendTemplates ?? Array.Empty<LegendTemplateOption>()).Where(option => option is not null).ToList());
        LegendHosts = legendHosts;

        // Decided once, here, rather than on every read: this type never changes after it is built,
        // and the panel asks for the host and the filtered list four times while filling two
        // dropdowns.
        LegendHost = LegendTemplateChoice.Decide(null, LegendHosts, LegendTemplates).Host;
        ForHost = new ReadOnlyCollection<LegendTemplateOption>(
            LegendHost is LegendHostKind host
                ? LegendTemplates.Where(option => option.Host == host).ToList()
                : new List<LegendTemplateOption>());
    }

    /// <summary>
    /// A project that offers nothing — what the panel shows before it has read the model, and what a
    /// project with no Title Block and no legend view really does offer.
    /// </summary>
    public static DocumentationChoices Empty => new DocumentationChoices();

    /// <summary>
    /// Every Title Block type the project holds, spelled 「家族名 : 類型名」 as
    /// <c>DocumentationSettings.TitleBlockTypeName</c> expects them.
    /// </summary>
    public IReadOnlyList<SheetTitleBlockOption> TitleBlocks { get; }

    /// <summary>Every View Template that could apply to a legend, of either host kind.</summary>
    public IReadOnlyList<LegendTemplateOption> LegendTemplates { get; }

    /// <summary>What the project can host a legend in.</summary>
    public LegendHostAvailability LegendHosts { get; }

    /// <summary>
    /// The kind of view this project's legend will be drawn in; null when it can host neither kind
    /// and there is therefore no template worth offering.
    /// </summary>
    /// <remarks>
    /// Asked of <see cref="LegendTemplateChoice"/> rather than worked out from
    /// <see cref="LegendHosts"/> here, so that the host the dropdown filters by cannot drift from
    /// the host the run will actually use (AGENT.md 原則 4).
    /// </remarks>
    public LegendHostKind? LegendHost { get; }

    /// <summary>
    /// The templates worth offering for a field whose value will be applied to
    /// <see cref="LegendHost"/>: those belonging to that kind of view, in the order the adapter read
    /// them. Empty when the project can host no legend at all.
    /// </summary>
    public IReadOnlyList<LegendTemplateOption> ForHost { get; }

    public override string ToString() => string.Format(
        CultureInfo.InvariantCulture,
        "圖框 {0} 種；圖例樣板 {1} 種（可用於{2} {3} 種）",
        TitleBlocks.Count,
        LegendTemplates.Count,
        LegendHost is LegendHostKind host ? LegendHostKindText.Describe(host) : "（無可用的圖例視圖）",
        ForHost.Count);
}
