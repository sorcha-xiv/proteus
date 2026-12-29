using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Vec3 = Proteus.Services.SecondSkinWriter.Vec3;

namespace Proteus.Services;

internal static partial class BodyRetarget
{
    /// <summary>How far under a point the piece it lies over may be, as authored (45 mm): a scarf's ends hang free between the
    /// breasts, much further off a sweater than a shell off its lining.</summary>
    internal const float InFrontReach = 0.045f;

    /// <summary>The smallest piece, corner to corner, that is kept in front or lain over (200 mm): a button goes with what it
    /// sits on, and tufts of fur cross each other as they are drawn.</summary>
    private const float InFrontPiece = 0.2f;

    /// <summary>How far behind the piece under it a point has to be for its piece to count as sunk (8 mm).</summary>
    private const float InFrontSunk = 0.008f;

    /// <summary>A piece made with more than one point behind another for every so many before it (20) crosses that one, and has no
    /// order to keep.</summary>
    private const int InFrontCrossed = 20;

    /// <summary>Rounds <see cref="KeepInFront"/> measures and moves again, at most: a piece moved forward has other faces before it.</summary>
    private const int InFrontRounds = 6;

    /// <summary>How much two neighbouring points' lifts may differ, by the edge between them as authored (a third): past it the
    /// edge bends or stretches enough to show.</summary>
    private const float LiftSlope = 0.33f;

    /// <summary>
    /// Keep a loose piece in front of the one it lay over. The push-out moves the cloth nearest the skin out of a larger bust
    /// and leaves what stands clear of the skin where it is, so the inner piece comes through the outer: "Wintertide Sweater"
    /// onto RueXB+ Small showed a sixth less of its scarf from the front. <see cref="KeepLayerOrder"/> reads pieces a few
    /// millimetres apart, by the points a cover hides, and cloth this coarse has none there.
    /// <para/>
    /// Each point that stood outside another piece is lifted until it stands outside where that piece now is: by the gap its
    /// author left, or by as much as its own faces sag between their corners, whichever is less. Which way the point itself
    /// faces is not asked: a strip modelled on both sides faces every way at its edge, and both its sides belong in front.
    /// </summary>
    /// <returns>How many points it moved.</returns>
    internal static int KeepInFront(ModelParts garment, Sets sets, Vec3[] nodeDelta, bool[]? stay, bool[] layered)
    {
        var pieces = LargePieces(sets, layered);
        if (pieces.Count < 2) return 0;
        var oneWay = FacesOneWay(garment, sets);
        float cell = BodySurface.CellFor(sets.MeanEdge);

        var over = new List<(int Node, int Piece, float Gap)>();
        for (int under = 0; under < pieces.Count; under++)
        {
            var surface = SurfaceOf(garment, sets, pieces[under].Triangles, null, cell);
            for (int i = 0; i < pieces.Count; i++)
            {
                if (i == under || !Near(pieces[i], pieces[under])) continue;
                int behind = 0, before = over.Count;
                foreach (int n in pieces[i].Nodes)
                {
                    if (stay?[n] == true) continue;
                    if (Off(surface, sets, oneWay, ToVector(sets.NodeAt[n])) is not { } at) continue;
                    if (at.Off > LayerOrderTouching) over.Add((n, under, at.Off));
                    else if (at.Off < -LayerOrderTouching) behind++;
                }
                // The layers of a jacket's fur are drawn through each other all over, and lifting them crumples each.
                if (behind * InFrontCrossed > over.Count - before) over.RemoveRange(before, over.Count - before);
            }
        }
        over = Sunk(garment, sets, nodeDelta, pieces, over, oneWay, cell);
        if (over.Count == 0) return 0;

        var free = new bool[sets.NodeCount];
        foreach (int n in pieces.SelectMany(p => p.Nodes)) free[n] = stay?[n] != true;
        var moved = new HashSet<int>();
        for (int round = 0; round < InFrontRounds; round++)
        {
            var lift = new Vector3[sets.NodeCount];
            bool any = false;
            foreach (var on in over.GroupBy(o => o.Piece))
            {
                var surface = SurfaceOf(garment, sets, pieces[on.Key].Triangles, nodeDelta, cell);
                var gapOf = on.ToDictionary(o => o.Node, o => o.Gap);
                void Lift(int n, Vector3 way, float rise)
                {
                    if (rise <= SettleTolerance || rise * rise <= lift[n].LengthSquared()) return;
                    lift[n] = way * rise;
                    any = true;
                }
                foreach (var (n, gap) in gapOf)
                {
                    var at = Placed(sets, nodeDelta, n);
                    // The cloth under it bends between its own corners too, so the middle of an edge can be behind it with both ends clear.
                    foreach (int m in sets.Adj[n])
                    {
                        if (m < n || !gapOf.TryGetValue(m, out float other)) continue;
                        if (Off(surface, sets, oneWay, (at + Placed(sets, nodeDelta, m)) / 2f) is not { } mid) continue;
                        float lack = MathF.Min(MathF.Min(gap, other), LayerOrderGap) - mid.Off;
                        Lift(n, mid.Way, lack);
                        Lift(m, mid.Way, lack);
                    }
                    if (Off(surface, sets, oneWay, at) is not { } now) continue;
                    float longest = sets.Adj[n].Count == 0 ? 0f : sets.Adj[n].Max(m => Vector3.Distance(ToVector(sets.NodeAt[n]), ToVector(sets.NodeAt[m])));
                    float sag = MathF.Min(ClearFaceSagMax, longest * longest / (8f * ClearFaceSagRadius));
                    Lift(n, now.Way, MathF.Min(gap, LayerOrderGap + sag) - now.Off);
                }
            }
            if (!any) break;
            EvenLift(sets, free, lift);
            for (int n = 0; n < sets.NodeCount; n++)
            {
                if (!free[n] || lift[n] == Vector3.Zero) continue;
                nodeDelta[n] = ToVec(ToVector(nodeDelta[n]) + lift[n]);
                moved.Add(n);
            }
        }
        return moved.Count;
    }

    /// <summary>The points of the pieces that have sunk behind the one under them, by <see cref="InFrontSunk"/> somewhere.</summary>
    private static List<(int Node, int Piece, float Gap)> Sunk(ModelParts garment, Sets sets, Vec3[] nodeDelta,
        List<(List<int> Triangles, List<int> Nodes, Vector3 Low, Vector3 High)> pieces, List<(int Node, int Piece, float Gap)> over,
        bool[] oneWay, float cell)
    {
        var pieceOf = new int[sets.NodeCount];
        for (int i = 0; i < pieces.Count; i++)
            foreach (int n in pieces[i].Nodes) pieceOf[n] = i;
        var left = new List<(int Node, int Piece, float Gap)>();
        foreach (var on in over.GroupBy(o => o.Piece))
        {
            var surface = SurfaceOf(garment, sets, pieces[on.Key].Triangles, nodeDelta, cell);
            foreach (var pair in on.GroupBy(o => pieceOf[o.Node]))
            {
                if (pair.Any(o => Off(surface, sets, oneWay, Placed(sets, nodeDelta, o.Node)) is { } now && now.Off < -InFrontSunk)) left.AddRange(pair);
            }
        }
        return left;
    }

    /// <summary>Raises the cloth around each lift with it, among the nodes <paramref name="free"/> to take one, so no edge rises
    /// faster than <see cref="LiftSlope"/>. A lift is never lowered: averaged with the still cloth around it, a lift in
    /// the middle of a scarf fades before the scarf clears the sweater.</summary>
    private static void EvenLift(Sets sets, bool[] free, Vector3[] by)
    {
        // From the highest down, so each node is reached first by the lift that raises it most.
        var next = new PriorityQueue<int, float>();
        foreach (int n in sets.ClothNodes)
            if (free[n] && by[n] != Vector3.Zero) next.Enqueue(n, -by[n].Length());
        while (next.TryDequeue(out int n, out float order))
        {
            float high = by[n].Length();
            if (-order < high) continue;
            var at = ToVector(sets.NodeAt[n]);
            foreach (int m in sets.Adj[n])
            {
                if (!free[m]) continue;
                float least = high - Vector3.Distance(at, ToVector(sets.NodeAt[m])) * LiftSlope;
                if (least <= by[m].Length() + SettleTolerance) continue;
                by[m] = by[n] / high * least;
                next.Enqueue(m, -by[m].Length());
            }
        }
    }

    /// <summary>How far a point stands outside a piece, negative inside, and that piece's way out there. Null where the piece is
    /// out of reach, ends beside the point, or is modelled on both sides and so has no way out.</summary>
    private static (float Off, Vector3 Way)? Off(BodySurface piece, Sets sets, bool[] oneWay, Vector3 at)
    {
        if (piece.IsEmpty || !piece.Nearest(at, InFrontReach, out var hit)) return null;
        if (!oneWay[sets.NodeOf[hit.A]] || !oneWay[sets.NodeOf[hit.B]] || !oneWay[sets.NodeOf[hit.C]]) return null;
        float off = Vector3.Dot(at - hit.Point, hit.Normal);
        return MathF.Abs(off) < hit.Distance * 0.7f ? null : (off, hit.Normal);
    }

    /// <summary>The garment's cloth by connected piece, those of <see cref="InFrontPiece"/> and more.</summary>
    private static List<(List<int> Triangles, List<int> Nodes, Vector3 Low, Vector3 High)> LargePieces(Sets sets, bool[] layered)
    {
        var cloth = new bool[sets.NodeCount];
        foreach (int n in sets.ClothNodes) cloth[n] = layered[n];
        var (pieceOf, size) = Pieces(sets, cloth);
        var all = size.Select(_ => (Triangles: new List<int>(), Nodes: new List<int>(), Low: new Vector3(float.MaxValue), High: new Vector3(float.MinValue))).ToArray();
        for (int n = 0; n < sets.NodeCount; n++)
        {
            if (pieceOf[n] == 0) continue;
            ref var piece = ref all[pieceOf[n]];
            piece.Nodes.Add(n);
            piece.Low = Vector3.Min(piece.Low, ToVector(sets.NodeAt[n]));
            piece.High = Vector3.Max(piece.High, ToVector(sets.NodeAt[n]));
        }
        for (int t = 0; t + 2 < sets.Tris.Length; t += 3)
        {
            int va = sets.Tris[t], vb = sets.Tris[t + 1], vc = sets.Tris[t + 2];
            if (va < 0 || vb < 0 || vc < 0 || va >= sets.NodeOf.Length || vb >= sets.NodeOf.Length || vc >= sets.NodeOf.Length) continue;
            int of = pieceOf[sets.NodeOf[va]];
            if (of != 0 && of == pieceOf[sets.NodeOf[vb]] && of == pieceOf[sets.NodeOf[vc]]) all[of].Triangles.AddRange([va, vb, vc]);
        }
        return [.. all.Where(p => p.Triangles.Count > 0 && Vector3.Distance(p.Low, p.High) >= InFrontPiece)];
    }

    private static bool Near((List<int>, List<int>, Vector3 Low, Vector3 High) a, (List<int>, List<int>, Vector3 Low, Vector3 High) b)
    {
        var apart = Vector3.Max(a.Low - b.High, b.Low - a.High);
        return MathF.Max(apart.X, MathF.Max(apart.Y, apart.Z)) <= InFrontReach;
    }

    /// <summary>One piece's cloth to measure against, moved by <paramref name="nodeDelta"/> or as authored.</summary>
    private static BodySurface SurfaceOf(ModelParts garment, Sets sets, List<int> triangles, Vec3[]? nodeDelta, float cell)
    {
        var at = garment.Positions;
        if (nodeDelta != null)
        {
            at = (float[])at.Clone();
            foreach (int v in triangles.Distinct())
            {
                var p = Placed(sets, nodeDelta, sets.NodeOf[v]);
                (at[v * 3], at[v * 3 + 1], at[v * 3 + 2]) = (p.X, p.Y, p.Z);
            }
        }
        return BodySurface.OfCloth(new ModelParts
        {
            Positions = at, Normals = garment.Normals, MeshSpans = garment.MeshSpans, AttributeNames = garment.AttributeNames,
            Min = garment.Min, Max = garment.Max, ShatteredSubmeshes = garment.ShatteredSubmeshes,
            Parts = [new ModelPart
            {
                Mesh = 0, Submesh = 0, Island = -1, Label = "", Material = "cloth", Triangles = [.. triangles], Ordinals = [],
                AttributeMask = 0, Toggleable = false, Min = garment.Min, Max = garment.Max,
            }],
        }, cell);
    }
}
