using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using ThreeDScan.Infrastructure.Export;

internal static partial class OutlineFillChecks
{
    private static object OuterWingStrips()
    {
        HashSet<(int R, int C)> Main(int start = -80) => MainCells(700, 120).Where(p =>
            !(p.R >= start && p.R < start + 20 && p.C >= 60)
            && !(p.R >= start + 20 && p.R < start + 60 && p.C >= 73)).ToHashSet();
        HashSet<(int R, int C)> Strip(int start = -75, int cross = 75, int length = 45) =>
            (from r in Enumerable.Range(start, length) from c in Enumerable.Range(cross, 5)
             select (R: r, C: c)).ToHashSet();
        var direct = (from r in Enumerable.Range(-80, 20) from c in Enumerable.Range(60, 20)
                      select (R: r, C: c)).ToHashSet();
        var checks = new List<object>();
        void Run(string name, HashSet<(int R, int C)> main, HashSet<(int R, int C)> fragment,
            bool enabled, bool merge, bool repairRemainsSeparate = false,
            HashSet<(int R, int C)>? secondary = null, int fragmentHoles = 0, int notchStart = -80)
        {
            var patches = secondary is null ? new[] { fragment } : new[] { fragment, secondary };
            var sourceCells = main.Concat(patches.SelectMany(p => p)).ToHashSet();
            var source = PatchModel(main, patches);
            var before = source.Validate();
            Assert(before.ThroughHoleCount == 2 + fragmentHoles, "The independent strip fixture's original hole count is incorrect.");
            var result = enabled ? AngleSolidOutlineFiller.Fill(source, 10, mergeCoveredEdgeFragments: true)
                : AngleSolidOutlineFiller.Fill(source, 10);
            var report = result.OutlineFill!;
            var expected = new HashSet<(int R, int C)>(sourceCells);
            if (merge || repairRemainsSeparate) expected.UnionWith(direct);
            var actual = Footprint(result, source.Reconstructions[0], 1);
            Assert(actual.SetEquals(expected) && sourceCells.IsSubsetOf(actual),
                $"Outer strip {name} removed measured cells or added material outside the independently known deep notch.");
            Assert(!actual.Contains((notchStart + 40, 73)) && !actual.Contains((notchStart + 55, 76)),
                "Keeping a measured strip increased the depth of an unrelated 7mm shallow repair.");
            Assert(report.MergedEdgeFragmentCount == (merge ? 1 : 0)
                && report.MergedEdgeFragmentCellCount == (merge ? fragment.Count : 0)
                && report.ExcludedSmallIslandCount == 0,
                $"Outer strip {name} was incorrectly merged, deleted, or counted as newly estimated material.");
            var after = result.Validate();
            Assert(after.ClosedSolidCount == (merge ? 1 : 1 + patches.Length)
                && after.ThroughHoleCount == before.ThroughHoleCount,
                $"Outer strip {name} changed unsupported connectivity or an original hole.");
            Assert(Math.Abs(after.VolumeMm3 - before.VolumeMm3 - (expected.Count - sourceCells.Count) * 6 * Math.Sqrt(2)) < .001,
                "An original measured strip cell was counted twice in the estimated repair volume.");
            Assert(Footprint(source, source.Reconstructions[0], 1).SetEquals(sourceCells),
                "Outer-strip repair changed the original measured source footprint.");
            checks.Add(new { name, enabled, measuredStripCells = fragment.Count,
                sourceStripVolumeFraction = fragment.Count / (double)sourceCells.Count,
                merged = report.MergedEdgeFragmentCount, addedCells = expected.Count - sourceCells.Count,
                allOriginalMeasuredCellsPreserved = true, sevenMmShallowNotchPreserved = true });
            GC.Collect();
        }

        var strip = Strip();
        Assert(strip.Count == 225 && strip.Count / (double)(Main().Count + strip.Count) > .001,
            "The 45mm-long strip must exceed the old compact 0.1% budget while remaining below 1%.");
        Run("45mm-strip-at-exact-outer-five-mm-band-is-kept", Main(), strip, true, true);
        Run("disabled-merge-keeps-original-separation", Main(), strip, false, false);
        Run("one-column-outside-five-mm-band-is-not-merged", Main(), Strip(cross: 74), true, false);
        Run("no-direct-repair-contact-keeps-separate-strip", Main(), Strip(-55, length: 30), true, false, true);
        Run("strip-outside-original-main-length-is-not-merged", Main(-350), Strip(-355), true, false, notchStart: -350);
        var secondary = (from r in Enumerable.Range(100, 50) from c in Enumerable.Range(100, 20)
                         select (R: r, C: c)).ToHashSet();
        Run("no-99-percent-main-keeps-strip-and-secondary", Main(), strip, true, false, secondary: secondary);
        var ring = strip.Where(p => p.R == -75 || p.R == -31 || p.C == 75 || p.C == 79).ToHashSet();
        Run("outer-strip-with-a-real-hole-is-kept-separate", Main(), ring, true, false, fragmentHoles: 1);
        return checks;
    }

    private static object RecordedOuterWingStrips()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "outer-wing-strips-51c.json.gz");
        string fixtureHash;
        using (var file = File.OpenRead(path)) fixtureHash = Convert.ToHexStringLower(SHA256.HashData(file));
        Assert(fixtureHash == "c09b1178a97613a628b4d35fe0030ad9351ce0002a942f3cd9a495503b614719",
            "The exact recorded 51c footprint differs from its independently frozen fixture.");
        using var compressed = File.OpenRead(path);
        using var gzip = new GZipStream(compressed, CompressionMode.Decompress);
        using var document = JsonDocument.Parse(gzip);
        var metadata = document.RootElement;
        Assert(metadata.GetProperty("sourceTaskId").GetString() == "SURFACE-51c6873574c043f48059e0c27625837b"
            && metadata.GetProperty("sourceStitchedPlySha256").GetString() == "477e834c64a5e8b2ac6f32d42c271e766dc283f56a3ec442a24df620deb64db1",
            "Recorded outer-strip provenance changed.");
        var bodies = metadata.GetProperty("bodies").EnumerateArray().Select(body =>
        {
            var cells = new HashSet<(int R, int C)>();
            foreach (var run in body.GetProperty("runs").EnumerateArray())
            {
                int r = run[0].GetInt32(), first = run[1].GetInt32(), last = run[2].GetInt32();
                Assert(first < last, "Recorded footprint has an empty or reversed grid run.");
                for (int c = first; c < last; c++) Assert(cells.Add((r, c)), "Recorded footprint grid runs overlap.");
            }
            Assert(cells.Count == body.GetProperty("cells").GetInt32(), "Recorded footprint lost original measured cells.");
            return cells;
        }).ToArray();
        var main = bodies[0];
        var fragments = bodies[1..];
        var measured = bodies.SelectMany(b => b).ToHashSet();
        Assert(bodies.Length == 9 && main.Count == 101886 && fragments.Sum(p => p.Count) == 326
            && measured.Count == 102212, "Recorded 51c body/cell counts no longer match the original model.");
        var originalHoles = EnclosedGridCells(main);
        var source = PatchModel(main, fragments);
        var before = source.Validate();
        Assert(before.ClosedSolidCount == 9 && before.ThroughHoleCount == 11, "The frozen original model no longer has nine bodies and eleven holes.");
        var result = AngleSolidOutlineFiller.Fill(source, 10, mergeCoveredEdgeFragments: true);
        var after = result.Validate();
        var actual = Footprint(result, source.Reconstructions[0], 1);
        Assert(after.ClosedSolidCount == 1 && after.ThroughHoleCount == 11,
            "Keeping all recorded outer-wing strip measurements did not preserve one closed main body and eleven original holes.");
        Assert(measured.IsSubsetOf(actual) && !actual.Overlaps(originalHoles),
            "Recorded strip merging removed an original measured cell or filled an original enclosed hole.");
        Assert(result.OutlineFill is { MergedEdgeFragmentCount: 8, MergedEdgeFragmentCellCount: 326, ExcludedSmallIslandCount: 0 },
            "The actual 51c strips were deleted, omitted or reported with incorrect measured-cell provenance.");
        Assert(Math.Abs(after.VolumeMm3 - before.VolumeMm3 - (actual.Count - measured.Count) * 6 * Math.Sqrt(2)) < .001,
            "Recorded measured fragment cells were counted again as estimated added volume.");
        Assert(Footprint(source, source.Reconstructions[0], 1).SetEquals(measured), "Recorded source model was modified by strip merging.");
        return new { sourceTaskId = metadata.GetProperty("sourceTaskId").GetString(), fixtureSha256 = fixtureHash,
            originalMainCells = main.Count, preservedMeasuredFragmentCells = 326, originalHoleCellsPreserved = originalHoles.Count,
            sourceBodies = 9, finalBodies = 1, originalAndFinalHoles = 11, newEstimatedCells = actual.Count - measured.Count,
            allOriginalMeasuredCellsPreserved = true, measuredCellsExcludedFromAddedVolume = true };
    }

    private static HashSet<(int R, int C)> EnclosedGridCells(HashSet<(int R, int C)> occupied)
    {
        int r0 = occupied.Min(p => p.R), r1 = occupied.Max(p => p.R), c0 = occupied.Min(p => p.C), c1 = occupied.Max(p => p.C);
        var exterior = new HashSet<(int R, int C)>();
        var queue = new Queue<(int R, int C)>();
        void Visit(int r, int c)
        {
            if (r < r0 || r > r1 || c < c0 || c > c1 || occupied.Contains((r, c)) || !exterior.Add((r, c))) return;
            queue.Enqueue((r, c));
        }
        for (int r = r0; r <= r1; r++) { Visit(r, c0); Visit(r, c1); }
        for (int c = c0; c <= c1; c++) { Visit(r0, c); Visit(r1, c); }
        while (queue.TryDequeue(out var p)) { Visit(p.R - 1, p.C); Visit(p.R + 1, p.C); Visit(p.R, p.C - 1); Visit(p.R, p.C + 1); }
        return (from r in Enumerable.Range(r0, r1 - r0 + 1) from c in Enumerable.Range(c0, c1 - c0 + 1)
                where !occupied.Contains((r, c)) && !exterior.Contains((r, c)) select (R: r, C: c)).ToHashSet();
    }
}
