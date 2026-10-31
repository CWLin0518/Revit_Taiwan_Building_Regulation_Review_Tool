using System;
using System.Collections.Generic;
using BuildingRegulationReview.Application.ReviewPackages;
using BuildingRegulationReview.Domain.ReviewPackages;
using Xunit;

namespace BuildingRegulationReview.Core.Tests.ReviewPackages;

public sealed class ReviewPackageTests
{
    [Fact]
    public void Constructor_rejects_missing_required_identity()
    {
        Assert.Throws<ArgumentException>(() => new ReviewPackage(Guid.Empty, "view", "level", "scheme"));
        Assert.Throws<ArgumentException>(() => new ReviewPackage(Guid.NewGuid(), " ", "level", "scheme"));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ReviewPackage(Guid.NewGuid(), "view", "level", "scheme", boundaryRevision: -1));
    }

    [Fact]
    public void Constructor_normalizes_optional_ids_and_collections()
    {
        var package = new ReviewPackage(Guid.NewGuid(), " view ", " level ", " scheme ",
            legendViewUniqueIds: new[] { " legend-1 ", "legend-1", "", "legend-2" });

        Assert.Equal("view", package.SourceFloorPlanUniqueId);
        Assert.Null(package.AreaPlanUniqueId);
        Assert.Equal(new[] { "legend-1", "legend-2" }, package.LegendViewUniqueIds);
        Assert.Equal(ReviewPackage.CurrentSchemaVersion, package.SchemaVersion);
    }

    [Fact]
    public void With_drafting_view_records_the_identity_and_keeps_everything_else()
    {
        // Spec 10.5 item 5: the UniqueId is the 唯一識別 that survives a rename, so the write-back
        // records it on the package rather than hoping to find the view by name next time.
        var original = new ReviewPackage(Guid.NewGuid(), "source", "level", "scheme", "area",
            legendViewUniqueIds: new[] { "legend-a" }, sheetUniqueId: "sheet", boundaryRevision: 3);

        var updated = original.WithDraftingView(" drafting-1 ");

        Assert.Equal("drafting-1", updated.DraftingViewUniqueId);
        Assert.Equal(original.PackageId, updated.PackageId);
        Assert.Equal(original.AreaPlanUniqueId, updated.AreaPlanUniqueId);
        Assert.Equal(original.LegendViewUniqueIds, updated.LegendViewUniqueIds);
        Assert.Equal(original.SheetUniqueId, updated.SheetUniqueId);
        Assert.Equal(original.BoundaryRevision, updated.BoundaryRevision);
        Assert.Equal(original.Status, updated.Status);
    }

    [Fact]
    public void With_drafting_view_rejects_an_identity_that_is_not_one()
    {
        var package = new ReviewPackage(Guid.NewGuid(), "source", "level", "scheme", "area");

        Assert.Throws<ArgumentException>(() => package.WithDraftingView("  "));
    }

    [Fact]
    public void With_legend_views_replaces_the_list_and_keeps_everything_else()
    {
        // Spec 12.2 / P4-T04: LegendUpdatePlan has already decided which ids the package keeps —
        // including the ones it should stop remembering — so the whole list is replaced. A package
        // that could only ever add would carry every cancelled run's legend for ever.
        var original = new ReviewPackage(Guid.NewGuid(), "source", "level", "scheme", "area", "draft",
            new[] { "legend-a", "legend-b" }, "sheet", boundaryRevision: 3);

        var updated = original.WithLegendViews(new[] { " legend-c ", "legend-c", "", "legend-a" });

        Assert.Equal(new[] { "legend-c", "legend-a" }, updated.LegendViewUniqueIds);
        Assert.Equal(original.PackageId, updated.PackageId);
        Assert.Equal(original.DraftingViewUniqueId, updated.DraftingViewUniqueId);
        Assert.Equal(original.SheetUniqueId, updated.SheetUniqueId);
        Assert.Equal(original.BoundaryRevision, updated.BoundaryRevision);
        Assert.Equal(original.Status, updated.Status);
    }

    [Fact]
    public void With_legend_views_accepts_nothing_because_forgetting_a_deleted_legend_is_the_point()
    {
        var original = new ReviewPackage(Guid.NewGuid(), "source", "level", "scheme", "area",
            legendViewUniqueIds: new[] { "legend-a" });

        Assert.Empty(original.WithLegendViews(null).LegendViewUniqueIds);
        Assert.Empty(original.WithLegendViews(Array.Empty<string>()).LegendViewUniqueIds);
    }

    [Fact]
    public void With_sheet_records_the_identity_and_keeps_everything_else()
    {
        // Spec 12.4「重跑不新增重複 Sheet」: the sheet is found by UniqueId next run, so a user who
        // renamed or renumbered it keeps their name and the package keeps the sheet.
        var original = new ReviewPackage(Guid.NewGuid(), "source", "level", "scheme", "area", "draft",
            new[] { "legend-a" }, boundaryRevision: 3);

        var updated = original.WithSheet(" sheet-1 ");

        Assert.Equal("sheet-1", updated.SheetUniqueId);
        Assert.Equal(original.PackageId, updated.PackageId);
        Assert.Equal(original.DraftingViewUniqueId, updated.DraftingViewUniqueId);
        Assert.Equal(original.LegendViewUniqueIds, updated.LegendViewUniqueIds);
        Assert.Equal(original.BoundaryRevision, updated.BoundaryRevision);
        Assert.Equal(original.Status, updated.Status);
    }

    [Fact]
    public void With_sheet_rejects_an_identity_that_is_not_one()
    {
        var package = new ReviewPackage(Guid.NewGuid(), "source", "level", "scheme", "area");

        Assert.Throws<ArgumentException>(() => package.WithSheet("  "));
    }

    [Fact]
    public void With_progress_moves_the_status_and_keeps_everything_else()
    {
        var original = new ReviewPackage(Guid.NewGuid(), "source", "level", "scheme", "area", "draft",
            new[] { "legend-a" }, "sheet", boundaryRevision: 3, ruleSetVersion: "2026.09");

        var advanced = original.WithProgress(ReviewPackageStatus.Ready);

        Assert.Equal(ReviewPackageStatus.Ready, advanced.Status);
        Assert.Equal(3, advanced.BoundaryRevision);
        Assert.Equal(original.DraftingViewUniqueId, advanced.DraftingViewUniqueId);
        Assert.Equal(original.LegendViewUniqueIds, advanced.LegendViewUniqueIds);
        Assert.Equal(original.SheetUniqueId, advanced.SheetUniqueId);
        Assert.Equal(original.RuleSetVersion, advanced.RuleSetVersion);
    }

    [Fact]
    public void With_next_boundary_revision_advances_the_revision_by_one()
    {
        var original = new ReviewPackage(Guid.NewGuid(), "source", "level", "scheme", "area", boundaryRevision: 3);

        var advanced = original.WithNextBoundaryRevision(ReviewPackageStatus.BoundaryDraft);

        Assert.Equal(4, advanced.BoundaryRevision);
        Assert.Equal(ReviewPackageStatus.BoundaryDraft, advanced.Status);
    }

    [Fact]
    public void A_boundary_revision_never_moves_backwards()
    {
        // It is what tells one written boundary from the next; a revision that could go back would
        // make two different boundaries share a number.
        var original = new ReviewPackage(Guid.NewGuid(), "source", "level", "scheme", "area", boundaryRevision: 3);

        Assert.Throws<ArgumentOutOfRangeException>(() => original.WithProgress(ReviewPackageStatus.Ready, 2));
    }

    [Fact]
    public void A_status_the_tool_worked_out_survives_the_round_trip_to_storage()
    {
        var original = new ReviewPackage(Guid.NewGuid(), "source", "level", "scheme", "area", boundaryRevision: 1)
            .WithNextBoundaryRevision(ReviewPackageStatus.Stale);

        var restored = ReviewPackageStorageMapper.FromRecord(ReviewPackageStorageMapper.ToRecord(original));

        Assert.Equal(ReviewPackageStatus.Stale, restored.Status);
        Assert.Equal(2, restored.BoundaryRevision);
    }

    [Fact]
    public void Storage_mapper_round_trips_all_fields()
    {
        var id = Guid.NewGuid();
        var updated = new DateTime(638900000000000000, DateTimeKind.Utc);
        var original = new ReviewPackage(id, "source", "level", "scheme", "area", "draft",
            new[] { "legend-a", "legend-b" }, "sheet", new[] { "boundary", "area-element" }, 7,
            "rules", "2026.09", "run-42", ReviewPackageStatus.Reviewed, updated);

        var restored = ReviewPackageStorageMapper.FromRecord(ReviewPackageStorageMapper.ToRecord(original));

        Assert.Equal(original.PackageId, restored.PackageId);
        Assert.Equal(original.SourceFloorPlanUniqueId, restored.SourceFloorPlanUniqueId);
        Assert.Equal(original.LevelUniqueId, restored.LevelUniqueId);
        Assert.Equal(original.AreaSchemeUniqueId, restored.AreaSchemeUniqueId);
        Assert.Equal(original.AreaPlanUniqueId, restored.AreaPlanUniqueId);
        Assert.Equal(original.DraftingViewUniqueId, restored.DraftingViewUniqueId);
        Assert.Equal(original.LegendViewUniqueIds, restored.LegendViewUniqueIds);
        Assert.Equal(original.SheetUniqueId, restored.SheetUniqueId);
        Assert.Equal(original.GeneratedElementUniqueIds, restored.GeneratedElementUniqueIds);
        Assert.Equal(original.BoundaryRevision, restored.BoundaryRevision);
        Assert.Equal(original.RuleSetId, restored.RuleSetId);
        Assert.Equal(original.RuleSetVersion, restored.RuleSetVersion);
        Assert.Equal(original.LastReviewRunId, restored.LastReviewRunId);
        Assert.Equal(original.Status, restored.Status);
        Assert.Equal(original.UpdatedAtUtc, restored.UpdatedAtUtc);
    }

    [Fact]
    public void Storage_mapper_migrates_legacy_0_9_record()
    {
        var record = RequiredRecord("0.9");
        record.LegendViewUniqueIds = null!;
        record.GeneratedElementUniqueIds = null!;

        var restored = ReviewPackageStorageMapper.FromRecord(record);

        Assert.Empty(restored.LegendViewUniqueIds);
        Assert.Empty(restored.GeneratedElementUniqueIds);
        Assert.Equal(ReviewPackage.CurrentSchemaVersion, record.SchemaVersion);
    }

    [Fact]
    public void Storage_mapper_rejects_unknown_schema_version()
    {
        var error = Assert.Throws<NotSupportedException>(() =>
            ReviewPackageStorageMapper.FromRecord(RequiredRecord("2.0")));
        Assert.Contains("2.0", error.Message, StringComparison.Ordinal);
    }

    private static ReviewPackageStorageRecord RequiredRecord(string version) => new ReviewPackageStorageRecord
    {
        SchemaVersion = version,
        PackageId = Guid.NewGuid().ToString("D"),
        SourceFloorPlanUniqueId = "source",
        LevelUniqueId = "level",
        AreaSchemeUniqueId = "scheme",
        LegendViewUniqueIds = new List<string>(),
        GeneratedElementUniqueIds = new List<string>(),
        Status = (int)ReviewPackageStatus.Setup,
        UpdatedAtUtcTicks = DateTime.UtcNow.Ticks
    };
}
