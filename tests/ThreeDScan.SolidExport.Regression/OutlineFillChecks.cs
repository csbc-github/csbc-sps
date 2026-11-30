using System.Text.Json;
using ThreeDScan.Infrastructure.Export;
using ThreeDScan.Infrastructure.Export.Models;

internal static partial class OutlineFillChecks
{
    internal static void Run(Action<string, Func<object>> check, string output)
    {
        check("outline-repair-default-only-notches-deeper-than-10mm", () => Threshold(1, 9, 10, 11));
        check("outline-repair-depth-threshold-uses-mm-on-1.25mm-grid", () => Threshold(1.25, 7, 8, 9));
        check("outline-fill-straightens-edges-preserves-exact-hole-cells", () => Positive(output, 6, 1, 35, 17, 31));
        check("outline-fill-oblique-XYZ-1.25mm-grid-4.5mm-thickness", () => Positive(output, 4.5, 1.25, -58, -9, 23));
        check("outline-fill-straight-envelope-is-no-op", () => NoOp(output));
        check("outline-fill-small-edge-island-only-is-excluded", () => SmallIsland(output));
        check("outline-fill-island-proximity-uses-nearest-real-outer-edge", NearestOuterEdge);
        check("outline-fill-sparse-compact-edge-debris-is-excluded", CompactDebris);
        check("outline-fill-recorded-compact-debris-has-strict-half-envelope-boundary", CompactHalfEnvelope);
        check("outline-fill-compact-debris-size-density-and-volume-guards", CompactGuards);
        check("outline-fill-compact-proximity-requires-local-main-material", CompactLocalProximity);
        check("outline-fill-narrow-and-compact-debris-use-separate-budgets", MixedDebris);
        check("outline-fill-narrow-debris-total-budget-remains-0.1-percent", NarrowBudget);
        check("outline-fill-covered-edge-fragments-merge-only-in-direct-repair", CoveredEdgeFragments);
        check("outline-fill-outer-wing-strips-retain-measurements-without-deeper-repair", OuterWingStrips);
        check("outline-fill-recorded-51c-outer-wing-strips-preserve-326-cells-and-11-holes", RecordedOuterWingStrips);
        check("outline-fill-large-secondary-body-is-retained", LargeIsland);
        check("outline-fill-preserves-unmeasured-ridge-corridor", RidgeGap);
        check("outline-fill-preserves-declared-longitudinal-material-gap", LongGap);
        check("outline-fill-cancelled-operation-keeps-source-unchanged", Cancelled);
    }

    private static object Threshold(double cell, int smallDepth, int exactDepth, int largeDepth)
    {
        var rectangle = Rectangle();
        var holes = HoleCells();
        bool Small((int R, int C) p) => p.R >= -80 && p.R < -60 && p.C >= 80 - smallDepth;
        bool Exact((int R, int C) p) => p.R >= -20 && p.R < 0 && p.C >= 80 - exactDepth;
        bool Large((int R, int C) p) => p.R >= 40 && p.R < 60 && p.C >= 80 - largeDepth;
        var measured = rectangle.Where(p => !holes.Contains(p) && !Small(p) && !Exact(p) && !Large(p)).ToHashSet();
        var expected = rectangle.Where(p => !holes.Contains(p) && !Small(p) && !Exact(p)).ToHashSet();
        var source = Fixture(measured, cell: cell);
        string snapshot = Snapshot(source);
        var repaired = AngleSolidOutlineFiller.Fill(source);
        var actual = Footprint(repaired, source.Reconstructions[0], cell);
        Assert(actual.SetEquals(expected), "10 mm repair did not preserve shallow/exact-threshold notches while filling only the deeper notch.");
        Assert(Snapshot(source) == snapshot, "Selective edge repair changed the source mesh.");
        Assert(repaired.OutlineFill is not null && repaired.OutlineFill.FilledExteriorCells == 20 * largeDepth, "Reported threshold repair area is incorrect.");
        var topology = VerifyMesh(repaired, 6);
        Assert(topology.ClosedSolidCount == 1 && topology.ThroughHoleCount == 2, "Selective edge repair altered internal hole/body topology.");
        return new { minimumRepairDepthMm = 10, cellMm = cell, preservedDepthsMm = new[] { smallDepth * cell, exactDepth * cell }, repairedDepthMm = largeDepth * cell, filledCells = 20 * largeDepth, exactInteriorHoleCellsPreserved = holes.Count };
    }

    private static object Positive(string output, double thickness, double cell, double yaw, double pitch, double roll)
    {
        var rectangle = Rectangle();
        var holes = HoleCells();
        var measured = rectangle.Where(p => !holes.Contains(p) && !Notch(p)).ToHashSet();
        var source = Fixture(measured, thickness, cell, yaw, pitch, roll);
        var snapshot = Snapshot(source);
        var filled = AngleSolidOutlineFiller.Fill(source, 0);
        Assert(Snapshot(source) == snapshot, "Outline fill mutated the original mesh/frame.");
        var actual = Footprint(filled, source.Reconstructions[0], cell);
        var expected = rectangle.Except(holes).ToHashSet();
        Assert(actual.SetEquals(expected), "Filled footprint does not equal the known rectangle minus the exact original hole cells.");
        Assert(measured.IsSubsetOf(actual), "Outline fill removed previously reconstructed material.");
        Assert(rectangle.Except(actual).ToHashSet().SetEquals(holes), "An enclosed hole changed its exact footprint, even if the hole count stayed equal.");
        var topology = VerifyMesh(filled, thickness);
        Assert(topology.ClosedSolidCount == 1 && topology.ThroughHoleCount == 2, "Straightening changed the independent fixture's closed-body or two-hole topology.");
        Assert(filled.OutlineFill is { EstimatedGeometry: true, OriginalMeasuredPointCloudUnchanged: true }, "Inferred fill is missing provenance metadata.");
        var report = filled.OutlineFill ?? throw new InvalidOperationException("Missing edge fill report.");
        Assert(report.FilledExteriorCells == expected.Count - measured.Count, "Reported added cells disagree with the known notches.");
        Assert(report.RetainedEnclosedHoleCells == holes.Count, "Reported hole area disagrees with exact known holes.");
        double expectedAddedVolume = (expected.Count - measured.Count) * cell * cell * thickness * Math.Sqrt(2);
        Assert(Math.Abs(topology.VolumeMm3 - source.Validate().VolumeMm3 - expectedAddedVolume) < .001, "Fill volume disagrees with the independently known folded thickness and added area.");
        string directory = Path.Combine(output, $"outline-{cell:G}-{thickness:G}");
        Directory.CreateDirectory(directory);
        SolidGltfWriter.Write(Path.Combine(directory, "model.gltf"), Path.Combine(directory, "model.glb"), filled);
        SolidStepWriter.Write(Path.Combine(directory, "model.step"), filled);
        return new { cellMm = cell, thicknessMm = thickness, topology, addedCells = expected.Count - measured.Count, exactHoleCellsPreserved = holes.Count, originalMeshUnchanged = true };
    }

    private static object NoOp(string output)
    {
        var cells = Rectangle().Except(HoleCells()).ToHashSet();
        var source = Fixture(cells);
        string geometry = GeometrySnapshot(source);
        var result = AngleSolidOutlineFiller.Fill(source, 0);
        Assert(Footprint(result, source.Reconstructions[0], 1).SetEquals(cells), "Already straight outer edges were changed.");
        Assert(result.OutlineFill is { Applied: false, SkipReason: null, FilledExteriorCells: 0 }, "No-op fill reported an applied repair or fabricated additional material.");
        Assert(result.Reconstructions.All(frame => !frame.OuterEdgesFilled), "No-op frame falsely claims filled outer edges.");
        Assert(GeometrySnapshot(result) == geometry, "No-op changed source mesh/frame data rather than preserving an exact copy.");
        Assert(Math.Abs(result.Validate().VolumeMm3 - source.Validate().VolumeMm3) < .001, "No-op changed volume.");
        AssertNoAddedMaterialMetadata(result, Path.Combine(output, "outline-no-op"));
        return new { applied = false, filledCells = 0, exactGeometryPreserved = true, glbClaimsNoAddedMaterial = true };
    }

    private static object SmallIsland(string output)
    {
        var main = Rectangle().Except(HoleCells()).ToHashSet();
        var island = (from r in Enumerable.Range(-80, 8) from c in Enumerable.Range(82, 2) select (R: r, C: c)).ToHashSet();
        var source = Fixture(main.Union(island).ToHashSet(), solid: p => p.C >= 82 ? 1 : 0);
        string before = Snapshot(source);
        var result = AngleSolidOutlineFiller.Fill(source, 0);
        Assert(Footprint(result, source.Reconstructions[0], 1).SetEquals(main), "Small edge fragment enlarged the fixed main-body envelope or removed main-body cells.");
        Assert(result.OutlineFill is { Applied: true, ExcludedSmallIslandCount: 1, FilledExteriorCells: 0 }, "Eligible tiny edge island was not reported as an exclusion-only change.");
        Assert(result.Reconstructions.All(frame => !frame.OuterEdgesFilled), "Excluding a fragment falsely claims that outer-edge material was filled.");
        Assert(result.Validate().ClosedSolidCount == 1, "Eligible isolated edge fragment prevented a single main model.");
        Assert(Snapshot(source) == before, "Island selection mutated the source mesh.");
        AssertNoAddedMaterialMetadata(result, Path.Combine(output, "outline-island-only"));
        return new { excludedIslandCells = island.Count, sourceBodies = 2, finalBodies = 1, originalMeshUnchanged = true };
    }

    private static object NearestOuterEdge()
    {
        var checks = new List<object>();
        foreach (var (name, start, expectedExcluded) in new[]
        {
            ("outside-right-gap4", 84, true), ("outside-left-gap4", -48, true),
            ("outside-right-gap6", 86, false), ("inside-far-from-outer-edges", 26, false),
        })
        {
            var main = Rectangle().Except(HoleCells()).ToHashSet();
            if (name.StartsWith("inside")) main.RemoveWhere(p => p.R >= -90 && p.R < -60 && p.C >= 20 && p.C < 40);
            var island = (from r in Enumerable.Range(-80, 5) from c in Enumerable.Range(start, 4) select (R: r, C: c)).ToHashSet();
            var source = Fixture(main.Union(island).ToHashSet(), solid: p => island.Contains(p) ? 1 : 0);
            string before = Snapshot(source);
            var result = AngleSolidOutlineFiller.Fill(source);
            int excluded = result.OutlineFill!.ExcludedSmallIslandCount;
            Assert(excluded == (expectedExcluded ? 1 : 0), $"Incorrect closest outer-boundary distance for {name}.");
            var expected = expectedExcluded ? main : main.Union(island).ToHashSet();
            Assert(Footprint(result, source.Reconstructions[0], 1).SetEquals(expected), $"Changed unrelated footprint for {name}.");
            Assert(result.Validate().ClosedSolidCount == (expectedExcluded ? 1 : 2), $"Incorrect retained body count for {name}.");
            Assert(Snapshot(source) == before, "Outer-edge proximity selection modified source geometry.");
            checks.Add(new { name, excluded, sourceUnchanged = true });
        }
        return checks;
    }

    private static object LargeIsland()
    {
        var main = Rectangle().Except(HoleCells()).ToHashSet();
        var island = (from r in Enumerable.Range(-80, 30) from c in Enumerable.Range(82, 2) select (R: r, C: c)).ToHashSet();
        var source = Fixture(main.Union(island).ToHashSet(), solid: p => p.C >= 82 ? 1 : 0);
        var result = AngleSolidOutlineFiller.Fill(source, 0);
        Assert(result.Validate().ClosedSolidCount == 2, "A substantial secondary body was silently discarded.");
        Assert(Footprint(result, source.Reconstructions[0], 1).SetEquals(main.Union(island)), "A large secondary body was removed or the space between bodies was bridged.");
        Assert(result.OutlineFill is { ExcludedSmallIslandCount: 0 }, "Large island incorrectly qualified as a tiny-fragment exclusion.");
        return new { sourceBodies = 2, finalBodies = 2, substantialBodyPreserved = true };
    }

    private static object CompactDebris()
    {
        var main = MainCells(500, 120);
        var compact = CompactU(-80, 82, 9, 9, true);
        Assert(compact.Count == 27, "The independently defined compact fixture must have exactly 27 occupied cells in a 9x9 envelope.");
        var source = PatchModel(main, compact);
        string before = Snapshot(source);
        double volume = source.Validate().VolumeMm3;
        var repaired = AngleSolidOutlineFiller.Fill(source);
        Assert(Footprint(repaired, source.Reconstructions[0], 1).SetEquals(main), "Eligible compact sparse edge debris remained or altered the main footprint.");
        Assert(repaired.OutlineFill is { ExcludedSmallIslandCount: 1, FilledExteriorCells: 0 }, "Compact debris exclusion was not reported as a model-only removal.");
        var topology = VerifyMesh(repaired, 6);
        Assert(topology.ClosedSolidCount == 1 && topology.ThroughHoleCount == 2, "Compact debris selection changed the two independently defined main-body holes.");
        Assert(Snapshot(source) == before, "Compact debris selection changed the source mesh.");
        return new { boundingCrossMm = 9, boundingAlongMm = 9, occupiedCells = compact.Count,
            excludedVolumeFraction = repaired.OutlineFill!.ExcludedSmallIslandVolumeMm3 / volume,
            sourceBodies = 2, finalBodies = 1, exactMainAndHoleCellsPreserved = true, originalMeshUnchanged = true };
    }

    private static object CompactHalfEnvelope()
    {
        // Exact body-1 footprint from the four-segment bulb-steel recording
        // SURFACE-de1962e157ad416a9561ea6af81de5b6, translated only in the grid.
        // Original stitched.ply SHA-256:
        // 1e4c47509b043b50ea3e706c34e990aec2aff5ba2a939d37872b2930508c2326.
        // The original outline is 7mm cross by 10mm along, with 30 real cells.
        string[] recorded = ["##.....", "####...", ".##....", ".####..", "..###..",
            "..##...", "...####", "...####", "....##.", "....###"];
        HashSet<(int R, int C)> Shape(int startR = -80, int startC = 82) =>
            (from r in Enumerable.Range(0, recorded.Length) from c in Enumerable.Range(0, recorded[r].Length)
             where recorded[r][c] == '#' select (R: startR + r, C: startC + c)).ToHashSet();
        var checks = new List<object>();
        void Run(string name, HashSet<(int R, int C)> main, HashSet<(int R, int C)>[] patches,
            bool exclude, int additionalHoles = 0)
        {
            var allSourceCells = main.Concat(patches.SelectMany(p => p)).ToHashSet();
            int patchCells = patches.Sum(p => p.Count);
            double patchVolumeFraction = patchCells / (double)allSourceCells.Count;
            Assert(patches.Where(p => p.Count <= 36).Sum(p => p.Count) / (double)allSourceCells.Count < .0005,
                "Density/proximity fixtures must satisfy the separate compact volume budget.");
            var source = PatchModel(main, patches);
            Assert(source.Validate().ClosedSolidCount == 1 + patches.Length,
                "The independent compact footprint is disconnected or touches the main body.");
            var result = AngleSolidOutlineFiller.Fill(source);
            Assert(result.OutlineFill is { FilledExteriorCells: 0 }
                && result.OutlineFill.ExcludedSmallIslandCount == (exclude ? patches.Length : 0),
                $"Compact half-envelope case {name} incorrectly removed or filled material.");
            var expected = exclude ? main : allSourceCells;
            Assert(Footprint(result, source.Reconstructions[0], 1).SetEquals(expected),
                $"Compact half-envelope case {name} changed the exact retained footprint.");
            var topology = result.Validate();
            Assert(topology.ClosedSolidCount == (exclude ? 1 : 1 + patches.Length)
                && topology.ThroughHoleCount == 2 + additionalHoles,
                $"Compact half-envelope case {name} changed retained bodies or original holes.");
            Assert(Footprint(source, source.Reconstructions[0], 1).SetEquals(allSourceCells),
                "Compact density classification modified original reconstructed measurements.");
            checks.Add(new { name, patchCells, patchVolumeFraction, excludedBodies = exclude ? patches.Length : 0,
                exactRetainedCellsAndHolesPreserved = true, originalMeshFootprintUnchanged = true });
            GC.Collect();
        }

        var thirty = Shape();
        Assert(thirty.Count == 30 && thirty.Max(p => p.C) - thirty.Min(p => p.C) + 1 == 7
            && thirty.Max(p => p.R) - thirty.Min(p => p.R) + 1 == 10,
            "The archived compact footprint no longer matches its independent 7x10mm / 30-cell source.");
        // >72,000 main cells keep even the 36-cell negative below 0.05%, so
        // the volume budget cannot conceal an incorrect density boundary.
        Run("recorded-7x10mm-30-cells-is-sparse", MainCells(700, 120), [thirty], true);
        var half = Shape();
        foreach (var p in new[] { (-78, 82), (-77, 82), (-76, 83), (-75, 83), (-75, 86) }) half.Add(p);
        Assert(half.Count == 35, "Exact-half fixture must occupy 35 of 70 envelope cells.");
        Run("exact-50-percent-is-retained", MainCells(700, 120), [half], false);
        var overHalf = new HashSet<(int R, int C)>(half) { (-76, 82) };
        Assert(overHalf.Count == 36, "Over-half fixture must occupy 36 of 70 envelope cells.");
        Run("over-50-percent-is-retained", MainCells(700, 120), [overHalf], false);

        var localNotch = MainCells(700, 120);
        localNotch.RemoveWhere(p => p.R >= 80 && p.R < 110 && p.C >= 76);
        Run("new-density-range-local-gap-6mm-is-retained", localNotch, [Shape(90)], false);
        Run("new-density-range-global-gap-6mm-is-retained", MainCells(700, 120), [Shape(-80, 86)], false);
        Run("new-density-range-outside-main-length-is-retained", MainCells(700, 120), [Shape(351)], false);
        var ring = (from r in Enumerable.Range(-80, 10) from c in Enumerable.Range(82, 7)
            where r == -80 || r == -71 || c == 82 || c == 88 select (R: r, C: c)).ToHashSet();
        Assert(ring.Count == 30, "New-range hole guard must also occupy 30 of 70 envelope cells.");
        Run("new-density-range-real-enclosed-hole-is-retained", MainCells(700, 120), [ring], false, 1);
        var secondary = (from r in Enumerable.Range(-100, 100) from c in Enumerable.Range(100, 20)
            select (R: r, C: c)).ToHashSet();
        Run("new-density-range-without-99-percent-main-is-retained", MainCells(700, 120), [secondary, Shape(100)], false);
        return checks;
    }

    private static object CompactGuards()
    {
        var checks = new List<object>();
        void Run(string name, HashSet<(int R, int C)> main, HashSet<(int R, int C)>[] patches, bool exclude, int expectedAdditionalHoles = 0)
        {
            var source = PatchModel(main, patches);
            double sourceVolume = source.Validate().VolumeMm3;
            var result = AngleSolidOutlineFiller.Fill(source);
            int expectedExcluded = exclude ? patches.Length : 0;
            Assert(result.OutlineFill!.ExcludedSmallIslandCount == expectedExcluded, $"Compact debris guard {name} incorrectly excluded {result.OutlineFill.ExcludedSmallIslandCount} bodies.");
            var expected = exclude ? main : patches.Aggregate(new HashSet<(int R, int C)>(main), (all, patch) => { all.UnionWith(patch); return all; });
            Assert(Footprint(result, source.Reconstructions[0], 1).SetEquals(expected), $"Compact debris guard {name} changed retained footprint cells.");
            var topology = result.Validate();
            Assert(topology.ThroughHoleCount == 2 + expectedAdditionalHoles && topology.ClosedSolidCount == (exclude ? 1 : 1 + patches.Length), $"Compact debris guard {name} changed closed-body or enclosed-hole topology.");
            checks.Add(new { name, excluded = expectedExcluded, sourcePatchCells = patches.Sum(p => p.Count), sourceVolumeMm3 = sourceVolume, exactRetainedCellsAndHolesPreserved = true });
            GC.Collect();
        }

        // A larger main body makes even 81 cells pass the volume budget. This
        // isolates the occupancy-density guard from the separate volume guard.
        Run("dense-9x9-is-real-small-body", MainCells(1000, 180),
            [(from r in Enumerable.Range(-80, 9) from c in Enumerable.Range(142, 9) select (R: r, C: c)).ToHashSet()], false);
        Run("exact-10x10-sparse-envelope-is-eligible", MainCells(500, 120), [CompactU(-80, 82, 10, 10)], true);
        Run("cross-span-11mm-is-too-large", MainCells(500, 120), [CompactU(-80, 82, 9, 11)], false);
        Run("along-span-11mm-is-too-large", MainCells(500, 120), [CompactU(-80, 82, 11, 9)], false);
        Run("single-compact-body-exceeds-0.05-percent", MainCells(400, 100), [CompactU(-80, 62, 9, 9, true)], false);
        Run("combined-compact-bodies-exceed-0.05-percent", MainCells(500, 120),
            [CompactU(-80, 82, 9, 9, true), CompactU(80, 82, 9, 9, true)], false);
        var tinyHoledBody = (from r in Enumerable.Range(-80, 6) from c in Enumerable.Range(82, 6)
            where r == -80 || r == -75 || c == 82 || c == 87 select (R: r, C: c)).ToHashSet();
        for (int extension = 0; extension < 4; extension++)
        {
            tinyHoledBody.Add((-80, 88 + extension));
            tinyHoledBody.Add((-74 + extension, 82));
        }
        // A 6x6 ring with two short arms has one real 4x4 enclosed hole, while
        // its 28/100 occupied envelope cells and volume satisfy every other
        // compact-debris limit. Its own hole must therefore prevent exclusion.
        Run("sparse-compact-body-with-an-enclosed-hole-is-preserved", MainCells(500, 120), [tinyHoledBody], false, 1);

        var dominantMain = MainCells(500, 120);
        var secondary = (from r in Enumerable.Range(-100, 100) from c in Enumerable.Range(100, 20) select (R: r, C: c)).ToHashSet();
        var compact = CompactU(100, 82, 9, 9, true);
        var withoutDominant = PatchModel(dominantMain, secondary, compact);
        var preserved = AngleSolidOutlineFiller.Fill(withoutDominant);
        Assert(preserved.OutlineFill!.ExcludedSmallIslandCount == 0 && preserved.Validate().ClosedSolidCount == 3,
            "A compact fragment beside stock without a 99% dominant body was silently discarded.");
        Assert(Footprint(preserved, withoutDominant.Reconstructions[0], 1).SetEquals(dominantMain.Concat(secondary).Concat(compact)),
            "Missing dominant-main evidence changed source footprint geometry.");
        checks.Add(new { name = "no-99-percent-dominant-main", excluded = 0, allThreeBodiesPreserved = true });
        return checks;
    }

    private static object CompactLocalProximity()
    {
        var checks = new List<object>();
        foreach (var (localEdge, expectedExcluded) in new[] { (77, true), (76, false), (70, false) })
        {
            var main = MainCells(500, 120);
            // Global right edge remains C=80, only 2mm from the fragment.
            // At its own longitudinal station the real main material ends at
            // C=77/76/70 instead, giving independent local gaps 5/6/12mm.
            main.RemoveWhere(p => p.R >= 80 && p.R < 110 && p.C >= localEdge);
            var compact = CompactU(90, 82, 9, 9, true);
            var source = PatchModel(main, compact);
            var repaired = AngleSolidOutlineFiller.Fill(source);
            Assert(repaired.OutlineFill!.ExcludedSmallIslandCount == (expectedExcluded ? 1 : 0),
                $"A compact fragment's local {82 - localEdge}mm distance was confused with the 2mm global-envelope distance.");
            var expected = expectedExcluded ? main : main.Union(compact).ToHashSet();
            Assert(Footprint(repaired, source.Reconstructions[0], 1).SetEquals(expected), "Local proximity selection modified the preserved shallow notch or unrelated fragment cells.");
            Assert(repaired.Validate().ThroughHoleCount == 2, "Local proximity selection changed main-body holes.");
            checks.Add(new { globalEnvelopeGapMm = 2, localMeasuredMaterialGapMm = 82 - localEdge, excluded = expectedExcluded, shallowMainNotchPreserved = true });
            GC.Collect();
        }
        return checks;
    }

    private static object MixedDebris()
    {
        var main = MainCells(500, 200);
        var narrow = new[] { -200, -140, -80, -20 }.Select(start =>
            (from r in Enumerable.Range(start, 11) from c in Enumerable.Range(162, 2) select (R: r, C: c)).ToHashSet()).ToArray();
        var compact = CompactU(80, 162, 9, 9, true);
        var patches = narrow.Concat([compact]).ToArray();
        var source = PatchModel(main, patches);
        string before = Snapshot(source);
        int narrowCells = narrow.Sum(p => p.Count), compactCells = compact.Count;
        double totalCells = main.Count + narrowCells + compactCells;
        Assert(narrowCells / totalCells < .001 && compactCells / totalCells < .0005 && (narrowCells + compactCells) / totalCells > .001,
            "Mixed fixture must independently satisfy both budgets while exceeding the old single combined 0.1% limit.");
        var result = AngleSolidOutlineFiller.Fill(source);
        Assert(result.OutlineFill is { ExcludedSmallIslandCount: 5, FilledExteriorCells: 0 }, "Independent narrow/compact budgets did not remove all five eligible fragments.");
        Assert(Footprint(result, source.Reconstructions[0], 1).SetEquals(main), "Mixed debris selection altered the main footprint or preserved a classified fragment.");
        var topology = VerifyMesh(result, 6);
        Assert(topology.ClosedSolidCount == 1 && topology.ThroughHoleCount == 2, "Mixed debris selection changed original main-body holes or closure.");
        Assert(Snapshot(source) == before, "Mixed debris selection changed source geometry.");
        return new { sourceBodies = 6, excludedBodies = 5, finalBodies = 1, narrowCells, compactCells,
            narrowVolumeFraction = narrowCells / totalCells, compactVolumeFraction = compactCells / totalCells,
            originalHoleCount = 2, exactMainCellsPreserved = true, originalMeshUnchanged = true };
    }

    private static object NarrowBudget()
    {
        var main = MainCells(500, 120);
        var narrow = new[] { -80, 80 }.Select(start =>
            (from r in Enumerable.Range(start, 16) from c in Enumerable.Range(82, 2) select (R: r, C: c)).ToHashSet()).ToArray();
        var source = PatchModel(main, narrow);
        Assert(narrow.Sum(p => p.Count) / (double)(main.Count + narrow.Sum(p => p.Count)) > .001, "Narrow-budget fixture must exceed the original 0.1% threshold.");
        var result = AngleSolidOutlineFiller.Fill(source);
        Assert(result.OutlineFill!.ExcludedSmallIslandCount == 0 && result.Validate().ClosedSolidCount == 3,
            "Adding compact debris policy silently relaxed the existing total narrow-island budget.");
        Assert(Footprint(result, source.Reconstructions[0], 1).SetEquals(main.Concat(narrow.SelectMany(p => p))), "Over-budget narrow fragments were discarded or altered.");
        return new { narrowCells = 64, narrowVolumeBudget = .001, excludedBodies = 0, allThreeBodiesPreserved = true };
    }

    private static object CoveredEdgeFragments()
    {
        HashSet<(int R, int C)> Main(int rows = 900) => MainCells(rows, 120)
            .Where(p => p.R < -80 || p.R >= -40 || p.C < 60).ToHashSet();
        HashSet<(int R, int C)> Patch(int startR, int startC, int rows, int columns) =>
            (from r in Enumerable.Range(startR, rows) from c in Enumerable.Range(startC, columns)
             select (R: r, C: c)).ToHashSet();
        var compact = Patch(-70, 65, 8, 9);
        var narrow = Patch(-55, 65, 12, 2);
        var checks = new List<object>();
        void Run(string name, HashSet<(int R, int C)> main, HashSet<(int R, int C)>[] patches,
            bool enabled, double depth, bool merge, int additionalHoles = 0)
        {
            var sourceCells = main.Concat(patches.SelectMany(p => p)).ToHashSet();
            var source = PatchModel(main, patches);
            var before = source.Validate();
            int mergedCells = patches.Sum(p => p.Count);
            var result = enabled ? AngleSolidOutlineFiller.Fill(source, depth, mergeCoveredEdgeFragments: true)
                : AngleSolidOutlineFiller.Fill(source, depth);
            var report = result.OutlineFill!;
            Assert(report.MergedEdgeFragmentCount == (merge ? patches.Length : 0)
                && report.MergedEdgeFragmentCellCount == (merge ? mergedCells : 0),
                $"Covered-fragment case {name} reported an incorrect measured-fragment merge.");
            Assert(report.ExcludedSmallIslandCount == 0,
                "A covered measured fragment was deleted by the exclusion policy instead of retained in its main body.");
            var expected = merge ? MainCells(900, 120) : sourceCells;
            var actual = Footprint(result, source.Reconstructions[0], 1);
            Assert(actual.SetEquals(expected) && sourceCells.IsSubsetOf(actual),
                $"Covered-fragment case {name} removed measured cells or changed cells outside the independently defined repair.");
            var after = result.Validate();
            Assert(after.ClosedSolidCount == (merge ? 1 : 1 + patches.Length)
                && after.ThroughHoleCount == 2 + additionalHoles,
                $"Covered-fragment case {name} changed an unsupported body or original enclosed hole.");
            double expectedAddedVolume = (expected.Count - sourceCells.Count) * 6 * Math.Sqrt(2);
            Assert(Math.Abs(after.VolumeMm3 - before.VolumeMm3 - expectedAddedVolume) < .001,
                "Covered-fragment volume counted already measured fragment cells as newly estimated material.");
            Assert(Footprint(source, source.Reconstructions[0], 1).SetEquals(sourceCells),
                "Covered-fragment repair changed the original source footprint.");
            checks.Add(new { name, enabled, minimumRepairDepthMm = depth, measuredFragmentCells = mergedCells,
                fragmentVolumeFraction = mergedCells / (double)sourceCells.Count,
                mergedBodies = report.MergedEdgeFragmentCount, retainedMeasuredCells = sourceCells.Count,
                expectedAddedCells = expected.Count - sourceCells.Count, exactOriginalHolesAndMeasurementsPreserved = true });
            GC.Collect();
        }

        // Both dense 9x8 and narrow 2x12 fragments lie wholly inside a known
        // 20mm-deep outer notch, five mm from actual local main material. Both
        // remain outside the old global-edge exclusion gate, and together use
        // less than 0.1% of source volume. Every measured cell must survive.
        Run("enabled-keeps-compact-and-narrow-measurements-in-one-main-body", Main(), [compact, narrow], true, 10, true);
        Run("default-off-retains-separate-measured-bodies", Main(), [compact, narrow], false, 10, false);
        Run("exact-depth-threshold-does-not-cover-or-merge", Main(), [compact, narrow], true, 20, false);
        // Two fragment columns extend beyond the original main envelope. Even
        // though some of this body lies in direct repair and is locally near
        // main material, covering only part of its measured cells is insufficient.
        Run("partial-direct-coverage-keeps-entire-fragment", Main(), [Patch(-79, 73, 8, 9)], true, 10, false);
        // This exterior cavity connects to the right edge through one deep
        // entrance row. Direct repair closes that entrance; the cavity itself
        // is filled only by the subsequent pocket step. Its measured fragment
        // must remain separate even though final estimated material covers it.
        var pocketMain = MainCells(900, 120).Where(p =>
            !(p.R >= -80 && p.R < -40 && p.C >= 50 && p.C < 70)
            && !(p.R == -60 && p.C >= 70)).ToHashSet();
        Run("pocket-only-coverage-does-not-qualify", pocketMain, [Patch(-75, 55, 8, 9)], true, 10, false);
        Run("11mm-compact-body-is-too-large", Main(), [Patch(-70, 65, 8, 11)], true, 10, false);
        Run("local-six-mm-gap-is-too-far", Main(), [Patch(-70, 66, 8, 9)], true, 10, false);
        var holed = compact.Where(p => p.R == -70 || p.R == -63 || p.C == 65 || p.C == 73).ToHashSet();
        Run("covered-small-body-with-its-own-hole-is-preserved", Main(), [holed], true, 10, false, 1);
        Run("combined-fragments-above-0.1-percent-are-preserved", Main(700), [compact, narrow], true, 10, false);
        return checks;
    }

    private static HashSet<(int R, int C)> MainCells(int rows, int columns) =>
        (from r in Enumerable.Range(-rows / 2, rows) from c in Enumerable.Range(-40, columns) select (R: r, C: c)).Except(HoleCells()).ToHashSet();

    private static HashSet<(int R, int C)> CompactU(int startR, int startC, int rows, int columns, bool twoExtraCells = false)
    {
        var cells = (from r in Enumerable.Range(startR, rows) from c in Enumerable.Range(startC, columns)
            where r == startR || c == startC || c == startC + columns - 1 select (R: r, C: c)).ToHashSet();
        if (twoExtraCells) { cells.Add((startR + 1, startC + 1)); cells.Add((startR + 1, startC + columns - 2)); }
        return cells;
    }

    private static SolidModel PatchModel(HashSet<(int R, int C)> main, params HashSet<(int R, int C)>[] patches)
    {
        var labels = main.ToDictionary(p => p, _ => 0);
        for (int i = 0; i < patches.Length; i++)
            foreach (var point in patches[i]) Assert(labels.TryAdd(point, i + 1), "Independent test patches overlap.");
        return Fixture(labels.Keys.ToHashSet(), solid: p => labels[p]);
    }

    private static object RidgeGap()
    {
        var cells = Rectangle().Where(p => p.C < -3 || p.C >= 3).ToHashSet();
        var source = Fixture(cells, solid: p => p.C < 0 ? 0 : 1);
        var result = AngleSolidOutlineFiller.Fill(source, 0);
        Assert(Footprint(result, source.Reconstructions[0], 1).SetEquals(cells), "Unobserved ridge corridor was supplied with estimated material.");
        Assert(result.Validate().ClosedSolidCount == 2, "Two large independent wings were converted into a joined angle.");
        return new { closedBodies = 2, emptyRidgePreserved = true };
    }

    private static object LongGap()
    {
        var cells = Rectangle().Where(p => p.R < 0 || p.R >= 3).ToHashSet();
        var source = Fixture(cells, solid: p => p.R < 0 ? 0 : 1);
        var result = AngleSolidOutlineFiller.Fill(source, 0);
        Assert(Footprint(result, source.Reconstructions[0], 1).SetEquals(cells), "A declared longitudinal material gap was filled.");
        Assert(result.Validate().ClosedSolidCount == 2, "Separated stock segments were merged by outline infill.");
        return new { closedBodies = 2, nominalGapMm = 3, gapPreserved = true };
    }

    private static object Cancelled()
    {
        var source = Fixture(Rectangle());
        string before = Snapshot(source);
        using var cts = new CancellationTokenSource(); cts.Cancel();
        bool cancelled = false;
        try { AngleSolidOutlineFiller.Fill(source, cancellationToken: cts.Token); }
        catch (OperationCanceledException) { cancelled = true; }
        Assert(cancelled && Snapshot(source) == before, "Cancellation was ignored or changed source geometry.");
        return new { cancelled, sourceMeshUnchanged = true };
    }

    private static HashSet<(int R, int C)> Rectangle() =>
        (from r in Enumerable.Range(-120, 240) from c in Enumerable.Range(-40, 120) select (R: r, C: c)).ToHashSet();
    private static HashSet<(int R, int C)> HoleCells() => Rectangle().Where(p =>
        (p.C + 20) * (p.C + 20) + (p.R - 30) * (p.R - 30) <= 16 ||
        (p.C - 35) * (p.C - 35) + (p.R + 40) * (p.R + 40) <= 25).ToHashSet();
    private static bool Notch((int R, int C) p) =>
        p.C >= 70 && (p.R + 120) % 20 < 12 || p.C < -35 && (p.R + 120) % 30 < 8 ||
        p.R < -113 && p.C >= 50 && p.C < 60;

    private static SolidModel Fixture(HashSet<(int R, int C)> cells, double thickness = 6, double cell = 1,
        double yaw = 35, double pitch = 17, double roll = 31, Func<(int R, int C), int>? solid = null)
    {
        ScanVector Rotate(ScanVector p)
        {
            double a = yaw * Math.PI / 180, b = pitch * Math.PI / 180, c = roll * Math.PI / 180;
            var q = new ScanVector(p.X, Math.Cos(b) * p.Y - Math.Sin(b) * p.Z, Math.Sin(b) * p.Y + Math.Cos(b) * p.Z);
            var r = new ScanVector(Math.Cos(c) * q.X + Math.Sin(c) * q.Z, q.Y, -Math.Sin(c) * q.X + Math.Cos(c) * q.Z);
            return new(Math.Cos(a) * r.X - Math.Sin(a) * r.Y, Math.Sin(a) * r.X + Math.Cos(a) * r.Y, r.Z);
        }
        var origin = new ScanVector(371.3, 451.7, 62.9);
        var cross = Rotate(new(1, 0, 0)); var along = Rotate(new(0, 1, 0)); var up = Rotate(new(0, 0, 1));
        double depth = thickness * Math.Sqrt(2);
        var model = new SolidModel { Options = new(thickness, cell) };
        model.Reconstructions.Add(new(origin, cross, along, up, 1, thickness, depth, 0, 0, 0, 0, 0, cells.Count));
        var nodes = new Dictionary<(int Solid, int R, int C), (int Top, int Bottom)>();
        var groups = new Dictionary<(int Solid, int Kind, int At), int>();
        (int Top, int Bottom) Node(int body, int r, int c)
        {
            if (nodes.TryGetValue((body, r, c), out var n)) return n;
            int index = model.Vertices.Count;
            var p = origin + cross.Scale(c * cell) + along.Scale(r * cell) + up.Scale(-Math.Abs(c * cell));
            model.Vertices.Add(p); model.Vertices.Add(p - up.Scale(depth));
            return nodes[(body, r, c)] = (index, index + 1);
        }
        void Triangle(int a, int b, int c, int body, int kind, int at = 0)
        {
            if (!groups.TryGetValue((body, kind, at), out int group))
            {
                groups[(body, kind, at)] = group = model.Planes.Count;
                var p = model.Vertices[a]; model.Planes.Add(new(p, (model.Vertices[b] - p).Cross(model.Vertices[c] - p).Normalize()));
            }
            model.Triangles.Add(new(a, b, c, group, body));
        }
        foreach (var p in cells.OrderBy(p => p.R).ThenBy(p => p.C))
        {
            int body = solid?.Invoke(p) ?? 0, wing = p.C < 0 ? 0 : 1;
            var a = Node(body, p.R, p.C); var b = Node(body, p.R, p.C + 1);
            var d = Node(body, p.R + 1, p.C); var e = Node(body, p.R + 1, p.C + 1);
            Triangle(a.Top, b.Top, e.Top, body, wing); Triangle(a.Top, e.Top, d.Top, body, wing);
            Triangle(a.Bottom, e.Bottom, b.Bottom, body, wing + 2); Triangle(a.Bottom, d.Bottom, e.Bottom, body, wing + 2);
            void Wall((int Top, int Bottom) x, (int Top, int Bottom) y, int kind, int at)
            { Triangle(x.Top, y.Bottom, y.Top, body, kind, at); Triangle(x.Top, x.Bottom, y.Bottom, body, kind, at); }
            if (!cells.Contains((p.R - 1, p.C))) Wall(a, b, 4, p.R);
            if (!cells.Contains((p.R, p.C + 1))) Wall(b, e, 5, p.C + 1);
            if (!cells.Contains((p.R + 1, p.C))) Wall(e, d, 6, p.R + 1);
            if (!cells.Contains((p.R, p.C - 1))) Wall(d, a, 7, p.C);
        }
        model.Validate();
        return model;
    }

    private static HashSet<(int R, int C)> Footprint(SolidModel model, SolidReconstruction frame, double cell)
    {
        var result = new Dictionary<(int R, int C), int>();
        foreach (var t in model.Triangles.Where(t => (t.A & 1) == 0 && (t.B & 1) == 0 && (t.C & 1) == 0))
        {
            var center = (model.Vertices[t.A] + model.Vertices[t.B] + model.Vertices[t.C]).Scale(1d / 3) - frame.Origin;
            var key = (R: (int)Math.Floor(center.Dot(frame.LongAxis) / cell + 1e-7), C: (int)Math.Floor(center.Dot(frame.CrossAxis) / cell + 1e-7));
            result[key] = result.GetValueOrDefault(key) + 1;
        }
        Assert(result.Values.All(n => n == 2), "Unexpected duplicate or missing top triangles in a grid cell.");
        return result.Keys.ToHashSet();
    }
    private static SolidTopology VerifyMesh(SolidModel model, double thickness)
    {
        var edges = new Dictionary<(int, int), List<(int, int)>>();
        foreach (var t in model.Triangles)
        foreach (var e in new[] { (t.A, t.B), (t.B, t.C), (t.C, t.A) })
        {
            var key = e.Item1 < e.Item2 ? e : (e.Item2, e.Item1);
            if (!edges.TryGetValue(key, out var uses)) edges[key] = uses = [];
            uses.Add(e);
        }
        Assert(edges.Values.All(e => e.Count == 2 && e[0].Item1 == e[1].Item2 && e[0].Item2 == e[1].Item1), "Filled model has an open or inconsistently wound mesh edge.");
        double maxError = 0;
        foreach (var t in model.Triangles.Where(t => (t.A & 1) == 0 && (t.B & 1) == 0 && (t.C & 1) == 0))
        {
            var n = (model.Vertices[t.B] - model.Vertices[t.A]).Cross(model.Vertices[t.C] - model.Vertices[t.A]).Normalize();
            foreach (int index in new[] { t.A, t.B, t.C }) maxError = Math.Max(maxError, Math.Abs((model.Vertices[index + 1] - model.Vertices[index]).Dot(n) + thickness));
        }
        Assert(maxError < .001, "Actual face-normal thickness changed during outline fill.");
        return model.Validate();
    }
    private static void AssertNoAddedMaterialMetadata(SolidModel model, string directory)
    {
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, "model.glb");
        SolidGltfWriter.Write(Path.Combine(directory, "model.gltf"), path, model);
        byte[] bytes = File.ReadAllBytes(path);
        using var json = JsonDocument.Parse(bytes.AsMemory(20, BitConverter.ToInt32(bytes, 12)));
        var extras = json.RootElement.GetProperty("extras");
        Assert(!extras.GetProperty("outerEdgesFilled").GetBoolean() && !extras.GetProperty("addedOuterGeometryIsEstimated").GetBoolean(),
            "No added cells were produced, but the actual GLB advertises estimated outer-edge infill.");
        Assert(extras.GetProperty("edgeInfillReport").GetProperty("applied").GetBoolean() == model.OutlineFill!.Applied,
            "GLB lost the distinction between a no-op and fragment exclusion.");
    }
    private static string GeometrySnapshot(SolidModel source) => JsonSerializer.Serialize(new { source.Vertices, source.Triangles, source.Planes, source.Reconstructions, source.Options });
    private static string Snapshot(SolidModel source) => JsonSerializer.Serialize(new { source.Vertices, source.Triangles, source.Planes, source.Reconstructions, source.Options, source.OutlineFill });
    private static void Assert(bool passed, string message) { if (!passed) throw new InvalidOperationException(message); }
}

