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
        ("no-give-up", new(NoGiveUp: true)),
        ("no-give-up-reach", new(NoGiveUpReach: true)),
        ("no-face-leave", new(NoFaceLeave: true)),
    ];

    /// <summary>The size word <c>PROTEUS_CRUMPLE_HINT</c> holds; null when it is unset or empty.</summary>
    private static string? Hint()
        => Environment.GetEnvironmentVariable("PROTEUS_CRUMPLE_HINT") is { Length: > 0 } hint ? hint : null;

    /// <summary>The switch <c>PROTEUS_CRUMPLE_TUNING</c> names among <see cref="Off"/>, else the refit as shipped.</summary>
    private static BodyRetarget.Tuning Named()
        => Environment.GetEnvironmentVariable("PROTEUS_CRUMPLE_TUNING") is { Length: > 0 } name
            ? Off.Single(o => o.Name == name).Tuning : Off[0].Tuning;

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
        string? hint = Hint();
        string chest = Environment.GetEnvironmentVariable("PROTEUS_CRUMPLE_CHEST") ?? "Puffy+Buff";
        string target = LocalData.Path(RefitCorpus.RueXb), source = Source();
        var size = SingleRefit.Sizes(target, "_top", "0201").First(o => o.FullLabel.EndsWith(" " + chest));
        var genA = SingleRefit.Sizes(target, "_dwn", "0201").First(o => o.FullLabel.EndsWith("Gen A"));
        var request = new SingleRefit.Request(garment, "_top", "0201", source, null, null, target, size.Rel, null,
                                              TargetLegs: genA.Rel, SourceHint: hint);
        var fits = new ModelParts?[Off.Length];
        var hashes = new string[Off.Length];
        var counts = new string[Off.Length];
        Parallel.For(0, Off.Length, k =>
        {
            BodyRetarget.SolvedTrace.Value = (sets, d) => counts[k] = $"creases {Creases.Count(sets, d)}  teeth {Creases.Teeth(sets, d)}";
            var outcome = BodyRetarget.WithTuning(Off[k].Tuning, () => SingleRefit.Run(request, Maps()));
            fits[k] = outcome.Model is { } bytes ? RefitCorpus.Read(bytes) : null;
            hashes[k] = outcome.Model is { } b ? Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(b))[..12] : outcome.Message;
        });
        for (int k = 0; k < Off.Length; k++)
        {
            output.WriteLine($"{Off[k].Name}\t{hashes[k]}\t{(fits[k] is { } fit ? $"{ChestRender.BustShowing(fit)} px" : "refused")}"
                             + $"\t{counts[k]}{(hashes[k] == hashes[0] && k > 0 ? "\tsame as shipped" : "")}");
            if (k > 0 && hashes[k] != hashes[0]) ChestRender.Write([fits[0], fits[k]], $"{k:00}-{Off[k].Name}");
        }
        ChestRender.Write([RefitCorpus.Read(File.ReadAllBytes(garment)), fits[0]], "00-author-shipped");
        Assert.NotNull(fits[0]);
    }

    /// <summary>
    /// The garment's fit drawn with the target's Gen A legs at their crotch, from the front, underneath and behind, under
    /// its author's model drawn with the source legs <c>PROTEUS_CRUMPLE_SOURCE_LEGS</c> names (a path; none leaves that
    /// row out). With <c>PROTEUS_CRUMPLE_OUTFIT_LEGS</c> (a path), the refit reads the hips the garment was made on off
    /// that model instead of the garment's hem. Prints the skin pixels showing through the cloth within 10 cm of the
    /// crotch, per view.
    /// </summary>
    [LocalDataFact(RefitCorpus.Rue, RefitCorpus.RueXb)]
    public void Crotch_views()
    {
        string garment = Environment.GetEnvironmentVariable("PROTEUS_CRUMPLE_GARMENT")
                         ?? throw new InvalidOperationException("set PROTEUS_CRUMPLE_GARMENT");
        string chest = Environment.GetEnvironmentVariable("PROTEUS_CRUMPLE_CHEST") ?? "Puffy+Buff";
        string? outfitLegs = Environment.GetEnvironmentVariable("PROTEUS_CRUMPLE_OUTFIT_LEGS") is { Length: > 0 } o ? o : null;
        string? sourceLegs = Environment.GetEnvironmentVariable("PROTEUS_CRUMPLE_SOURCE_LEGS") is { Length: > 0 } s ? s : null;
        string target = LocalData.Path(RefitCorpus.RueXb), source = Source();
        var size = SingleRefit.Sizes(target, "_top", "0201").First(o => o.FullLabel.EndsWith(" " + chest));
        var genA = SingleRefit.Sizes(target, "_dwn", "0201").First(o => o.FullLabel.EndsWith("Gen A"));
        var request = new SingleRefit.Request(garment, "_top", "0201", source, null, null, target, size.Rel, null,
                                              TargetLegs: genA.Rel, OutfitLegs: outfitLegs, SourceHint: Hint());
        var outcome = BodyRetarget.WithTuning(Named(), () => SingleRefit.Run(request, Maps()));
        output.WriteLine($"refit: {outcome.Message}");
        Assert.NotNull(outcome.Model);

        var legsBytes = File.ReadAllBytes(System.IO.Path.Combine(target, genA.Rel));
        var legs = RefitCorpus.Read(legsBytes);
        var crotch = BodyRetarget.FindCrotch([(legs, ModelSkinReader.Read(legsBytes, null, null)!)])
                     ?? throw new InvalidOperationException("no crotch on the target legs");
        var rows = new List<(string Name, ModelParts Model)>
        {
            ("fit", Merge(RefitCorpus.Read(outcome.Model!), legs)), ("fit alone", RefitCorpus.Read(outcome.Model!)),
        };
        rows.Insert(0, ("author alone", RefitCorpus.Read(File.ReadAllBytes(garment))));
        foreach (var (name, model) in new[] { ("legs", legs), ("fit", RefitCorpus.Read(outcome.Model!)) })
            foreach (var part in model.Parts.Where(p => p.Island < 0))
                output.WriteLine($"part {name}: {part.Material} label {part.Label} tris {part.Triangles.Length / 3} attrs {part.AttributeMask:X} " +
                                 $"skin {SecondSkinWriter.IsBodySkinMaterial(part.Material)} cloth {FacePoke.IsCloth(part)}");
        if (sourceLegs != null)
            rows.Insert(0, ("author", Merge(RefitCorpus.Read(File.ReadAllBytes(garment)), RefitCorpus.Read(File.ReadAllBytes(sourceLegs)))));

        // How far the fit's own skin around the crotch lies off the target legs' skin.
        var legsSkin = new SkinDepth([legs]);
        var fitModel = RefitCorpus.Read(outcome.Model!);
        var own = fitModel.Parts.Where(p => p.Island < 0 && SecondSkinWriter.IsBodySkinMaterial(p.Material))
            .SelectMany(p => p.Triangles).Distinct()
            .Select(v => new System.Numerics.Vector3(fitModel.Positions[v * 3], fitModel.Positions[v * 3 + 1], fitModel.Positions[v * 3 + 2]))
            .Where(p => System.Numerics.Vector3.Distance(p, crotch.At) < 0.15f).Select(legsSkin.Depth).Where(float.IsFinite).Order().ToArray();
        if (own.Length > 0)
            output.WriteLine($"own skin off the legs skin near the crotch: {own.Length} vertices, p5 {own[own.Length / 20] * 1000:0.0} mm, " +
                             $"median {own[own.Length / 2] * 1000:0.0} mm, p95 {own[own.Length * 19 / 20] * 1000:0.0} mm; " +
                             $"{own.Count(d => MathF.Abs(d) < 0.0003f)} within 0.3 mm");

        float half = float.TryParse(Environment.GetEnvironmentVariable("PROTEUS_CRUMPLE_HALF"), System.Globalization.CultureInfo.InvariantCulture, out float h) ? h : 0.17f;
        (float Yaw, float Pitch)[] angles = [(0f, -20f), (0f, -75f), (180f, -20f)];
        int width = ClothView.Size * angles.Length;
        var rgb = ClothRender.Blank(width, ClothView.Size * rows.Count);
        for (int r = 0; r < rows.Count; r++)
            for (int a = 0; a < angles.Length; a++)
            {
                var view = ClothView.Draw(rows[r].Model, new ClothView.Camera(crotch.At, half, angles[a].Yaw, angles[a].Pitch), clothBeneath: true);
                var through = ClothView.Through(view).Where(p => System.Numerics.Vector3.Distance(view.CentreAt(p), crotch.At) < 0.10f).ToHashSet();
                output.WriteLine($"{rows[r].Name} view {a}: {through.Count} skin px through the cloth near the crotch");
                ClothRender.Paint(view, through, rgb, width, a * ClothView.Size, r * ClothView.Size);
            }
        ClothRender.WritePng(rgb, width, ClothView.Size * rows.Count, "crotch");
    }

    /// <summary>
    /// Where the cloth around the target's crotch goes under its skin: for the cloth nodes that end within 10 cm of the
    /// crotch, after each solve stage, how many lie over 1 mm under the target's skin (its chest and Gen A legs) and how
    /// deep; how many lay under the source legs <c>PROTEUS_CRUMPLE_SOURCE_LEGS</c> names as authored; and why the push
    /// left their faces (<see cref="BodyRetarget.FaceTrace"/>) and what it asked of them (<see cref="BodyRetarget.PushTrace"/>).
    /// </summary>
    [LocalDataFact(RefitCorpus.Rue, RefitCorpus.RueXb)]
    public void Crotch_depth()
    {
        string garment = Environment.GetEnvironmentVariable("PROTEUS_CRUMPLE_GARMENT")
                         ?? throw new InvalidOperationException("set PROTEUS_CRUMPLE_GARMENT");
        string chest = Environment.GetEnvironmentVariable("PROTEUS_CRUMPLE_CHEST") ?? "Puffy+Buff";
        string? sourceLegs = Environment.GetEnvironmentVariable("PROTEUS_CRUMPLE_SOURCE_LEGS") is { Length: > 0 } s ? s : null;
        string? outfitLegs = Environment.GetEnvironmentVariable("PROTEUS_CRUMPLE_OUTFIT_LEGS") is { Length: > 0 } o ? o : null;
        string target = LocalData.Path(RefitCorpus.RueXb), source = Source();
        var size = SingleRefit.Sizes(target, "_top", "0201").First(o => o.FullLabel.EndsWith(" " + chest));
        var genA = SingleRefit.Sizes(target, "_dwn", "0201").First(o => o.FullLabel.EndsWith("Gen A"));
        var request = new SingleRefit.Request(garment, "_top", "0201", source, null, null, target, size.Rel, null,
                                              TargetLegs: genA.Rel, OutfitLegs: outfitLegs, SourceHint: Hint());

        int plan = -1;
        var runs = new List<List<(string Stage, SecondSkinWriter.Vec3[] Delta)>>();
        var faces = new List<(int Plan, (int, int, int) Face, string Tag)>();
        var needs = new List<(int Plan, string Key, float[] Need)>();
        BodyRetarget.Sets? solvedSets = null;
        BodyRetarget.FaceTrace.Value = (face, tag) => { lock (faces) faces.Add((plan, face, tag)); };
        BodyRetarget.PushTrace.Value = (key, need) => { lock (needs) needs.Add((plan, key, need)); };
        BodyRetarget.SolvedTrace.Value = (sets, _) => solvedSets ??= sets;
        SingleRefit.Outcome outcome;
        try
        {
            outcome = BodyRetarget.WithTuning(Named(), () => SingleRefit.Run(request, Maps(), trace: (stage, delta) =>
            {
                if (stage == "transfer") { runs.Add([]); plan++; }
                runs[^1].Add((stage, delta));
            }));
        }
        finally
        {
            BodyRetarget.FaceTrace.Value = null;
            BodyRetarget.PushTrace.Value = null;
            BodyRetarget.SolvedTrace.Value = null;
        }
        output.WriteLine($"refit: {outcome.Message}");
        Assert.NotNull(solvedSets);
        var sets = solvedSets!;
        int kept = outcome.Message.Contains("flattened further", StringComparison.Ordinal) ? runs.Count - 1 : 0;
        var stages = runs[kept];

        var legsBytes = File.ReadAllBytes(System.IO.Path.Combine(target, genA.Rel));
        var legs = RefitCorpus.Read(legsBytes);
        var crotch = BodyRetarget.FindCrotch([(legs, ModelSkinReader.Read(legsBytes, null, null)!)])
                     ?? throw new InvalidOperationException("no crotch on the target legs");
        var skin = new SkinDepth([legs, RefitCorpus.Read(File.ReadAllBytes(System.IO.Path.Combine(target, size.Rel)))]);
        var final = stages[^1].Delta;
        System.Numerics.Vector3 At(int n, SecondSkinWriter.Vec3[] d)
            => new(sets.NodeAt[n].X + d[n].X, sets.NodeAt[n].Y + d[n].Y, sets.NodeAt[n].Z + d[n].Z);
        // PROTEUS_CRUMPLE_BAND=belly: the front of the belly 3 to 20 cm above the crotch instead.
        bool belly = Environment.GetEnvironmentVariable("PROTEUS_CRUMPLE_BAND") == "belly";
        var region = sets.ClothNodes.Where(n => At(n, final) is var p && (belly
            ? p.Y - crotch.At.Y is > 0.03f and < 0.20f && p.Z > crotch.At.Z && MathF.Abs(p.X) < 0.12f
            : System.Numerics.Vector3.Distance(p, crotch.At) < 0.10f)).ToArray();
        var inRegion = new bool[sets.NodeCount];
        foreach (int n in region) inRegion[n] = true;
        output.WriteLine($"{runs.Count} plan(s), plan {kept} kept; {region.Length} cloth nodes end {(belly ? "on the belly" : "within 10 cm of the crotch")}");

        if (sourceLegs != null)
        {
            var authorSkin = new SkinDepth([RefitCorpus.Read(File.ReadAllBytes(sourceLegs))]);
            var zero = new SecondSkinWriter.Vec3[sets.NodeCount];
            var depths = region.Select(n => authorSkin.Depth(At(n, zero))).Where(float.IsFinite).ToArray();
            output.WriteLine($"as authored, against the source legs: {depths.Count(d => d < -0.001f)} over 1 mm under, " +
                             $"{depths.Count(d => d is >= -0.001f and < 0f)} within 1 mm under, {depths.Count(d => d >= 0f)} outside");
            // The cloth that ends under the target skin, by how it was authored, and what the push asked of it.
            var ends = region.Where(n => skin.Depth(At(n, final)) < -0.0002f).ToArray();
            var guarded = needs.LastOrDefault(x => x.Plan == kept && x.Key == "need-guarded").Need;
            var direct = needs.LastOrDefault(x => x.Plan == kept && x.Key == "need-direct").Need;
            foreach (var (label, test) in new (string, Func<float, bool>)[]
                     {
                         ("authored outside", d => d >= 0f), ("authored within 1 mm under", d => d is >= -0.001f and < 0f),
                         ("authored 1 to 8 mm under", d => d is >= -0.008f and < -0.001f), ("authored deeper", d => d < -0.008f),
                         ("authored off the legs", d => !float.IsFinite(d)),
                     })
            {
                var these = ends.Where(n => test(authorSkin.Depth(At(n, zero)))).ToArray();
                if (these.Length == 0) continue;
                output.WriteLine($"ends under, {label}: {these.Length}, mean end depth {-these.Average(n => skin.Depth(At(n, final))) * 1000:0.0} mm; " +
                                 $"pushed directly {these.Count(n => direct?[n] > 0f)}, after the guard {these.Count(n => guarded?[n] > 0f)}; " +
                                 $"mean y {these.Average(n => At(n, final).Y):0.000} z-crotch {these.Average(n => At(n, final).Z - crotch.At.Z) * 1000:0} mm");
            }
        }
        foreach (var (stage, d) in stages)
        {
            var depths = region.Select(n => skin.Depth(At(n, d))).Where(float.IsFinite).ToArray();
            var under = depths.Where(x => x < -0.001f).ToArray();
            output.WriteLine($"{stage,-14} {under.Length,5} over 1 mm under the target skin" +
                             (under.Length > 0 ? $", mean {-under.Average() * 1000:0.0} mm, worst {-under.Min() * 1000:0.0} mm" : ""));
        }

        foreach (var group in faces.Where(f => f.Plan == kept && inRegion[f.Face.Item1] && inRegion[f.Face.Item2] && inRegion[f.Face.Item3])
                                   .GroupBy(f => f.Tag).OrderByDescending(g => g.Count()))
            output.WriteLine($"faces {group.Key}: {group.Count()}");
        foreach (var (_, key, need) in needs.Where(x => x.Plan == kept && x.Need.Length == sets.NodeCount))
        {
            var mine = region.Select(n => need[n]).ToArray();
            output.WriteLine($"push {key}: {mine.Count(x => x > 0f)} nodes, most {mine.DefaultIfEmpty().Max() * 1000:0.0}");
        }
    }

    /// <summary>How far a point lies out of a body's skin along the normal of the skin vertex nearest it (within 3 cm;
    /// NaN beyond), negative under it. Rough, for a diagnostic.</summary>
    private sealed class SkinDepth
    {
        private const float Cell = 0.01f;
        private readonly Dictionary<(int, int, int), List<(System.Numerics.Vector3 At, System.Numerics.Vector3 Normal)>> cells = new();

        internal SkinDepth(IEnumerable<ModelParts> models)
        {
            foreach (var m in models)
                for (int v = 0; v * 3 + 2 < m.Positions.Length; v++)
                {
                    var at = new System.Numerics.Vector3(m.Positions[v * 3], m.Positions[v * 3 + 1], m.Positions[v * 3 + 2]);
                    var normal = new System.Numerics.Vector3(m.Normals[v * 3], m.Normals[v * 3 + 1], m.Normals[v * 3 + 2]);
                    if (normal.LengthSquared() < 1e-12f) continue;
                    var key = Key(at);
                    if (!cells.TryGetValue(key, out var list)) cells[key] = list = [];
                    list.Add((at, System.Numerics.Vector3.Normalize(normal)));
                }
        }

        private static (int, int, int) Key(System.Numerics.Vector3 p)
            => ((int)MathF.Floor(p.X / Cell), (int)MathF.Floor(p.Y / Cell), (int)MathF.Floor(p.Z / Cell));

        internal float Depth(System.Numerics.Vector3 p)
        {
            var (x, y, z) = Key(p);
            float best = 0.03f * 0.03f, depth = float.NaN;
            for (int i = -3; i <= 3; i++)
                for (int j = -3; j <= 3; j++)
                    for (int k = -3; k <= 3; k++)
                        if (cells.TryGetValue((x + i, y + j, z + k), out var list))
                            foreach (var (at, normal) in list)
                                if (System.Numerics.Vector3.DistanceSquared(p, at) is var d2 && d2 < best)
                                    (best, depth) = (d2, System.Numerics.Vector3.Dot(p - at, normal));
            return depth;
        }
    }

    /// <summary>Two models as one to draw, the second's vertices after the first's, every part kept.</summary>
    private static ModelParts Merge(ModelParts a, ModelParts b)
    {
        int na = a.Positions.Length / 3;
        var parts = a.Parts.ToList();
        parts.AddRange(b.Parts.Select(p => new ModelPart
        {
            Mesh = p.Mesh, Submesh = p.Submesh, Island = p.Island, Label = p.Label, Material = p.Material,
            Triangles = [.. p.Triangles.Select(t => t + na)], Ordinals = p.Ordinals, AttributeMask = p.AttributeMask,
            Min = p.Min, Max = p.Max, Toggleable = p.Toggleable,
        }));
        return new ModelParts
        {
            Positions = [.. a.Positions, .. b.Positions], Normals = [.. a.Normals, .. b.Normals], MeshSpans = a.MeshSpans,
            Parts = parts, AttributeNames = a.AttributeNames, Min = System.Numerics.Vector3.Min(a.Min, b.Min),
            Max = System.Numerics.Vector3.Max(a.Max, b.Max), ShatteredSubmeshes = a.ShatteredSubmeshes,
        };
    }

    /// <summary>Triangles the moves turn over against the garment as authored, as the refit's unfold counts them.</summary>
    private static int Folded(BodyRetarget.Sets sets, SecondSkinWriter.Vec3[] d)
    {
        System.Numerics.Vector3 At(int n, bool moved) => new System.Numerics.Vector3(sets.NodeAt[n].X, sets.NodeAt[n].Y, sets.NodeAt[n].Z)
            + (moved ? new System.Numerics.Vector3(d[n].X, d[n].Y, d[n].Z) : default);
        int folded = 0;
        for (int t = 0; t + 2 < sets.Tris.Length; t += 3)
        {
            int va = sets.Tris[t], vb = sets.Tris[t + 1], vc = sets.Tris[t + 2];
            if (va < 0 || vb < 0 || vc < 0) continue;
            int a = sets.NodeOf[va], b = sets.NodeOf[vb], c = sets.NodeOf[vc];
            if (a == b || b == c || c == a) continue;
            var n0 = System.Numerics.Vector3.Cross(At(b, false) - At(a, false), At(c, false) - At(a, false));
            if (n0.Length() <= 1e-12f) continue;
            var n1 = System.Numerics.Vector3.Cross(At(b, true) - At(a, true), At(c, true) - At(a, true));
            if (System.Numerics.Vector3.Dot(n0, n1) < 0f) folded++;
        }
        return folded;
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
        string? hint = Hint();
        string chest = Environment.GetEnvironmentVariable("PROTEUS_CRUMPLE_CHEST") ?? "Puffy+Buff";
        string target = LocalData.Path(RefitCorpus.RueXb), source = Source();
        var size = SingleRefit.Sizes(target, "_top", "0201").First(o => o.FullLabel.EndsWith(" " + chest));
        var genA = SingleRefit.Sizes(target, "_dwn", "0201").First(o => o.FullLabel.EndsWith("Gen A"));
        var request = new SingleRefit.Request(garment, "_top", "0201", source, null, null, target, size.Rel, null,
                                              TargetLegs: genA.Rel, SourceHint: hint);
        var runs = new List<List<(string Stage, SecondSkinWriter.Vec3[] Delta)>>();
        var outcome = BodyRetarget.WithTuning(Named(), () => SingleRefit.Run(request, Maps(), trace: (stage, delta) =>
        {
            if (stage == "transfer") runs.Add([]);
            runs[^1].Add((stage, delta));
        }));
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
            output.WriteLine($"{stage,-14} rough mean {off.Average():0.00} mm  p95 {off[(int)(off.Length * 0.95)]:0.00} mm  max {off[^1]:0.00} mm  (mean move {move:0.0} mm)  folded {Folded(sets, d)}  creases {Creases.Count(sets, d)}  teeth {Creases.Teeth(sets, d)}  densest {Creases.Densest(sets, d, 0.01f)}");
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
