using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Vec3 = Proteus.Services.SecondSkinWriter.Vec3;

namespace Proteus.Services;

internal static partial class BodyRetarget
{
    // The nearest skin can switch under a single detail and fold the cloth back on itself.
    // Average the moves in the author's space to preserve the gaps between layers. At 16 mm
    // the grid still split a chest detail across conflicting moves. At 30 mm it travels together.
    private const float VariantCell = 0.03f;

    internal static int SmoothVariantMotion(ModelParts garment, SkinVariants variants, Sets sets, Vec3[] delta)
    {
        int before = FoldedTriangles(sets, delta);
        if (before == 0) return 0;

        // A shared seam looks like an interior edge if both options are counted together.
        // Treat the edge against an unswitched arm or calf as open too: a glove or shoe joins it.
        static bool Switched(ModelPart p) => p.Island < 0 && p.AuthorSwitched && SecondSkinWriter.IsBodySkinMaterial(p.Material);
        var skin = new bool[sets.NodeCount];
        foreach (var part in garment.Parts.Where(Switched))
            foreach (int v in part.Triangles) skin[sets.NodeOf[v]] = true;
        float[] SeamWeights(IReadOnlySet<string> hidden)
        {
            var triangles = Without(garment, hidden).Parts
                .Where(Switched)
                .SelectMany(p => p.Triangles).Select(v => sets.NodeOf[v]).ToArray();
            return SkinFollow.Seams(sets.NodeCount, skin, sets.Adj, triangles, sets.NodeAt);
        }
        var on = SeamWeights(variants.Bare);
        var off = SeamWeights(variants.Covered);

        foreach (int n in sets.SkinNodes)
            if (!skin[n]) on[n] = 0f;

        // A large size change can fold a whole panel. Try one wider cell only if needed,
        // starting from the original moves so repeated averaging cannot shrink the fit.
        var best = delta;
        int least = before;
        for (float cell = VariantCell; cell <= 2 * VariantCell && least > 0; cell *= 2)
        {
            var trial = AverageMoves(sets, delta, skin, on, off, cell);
            int count = FoldedTriangles(sets, trial);
            if (count >= least) continue;
            best = trial;
            least = count;
        }
        if (best != delta) best.CopyTo(delta, 0);
        return least;
    }

    // Distribute each move to the eight corners of its cell, then sample the mean at those
    // same corners. W holds the accumulated weight. Coincident points get the same answer.
    private static Vec3[] AverageMoves(Sets sets, Vec3[] delta, bool[] skin, float[] on, float[] off, float cell)
    {
        var grid = new Dictionary<(int, int, int), Vector4>();
        foreach (int n in sets.SkinNodes)
            if (skin[n])
                foreach (var (corner, _) in Corners(sets.NodeAt[n], cell)) grid.TryAdd(corner, default);
        var moves = new List<(int Node, Vector3 By)>();
        foreach (int n in sets.AllNodes)
            foreach (var (corner, weight) in Corners(sets.NodeAt[n], cell))
                if (grid.TryGetValue(corner, out var sum))
                    grid[corner] = sum + new Vector4(ToVector(delta[n]), 1f) * weight;
        foreach (int n in sets.AllNodes)
        {
            // Only smooth near the switched skin. A distant cuff must still fit its shoe or glove.
            var move = ToVector(delta[n]);
            var correction = Vector3.Zero;
            foreach (var (corner, weight) in Corners(sets.NodeAt[n], cell))
            {
                if (!grid.TryGetValue(corner, out var sum) || sum.W <= 0f) continue;
                correction += (new Vector3(sum.X, sum.Y, sum.Z) / sum.W - move) * weight;
            }
            correction *= MathF.Min(on[n], off[n]);
            if (correction != Vector3.Zero) moves.Add((n, correction));
        }

        // Averaging can straighten a whole patch but tip a neighbouring sliver the other way.
        // Back off only at corners that would introduce a new fold.
        var smooth = (Vec3[])delta.Clone();
        PullIn(sets, smooth, moves);
        return smooth;
    }

    private static IEnumerable<((int, int, int) Corner, float Weight)> Corners(Vec3 point, float cell)
    {
        var p = ToVector(point) / cell;
        int x = (int)MathF.Floor(p.X), y = (int)MathF.Floor(p.Y), z = (int)MathF.Floor(p.Z);
        for (int i = 0; i <= 1; i++)
        for (int j = 0; j <= 1; j++)
        for (int k = 0; k <= 1; k++)
        {
            var at = (X: x + i, Y: y + j, Z: z + k);
            float w = (1 - MathF.Abs(p.X - at.X)) * (1 - MathF.Abs(p.Y - at.Y)) * (1 - MathF.Abs(p.Z - at.Z));
            if (w > 0f) yield return (at, w);
        }
    }
}
