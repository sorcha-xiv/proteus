using System;
using System.Collections.Generic;
using System.Numerics;

namespace Proteus.Services;

internal static partial class FacePoke
{
    /// <summary>
    /// Skin standing out past a fold of the cloth, read by the nearest cloth point (<see cref="Through"/> feeds it every
    /// face: <see cref="Share"/>, then <see cref="Add"/> for a face that reads skin or <see cref="Block"/> for one that
    /// does not, or reads less far than a fold is read; both take the face last shared). A face reads only skin straight over it,
    /// and where coarse cloth bends over the body, at an edge or a corner between faces, the space just outside the bend
    /// lies over none of them: skin rising there is outside the cloth and no face reads it. "[Pocky] Laced in Leather"
    /// (Rue+ M) onto RueXB+ Puffy+Buff kept such spots by one nipple, 2-6 mm out of 45-54 mm faces whose shared corner
    /// lay on the nipple, while every face read none.
    /// <para/>
    /// A skin point whose nearest cloth point is on a fold, and which lies on the outer side of both faces there, is
    /// through by its distance to that point, up to <see cref="Reach"/>. A fold is an edge two faces share where each goes
    /// on past it, or a corner all of whose edges are folds. An open edge (a neckline, a hem, a cut-out's rim) is none,
    /// nor is the long edge of a strap drawn front and back, where the back face turns under the front: the skin beside
    /// it is bare, not through. A nearer face of any kind, small or buried too, covers the fold, so it is not read.
    /// </summary>
    private sealed class RimReading(int skinCount)
    {
        private readonly Nearest[] nearest = Fill(skinCount);
        private readonly List<Face> faces = [];
        private readonly List<Vector3> outs = [];
        private readonly Dictionary<(Corner, Corner), Sharing> edges = [];
        /// <summary>The blocking faces filed under every cell their box touches, by index in <see cref="faces"/>: a large
        /// face touches hundreds of cells, so copying the face itself into each made this the press's costliest step.</summary>
        private readonly Dictionary<(int, int, int), List<int>> blocking = [];

        /// <summary>A skin point's nearest reading cloth: the face, the point on it, the corners of the edge or the corner it
        /// lies on (none inside the face), and how deep and at what facing that face reads.</summary>
        private record struct Nearest(float Distance, int Face, Vector3 At, Corner? P, Corner? Q, float Reach, float Facing);

        private readonly record struct Corner(long X, long Y, long Z);

        /// <summary>The faces on an edge: the first two and how many.</summary>
        private record struct Sharing(int First, int Second, int Count);

        /// <summary>Counts a cloth face on its edges, so a fold is told from an open or turned edge.</summary>
        internal void Share(Face face)
        {
            int index = faces.Count;
            faces.Add(face);
            outs.Add(Vector3.Zero);
            Corner ka = Key(face.A), kb = Key(face.B), kc = Key(face.C);
            Share(ka, kb, index);
            Share(kb, kc, index);
            Share(kc, ka, index);
        }

        /// <summary>The face last shared reads no fold but covers one nearer than the face that does.</summary>
        internal void Block()
        {
            int index = faces.Count - 1;
            var face = faces[index];
            var (x0, y0, z0) = FacePoke.Key(Vector3.Min(face.A, Vector3.Min(face.B, face.C)));
            var (x1, y1, z1) = FacePoke.Key(Vector3.Max(face.A, Vector3.Max(face.B, face.C)));
            for (int x = x0; x <= x1; x++)
            for (int y = y0; y <= y1; y++)
            for (int z = z0; z <= z1; z++)
            {
                if (!blocking.TryGetValue((x, y, z), out var list)) blocking[(x, y, z)] = list = [];
                list.Add(index);
            }
        }

        /// <summary>Weighs the face last shared, which reads skin, its way out <paramref name="outward"/>, against the skin
        /// points near it: a fold is read up to <paramref name="reach"/> or <see cref="Reach"/>, whichever is less.</summary>
        internal void Add(Face face, Vector3 outward, List<int> near, IReadOnlyList<SkinPoint> skin, float reach, float facing)
        {
            int index = faces.Count - 1;
            outs[index] = outward;
            var (_, a, b, c) = face;
            Corner ka = Key(a), kb = Key(b), kc = Key(c);
            foreach (int i in near)
            {
                // No point of the face is nearer than its plane.
                if (MathF.Abs(Vector3.Dot(skin[i].At - a, outward)) >= nearest[i].Distance) continue;
                var (at, feature) = Closest(a, b, c, skin[i].At);
                float d = Vector3.Distance(at, skin[i].At);
                if (d >= nearest[i].Distance) continue;
                (Corner?, Corner?) rim = feature switch
                {
                    1 => (ka, kb), 2 => (kb, kc), 3 => (kc, ka), 4 => (ka, null), 5 => (kb, null), 6 => (kc, null), _ => (null, null),
                };
                nearest[i] = new Nearest(d, index, at, rim.Item1, rim.Item2, MathF.Min(reach, Reach), facing);
            }
        }

        /// <summary>Each skin point out past a fold, as its own face read: the way out is from the fold to it.</summary>
        internal IEnumerable<FaceThrough> Through(IReadOnlyList<SkinPoint> skin)
        {
            var folds = new HashSet<(Corner, Corner)>(edges.Count);
            var unfolded = new HashSet<Corner>();
            foreach (var (edge, sharing) in edges)
                if (sharing.Count == 2 && GoesOn(sharing.First, sharing.Second, edge) && GoesOn(sharing.Second, sharing.First, edge))
                    folds.Add(edge);
                else
                {
                    unfolded.Add(edge.Item1);
                    unfolded.Add(edge.Item2);
                }
            for (int i = 0; i < nearest.Length; i++)
            {
                var n = nearest[i];
                if (n.Face < 0 || n.P is not { } p) continue;
                if (n.Distance <= 0f || n.Distance > n.Reach) continue;
                var away = skin[i].At - n.At;
                if (Vector3.Dot(away, outs[n.Face]) <= 0f) continue;
                if (n.Q is { } q)
                {
                    var edge = Ordered(p, q);
                    if (!folds.Contains(edge)) continue;
                    var sharing = edges[edge];
                    int other = sharing.First == n.Face ? sharing.Second : sharing.First;
                    if (Vector3.Dot(away, OutOf(other, n.Face, edge)) <= 0f) continue;
                }
                else if (unfolded.Contains(p)) continue;
                var way = away / n.Distance;
                if (Vector3.Dot(skin[i].Normal, way) < n.Facing || Covered(skin[i].At, n.Distance)) continue;
                yield return new FaceThrough(faces[n.Face], way, [(i, n.Distance)]);
            }
        }

        /// <summary>The way out of face <paramref name="face"/>: its own when it reads skin, else carried over from
        /// <paramref name="from"/> across their shared edge by the mesh's winding.</summary>
        private Vector3 OutOf(int face, int from, (Corner, Corner) edge)
        {
            if (outs[face] != Vector3.Zero) return outs[face];
            var wound = Wound(faces[face]);
            bool same = Runs(faces[face], edge) == Runs(faces[from], edge);
            float sign = Vector3.Dot(outs[from], Wound(faces[from])) >= 0f ? 1f : -1f;
            return wound * (same ? -sign : sign);
        }

        private static Vector3 Wound(Face face)
        {
            var n = Vector3.Cross(face.B - face.A, face.C - face.A);
            return n.LengthSquared() < 1e-14f ? Vector3.Zero : Vector3.Normalize(n);
        }

        /// <summary>Whether a face runs along <paramref name="edge"/> from its first corner to its second.</summary>
        private static bool Runs(Face face, (Corner, Corner) edge)
        {
            ReadOnlySpan<Corner> corners = [Key(face.A), Key(face.B), Key(face.C)];
            for (int k = 0; k < 3; k++)
                if (corners[k] == edge.Item1) return corners[(k + 1) % 3] == edge.Item2;
            return false;
        }

        /// <summary>Whether a blocking face lies nearer <paramref name="p"/> than <paramref name="distance"/>.</summary>
        private bool Covered(Vector3 p, float distance)
        {
            var (x0, y0, z0) = FacePoke.Key(p - new Vector3(distance));
            var (x1, y1, z1) = FacePoke.Key(p + new Vector3(distance));
            for (int x = x0; x <= x1; x++)
            for (int y = y0; y <= y1; y++)
            for (int z = z0; z <= z1; z++)
            {
                if (!blocking.TryGetValue((x, y, z), out var list)) continue;
                foreach (int index in list)
                {
                    var face = faces[index];
                    if (Vector3.Distance(Closest(face.A, face.B, face.C, p).At, p) < distance) return true;
                }
            }
            return false;
        }

        /// <summary>Whether face <paramref name="from"/>'s far corner, laid into face <paramref name="onto"/>'s plane, lies
        /// past their shared edge from <paramref name="onto"/>: the cloth goes on across the edge rather than turning under.</summary>
        private bool GoesOn(int from, int onto, (Corner, Corner) edge)
        {
            var (pa, pb, far) = Split(faces[onto], edge);
            var (_, _, beyond) = Split(faces[from], edge);
            var n = Vector3.Cross(pb - pa, far - pa);
            if (n.LengthSquared() < 1e-14f) return false;
            n = Vector3.Normalize(n);
            var laid = beyond - n * Vector3.Dot(beyond - pa, n);
            var side = Vector3.Cross(pb - pa, n);
            return Vector3.Dot(far - pa, side) * Vector3.Dot(laid - pa, side) < 0f;
        }

        /// <summary>A face's corners on an edge, then its corner off it.</summary>
        private static (Vector3 P, Vector3 Q, Vector3 Far) Split(Face face, (Corner, Corner) edge)
        {
            ReadOnlySpan<Vector3> corners = [face.A, face.B, face.C];
            Vector3? p = null, q = null, far = null;
            foreach (var corner in corners)
            {
                var key = Key(corner);
                if (key == edge.Item1) p = corner;
                else if (key == edge.Item2) q = corner;
                else far = corner;
            }
            return (p ?? face.A, q ?? face.B, far ?? face.C);
        }

        private void Share(Corner p, Corner q, int face)
        {
            var edge = Ordered(p, q);
            edges[edge] = edges.TryGetValue(edge, out var s)
                ? s with { Second = s.Count == 1 ? face : s.Second, Count = s.Count + 1 }
                : new Sharing(face, -1, 1);
        }

        private static (Corner, Corner) Ordered(Corner p, Corner q) => Compare(p, q) < 0 ? (p, q) : (q, p);

        private static int Compare(Corner p, Corner q)
            => p.X != q.X ? p.X.CompareTo(q.X) : p.Y != q.Y ? p.Y.CompareTo(q.Y) : p.Z.CompareTo(q.Z);

        /// <summary>Corners closer than 10 µm are one, split by a seam.</summary>
        private static Corner Key(Vector3 p)
            => new((long)MathF.Round(p.X / 1e-5f), (long)MathF.Round(p.Y / 1e-5f), (long)MathF.Round(p.Z / 1e-5f));

        private static Nearest[] Fill(int count)
        {
            var all = new Nearest[count];
            // A fold is read no deeper than Reach, so cloth farther off is nobody's nearest that matters.
            Array.Fill(all, new Nearest(Reach, -1, default, null, null, 0f, 0f));
            return all;
        }

        /// <summary>The point of triangle abc nearest <paramref name="p"/>, and where it lies: 0 inside, 1-3 on edge ab, bc,
        /// ca, 4-6 at corner a, b, c (Ericson, Real-Time Collision Detection, 5.1.5).</summary>
        private static (Vector3 At, int Feature) Closest(Vector3 a, Vector3 b, Vector3 c, Vector3 p)
        {
            Vector3 ab = b - a, ac = c - a, ap = p - a;
            float d1 = Vector3.Dot(ab, ap), d2 = Vector3.Dot(ac, ap);
            if (d1 <= 0f && d2 <= 0f) return (a, 4);
            var bp = p - b;
            float d3 = Vector3.Dot(ab, bp), d4 = Vector3.Dot(ac, bp);
            if (d3 >= 0f && d4 <= d3) return (b, 5);
            float vc = d1 * d4 - d3 * d2;
            if (vc <= 0f && d1 >= 0f && d3 <= 0f) return (a + ab * (d1 / (d1 - d3)), 1);
            var cp = p - c;
            float d5 = Vector3.Dot(ab, cp), d6 = Vector3.Dot(ac, cp);
            if (d6 >= 0f && d5 <= d6) return (c, 6);
            float vb = d5 * d2 - d1 * d6;
            if (vb <= 0f && d2 >= 0f && d6 <= 0f) return (a + ac * (d2 / (d2 - d6)), 3);
            float va = d3 * d6 - d5 * d4;
            if (va <= 0f && d4 - d3 >= 0f && d5 - d6 >= 0f) return (b + (c - b) * ((d4 - d3) / (d4 - d3 + (d5 - d6))), 2);
            float denom = 1f / (va + vb + vc);
            return (a + ab * (vb * denom) + ac * (vc * denom), 0);
        }
    }
}
