using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Vec3 = Proteus.Services.SecondSkinWriter.Vec3;

namespace Proteus.Services;

internal static partial class BodyRetarget
{
    /// <summary>
    /// How far past the author's skin the new body's may be drawn on to its own end (60 mm; see <see cref="GrowToBodyEnd"/>).
    /// RueXB+'s chest runs 27 mm further down than Eve's.
    /// </summary>
    internal const float BodyEndReach = 0.06f;

    /// <summary>
    /// Which open edges of the garment's skin are the made-on body's own end (its waist, neck or wrists), not a cut its
    /// author made.
    /// </summary>
    private sealed class BodyEnds
    {
        private readonly SkinEdges edges;
        private readonly HashSet<(int, int)> ends;
        private readonly HashSet<int> corners;

        private BodyEnds(SkinEdges edges, HashSet<(int, int)> ends)
        {
            this.edges = edges;
            this.ends = ends;
            // Where the author's cut starts at the body's end, the corner belongs to the cut.
            corners = [.. ends.SelectMany(e => new[] { e.Item1, e.Item2 })];
            foreach (var (a, b) in edges.Open)
                if (!ends.Contains((a, b)))
                {
                    corners.Remove(a);
                    corners.Remove(b);
                }
        }

        /// <param name="made">The garment as its author made it, vertex for vertex the laid one <paramref name="edges"/> is
        /// of.</param>
        internal static BodyEnds Of(ModelParts made, SkinEdges edges, SlotPair pair)
        {
            var onEnd = new Dictionary<int, Vector3>();
            var body = pair.SourceSurface();
            var bodyEdges = pair.SourceEdges();
            foreach (int v in made.Parts.Where(p => p.Island < 0 && SecondSkinWriter.IsBodySkinMaterial(p.Material))
                                        .SelectMany(p => p.Triangles).Distinct().Where(edges.OnBoundary))
                if (OnEnd(At(made, v))) onEnd[edges.NodeOf(v)] = At(made, v);
            // The middle too: a cut straight across the body has both its corners on the body's sides.
            return new BodyEnds(edges, [.. edges.Open.Where(e => onEnd.TryGetValue(e.A, out var a) && onEnd.TryGetValue(e.B, out var b)
                                                                 && OnEnd((a + b) / 2))]);

            bool OnEnd(Vector3 p) => body.Nearest(p, CutReach, out var hit) && PastEdge(hit, bodyEdges);
        }

        internal bool Any => ends.Count > 0;

        /// <summary>Whether a landing past the garment's skin (<see cref="PastEdge"/>) is past such an end.</summary>
        internal bool Past(BodySurface.Hit hit)
        {
            const float inside = 0.01f;   // PastEdge's
            var at = new List<int>(3);
            if (hit.U >= inside) at.Add(edges.NodeOf(hit.A));
            if (hit.V >= inside) at.Add(edges.NodeOf(hit.B));
            if (hit.W >= inside) at.Add(edges.NodeOf(hit.C));
            return at.Count == 1 ? corners.Contains(at[0])
                 : at.Count == 2 && (ends.Contains((at[0], at[1])) || ends.Contains((at[1], at[0])));
        }
    }

    /// <summary>
    /// The new body's skin past the author's, where theirs ran to the end of the body it was made on: drawn on to the new
    /// body's own end.
    /// <para/>
    /// Body mods part the chest from the legs at different heights. Eve's chest stops 27 mm above RueXB+'s, so a top made on
    /// Eve, its skin whole down to Eve's waist, was cut there on RueXB+, whose legs start only at its own waist: "Dragon
    /// Princess" showed a band of nothing all round the stomach. Grown one welded vertex at a time out from the skin the cut
    /// kept, over vertices whose nearest skin of the author's is such an end; a patch that never meets the new body's own
    /// open edge is left cut.
    /// </summary>
    /// <param name="drawnBy">Per vertex of <paramref name="parts"/>, whether the cut draws it; the grown ones are added.</param>
    /// <returns>The vertices added.</returns>
    private static HashSet<int> GrowToBodyEnd(BodySurface drawn, SkinEdges edges, BodyEnds ends, ModelParts parts,
                                              bool[] drawnBy)
    {
        var added = new HashSet<int>();
        if (!ends.Any) return added;
        int vc = parts.Positions.Length / 3;
        var pos = new Vec3[vc];
        for (int v = 0; v < vc; v++) pos[v] = ToVec(At(parts, v));
        var nodeOf = MeshMath.WeldByPosition(pos, out int nodes);
        var copies = new HashSet<int>?[nodes];
        var near = new HashSet<int>?[nodes];
        foreach (var part in parts.Parts.Where(p => p.Island < 0 && SecondSkinWriter.IsBodySkinMaterial(p.Material)))
            for (int t = 0; t + 2 < part.Triangles.Length; t += 3)
                for (int e = 0; e < 3; e++)
                {
                    int a = part.Triangles[t + e], b = part.Triangles[t + (e + 1) % 3];
                    (copies[nodeOf[a]] ??= []).Add(a);
                    (near[nodeOf[a]] ??= []).Add(nodeOf[b]);
                    (near[nodeOf[b]] ??= []).Add(nodeOf[a]);
                }

        bool Drawn(int n) => copies[n]!.Any(v => drawnBy[v]);
        var bodyEdges = SkinEdges.Of(parts);
        var seen = new bool[nodes];
        foreach (int start in Enumerable.Range(0, nodes).Where(n => copies[n] != null && Drawn(n)))
            foreach (int first in near[start]!)
            {
                if (!Grows(first)) continue;
                var patch = new List<int> { first };
                for (int i = 0; i < patch.Count; i++)
                    patch.AddRange(near[patch[i]]!.Where(Grows));
                if (patch.Any(n => copies[n]!.Any(bodyEdges.OnBoundary)))
                    foreach (int n in patch) added.UnionWith(copies[n]!);
            }
        foreach (int v in added) drawnBy[v] = true;
        return added;

        // Each node is judged once, the first time the growth meets it.
        bool Grows(int n)
        {
            if (seen[n] || Drawn(n)) return false;
            seen[n] = true;
            return drawn.Nearest(At(parts, copies[n]!.First()), BodyEndReach, out var hit) && PastEdge(hit, edges)
                   && ends.Past(hit);
        }
    }
}
