using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ThreeDScan.Infrastructure.Export;
using ThreeDScan.Infrastructure.Export.Models;

internal static class RecordedHoldoutChecks
{
    internal static void Run(Action<string, Func<object>> check)
    {
        check("recorded-bulb-steel-final-frame-holdout-remains-independent", BulbRecording);
        check("recorded-L-angle-near-end-support-keeps-independent-holdout", AngleRecording);
    }

    private static object BulbRecording() => Recording("holdout-overlap", "bulb_steel", false);
    private static object AngleRecording() => Recording("angle-end-support", "angle_steel", true);

    private static object Recording(string fixtureDirectory, string expectedMaterial, bool requireQualityPass)
    {
        string directory = Path.Combine(AppContext.BaseDirectory, "Fixtures", fixtureDirectory);
        using var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, "provenance.json")));
        var metadata = manifest.RootElement;
        Assert(metadata.GetProperty("material").GetString() == expectedMaterial, "The archived recording's independently identified material type changed.");
        var files = metadata.GetProperty("fixture").EnumerateArray().Select(item => item.Clone()).ToArray();
        Assert(files.Length == 2, "The archived seam needs exactly the original second and third source segments.");
        var clouds = files.Select(item => Read(Path.Combine(directory, item.GetProperty("file").GetString()!), item)).ToArray();
        var snapshots = clouds.Select(Snapshot).ToArray();
        var pair = ButtStitcher.Run(clouds[0], clouds[1]);
        var options = new ButtStitchOptions();
        var holdoutCounts = new List<object>();
        foreach (var (part, upper) in new[] { (pair.PartA, true), (pair.PartB, false) })
        {
            Assert(part.PlaneTrainingIndices.Length >= 500, "The recording bypassed the original minimum plane-fitting data requirement.");
            Assert(part.ProfileTrainingIndices.Length > 0 && part.ValidationIndices.Length > 0, "The recording passed by discarding its fitting or held-out data.");
            Assert((part.Frame.WingSupportLeftSurface is null) == (part.Frame.WingSupportRightSurface is null),
                "A near-end classifier was published without independent support for both material faces.");
            foreach (int index in part.Frame.WingSupportTrainingIndices)
            {
                double station = part.Frame.Align(part.Source.Points[index].Position).Y;
                double depth = upper ? -station : station;
                Assert(depth >= options.ProfileTrainingStartMm && depth <= options.ProfileTrainingEndMm,
                    "Near-end wing support used a point outside the independent profile-training band.");
            }
            if (part.Frame.WingSupportLeftSurface is { } nearLeft && part.Frame.WingSupportRightSurface is { } nearRight)
            {
                Assert(nearLeft.SampleCount >= 100 && nearRight.SampleCount >= 100
                    && nearLeft.RmsMm <= options.MaximumValidationRmsMm && nearRight.RmsMm <= options.MaximumValidationRmsMm,
                    "Near-end support bypassed either per-face sample support or the existing plane RMS bound.");
                Assert(part.Frame.WingSupportTrainingIndices.Length == nearLeft.SampleCount + nearRight.SampleCount,
                    "Near-end support provenance omitted points used as fitting input.");
            }
            var expected = Enumerable.Range(0, part.Source.Points.Length).Where(index =>
            {
                var p = part.Frame.Align(part.Source.Points[index].Position);
                double depth = upper ? -p.Y : p.Y;
                if (!part.Retained[index] || depth < 0 || depth > options.ValidationDepthMm) return false;
                var plane = p.X < 0 ? part.Frame.WingSupportLeftSurface ?? part.Frame.LeftSurface
                    : part.Frame.WingSupportRightSurface ?? part.Frame.RightSurface;
                double normalResidual = Math.Abs(p.Z - plane.A * p.X - plane.B * p.Y - plane.C)
                    / Math.Sqrt(1 + plane.A * plane.A + plane.B * plane.B);
                return normalResidual <= Math.Max(options.MinimumPlaneToleranceMm, 3 * plane.RmsMm);
            }).ToHashSet();
            Assert(expected.SetEquals(part.ValidationIndices),
                "Final-frame held-out measurements were removed to hide overlap with previously used fitting data.");
            Assert(!expected.Overlaps(part.PlaneTrainingIndices) && !expected.Overlaps(part.ProfileTrainingIndices)
                && !expected.Overlaps(part.Frame.WingSupportTrainingIndices),
                "An actual final-frame held-out point was already used to fit or refine the seam.");
            holdoutCounts.Add(new { upper, planeTraining = part.PlaneTrainingIndices.Length,
                profileTraining = part.ProfileTrainingIndices.Length, nearSupportTraining = part.Frame.WingSupportTrainingIndices.Length,
                independentlySelectedValidation = expected.Count });
        }
        Assert(pair.Validation.FitAndValidationIndicesDisjoint && pair.Validation.ProfileSampleCount >= 30,
            "The public seam result lost independent held-out cross-section validation.");
        if (requireQualityPass)
        {
            Assert(pair.PartA.Frame.WingSupportLeftSurface is not null && pair.PartB.Frame.WingSupportLeftSurface is not null,
                "The L-angle recording lost its independently trained near-end support classifier.");
            Assert(pair.Validation.Passed && pair.Validation.LeftEndWingSupportFraction >= .7 && pair.Validation.RightEndWingSupportFraction >= .7,
                $"The L-angle recording did not pass the unchanged geometry and 70% held-out support gates: support={pair.Validation.LeftEndWingSupportFraction:F6}/{pair.Validation.RightEndWingSupportFraction:F6}, RMS={pair.Validation.CrossSectionHeightRmsMm:F6}, P95={pair.Validation.CrossSectionHeightP95AbsoluteMm:F6}.");
        }
        Assert(pair.PartA.Source.Points.Length == clouds[0].Points.Length && pair.PartB.Source.Points.Length == clouds[1].Points.Length,
            "Frame stabilization removed source measurements.");
        Assert(clouds.Select(Snapshot).SequenceEqual(snapshots), "Frame stabilization changed archived source coordinates, attributes or provenance.");
        if (pair.Validation.CrossSectionHeightRmsMm > .5 || pair.Validation.CrossSectionHeightP95AbsoluteMm > 1)
            Assert(!pair.Validation.Passed, "The real recording passed after relaxing the existing 0.5mm RMS / 1mm P95 quality gates.");
        foreach (var item in files)
            Assert(Hash(Path.Combine(directory, item.GetProperty("file").GetString()!)) == item.GetProperty("sha256").GetString(),
                "The regression mutated an archived recording file.");
        return new { sourceTaskId = metadata.GetProperty("sourceTaskId").GetString(), material = expectedMaterial,
            seamNumber = metadata.GetProperty("seamNumber").GetInt32(),
            sourcePointCounts = clouds.Select(c => c.Points.Length).ToArray(), holdoutCounts,
            frames = new[] { new { end = "first-tail", pair.PartA.Frame.Origin, pair.PartA.Frame.LongAxis, pair.PartA.Frame.CrossAxis, pair.PartA.Frame.UpAxis },
                new { end = "second-head", pair.PartB.Frame.Origin, pair.PartB.Frame.LongAxis, pair.PartB.Frame.CrossAxis, pair.PartB.Frame.UpAxis } },
            pair.Validation, originalCoordinatesAndAttributesUnchanged = true, noMeasurementPointRemovedToHideOverlap = true };
    }

    private static ScanCloud Read(string path, JsonElement metadata)
    {
        Assert(Hash(path) == metadata.GetProperty("sha256").GetString(), "Archived CSV SHA-256 differs from its independent source-selection manifest.");
        int count = metadata.GetProperty("selectedPointCount").GetInt32();
        int stride = metadata.GetProperty("stride").GetInt32(), phase = metadata.GetProperty("phase").GetInt32();
        using var file = File.OpenRead(path);
        using var zipped = new GZipStream(file, CompressionMode.Decompress);
        using var reader = new StreamReader(zipped, Encoding.UTF8);
        Assert(reader.ReadLine() == "x,y,z,intensity,raw_point_index,source_point_index", "Unexpected recorded point schema.");
        var points = new List<SourceScanPoint>(count);
        while (reader.ReadLine() is { } line)
        {
            var fields = line.Split(',');
            Assert(fields.Length == 6, "The recorded point has incomplete geometry or provenance.");
            int sourceIndex = int.Parse(fields[5], CultureInfo.InvariantCulture);
            Assert(sourceIndex == points.Count * stride + phase && sourceIndex < metadata.GetProperty("originalPointCount").GetInt32(),
                "The recording no longer follows its declared original scanner-row selection.");
            var p = new ScanVector(double.Parse(fields[0], CultureInfo.InvariantCulture),
                double.Parse(fields[1], CultureInfo.InvariantCulture), double.Parse(fields[2], CultureInfo.InvariantCulture));
            Assert(double.IsFinite(p.X) && double.IsFinite(p.Y) && double.IsFinite(p.Z), "Recorded coordinates are nonfinite.");
            points.Add(new(sourceIndex, p, fields[3] + " " + fields[4]));
        }
        Assert(points.Count == count, "Recorded point count differs from its source-selection manifest.");
        string[] header = ["ply", "format ascii 1.0", "element vertex 0", "property float x", "property float y", "property float z",
            "property uchar intensity", "property int raw_point_index", "end_header"];
        return new(header, points.ToArray(), metadata.GetProperty("sourceSha256").GetString());
    }

    private static string Hash(string path) { using var file = File.OpenRead(path); return Convert.ToHexStringLower(SHA256.HashData(file)); }
    private static string Snapshot(ScanCloud cloud)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Span<byte> row = stackalloc byte[32];
        foreach (var point in cloud.Points)
        {
            System.Buffers.Binary.BinaryPrimitives.WriteInt64LittleEndian(row, BitConverter.DoubleToInt64Bits(point.Position.X));
            System.Buffers.Binary.BinaryPrimitives.WriteInt64LittleEndian(row[8..], BitConverter.DoubleToInt64Bits(point.Position.Y));
            System.Buffers.Binary.BinaryPrimitives.WriteInt64LittleEndian(row[16..], BitConverter.DoubleToInt64Bits(point.Position.Z));
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(row[24..], point.SourcePointIndex);
            var attributes = Encoding.UTF8.GetBytes(point.ExtraColumns);
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(row[28..], attributes.Length);
            hash.AppendData(row); hash.AppendData(attributes);
        }
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }
    private static void Assert(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
