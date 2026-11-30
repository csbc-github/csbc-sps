using System.Reflection;
using ThreeDScan.Infrastructure.Export;
using ThreeDScan.Infrastructure.Export.Models;

internal static class PlaneRankingChecks
{
    internal static void Run(Action<string, Func<object>> check) =>
        check("broad-web-with-sparse-longitudinal-side-outranks-sparser-end-cap", LabelledThreeFaceRecording);

    private static object LabelledThreeFaceRecording()
    {
        // Independent physical labels: a 450x150mm web extrudes along +Y.
        // Its real longitudinal side is only 40mm tall and sparsely sampled.
        // The broad 450x40mm Y=0 end cap is sampled even less often. Both
        // candidate pairs meet the existing geometric gates, so success alone
        // cannot establish that the chosen intersection is the real long axis.
        var points = new List<ScanVector>();
        for (int x = 0; x < 100; x++)
            for (int y = 0; y < 100; y++) points.Add(new(450d * x / 99, 150d * y / 99, 0));
        int[] broad = Enumerable.Range(0, points.Count).ToArray();
        int start = points.Count;
        for (int y = 0; y < 40; y++)
            for (int z = 0; z < 10; z++) points.Add(new(0, 150d * y / 39, 40d * z / 9));
        int[] longitudinalSide = Enumerable.Range(start, points.Count - start).ToArray();
        start = points.Count;
        for (int x = 0; x < 20; x++)
            for (int z = 0; z < 5; z++) points.Add(new(450d * x / 19, 0, 40d * z / 4));
        int[] endCap = Enumerable.Range(start, points.Count - start).ToArray();
        var input = points.ToArray();
        var snapshot = (ScanVector[])input.Clone();
        var indices = Enumerable.Range(0, input.Length).ToArray();
        int[][] labels = [broad, longitudinalSide, endCap];
        ScanVector[] normals = [new(0, 0, 1), new(1, 0, 0), new(0, 1, 0)];
        int[][] permutations = [[0, 1, 2], [0, 2, 1], [1, 0, 2], [1, 2, 0], [2, 0, 1], [2, 1, 0]];
        var axes = new List<ScanVector>();
        var assembly = typeof(ButtStitcher).Assembly;
        var planeType = assembly.GetType("ThreeDScan.Infrastructure.Export.Models.PlaneFit", true)!;
        var fitting = assembly.GetType("ThreeDScan.Infrastructure.Export.GeometryFitting", true)!;
        var fitMethod = fitting.GetMethod("TryFitWings", BindingFlags.Static | BindingFlags.NonPublic)!;
        object Property(object value, string name) => value.GetType().GetProperty(name)!.GetValue(value)!;
        foreach (var permutation in permutations)
        {
            var planes = Array.CreateInstance(planeType, 3);
            for (int position = 0; position < permutation.Length; position++)
            {
                int label = permutation[position];
                var plane = Activator.CreateInstance(planeType, nonPublic: true)!;
                planeType.GetProperty("Normal")!.SetValue(plane, normals[label]);
                planeType.GetProperty("D")!.SetValue(plane, 0d);
                planeType.GetProperty("Rms")!.SetValue(plane, 0d);
                planeType.GetProperty("Indices")!.SetValue(plane, (int[])labels[label].Clone());
                planes.SetValue(plane, position);
            }
            var parameters = fitMethod.GetParameters();
            var values = parameters.Select(p => p.Name switch
            {
                "points" => (object?)input, "rawIndices" => indices, "maximumRms" => .5,
                "cancellationToken" => CancellationToken.None, "planeCandidates" => planes, _ => null,
            }).ToArray();
            bool fitted = (bool)fitMethod.Invoke(null, values)!;
            int resultIndex = Array.FindIndex(parameters, p => p.Name == "result");
            int reasonIndex = Array.FindIndex(parameters, p => p.Name == "reason");
            Assert(fitted && values[resultIndex] is not null, "The independently labelled three-face fixture failed its unchanged geometric candidate gates: " + values[reasonIndex]);
            object fit = values[resultIndex]!;
            var axis = (ScanVector)Property(fit, "LongAxis");
            var selected = ((int[])Property(Property(fit, "Left"), "Indices"))
                .Concat((int[])Property(Property(fit, "Right"), "Indices")).ToHashSet();
            Assert(axis.Dot(new(0, 1, 0)) > .999999 && longitudinalSide.All(selected.Contains)
                && !endCap.Any(selected.Contains) && selected.Count == broad.Length + longitudinalSide.Length,
                $"The broad web's sparse real longitudinal side was replaced by the sparser end cap: axis=({axis.X:F6},{axis.Y:F6},{axis.Z:F6}), selected={selected.Count}; expected +Y and all 400 labelled side samples.");
            Assert(input.SequenceEqual(snapshot) && indices.SequenceEqual(Enumerable.Range(0, input.Length)), "Candidate ranking changed original points or source-row provenance.");
            axes.Add(axis);
        }
        return new { broadWebPoints = broad.Length, realLongitudinalSidePoints = longitudinalSide.Length,
            distractingEndCapPoints = endCap.Length, independentlyKnownAxis = new ScanVector(0, 1, 0),
            candidateOrderings = permutations.Length, selectedAxes = axes, allRealSideSamplesSelected = true,
            noEndCapSubstitutedForSide = true, sourceUnchanged = true };
    }

    private static void Assert(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
