using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Proteus.Services;
using Xunit;
using Xunit.Abstractions;

namespace Proteus.Tests;

/// <summary>
/// Where a refit creases a top (<see cref="Creases"/>): by part and by place as authored, after each solve stage, and at
/// the end with each stage switched off. The request is <see cref="CrumpleStagesLocalTests.TopRequest"/>'s.
/// </summary>
[Trait("Speed", "Slow")]
[Trait("Suite", "Diagnostic")]
[Collection(RefitCorpus.Collection)]
public class CreaseMapLocalTests(ITestOutputHelper output)
{
    private static readonly string[] Places = ["nipple", "breast", "ribs", "shoulder", "arm", "back"];

    [LocalDataFact(RefitCorpus.Rue, RefitCorpus.RueXb)]
    public void Crease_map()
    {
        var request = CrumpleStagesLocalTests.TopRequest();
        var author = RefitCorpus.Read(File.ReadAllBytes(request.Garment));
        var sets = BodyRetarget.Sets.From(author);
        Vector3 At(int n) => new(sets.NodeAt[n].X, sets.NodeAt[n].Y, sets.NodeAt[n].Z);

        var body = RefitCorpus.Read(File.ReadAllBytes(SourceChest(request)));
        var skin = body.Parts.Where(p => p.Island < 0 && SecondSkinWriter.IsBodySkinMaterial(p.Material)).SelectMany(p => p.Triangles).Distinct()
            .Select(v => new Vector3(body.Positions[v * 3], body.Positions[v * 3 + 1], body.Positions[v * 3 + 2])).Where(p => p.Y is > 1.1f and < 1.35f).ToArray();
        var tips = new[] { skin.Where(p => p.X > 0.03f).MaxBy(p => p.Z), skin.Where(p => p.X < -0.03f).MaxBy(p => p.Z) };
        output.WriteLine($"tips {string.Join(", ", tips.Select(t => $"({t.X * 1000:0} {t.Y * 1000:0} {t.Z * 1000:0})"))}");
        int Place(Vector3 p) => tips.Any(t => Vector3.Distance(p, t) < 0.03f) ? 0
            : MathF.Abs(p.X) > 0.17f ? 4 : p.Z < 0f ? 5 : p.Y > 1.30f ? 3 : p.Y > 1.15f ? 1 : 2;

        var labels = new Dictionary<int, string>();
        foreach (var part in author.Parts.Where(p => p.Island < 0))
            foreach (int v in part.Triangles) labels.TryAdd(sets.NodeOf[v], $"{part.Label} {Path.GetFileName(part.Material)}");
        var cloth = sets.ClothNodes.Select(n => (At: At(n), Label: labels.GetValueOrDefault(n, "?"))).ToArray();
        string LabelAt(Vector3 p) => cloth.MinBy(c => Vector3.DistanceSquared(c.At, p)).Label;
        string Row(SecondSkinWriter.Vec3[] d)
        {
            var found = Creases.Find(sets, d)!;
            return $"{found.Count,5}  " + string.Join("  ", Places.Select((name, i) => $"{name} {found.Count(p => Place(p) == i),4}"));
        }

        // PROTEUS_CREASE_WAYS names the switches to run, split at ','; every one without it.
        var named = Environment.GetEnvironmentVariable("PROTEUS_CREASE_WAYS") is { Length: > 0 } list ? list.Split(',') : null;
        var ways = CrumpleStagesLocalTests.Off.Where(o => named == null || named.Contains(o.Name)).ToArray();
        var stagesOf = new List<(string Stage, SecondSkinWriter.Vec3[] Delta)>[ways.Length];
        var shown = new int[ways.Length];
        Parallel.For(0, ways.Length, new ParallelOptions { MaxDegreeOfParallelism = 8 }, w =>
        {
            var runs = new List<List<(string, SecondSkinWriter.Vec3[])>>();
            var outcome = BodyRetarget.WithTuning(ways[w].Tuning, () => SingleRefit.Run(request, CrumpleStagesLocalTests.Maps(), trace: (stage, delta) =>
            {
                if (stage == "transfer") runs.Add([]);
                runs[^1].Add((stage, delta));
            }));
            stagesOf[w] = runs[outcome.PlanIndex];
            shown[w] = ChestRender.BustShowing(RefitCorpus.Read(outcome.Model!));
        });

        foreach (var (stage, d) in stagesOf[0]) output.WriteLine($"{stage,-14} {Row(d)}");
        foreach (var group in Creases.Find(sets, stagesOf[0][^1].Delta)!.GroupBy(p => (Label: LabelAt(p), Place: Place(p))).OrderByDescending(g => g.Count()).Take(16))
            output.WriteLine($"  {group.Key.Label}: {Places[group.Key.Place]} {group.Count()}");
        for (int w = 0; w < ways.Length; w++) output.WriteLine($"{ways[w].Name,-18} {shown[w],4} px {Row(stagesOf[w][^1].Delta)}");
    }

    /// <summary>The source body's chest whose size word the refit is told of, or its first.</summary>
    private static string SourceChest(SingleRefit.Request request)
    {
        string word = request.SourceHint switch { "S" => "Small", "M" => "Medium", "L" => "Large", _ => request.SourceHint ?? "" };
        var sizes = SingleRefit.Sizes(request.SourceBody, "_top", "0201");
        return Path.Combine(request.SourceBody, (sizes.FirstOrDefault(s => word.Length > 0 && s.FullLabel.EndsWith(word, StringComparison.OrdinalIgnoreCase)) ?? sizes[0]).Rel);
    }
}
