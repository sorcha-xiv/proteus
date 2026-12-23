using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Vec3 = Proteus.Services.SecondSkinWriter.Vec3;

namespace Proteus.Services;

internal static partial class BodyRetarget
{
    /// <summary>A rim turning less than this at a point as made (25 degrees) runs on through it.</summary>
    private const float RimSmooth = 25f * MathF.PI / 180f;

    /// <summary>Rim neighbours nearer than this (2 mm) say nothing of the rim's line: a hem's own thickness, a stitch.</summary>
    private const float RimStep = 0.002f;

    /// <summary>Rounds of evening out a rim, each halfway to its neighbours' mean move. With points 3 to 4 mm apart ten
    /// even out what is shorter than about 15 mm, a tooth or a kink, and leave the shape of the breast.</summary>
    private const int EvenRimRounds = 10;

    /// <summary>How far from the rim the cloth goes along with what evens it out, fading (15 mm).</summary>
    private const float RimSpread = 0.015f;

    /// <summary>A point where a cloth rim runs on smoothly as made, its neighbours along the rim, and how much it turns there.</summary>
    internal readonly record struct RimPoint(int Before, int Node, int After, float Made);

    /// <summary>
    /// Where the cloth's rims run on smoothly as made. A rim is an open edge, or the fold where a sheet drawn from both sides
    /// turns over: a cup has no open edge at all.
    /// </summary>
    internal static List<RimPoint> SmoothRims(Sets sets)
    {
        var cloth = new bool[sets.NodeCount];
        foreach (int n in sets.ClothNodes) cloth[n] = true;
        Vector3 At(int n) => ToVector(sets.NodeAt[n]);

        var edges = new Dictionary<(int, int), (Vector3 Normal, int Faces, bool Fold)>();
        for (int t = 0; t + 2 < sets.Tris.Length; t += 3)
        {
            int a = sets.NodeOf[sets.Tris[t]], b = sets.NodeOf[sets.Tris[t + 1]], c = sets.NodeOf[sets.Tris[t + 2]];
            if (a == b || b == c || c == a || !cloth[a] || !cloth[b] || !cloth[c]) continue;
            var normal = Vector3.Cross(At(b) - At(a), At(c) - At(a));
            if (normal.LengthSquared() == 0f) continue;
            normal = Vector3.Normalize(normal);
            foreach (var (p, q) in ((int, int)[])[(a, b), (b, c), (c, a)])
            {
                var key = p < q ? (p, q) : (q, p);
                edges[key] = edges.TryGetValue(key, out var seen)
                    ? (seen.Normal, seen.Faces + 1, Vector3.Dot(seen.Normal, normal) < 0.5f) : (normal, 1, false);
            }
        }
        var next = new Dictionary<int, List<int>>();
        foreach (var ((p, q), edge) in edges)
        {
            if (edge.Faces != 1 && !(edge.Faces == 2 && edge.Fold) || Vector3.Distance(At(p), At(q)) < RimStep) continue;
            (next.TryGetValue(p, out var near) ? near : next[p] = []).Add(q);
            (next.TryGetValue(q, out near) ? near : next[q] = []).Add(p);
        }

        var points = new List<RimPoint>();
        foreach (var (n, near) in next)
        {
            var best = new RimPoint(-1, n, -1, RimSmooth);
            for (int i = 0; i < near.Count; i++)
                for (int j = i + 1; j < near.Count; j++)
                    if (Turn(At(near[i]), At(n), At(near[j])) is var turn && turn < best.Made) best = new RimPoint(near[i], n, near[j], turn);
            if (best.Before >= 0) points.Add(best);
        }
        return points;
    }

    /// <summary>How far a line turns at its middle point, in radians.</summary>
    private static float Turn(Vector3 before, Vector3 at, Vector3 after)
    {
        var (u, v) = (at - before, after - at);
        float size = MathF.Sqrt(u.LengthSquared() * v.LengthSquared());
        return size > 0f ? MathF.Acos(Math.Clamp(Vector3.Dot(u, v) / size, -1f, 1f)) : MathF.PI;
    }

    /// <summary>
    /// Evens out the moves of the rims of a top that follows squeezed skin, along each rim: its cups' and its bands'. The
    /// passes that clear the skin lift them point by point, which leaves a rim they cross in short zigzags; the skin itself is
    /// pressed under the cloth afterwards. The cloth within <see cref="RimSpread"/> goes along, so no fold forms beside the rim.
    /// </summary>
    /// <param name="stay">Nodes to leave as they are; null for none.</param>
    internal static void EvenRims(Sets sets, Vec3[] nodeDelta, bool[]? stay)
    {
        Vector3 Made(int n) => ToVector(sets.NodeAt[n]);
        var rims = SmoothRims(sets)
            .Where(r => stay?[r.Node] != true)
            .Select(r => (Rim: r, Along: Vector3.Distance(Made(r.Before), Made(r.Node))
                                         / (Vector3.Distance(Made(r.Before), Made(r.Node)) + Vector3.Distance(Made(r.Node), Made(r.After)))))
            .ToArray();
        if (rims.Length == 0) return;

        var moves = new Dictionary<int, Vector3>();
        foreach (var (rim, _) in rims)
            foreach (int n in (int[])[rim.Before, rim.Node, rim.After]) moves[n] = ToVector(nodeDelta[n]);
        var evened = new Vector3[rims.Length];
        for (int round = 0; round < EvenRimRounds; round++)
        {
            for (int i = 0; i < rims.Length; i++)
            {
                var (rim, along) = rims[i];
                evened[i] = Vector3.Lerp(moves[rim.Node], Vector3.Lerp(moves[rim.Before], moves[rim.After], along), 0.5f);
            }
            for (int i = 0; i < rims.Length; i++) moves[rims[i].Rim.Node] = evened[i];
        }

        (int, int, int) Cell(Vector3 p) => ((int)MathF.Floor(p.X / RimSpread), (int)MathF.Floor(p.Y / RimSpread), (int)MathF.Floor(p.Z / RimSpread));
        var cells = new Dictionary<(int, int, int), List<(Vector3 At, Vector3 By)>>();
        foreach (var (rim, _) in rims)
        {
            var key = Cell(Made(rim.Node));
            (cells.TryGetValue(key, out var list) ? list : cells[key] = []).Add((Made(rim.Node), moves[rim.Node] - ToVector(nodeDelta[rim.Node])));
        }
        foreach (int n in sets.ClothNodes)
        {
            if (stay?[n] == true) continue;
            var (x, y, z) = Cell(Made(n));
            var (sum, weight, nearest) = (Vector3.Zero, 0f, RimSpread);
            for (int i = -1; i <= 1; i++)
                for (int j = -1; j <= 1; j++)
                    for (int k = -1; k <= 1; k++)
                        foreach (var (at, by) in cells.GetValueOrDefault((x + i, y + j, z + k)) ?? [])
                        {
                            float distance = Vector3.Distance(at, Made(n));
                            if (distance >= RimSpread) continue;
                            // The nearest rim points say nearly all of it, so each side of a hem moves as its rim does.
                            float w = 1f / (distance * distance + 1e-6f);
                            (sum, weight, nearest) = (sum + w * by, weight + w, MathF.Min(nearest, distance));
                        }
            if (weight > 0f)
                nodeDelta[n] = ToVec(ToVector(nodeDelta[n]) + sum / weight * (1f - MeshMath.Smoothstep(nearest / RimSpread)));
        }
    }
}
