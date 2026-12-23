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
/// How far each separate hard-looking piece of cloth on a top is bent out of the shape its author gave it: the root mean
/// square change of the distances between its points, past one scale for the whole piece, as a share of its size. The
/// request is <see cref="CrumpleStagesLocalTests.TopRequest"/>'s, refitted with a small buried piece let go, as shipped
/// (<see cref="BodyRetarget.LiftedShare"/>), and left buried. With <c>PROTEUS_RENDERS</c> set, a sheet shows the author's
/// and each of them.
/// </summary>
[Trait("Speed", "Slow")]
[Trait("Suite", "Diagnostic")]
[Collection(RefitCorpus.Collection)]
public class PieceShapeLocalTests(ITestOutputHelper output)
{
    [LocalDataFact(RefitCorpus.Rue, RefitCorpus.RueXb)]
    public void Piece_shapes()
    {
        var request = CrumpleStagesLocalTests.TopRequest();
        var author = RefitCorpus.Read(File.ReadAllBytes(request.Garment));
        var sets = BodyRetarget.Sets.From(author);
        var hard = BodyRetarget.HardPieces(author).ToHashSet();
        (string Name, BodyRetarget.Tuning Tuning)[] ways =
        [
            ("let-go", new(NoPieceLift: true)), ("shipped", new()), ("buried", new(NoRelease: true)),
        ];
        var fits = new ModelParts[ways.Length];
        var deltas = new SecondSkinWriter.Vec3[ways.Length][];
        Parallel.For(0, ways.Length, w =>
        {
            var runs = new List<SecondSkinWriter.Vec3[]>();
            var outcome = BodyRetarget.WithTuning(ways[w].Tuning, () => SingleRefit.Run(request, CrumpleStagesLocalTests.Maps(), trace: (stage, delta) =>
            {
                if (stage == "transfer") runs.Add(delta);
                runs[^1] = delta;
            }));
            fits[w] = RefitCorpus.Read(outcome.Model!);
            deltas[w] = runs[outcome.PlanIndex];
        });
        for (int w = 0; w < ways.Length; w++)
            output.WriteLine($"{ways[w].Name}: bust showing {ChestRender.BustShowing(fits[w])} px, creases {Creases.Count(sets, deltas[w])}, teeth {Creases.Teeth(sets, deltas[w])}");
        ChestRender.Write([author, .. fits], "author-" + string.Join("-", ways.Select(w => w.Name)));

        var authorSkin = Skin(author);
        var skins = fits.Select(Skin).ToArray();
        foreach (var part in author.Parts.Where(p => p.Island >= 0 && hard.Contains(p.Label) && Vector3.Distance(p.Min, p.Max) >= 0.03f))
        {
            var nodes = part.Triangles.Select(v => sets.NodeOf[v]).Distinct().ToArray();
            float size = Vector3.Distance(part.Min, part.Max);
            output.WriteLine($"piece {part.Label} {Path.GetFileName(part.Material)}: {nodes.Length} nodes, {(part.Max.X - part.Min.X) * 1000:0} x {(part.Max.Y - part.Min.Y) * 1000:0} x {(part.Max.Z - part.Min.Z) * 1000:0} mm; "
                             + $"author off the skin {Off(nodes.Select(n => At(n, null)), authorSkin)}");
            for (int w = 0; w < ways.Length; w++)
                output.WriteLine($"    {ways[w].Name}: {Bent(nodes, deltas[w]) / size:P1} out of shape, off the skin {Off(nodes.Select(n => At(n, deltas[w])), skins[w])}, "
                                 + $"middle moved {nodes.Aggregate(Vector3.Zero, (sum, n) => sum + At(n, deltas[w]) - At(n, deltas[0])).Length() / nodes.Length * 1000:0.0} mm from where it was let go");
        }

        Vector3 At(int n, SecondSkinWriter.Vec3[]? d) => d == null
            ? new(sets.NodeAt[n].X, sets.NodeAt[n].Y, sets.NodeAt[n].Z)
            : new(sets.NodeAt[n].X + d[n].X, sets.NodeAt[n].Y + d[n].Y, sets.NodeAt[n].Z + d[n].Z);

        float Bent(int[] piece, SecondSkinWriter.Vec3[] d)
        {
            var some = piece.Where((_, i) => i % Math.Max(1, piece.Length / 150) == 0).ToArray();
            var pairs = some.SelectMany((a, i) => some.Skip(i + 1).Select(b => (
                Was: Vector3.Distance(At(a, null), At(b, null)), Now: Vector3.Distance(At(a, d), At(b, d))))).ToArray();
            float scale = pairs.Sum(p => p.Was * p.Now) / pairs.Sum(p => p.Was * p.Was);
            return MathF.Sqrt(pairs.Average(p => (p.Now - scale * p.Was) * (p.Now - scale * p.Was)));
        }
    }

    /// <summary>The signed distances to the nearest skin: least, tenth, median, ninetieth and most, in mm.</summary>
    private static string Off(IEnumerable<Vector3> points, BodySurface skin)
    {
        var off = points.Select(p => skin.Nearest(p, 0.05f, out var hit) ? Vector3.Dot(p - hit.Point, hit.Normal) * 1000 : float.NaN).Where(float.IsFinite).Order().ToArray();
        return off.Length == 0 ? "-" : string.Join("..", new[] { 0, off.Length / 10, off.Length / 2, off.Length * 9 / 10, off.Length - 1 }.Select(i => $"{off[i]:0.0}"));
    }

    private static BodySurface Skin(ModelParts model) => new(new ModelParts
    {
        Positions = model.Positions, Normals = model.Normals, MeshSpans = model.MeshSpans,
        Parts = [.. model.Parts.Where(p => p.Island < 0 && SecondSkinWriter.IsBodySkinMaterial(p.Material))],
        AttributeNames = model.AttributeNames, Min = model.Min, Max = model.Max, ShatteredSubmeshes = model.ShatteredSubmeshes,
    }, 0.01f);
}
