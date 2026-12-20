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
/// Cloth pieces sewn together by placement alone, refitted through the refit IPC as Sorcha asks for it: "[TiraXIV] Tira's
/// Basic Crop Top" builds its front and side panels as separate pieces whose open edges meet 0.9 to 1.6 mm apart. Its
/// "Rue M" top onto RueXB+ Puffy+Buff with Gen A legs opened the side seams under the bust by up to 12 mm, seen in game
/// as slits through the cloth, because the seam lock (<see cref="BodyRetarget.Sets.SeamWeld"/>) joined only points
/// within 1 mm. Measures each open-edge point against the nearest open-edge point of another piece within
/// <see cref="BodyRetarget.Sets.RimSeamWeld"/> as made, and how much further apart the refit left them.
/// </summary>
[Trait("Speed", "Slow")]
public class SeamJoinLocalTests(ITestOutputHelper output)
{
    private const string CropTop = LocalData.Mods + ":[TiraXIV] Tira's Basic Crop Top";
    private const string Rue = LocalData.Mods + ":Rue+";
    private const string RueXb = LocalData.Mods + ":RUEXB+";

    /// <summary>How much further apart a join may end up than as made (0.2 mm): a seam held as one moves as one.</summary>
    private const float OpensAtMost = 2e-4f;

    [LocalDataFact(CropTop, Rue, RueXb)]
    [Trait("Suite", "Diagnostic")]
    public void Crop_top_side_seams_stay_closed_onto_RueXB()
    {
        string target = LocalData.Path(RueXb);
        var genA = SingleRefit.Sizes(target, "_dwn", "0201").First(o => o.FullLabel.EndsWith("Gen A"));
        var chest = SingleRefit.Sizes(target, "_top", "0201").First(o => o.FullLabel.EndsWith(" Puffy+Buff"));
        string top = Path.Combine(LocalData.Path(CropTop), "rue", "rue m", "chara", "equipment", "e6024", "model",
                                  "c0201e6024_top.mdl");

        var outcome = SingleRefit.Run(new SingleRefit.Request(top, "_top", "0201", LocalData.Path(Rue), null, null, target,
                                                              chest.Rel, null, TargetLegs: genA.Rel),
                                      null, output.WriteLine);
        output.WriteLine(outcome.Message);
        Assert.NotNull(outcome.Model);

        var made = ModelPartReader.Read(File.ReadAllBytes(top))!;
        var fitted = ModelPartReader.Read(outcome.Model!)!;
        // The refit swaps the skin, which shifts the cloth's vertex numbers but keeps its count and order.
        var madeCloth = Cloth(made);
        var fittedCloth = Cloth(fitted);
        Assert.Equal(madeCloth.Count, fittedCloth.Count);
        var rank = madeCloth.Select((v, i) => (v, i)).ToDictionary(x => x.v, x => x.i);
        float FittedDistance(int a, int b) => Vector3.Distance(At(fitted, fittedCloth[rank[a]]), At(fitted, fittedCloth[rank[b]]));
        var opened = Joins(made).Select(j => (j.A, j.B, Grew: FittedDistance(j.A, j.B) - Distance(made, j.A, j.B)))
                                .OrderByDescending(j => j.Grew).ToList();
        output.WriteLine($"{opened.Count} joins between pieces; opened past {OpensAtMost * 1000:0.0} mm: "
                         + $"{opened.Count(j => j.Grew > OpensAtMost)}, most {opened[0].Grew * 1000:0.00} mm");
        foreach (var (a, b, grew) in opened.Take(8))
        {
            var p = At(made, a);
            output.WriteLine($"  +{grew * 1000:0.00} mm at x {p.X:+0.000;-0.000} y {p.Y:0.000} z {p.Z:+0.000;-0.000}, "
                             + $"{Distance(made, a, b) * 1000:0.00} mm apart as made");
        }
        Assert.NotEmpty(opened);
        Assert.DoesNotContain(opened, j => j.Grew > OpensAtMost);
    }

    /// <summary>The cloth's vertices in index order.</summary>
    private static List<int> Cloth(ModelParts model)
        => model.Parts.Where(p => p.Island < 0 && !SecondSkinWriter.IsBodySkinMaterial(p.Material))
                .SelectMany(p => p.Triangles).Distinct().Order().ToList();

    /// <summary>Each cloth point on an open edge with the nearest open-edge point of another piece within
    /// <see cref="BodyRetarget.Sets.RimSeamWeld"/>, by vertex index. Nearest only: points further along a seam spread as
    /// the cloth stretches, held or not.</summary>
    private static List<(int A, int B)> Joins(ModelParts model)
    {
        var pieceOf = new Dictionary<int, int>();
        foreach (var part in model.Parts.Where(p => p.Island >= 0 && !SecondSkinWriter.IsBodySkinMaterial(p.Material)))
            foreach (int v in part.Triangles)
                pieceOf[v] = (part.Mesh << 16) | (part.Island + 1);

        // Open edges over points welded by position: an attribute variant repeating a submesh draws each triangle twice.
        (long, long, long) Key(int v)
        {
            var p = At(model, v);
            return ((long)MathF.Round(p.X * 1e5f), (long)MathF.Round(p.Y * 1e5f), (long)MathF.Round(p.Z * 1e5f));
        }
        var faces = new HashSet<((long, long, long), (long, long, long), (long, long, long))>();
        foreach (var part in model.Parts.Where(p => p.Island < 0 && !SecondSkinWriter.IsBodySkinMaterial(p.Material)))
            for (int t = 0; t + 2 < part.Triangles.Length; t += 3)
            {
                var k = new[] { Key(part.Triangles[t]), Key(part.Triangles[t + 1]), Key(part.Triangles[t + 2]) }.Order().ToArray();
                faces.Add((k[0], k[1], k[2]));
            }
        var uses = new Dictionary<((long, long, long), (long, long, long)), int>();
        foreach (var (a, b, c) in faces)
            foreach (var edge in new[] { (a, b), (b, c), (a, c) })
                uses[edge] = uses.GetValueOrDefault(edge) + 1;
        var open = uses.Where(e => e.Value == 1).SelectMany(e => new[] { e.Key.Item1, e.Key.Item2 }).ToHashSet();
        var rim = pieceOf.Keys.Where(v => open.Contains(Key(v))).ToList();

        float reach = BodyRetarget.Sets.RimSeamWeld;
        var joins = new List<(int, int)>();
        foreach (int a in rim)
        {
            int nearest = -1;
            float best = reach;
            foreach (int b in rim)
            {
                if (pieceOf[a] == pieceOf[b]) continue;
                float d = Distance(model, a, b);
                if (d > best) continue;
                best = d;
                nearest = b;
            }
            if (nearest >= 0) joins.Add((a, nearest));
        }
        return joins;
    }

    private static Vector3 At(ModelParts m, int v) => new(m.Positions[v * 3], m.Positions[v * 3 + 1], m.Positions[v * 3 + 2]);

    private static float Distance(ModelParts m, int a, int b) => Vector3.Distance(At(m, a), At(m, b));
}
