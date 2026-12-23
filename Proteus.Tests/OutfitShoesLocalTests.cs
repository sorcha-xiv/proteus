using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using Proteus.Services;
using Xunit;
using Xunit.Abstractions;

namespace Proteus.Tests;

/// <summary>
/// An outfit's shoes over its legs, as made, with only the legs refitted onto RueXB+ Gen A, and with both refitted: how far
/// each shaft stands off the legs, and which of the legs' cloth faces sank under the skin the author had them over.
/// A second sheet draws the straps over the hips close, as made and refitted without and with
/// <see cref="SkinPress.BetweenCorners"/>. <c>PROTEUS_OUTFIT_SHOES</c> and <c>PROTEUS_OUTFIT_LEGS</c> name the two models,
/// <c>PROTEUS_CRUMPLE_SOURCE</c> the body mod they were made on. The models and both sheets are left in
/// <c>PROTEUS_RENDERS</c>.
/// </summary>
[Trait("Speed", "Slow")]
[Trait("Suite", "Diagnostic")]
public class OutfitShoesLocalTests(ITestOutputHelper output)
{
    /// <summary>The height (m) a shaft is measured from.</summary>
    private const float AboveKnee = 0.45f;

    private static readonly ClothView.Camera[] Cameras =
        [.. new[] { (0f, 0f), (0f, -50f), (45f, -50f), (90f, -30f), (180f, -50f), (-45f, -50f) }
            .Select(a => new ClothView.Camera(new Vector3(0f, 0.72f, 0f), 0.2f, a.Item1, a.Item2))];

    /// <summary>The straps over the hips and thighs, close: each hip from its front and side, the back, and a thigh's side.</summary>
    private static readonly ClothView.Camera[] Straps =
        [new(new(0.12f, 0.96f, 0.08f), 0.09f, 35f), new(new(-0.12f, 0.96f, 0.08f), 0.09f, -35f), new(new(0.14f, 0.99f, 0.03f), 0.09f, 75f),
         new(new(-0.14f, 0.99f, 0.03f), 0.09f, -75f), new(new(0f, 0.98f, -0.1f), 0.09f, 180f), new(new(0.17f, 0.8f, 0f), 0.09f, 90f)];

    [LocalDataFact(RefitCorpus.RueXb, LocalData.UvMaps)]
    public void Outfit_shoes()
    {
        string shoes = Named("PROTEUS_OUTFIT_SHOES"), legs = Named("PROTEUS_OUTFIT_LEGS");
        string source = CrumpleStagesLocalTests.Source(), target = LocalData.Path(RefitCorpus.RueXb);
        var genA = SingleRefit.Sizes(target, "_dwn", "0201").First(o => o.FullLabel.EndsWith("Gen A"));
        var maps = new UVRemapService(NSubstitute.Substitute.For<Dalamud.Plugin.Services.IPluginLog>(), LocalData.Path(LocalData.UvMaps));
        ModelParts? Fit(SingleRefit.Request request)
        {
            var outcome = SingleRefit.Run(request, maps, output.WriteLine);
            output.WriteLine($"{request.Slot}: {outcome.Message}");
            if (outcome.Model != null && ClothRender.Folder is { } folder)
                File.WriteAllBytes(Path.Combine(folder, $"fit{request.Slot}.mdl"), outcome.Model);
            return outcome.Model == null ? null : RefitCorpus.Read(outcome.Model);
        }
        var madeLegs = RefitCorpus.Read(File.ReadAllBytes(legs));
        var madeShoes = RefitCorpus.Read(File.ReadAllBytes(shoes));
        var fitLegs = Fit(new(legs, "_dwn", "0201", source, null, null, target, genA.Rel, null))!;
        var fitShoes = Fit(new(shoes, "_sho", "0201", source, null, null, target, genA.Rel, null, OutfitLegs: legs));

        var rows = new List<(string Name, ModelParts Shoes, ModelParts Legs)>
            { ("author", madeShoes, madeLegs), ("shoes as made", madeShoes, fitLegs) };
        if (fitShoes != null) rows.Add(("fit", fitShoes, fitLegs));
        foreach (var (name, over, under) in rows) Shafts(name, madeShoes, over, under);
        if (fitShoes != null)
        {
            Rim(madeShoes, fitShoes, madeLegs, fitLegs);
            Joins(madeShoes, fitShoes, madeLegs, fitLegs);
        }
        Sunk(madeLegs, fitLegs);
        Laid(madeLegs, fitLegs);
        Sheet([.. rows.Select(r => CrumpleStagesLocalTests.Merge(r.Shoes, r.Legs))], Cameras, "shoes");
        var unpressed = BodyRetarget.WithTuning(new BodyRetarget.Tuning(NoPressBetweenCorners: true),
                                                () => SingleRefit.Run(new(legs, "_dwn", "0201", source, null, null, target, genA.Rel, null), maps));
        Sheet([madeLegs, RefitCorpus.Read(unpressed.Model!), fitLegs], Straps, "straps");
    }

    /// <summary>One row per model, one column per camera.</summary>
    private void Sheet(IReadOnlyList<ModelParts> models, ClothView.Camera[] cameras, string name)
    {
        int width = ClothView.Size * cameras.Length;
        var rgb = ClothRender.Blank(width, ClothView.Size * models.Count);
        for (int row = 0; row < models.Count; row++)
            for (int c = 0; c < cameras.Length; c++)
                ClothRender.Paint(ClothView.Draw(models[row], cameras[c]), new HashSet<int>(), rgb, width, c * ClothView.Size, row * ClothView.Size);
        output.WriteLine(ClothRender.WritePng(rgb, width, ClothView.Size * models.Count, name) ?? "set PROTEUS_RENDERS");
    }

    /// <summary>How far the shoes' cloth stands off the legs, up each leg in 20 mm bands: in each of 24 directions round the
    /// leg the nearest of the cloth, negative under the surface. Its middle and most are what shows as a gap from above or
    /// below. The bands are the made shoes', so a band is the same cloth in every row.</summary>
    private void Shafts(string name, ModelParts made, ModelParts shoes, ModelParts legs)
    {
        const float band = 0.02f;
        const int around = 24;
        (string Of, BodySurface Surface)[] beneath = [("skin", new(legs, BodySurface.CellFor(0.01f))),
                                                      ("legs' cloth", BodySurface.OfCloth(legs, BodySurface.CellFor(0.01f)))];
        // A refit that replaces the shoes' skin renumbers their points, so the cloth is matched by order.
        var cloth = made.Parts.Where(FacePoke.IsCloth).Zip(shoes.Parts.Where(FacePoke.IsCloth)).SelectMany(p => p.First.Triangles.Zip(p.Second.Triangles))
                        .Distinct().Where(v => At(made, v.First).Y > AboveKnee);
        foreach (var g in cloth.GroupBy(v => (Left: At(made, v.First).X > 0f, Band: (int)MathF.Floor(At(made, v.First).Y / band)), v => v.Second).OrderBy(g => g.Key))
        {
            var axis = g.Aggregate(Vector3.Zero, (sum, v) => sum + At(shoes, v)) / g.Count();
            foreach (var (of, surface) in beneath)
            {
                var near = new Dictionary<int, float>();
                foreach (int v in g)
                {
                    var p = At(shoes, v);
                    if (!surface.Nearest(p, 0.03f, out var hit)) continue;
                    float gap = MathF.CopySign(hit.Distance, Vector3.Dot(p - hit.Point, hit.Normal)) * 1000f;
                    int way = (int)((MathF.Atan2(p.Z - axis.Z, p.X - axis.X) / MathF.Tau + 1f) * around) % around;
                    near[way] = MathF.Min(near.GetValueOrDefault(way, float.MaxValue), gap);
                }
                if (near.Count == 0) continue;
                var gaps = near.Values.Order().ToList();
                output.WriteLine($"{name}: {(g.Key.Left ? "left" : "right")} leg at y {g.Key.Band * band:F2}: {gaps[0]:F1} / {gaps[gaps.Count / 2]:F1} / {gaps[^1]:F1} mm "
                                 + $"off the {of} (least, middle, most of {gaps.Count} directions)");
            }
        }
    }

    /// <summary>Where the legs' cloth met the shoes as made (within 4 mm, above the knee): by 40 mm cell, how far apart the
    /// two are as made and as refitted, and how far under the legs' skin the legs' cloth lies there.</summary>
    private void Joins(ModelParts made, ModelParts fit, ModelParts madeLegs, ModelParts fitLegs)
    {
        BodySurface shoes = BodySurface.OfCloth(made, BodySurface.CellFor(0.01f)), fitted = BodySurface.OfCloth(fit, BodySurface.CellFor(0.01f));
        BodySurface before = new(madeLegs, BodySurface.CellFor(0.01f)), after = new(fitLegs, BodySurface.CellFor(0.01f));
        static float Off(BodySurface s, Vector3 p) => s.Nearest(p, 0.1f, out var hit) ? MathF.CopySign(hit.Distance, Vector3.Dot(p - hit.Point, hit.Normal)) * 1000f : float.NaN;
        var points = madeLegs.Parts.Where(FacePoke.IsCloth).Zip(fitLegs.Parts.Where(FacePoke.IsCloth))
                             .SelectMany(p => p.First.Triangles.Zip(p.Second.Triangles)).Distinct()
                             .Where(v => At(madeLegs, v.First).Y > AboveKnee && MathF.Abs(Off(shoes, At(madeLegs, v.First))) < 4f);
        foreach (var g in points.GroupBy(v => (X: MathF.Round(At(madeLegs, v.First).X / 0.04f), Y: MathF.Round(At(madeLegs, v.First).Y / 0.04f), Z: MathF.Round(At(madeLegs, v.First).Z / 0.04f))))
        {
            string Range(Func<(int First, int Second), float> of) { var s = g.Select(of).Order().ToList(); return $"{s[0]:F1} / {s[s.Count / 2]:F1} / {s[^1]:F1}"; }
            var at = At(madeLegs, g.First().First);
            output.WriteLine($"JOIN ({at.X:F2}, {at.Y:F2}, {at.Z:F2}), {g.Count()} pts of the legs' cloth: off the shoes {Range(v => Off(shoes, At(madeLegs, v.First)))} as made, {Range(v => Off(fitted, At(fitLegs, v.Second)))} fitted; "
                             + $"off the skin {Range(v => Off(before, At(madeLegs, v.First)))} as made, {Range(v => Off(after, At(fitLegs, v.Second)))} fitted");
        }
    }

    /// <summary>The top 60 mm of the right shoe's cloth and skin, by material and centimetre as made: how far each lies off
    /// the legs' skin as made and as refitted, and how far the refit moved it.</summary>
    private void Rim(ModelParts made, ModelParts fit, ModelParts madeLegs, ModelParts fitLegs)
    {
        BodySurface before = new(madeLegs, BodySurface.CellFor(0.01f)), after = new(fitLegs, BodySurface.CellFor(0.01f));
        static float Off(BodySurface skin, Vector3 p)
            => skin.Nearest(p, 0.1f, out var hit) ? MathF.CopySign(hit.Distance, Vector3.Dot(p - hit.Point, hit.Normal)) * 1000f : float.NaN;
        foreach (var (ours, kind) in new[] { (false, "cloth"), (true, "skin") })
        {
            bool Of(ModelPart p) => p.Island < 0 && (ours ? SecondSkinWriter.IsBodySkinMaterial(p.Material) : FacePoke.IsCloth(p));
            var (a, b) = (made.Parts.Where(Of).ToList(), fit.Parts.Where(Of).ToList());
            if (!a.Select(p => p.Triangles.Length).SequenceEqual(b.Select(p => p.Triangles.Length))) { output.WriteLine($"RIM {kind} does not pair"); continue; }
            var points = a.Zip(b).SelectMany(p => p.First.Triangles.Zip(p.Second.Triangles, (x, y) => (Made: x, Fit: y, p.First.Label))).Distinct()
                          .Where(v => At(made, v.Made).X < 0f).ToList();
            float top = points.Max(v => At(made, v.Made).Y);
            foreach (var g in points.Where(v => At(made, v.Made).Y > top - 0.06f).GroupBy(v => (v.Label, Cm: (int)MathF.Floor(At(made, v.Made).Y * 100f))).OrderBy(g => g.Key.Label).ThenByDescending(g => g.Key.Cm))
            {
                string Range(Func<(int Made, int Fit, string Label), float> of) { var s = g.Select(of).Order().ToList(); return $"{s[0]:F1} / {s[s.Count / 2]:F1} / {s[^1]:F1}"; }
                output.WriteLine($"RIM {kind} {g.Key.Label} y {g.Key.Cm / 100f:F2}, {g.Count()} pts: off the legs {Range(v => Off(before, At(made, v.Made)))} as made, {Range(v => Off(after, At(fit, v.Fit)))} fitted; "
                                 + $"moved {Range(v => Vector3.Distance(At(made, v.Made), At(fit, v.Fit)) * 1000f)}, down {Range(v => (At(made, v.Made).Y - At(fit, v.Fit).Y) * 1000f)} mm");
            }
        }
    }

    /// <summary>How far the legs' cloth its author laid on the skin, a stocking, stands off it as refitted, up the legs in
    /// 20 mm bands: what shows as a gap at a hem.</summary>
    private void Laid(ModelParts made, ModelParts fit)
    {
        const float band = 0.02f;
        BodySurface before = new(made, BodySurface.CellFor(0.01f)), after = new(fit, BodySurface.CellFor(0.01f));
        static float? Off(BodySurface skin, Vector3 p)
            => skin.Nearest(p, 0.03f, out var hit) ? Vector3.Dot(p - hit.Point, hit.Normal) : null;
        var points = made.Parts.Where(FacePoke.IsCloth).Zip(fit.Parts.Where(FacePoke.IsCloth))
                         .SelectMany(p => p.First.Triangles.Zip(p.Second.Triangles)).Distinct()
                         .Select(v => (At(made, v.First).Y, Was: Off(before, At(made, v.First)), Is: Off(after, At(fit, v.Second))))
                         .Where(p => p.Was is >= 0f and <= BodyRetarget.CloseLaid && p.Is != null);
        foreach (var g in points.GroupBy(p => (int)MathF.Floor(p.Y / band)).OrderBy(g => g.Key))
        {
            var now = g.Select(p => p.Is!.Value * 1000f).Order().ToList();
            output.WriteLine($"laid on the legs at y {g.Key * band:F2}: {now[0]:F1} / {now[now.Count / 2]:F1} / {now[now.Count * 9 / 10]:F1} / {now[^1]:F1} mm "
                             + $"off the skin (least, middle, 90%, most of {now.Count}), {g.Average(p => p.Was!.Value) * 1000f:F1} as made");
        }
    }

    /// <summary>The legs' cloth faces with a point the author had over the skin and the refit has under it, by piece: a strap
    /// is thin enough to break where only an edge of it sinks.</summary>
    private void Sunk(ModelParts made, ModelParts fit)
    {
        BodySurface before = new(made, BodySurface.CellFor(0.01f)), after = new(fit, BodySurface.CellFor(0.01f));
        static float? Over(BodySurface skin, ModelParts m, int[] corners, Vector3 at)
        {
            var p = At(m, corners[0]) * at.X + At(m, corners[1]) * at.Y + At(m, corners[2]) * at.Z;
            return skin.Nearest(p, 0.02f, out var hit) ? Vector3.Dot(p - hit.Point, hit.Normal) * 1000f : null;
        }
        const int steps = 6;
        var across = (from i in Enumerable.Range(0, steps + 1) from j in Enumerable.Range(0, steps + 1 - i)
                      select new Vector3(i, j, steps - i - j) / steps).ToList();
        // The refit replaces the skin meshes, so its cloth is matched by order, not by number.
        var (cloth, fitted) = (made.Parts.Where(FacePoke.IsCloth).ToList(), fit.Parts.Where(FacePoke.IsCloth).ToList());
        for (int p = 0; p < cloth.Count; p++)
        {
            var sunk = new List<(Vector3 At, float Was, float Is, float Share)>();
            for (int t = 0; t + 2 < cloth[p].Triangles.Length; t += 3)
            {
                int[] a = cloth[p].Triangles[t..(t + 3)], b = fitted[p].Triangles[t..(t + 3)];
                var under = across.Select(w => (Was: Over(before, made, a, w), Is: Over(after, fit, b, w)))
                                  .Where(s => s.Was > 0.05f && s.Is < -0.05f).ToList();
                if (under.Count > 0)
                    sunk.Add(((At(fit, b[0]) + At(fit, b[1]) + At(fit, b[2])) / 3f, under.Average(s => s.Was!.Value),
                              under.Min(s => s.Is!.Value), (float)under.Count / across.Count));
            }
            if (sunk.Count == 0) continue;
            output.WriteLine($"legs cloth {cloth[p].Label} {cloth[p].Material}: {sunk.Count} of {cloth[p].Triangles.Length / 3} faces sank under the skin");
            foreach (var g in sunk.GroupBy(s => (X: MathF.Round(s.At.X / 0.04f), Y: MathF.Round(s.At.Y / 0.04f))).OrderByDescending(g => g.Sum(s => s.Share)).Take(30))
                output.WriteLine($"  {g.Count()} near ({g.Average(s => s.At.X):F3}, {g.Average(s => s.At.Y):F3}, {g.Average(s => s.At.Z):F3}): "
                                 + $"{g.Average(s => s.Was):F2} mm over as made, down to {g.Min(s => s.Is):F2} mm now, {g.Average(s => s.Share):P0} of each");
        }
    }

    private static Vector3 At(ModelParts m, int v) => new(m.Positions[v * 3], m.Positions[v * 3 + 1], m.Positions[v * 3 + 2]);

    private static string Named(string variable)
        => Environment.GetEnvironmentVariable(variable) is { Length: > 0 } value ? value : throw new InvalidOperationException($"set {variable}");
}
