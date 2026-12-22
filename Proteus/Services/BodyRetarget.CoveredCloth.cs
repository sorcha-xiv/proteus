using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace Proteus.Services;

internal static partial class BodyRetarget
{
    /// <summary>
    /// Covers each patch of <paramref name="unlanded"/> skin with covered skin all round it. A nipple standing far prouder
    /// than any the source body has reaches past every landing: RueXB+ Puffy's 18 mm tip had none within
    /// <see cref="NippleLandingMatch"/> of it from Rue+, so it was read as bare and left standing in the middle of its
    /// smoothed breast, and the cloth folded over it. A patch with bare skin beside it, or on the body's open edge, stays
    /// uncovered: nothing says cloth reaches it.
    /// </summary>
    private static void CoverSurrounded(ModelParts target, HashSet<int> unlanded, bool[] covered)
    {
        if (unlanded.Count == 0) return;
        // By place, so a patch is not split, nor an edge read as open, along a texture seam.
        var positions = new SecondSkinWriter.Vec3[covered.Length];
        for (int v = 0; v < positions.Length; v++) positions[v] = ToVec(At(target, v));
        var place = MeshMath.WeldByPosition(positions, out _);
        var edges = new Dictionary<(int, int), int>();
        var near = new Dictionary<int, HashSet<int>>();
        var bare = new HashSet<int>();
        foreach (var part in target.Parts.Where(p => p.Island < 0 && SecondSkinWriter.IsBodySkinMaterial(p.Material)))
            for (int t = 0; t + 2 < part.Triangles.Length; t += 3)
                for (int k = 0; k < 3; k++)
                {
                    int v = part.Triangles[t + k];
                    int w = part.Triangles[t + (k + 1) % 3];
                    if ((uint)v >= place.Length || (uint)w >= place.Length) continue;
                    int a = place[v], b = place[w];
                    if (!unlanded.Contains(v) && !covered[v]) bare.Add(a);
                    if (a == b) continue;
                    var edge = a < b ? (a, b) : (b, a);
                    edges[edge] = edges.GetValueOrDefault(edge) + 1;
                    if (!near.TryGetValue(a, out var ofA)) near[a] = ofA = [];
                    if (!near.TryGetValue(b, out var ofB)) near[b] = ofB = [];
                    ofA.Add(b);
                    ofB.Add(a);
                }
        foreach (var ((a, b), count) in edges)
            if (count == 1) bare.UnionWith([a, b]);

        var open = unlanded.GroupBy(v => place[v]).ToDictionary(g => g.Key, g => g.ToList());
        var seen = new HashSet<int>();
        foreach (int start in open.Keys)
        {
            if (!seen.Add(start)) continue;
            var patch = new List<int> { start };
            bool surrounded = true, hasBorder = false;
            for (int i = 0; i < patch.Count; i++)
            {
                surrounded &= !bare.Contains(patch[i]);
                foreach (int k in near.GetValueOrDefault(patch[i]) ?? [])
                    if (!open.ContainsKey(k))
                    {
                        hasBorder = true;
                        surrounded &= !bare.Contains(k);
                    }
                    else if (seen.Add(k)) patch.Add(k);
            }
            if (!surrounded || !hasBorder) continue;
            foreach (int at in patch)
                foreach (int v in open[at]) covered[v] = true;
        }
    }

    internal sealed partial class SourceBody
    {
        /// <summary>
        /// The field with the skin within <see cref="SpanReach"/> of <paramref name="over"/> spanned from the skin around it:
        /// each of those vertices the average of its neighbours, as a cloth stretched over a gap, landed on
        /// <paramref name="target"/>'s skin. What cloth over a flattened nipple follows. Two bodies' nipples match point for
        /// point however their sizes differ: 6 mm of Rue+'s becomes 32 mm of RueXB+ Puffy's while the breast beside it does
        /// not stretch at all, and cloth asked to do the same tore open around the tip.
        /// </summary>
        private static IReadOnlyList<Vector3?> Spanned(ModelParts body, IReadOnlyList<Vector3?> field, bool[] over, ModelParts target)
        {
            if (!over.Contains(true)) return field;
            var skinIndex = new SkinIndex(body);
            var adj = Neighbours(body, field.Count);
            var inside = skinIndex.Vertices.Where(v => over[v])
                .SelectMany(v => skinIndex.Within(At(body, v), SpanReach))
                .Where(v => field[v] != null && adj[v] != null).Distinct().Order().ToArray();
            var spanned = field.ToArray();
            for (int round = 0; round < SpanRounds; round++)
            {
                float most = 0f;
                foreach (int v in inside)
                {
                    var sum = Vector3.Zero;
                    int n = 0;
                    foreach (int m in adj[v])
                        if (spanned[m] is { } d) { sum += d; n++; }
                    if (n == 0) continue;
                    most = MathF.Max(most, Vector3.DistanceSquared(sum / n, spanned[v]!.Value));
                    spanned[v] = sum / n;
                }
                if (most < SpanSettled * SpanSettled) break;
            }

            var skin = new BodySurface(target, BodySurface.CellFor(MeanEdgeOf(target)));
            foreach (int v in inside)
                if (skin.Nearest(At(body, v) + spanned[v]!.Value, SpanReach, out var hit))
                    spanned[v] = hit.Point - At(body, v);
            return spanned;
        }

        /// <summary>How far round a flattened nipple <see cref="Spanned"/> spreads its stretch, in metres.</summary>
        private const float SpanReach = 0.025f;

        /// <summary>Rounds <see cref="Spanned"/> gets at most, and the largest move of a round (1 µm) it stops at.</summary>
        private const int SpanRounds = 5000;
        private const float SpanSettled = 1e-6f;
    }
}
