using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace Proteus.Services;

/// <summary>
/// Skin through a strap narrower than the skin's own triangles. The press reads skin at its vertices, and a strap 5 mm wide
/// can cross a triangle 25 mm across with every corner beside it: "Dragon Princess" onto RueXB+ showed the thigh 0.3-1.1 mm
/// through the straps over its hips, which broke there. Here the cloth is what is read, point by point across each face, and
/// only where the author had it over their own skin: a lining they tucked in stays as they made it.
/// </summary>
internal sealed partial class SkinPress
{
    /// <summary>How far apart (4 mm) a cloth face is read.</summary>
    private const float SampleStep = 0.004f;

    /// <summary>The most steps along a face's edge (12).</summary>
    private const int SampleStepsMax = 12;

    /// <summary>How often it starts over (4), leaving the skin round the faces it sank deeper. In a crease the skin faces
    /// the cloth from both sides, and what clears one side buries it in the other.</summary>
    private const int Attempts = 4;

    /// <summary>How far round such a face (10 mm) the skin is left.</summary>
    private const float LeftRound = 0.01f;

    /// <summary>A landing this far (cosine) off straight under the cloth is the skin's open edge, not skin under it.</summary>
    private const float StraightUnder = 0.9f;

    /// <summary>The model with its skin pressed in wherever cloth the author had over it is still under it, by up to
    /// <see cref="FacePoke.SmallReach"/>: the corners of the triangle there go in together, by as much as the point under the
    /// cloth needs. Up to <see cref="Rounds"/> times, keeping the round that leaves least cloth under; a round that brings
    /// other skin through past <see cref="Floor"/> is left out, and so is the skin round cloth it sinks deeper. An open skin
    /// edge stays, since another piece's skin meets it, and so does the skin by <paramref name="nipples"/>, which the press
    /// shapes on its own terms. Null when nothing is under, or nothing helps.</summary>
    /// <param name="authored">The garment as made, whose cloth submeshes the refit keeps in order.</param>
    internal static byte[]? BetweenCorners(byte[] model, ModelParts authored, IReadOnlyList<Vector3>? nipples = null,
                                           Action<string>? log = null)
    {
        var press = new SkinPress(null, null, new Models());
        if (press.Read(model) is not { } parts) return null;
        var made = new BodySurface(authored, BodySurface.CellFor(SampleStep));
        if (made.IsEmpty) return null;
        var pairs = ClothPairs(authored, parts);
        if (pairs.Count == 0) return null;

        var before = Shown(parts, nipples);
        var start = Sunk(authored, parts, pairs, made, nipples, []);
        var left = new List<Vector3>();
        for (int attempt = 0; attempt < Attempts; attempt++)
        {
            var (current, now, under) = (model, parts, start);
            (byte[] Model, SunkCloth Under)? best = null;
            for (int round = 0; round < Rounds && under.Points > 0; round++)
            {
                var (groups, pinned, rim) = Welds(now);
                pinned.UnionWith(rim);
                pinned.UnionWith(groups.Keys.Where(v => Near(left, Point(now, v))));
                Settle(under.Move, groups, pinned);
                var move = Eased(now, under.Move, groups, pinned, rim);
                if (press.Written(current, now, move, log) is not var (written, after, _, _) || !NoWorse(Shown(after, nipples), before))
                    break;
                (current, now) = (written, after);
                under = Sunk(authored, now, pairs, made, nipples, left);
                if (under.Points < (best?.Under ?? start).Points) best = (current, under);
            }
            if (best is not { } done) return null;

            var worse = done.Under.Faces.Where(f => f.Value.Depth > start.Faces.GetValueOrDefault(f.Key).Depth + FineFloor)
                            .Select(f => f.Value.At).ToList();
            if (worse.Count == 0)
            {
                log?.Invoke($"skin press (between corners): {start.Points} -> {done.Under.Points} points of the cloth under the skin"
                            + (left.Count > 0 ? $", left as it was round {left.Count} faces it sank deeper" : ""));
                return done.Model;
            }
            left.AddRange(worse);
        }
        log?.Invoke("skin press (between corners): left out, it sank other cloth deeper");
        return null;
    }

    /// <summary>The cloth under the skin: how many points, each face's deepest and centre by its submesh and place in it, and
    /// what each skin vertex has to move for them to be over it again.</summary>
    private sealed record SunkCloth(int Points, Dictionary<(int Part, int Triangle), (float Depth, Vector3 At)> Faces, Vector3[] Move);

    /// <summary>Whether a point is within <see cref="LeftRound"/> of a face the press sank deeper.</summary>
    private static bool Near(List<Vector3> left, Vector3 p) => left.Any(l => Vector3.Distance(l, p) <= LeftRound);

    /// <summary>Each cloth submesh as made and as refitted, one after the other; none when the refit's differ.</summary>
    private static List<(ModelPart Made, ModelPart Now)> ClothPairs(ModelParts authored, ModelParts refitted)
    {
        var made = authored.Parts.Where(FacePoke.IsCloth).ToList();
        var now = refitted.Parts.Where(FacePoke.IsCloth).ToList();
        return made.Count != now.Count ? []
            : [.. made.Zip(now).Where(p => p.First.Material == p.Second.Material && p.First.Triangles.Length == p.Second.Triangles.Length)];
    }

    /// <summary>The cloth under the skin now that the author had over it; nothing is moved round <paramref name="left"/>.</summary>
    private static SunkCloth Sunk(ModelParts authored, ModelParts now, List<(ModelPart Made, ModelPart Now)> cloth,
                                  BodySurface made, IReadOnlyList<Vector3>? nipples, List<Vector3> left)
    {
        var skin = new BodySurface(now, BodySurface.CellFor(SampleStep));
        var move = new Vector3[now.Positions.Length / 3];
        var faces = new Dictionary<(int Part, int Triangle), (float Depth, Vector3 At)>();
        int points = 0;
        for (int p = 0; p < cloth.Count; p++)
        {
            var (was, part) = cloth[p];
            for (int t = 0; t + 2 < part.Triangles.Length; t += 3)
            {
                Vector3 a = Point(now, part.Triangles[t]), b = Point(now, part.Triangles[t + 1]), c = Point(now, part.Triangles[t + 2]);
                float longest = MathF.Max(Vector3.Distance(a, b), MathF.Max(Vector3.Distance(b, c), Vector3.Distance(c, a)));
                var centre = (a + b + c) / 3f;
                bool stay = Near(left, centre);
                int steps = Math.Clamp((int)MathF.Ceiling(longest / SampleStep), 1, SampleStepsMax);
                for (int i = 0; i <= steps; i++)
                    for (int j = 0; i + j <= steps; j++)
                    {
                        float u = (float)i / steps, v = (float)j / steps, w = 1f - u - v;
                        var at = a * u + b * v + c * w;
                        if (!skin.Nearest(at, FacePoke.Reach, out var hit) || Over(at, hit) is not { } height || height > -FineFloor)
                            continue;
                        if (nipples != null && nipples.Any(n => Vector3.Distance(n, at) <= SingleRefit.NippleReach)) continue;
                        var before = Point(authored, was.Triangles[t]) * u + Point(authored, was.Triangles[t + 1]) * v
                                     + Point(authored, was.Triangles[t + 2]) * w;
                        if (!made.Nearest(before, FacePoke.Reach, out var madeHit) || Over(before, madeHit) is not { } had || had < FineFloor)
                            continue;
                        points++;
                        faces[(p, t)] = (MathF.Max(faces.GetValueOrDefault((p, t)).Depth, -height), centre);
                        if (stay || height < -FacePoke.SmallReach) continue;
                        // Each corner by its share there, so that the point itself goes in by the whole of it.
                        var by = -hit.Normal * ((MathF.Min(had, Margin) - height) / (hit.U * hit.U + hit.V * hit.V + hit.W * hit.W));
                        Deepen(hit.A, by * hit.U);
                        Deepen(hit.B, by * hit.V);
                        Deepen(hit.C, by * hit.W);
                    }
            }
        }
        return new SunkCloth(points, faces, move);

        void Deepen(int v, Vector3 by)
        {
            if (by.LengthSquared() > move[v].LengthSquared()) move[v] = by;
        }

        static float? Over(Vector3 p, BodySurface.Hit hit)
        {
            float height = Vector3.Dot(p - hit.Point, hit.Normal);
            return MathF.Abs(height) >= hit.Distance * StraightUnder ? height : null;
        }
    }

    private static Vector3 Point(ModelParts m, int v) => new(m.Positions[v * 3], m.Positions[v * 3 + 1], m.Positions[v * 3 + 2]);
}
