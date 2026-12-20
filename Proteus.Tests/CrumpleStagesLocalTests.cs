using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Proteus.Services;
using Xunit;
using Xunit.Abstractions;

namespace Proteus.Tests;

/// <summary>
/// Which refit stage crumples a flat panel spanning the cleavage: one garment (<c>PROTEUS_CRUMPLE_GARMENT</c>, a path,
/// with <c>PROTEUS_CRUMPLE_HINT</c> as its size word) refitted from Rue+ onto RueXB+ Puffy+Buff as Sorcha asks for it,
/// once as shipped and once with each stage switched off. With <c>PROTEUS_RENDERS</c> set, each stage leaves a sheet:
/// the shipped fit above the fit without that stage.
/// </summary>
[Trait("Speed", "Slow")]
[Trait("Suite", "Diagnostic")]
[Collection(RefitCorpus.Collection)]
public class CrumpleStagesLocalTests(ITestOutputHelper output)
{
    private static readonly (string Name, BodyRetarget.Tuning Tuning)[] Off =
    [
        ("shipped", new()),
        ("no-follow", new(NoFollow: true)),
        ("no-layer-knit", new(NoLayerKnit: true)),
        ("no-relax", new(NoRelax: true)),
        ("no-face-settle", new(NoFaceSettle: true)),
        ("no-underbust-lift", new(NoUnderbustLift: true)),
        ("no-rim-lift", new(NoRimLift: true)),
        ("no-keep-standoff", new(NoKeepStandoff: true)),
        ("no-deep-clear", new(NoDeepClear: true)),
        ("no-snap-push", new(NoSnapPush: true)),
        ("no-layer-order", new(NoLayerOrder: true)),
        ("no-nipple-smooth", new(NoNippleSmooth: true)),
        ("no-skin-press", new(NoSkinPress: true)),
        ("no-settle", new(NoSettle: true)),
        ("no-weight-smooth", new(NoWeightSmooth: true)),
        ("no-coarse-sag", new(NoCoarseSag: true)),
        ("no-open-edge-fit", new(NoOpenEdgeFit: true)),
    ];

    /// <summary>The body the garment was made on: the mod <c>PROTEUS_CRUMPLE_SOURCE</c> names, else Rue+.</summary>
    private static string Source()
        => Environment.GetEnvironmentVariable("PROTEUS_CRUMPLE_SOURCE") is { Length: > 0 } mod
            ? System.IO.Path.Combine(Environment.GetEnvironmentVariable(LocalData.Mods)!, mod) : LocalData.Path(RefitCorpus.Rue);

    /// <summary>The texture-layout maps in the plugin folder <c>PROTEUS_CRUMPLE_UVMAPS</c> names (its <c>uvmaps</c>), for a
    /// garment made on a body of another layout; null without it.</summary>
    private static UVRemapService? Maps()
        => Environment.GetEnvironmentVariable("PROTEUS_CRUMPLE_UVMAPS") is { Length: > 0 } folder
            ? new UVRemapService(NSubstitute.Substitute.For<Dalamud.Plugin.Services.IPluginLog>(), folder) : null;

    [LocalDataFact(RefitCorpus.Rue, RefitCorpus.RueXb)]
    public void Each_stage_off()
    {
        string garment = Environment.GetEnvironmentVariable("PROTEUS_CRUMPLE_GARMENT")
                         ?? throw new InvalidOperationException("set PROTEUS_CRUMPLE_GARMENT");
        string? hint = Environment.GetEnvironmentVariable("PROTEUS_CRUMPLE_HINT");
        string chest = Environment.GetEnvironmentVariable("PROTEUS_CRUMPLE_CHEST") ?? "Puffy+Buff";
        string target = LocalData.Path(RefitCorpus.RueXb), source = Source();
        var size = SingleRefit.Sizes(target, "_top", "0201").First(o => o.FullLabel.EndsWith(" " + chest));
        var genA = SingleRefit.Sizes(target, "_dwn", "0201").First(o => o.FullLabel.EndsWith("Gen A"));
        var request = new SingleRefit.Request(garment, "_top", "0201", source, null, null, target, size.Rel, null,
                                              TargetLegs: genA.Rel, SourceHint: hint);
        var fits = new ModelParts?[Off.Length];
        var hashes = new string[Off.Length];
        Parallel.For(0, Off.Length, k =>
        {
            var outcome = BodyRetarget.WithTuning(Off[k].Tuning, () => SingleRefit.Run(request, Maps()));
            fits[k] = outcome.Model is { } bytes ? RefitCorpus.Read(bytes) : null;
            hashes[k] = outcome.Model is { } b ? Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(b))[..12] : outcome.Message;
        });
        for (int k = 0; k < Off.Length; k++)
        {
            output.WriteLine($"{Off[k].Name}\t{hashes[k]}{(hashes[k] == hashes[0] && k > 0 ? "\tsame as shipped" : "")}");
            if (k > 0 && hashes[k] != hashes[0]) ChestRender.Write([fits[0], fits[k]], $"{k:00}-{Off[k].Name}");
        }
        ChestRender.Write([RefitCorpus.Read(File.ReadAllBytes(garment)), fits[0]], "00-author-shipped");
        Assert.NotNull(fits[0]);
    }

    /// <summary>
    /// After each solve stage, how far the cloth's moves near the cleavage are out of line with their neighbours': the
    /// mean and 95th percentile, in mm, of each node's move minus its neighbours' mean move, over the cloth nodes in front
    /// of the sternum between the breasts and under them (as authored, |x| under 7 cm, 1.00 to 1.25 m up).
    /// </summary>
    [LocalDataFact(RefitCorpus.Rue, RefitCorpus.RueXb)]
    public void Stage_roughness()
    {
        string garment = Environment.GetEnvironmentVariable("PROTEUS_CRUMPLE_GARMENT")
                         ?? throw new InvalidOperationException("set PROTEUS_CRUMPLE_GARMENT");
        string? hint = Environment.GetEnvironmentVariable("PROTEUS_CRUMPLE_HINT");
        string chest = Environment.GetEnvironmentVariable("PROTEUS_CRUMPLE_CHEST") ?? "Puffy+Buff";
        string target = LocalData.Path(RefitCorpus.RueXb), source = Source();
        var size = SingleRefit.Sizes(target, "_top", "0201").First(o => o.FullLabel.EndsWith(" " + chest));
        var genA = SingleRefit.Sizes(target, "_dwn", "0201").First(o => o.FullLabel.EndsWith("Gen A"));
        var request = new SingleRefit.Request(garment, "_top", "0201", source, null, null, target, size.Rel, null,
                                              TargetLegs: genA.Rel, SourceHint: hint);
        var runs = new List<List<(string Stage, SecondSkinWriter.Vec3[] Delta)>>();
        var outcome = SingleRefit.Run(request, Maps(), trace: (stage, delta) =>
        {
            if (stage == "transfer") runs.Add([]);
            runs[^1].Add((stage, delta));
        });
        output.WriteLine($"refit: {outcome.Message}");
        Assert.NotEmpty(runs);
        var sets = BodyRetarget.Sets.From(RefitCorpus.Read(File.ReadAllBytes(garment)));
        var stages = runs[0];
        Assert.Equal(sets.NodeCount, stages[0].Delta.Length);
        var cloth = new HashSet<int>(sets.ClothNodes);
        var region = Enumerable.Range(0, sets.NodeCount).Where(n => cloth.Contains(n) && sets.Adj[n].Count > 0
            && Math.Abs(sets.NodeAt[n].X) < 0.07f && sets.NodeAt[n].Y is > 1.00f and < 1.25f && sets.NodeAt[n].Z > 0f).ToArray();
        output.WriteLine($"{runs.Count} plan(s), {region.Length} cloth nodes in the region");
        var bytes = File.ReadAllBytes(garment);
        var nodeSides = BodyRetarget.NodeSides(sets, ModelSkinReader.Read(bytes, null, null),
                                               new HashSet<string>(SecondSkinWriter.Parse(bytes).BoneNames));
        if (nodeSides == null) output.WriteLine("no garment sides");
        else
            foreach (var band in new[] { 0.01f, 0.03f, 0.07f })
            {
                var inBand = region.Where(n => Math.Abs(sets.NodeAt[n].X) < band).ToArray();
                output.WriteLine($"|x| < {band * 100:0} cm: {inBand.Length} nodes, left {inBand.Count(n => nodeSides[n] > 0)}, "
                                 + $"right {inBand.Count(n => nodeSides[n] < 0)}, neither {inBand.Count(n => nodeSides[n] == 0)}");
            }
        foreach (var (stage, d) in stages)
        {
            var off = region.Select(n =>
            {
                float x = 0, y = 0, z = 0;
                foreach (int m in sets.Adj[n]) { x += d[m].X; y += d[m].Y; z += d[m].Z; }
                int c = sets.Adj[n].Count;
                return MathF.Sqrt(MathF.Pow(d[n].X - x / c, 2) + MathF.Pow(d[n].Y - y / c, 2) + MathF.Pow(d[n].Z - z / c, 2)) * 1000f;
            }).Order().ToArray();
            float move = region.Average(n => MathF.Sqrt(d[n].X * d[n].X + d[n].Y * d[n].Y + d[n].Z * d[n].Z)) * 1000f;
            output.WriteLine($"{stage,-14} rough mean {off.Average():0.00} mm  p95 {off[(int)(off.Length * 0.95)]:0.00} mm  max {off[^1]:0.00} mm  (mean move {move:0.0} mm)");
        }

        // The points most out of line after the transfer and at the end of the solve.
        System.Numerics.Vector3 Mean(SecondSkinWriter.Vec3[] d, int n)
        {
            var sum = System.Numerics.Vector3.Zero;
            foreach (int m in sets.Adj[n]) sum += new System.Numerics.Vector3(d[m].X, d[m].Y, d[m].Z);
            return sum / sets.Adj[n].Count;
        }
        float Off(SecondSkinWriter.Vec3[] d, int n)
            => System.Numerics.Vector3.Distance(new System.Numerics.Vector3(d[n].X, d[n].Y, d[n].Z), Mean(d, n));
        foreach (var name in new[] { "transfer", "layer-order" })
        {
            var d = stages.First(s => s.Stage == name).Delta;
            output.WriteLine($"worst after {name}: x y z mm, move mm, neighbours' mean move mm, side, neighbours");
            foreach (var n in region.OrderByDescending(n => Off(d, n)).Take(12))
            {
                var at = sets.NodeAt[n];
                var mean = Mean(d, n);
                output.WriteLine($"  {at.X * 1000:0} {at.Y * 1000:0} {at.Z * 1000:0}  move ({d[n].X * 1000:0.0} {d[n].Y * 1000:0.0} {d[n].Z * 1000:0.0})"
                                 + $"  around ({mean.X * 1000:0.0} {mean.Y * 1000:0.0} {mean.Z * 1000:0.0})  side {nodeSides?[n]}  {sets.Adj[n].Count} adj");
            }
        }

        // The garment as each stage left it, one row per stage, under its author's model.
        string[] shown = ["transfer", "knit", "follow", "push", "unfold", "relax", "layer-order"];
        var rows = new List<ModelParts?> { RefitCorpus.Read(File.ReadAllBytes(garment)) };
        foreach (var name in shown)
        {
            var d = stages.First(s => s.Stage == name).Delta;
            var model = RefitCorpus.Read(File.ReadAllBytes(garment));
            for (int v = 0; v < sets.NodeOf.Length; v++)
            {
                var m = d[sets.NodeOf[v]];
                model.Positions[v * 3] += m.X;
                model.Positions[v * 3 + 1] += m.Y;
                model.Positions[v * 3 + 2] += m.Z;
            }
            rows.Add(model);
        }
        ChestRender.Write(rows, "stages-" + string.Join("-", shown));
    }
}
