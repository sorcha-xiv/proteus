using System;
using System.Collections.Generic;
using System.Numerics;
using Proteus.Services;

namespace Proteus.Tests;

/// <summary>
/// How crumpled a fit is: the cloth edges a refit bent sharply where its author had them flat or bent less. Two cloth
/// triangles sharing an edge count once their bend grows by more than <see cref="Turn"/>; a crumpled panel or a hem
/// turned into teeth is made of such edges, while a body-size change bends a garment gently. Triangles under
/// <see cref="MinArea"/> as authored are left out: beads, chain links and stitching turn over at the slightest move and
/// would bury the count.
/// <para/>
/// The skin gates count only skin showing through the cloth, and a crumpled panel over skin it covers passes them; this
/// is what the corpus compares for that.
/// </summary>
internal static class Creases
{
    /// <summary>How much more a pair of triangles has to bend than as authored to count (45 degrees).</summary>
    internal const float Turn = MathF.PI / 4f;

    /// <summary>The least area, as authored, of a triangle that counts (4 mm²).</summary>
    internal const float MinArea = 4e-6f;

    /// <summary>The creased cloth edges of a garment whose nodes moved by <paramref name="delta"/>; null when the moves are
    /// not of <paramref name="sets"/>' nodes.</summary>
    internal static int? Count(BodyRetarget.Sets sets, SecondSkinWriter.Vec3[] delta, float turn = Turn, float minArea = MinArea)
        => Find(sets, delta, turn, minArea)?.Count;

    /// <summary>The most creased edges within a radius of one creased edge, as authored: a crumpled panel packs them
    /// close, while a fit that only bends more all over spreads them out.</summary>
    internal static int? Densest(BodyRetarget.Sets sets, SecondSkinWriter.Vec3[] delta, float radius,
                                 float turn = Turn, float minArea = MinArea)
    {
        var found = Find(sets, delta, turn, minArea);
        if (found == null) return null;
        var cells = new Dictionary<(int, int, int), List<Vector3>>();
        (int, int, int) Cell(Vector3 p) => ((int)MathF.Floor(p.X / radius), (int)MathF.Floor(p.Y / radius), (int)MathF.Floor(p.Z / radius));
        foreach (var p in found)
        {
            var key = Cell(p);
            if (!cells.TryGetValue(key, out var list)) cells[key] = list = new List<Vector3>();
            list.Add(p);
        }
        int most = 0;
        foreach (var p in found)
        {
            var (x, y, z) = Cell(p);
            int near = 0;
            for (int i = -1; i <= 1; i++)
                for (int j = -1; j <= 1; j++)
                    for (int k = -1; k <= 1; k++)
                        if (cells.TryGetValue((x + i, y + j, z + k), out var list))
                            foreach (var q in list)
                                if (Vector3.DistanceSquared(p, q) <= radius * radius) near++;
            most = Math.Max(most, near);
        }
        return most;
    }

    /// <summary>Where the creased edges <see cref="Find"/> gives lie closest together: the spots of 40 mm radius holding at
    /// least 10, at most three, the fullest first, each with its creases and its middle on the body as authored.</summary>
    internal static List<(int Creases, Vector3 At)> Places(List<Vector3> found)
    {
        var places = new List<(int Creases, Vector3 At)>();
        var left = found;
        while (places.Count < 3 && left.Count >= 10)
        {
            List<Vector3> fullest = [];
            foreach (var p in left)
            {
                var near = left.FindAll(q => Vector3.DistanceSquared(p, q) <= 0.04f * 0.04f);
                if (near.Count > fullest.Count) fullest = near;
            }
            if (fullest.Count < 10) break;
            var sum = Vector3.Zero;
            foreach (var p in fullest) sum += p;
            places.Add((fullest.Count, sum / fullest.Count));
            var taken = new HashSet<Vector3>(fullest);
            left = left.FindAll(p => !taken.Contains(p));
        }
        return places;
    }

    /// <summary>The hem corners a refit sharpened: cloth nodes on an open edge whose two hem neighbours close in on each
    /// other by more than <paramref name="turn"/> against how they were authored. A hem cut into teeth is a row of them.
    /// Null when the moves are not of the sets' nodes.</summary>
    internal static int? Teeth(BodyRetarget.Sets sets, SecondSkinWriter.Vec3[] delta, float turn = Turn)
    {
        if (delta.Length != sets.NodeCount) return null;
        var cloth = new bool[sets.NodeCount];
        foreach (int n in sets.ClothNodes) cloth[n] = true;
        Vector3 At(int n, bool moved) => new Vector3(sets.NodeAt[n].X, sets.NodeAt[n].Y, sets.NodeAt[n].Z)
            + (moved ? new Vector3(delta[n].X, delta[n].Y, delta[n].Z) : Vector3.Zero);

        var uses = new Dictionary<(int, int), int>();
        for (int t = 0; t + 2 < sets.Tris.Length; t += 3)
        {
            int va = sets.Tris[t], vb = sets.Tris[t + 1], vc = sets.Tris[t + 2];
            if (va < 0 || vb < 0 || vc < 0 || va >= sets.NodeOf.Length || vb >= sets.NodeOf.Length || vc >= sets.NodeOf.Length)
                continue;
            int a = sets.NodeOf[va], b = sets.NodeOf[vb], c = sets.NodeOf[vc];
            if (a == b || b == c || c == a || !cloth[a] || !cloth[b] || !cloth[c]) continue;
            foreach (var (p, q) in new[] { (a, b), (b, c), (c, a) })
            {
                var key = p < q ? (p, q) : (q, p);
                uses[key] = uses.GetValueOrDefault(key) + 1;
            }
        }
        var hem = new Dictionary<int, List<int>>();
        foreach (var ((p, q), count) in uses)
        {
            if (count != 1) continue;
            if (!hem.TryGetValue(p, out var lp)) hem[p] = lp = new List<int>();
            if (!hem.TryGetValue(q, out var lq)) hem[q] = lq = new List<int>();
            lp.Add(q);
            lq.Add(p);
        }
        int teeth = 0;
        foreach (var (n, next) in hem)
        {
            if (next.Count != 2) continue;
            var was = Opening(At(next[0], false) - At(n, false), At(next[1], false) - At(n, false));
            var now = Opening(At(next[0], true) - At(n, true), At(next[1], true) - At(n, true));
            if (was - now > turn) teeth++;
        }
        return teeth;

        static float Opening(Vector3 u, Vector3 v) => u.LengthSquared() < 1e-20f || v.LengthSquared() < 1e-20f
            ? 0f : Angle(Vector3.Normalize(u), Vector3.Normalize(v));
    }

    /// <summary>The middles, as authored, of the creased cloth edges; null when the moves are not of the sets' nodes.</summary>
    internal static List<Vector3>? Find(BodyRetarget.Sets sets, SecondSkinWriter.Vec3[] delta, float turn = Turn, float minArea = MinArea)
    {
        if (delta.Length != sets.NodeCount) return null;
        var cloth = new bool[sets.NodeCount];
        foreach (int n in sets.ClothNodes) cloth[n] = true;

        Vector3 At(int n, bool moved) => new Vector3(sets.NodeAt[n].X, sets.NodeAt[n].Y, sets.NodeAt[n].Z)
            + (moved ? new Vector3(delta[n].X, delta[n].Y, delta[n].Z) : Vector3.Zero);

        // Each cloth triangle by its nodes, its normal as authored and as fitted; the first two triangles on an edge pair.
        var before = new List<Vector3>();
        var after = new List<Vector3>();
        var edges = new Dictionary<(int P, int Q), (int First, int Second)>();
        for (int t = 0; t + 2 < sets.Tris.Length; t += 3)
        {
            int va = sets.Tris[t], vb = sets.Tris[t + 1], vc = sets.Tris[t + 2];
            if (va < 0 || vb < 0 || vc < 0 || va >= sets.NodeOf.Length || vb >= sets.NodeOf.Length || vc >= sets.NodeOf.Length)
                continue;
            int a = sets.NodeOf[va], b = sets.NodeOf[vb], c = sets.NodeOf[vc];
            if (a == b || b == c || c == a || !cloth[a] || !cloth[b] || !cloth[c]) continue;
            var n0 = Vector3.Cross(At(b, false) - At(a, false), At(c, false) - At(a, false));
            if (n0.Length() * 0.5f < minArea) continue;
            var n1 = Vector3.Cross(At(b, true) - At(a, true), At(c, true) - At(a, true));
            int face = before.Count;
            before.Add(Vector3.Normalize(n0));
            after.Add(n1.LengthSquared() > 1e-20f ? Vector3.Normalize(n1) : Vector3.Zero);
            foreach (var (p, q) in new[] { (a, b), (b, c), (c, a) })
            {
                var key = p < q ? (p, q) : (q, p);
                if (!edges.TryGetValue(key, out var pair)) edges[key] = (face, -1);
                else if (pair.Second < 0) edges[key] = (pair.First, face);
            }
        }

        var creased = new List<Vector3>();
        foreach (var (edge, (first, second)) in edges)
        {
            if (second < 0) continue;
            float was = Angle(before[first], before[second]);
            // A triangle crushed to nothing has no way of facing: count it as turned right over.
            float now = after[first] == Vector3.Zero || after[second] == Vector3.Zero ? MathF.PI : Angle(after[first], after[second]);
            if (now - was > turn) creased.Add((At(edge.P, false) + At(edge.Q, false)) * 0.5f);
        }
        return creased;
    }

    private static float Angle(Vector3 a, Vector3 b) => MathF.Acos(Math.Clamp(Vector3.Dot(a, b), -1f, 1f));
}
