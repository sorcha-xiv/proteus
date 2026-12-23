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
/// <para/>
/// Cloth a custom attribute draws instead of the skin at its place (<see cref="MadeSkin"/>) had none there to lie under:
/// "Cowkini"'s stockings are the leg skin itself in another material, with a band the bare thigh swells over once its
/// option draws that instead, and the new body's thigh, always drawn, came over the band all round.
/// </summary>
internal sealed partial class SkinPress
{
    /// <summary>How far apart (4 mm) a cloth face is read.</summary>
    private const float SampleStep = 0.004f;

    /// <summary>The most steps along a face's edge (12).</summary>
    private const int SampleStepsMax = 12;

    /// <summary>How often it starts over (4), leaving the skin round the faces it made worse. In a crease the skin faces
    /// the cloth from both sides, and what clears one side buries it in the other.</summary>
    private const int Attempts = 4;

    /// <summary>How far round such a face's centre (10 mm) the skin is left, and as far again each time it is made worse
    /// still: skin crossing a wide face stands further off.</summary>
    private const float LeftRound = 0.01f;

    /// <summary>A landing this far (cosine) off straight under the cloth is the skin's open edge, not skin under it.</summary>
    private const float StraightUnder = 0.9f;

    /// <summary>The model with its skin pressed in wherever cloth the author had over it is still under it, by up to
    /// <see cref="FacePoke.SmallReach"/>: the corners of the triangle there go in together, by as much as the point under the
    /// cloth needs. Up to <see cref="Rounds"/> times, keeping the round that leaves least cloth under; a round that brings
    /// other skin through past <see cref="Floor"/> is left out, and the skin round the faces it came through, or round cloth
    /// it sinks deeper, stays while the rest is pressed again. An open skin edge stays, since another piece's skin meets it, and so does the skin by <paramref name="nipples"/>, which the press
    /// shapes on its own terms. Null when nothing is under, or nothing helps.</summary>
    /// <param name="authored">The garment as made, whose cloth submeshes the refit keeps in order.</param>
    internal static byte[]? BetweenCorners(byte[] model, ModelParts authored, IReadOnlyList<Vector3>? nipples = null,
                                           Action<string>? log = null)
    {
        var press = new SkinPress(null, null, new Models());
        if (press.Read(model) is not { } parts) return null;
        var pairs = ClothPairs(authored, parts);
        if (pairs.Count == 0) return null;
        var made = new MadeSkin(authored, pairs.Select(p => p.Made));
        if (made.IsEmpty) return null;

        var before = Shown(parts, nipples);
        var shown = Deep(parts, nipples).ToLookup(p => p.Centre, p => p.Depth);
        var start = Sunk(authored, parts, pairs, made, nipples, []);
        var left = new Dictionary<Vector3, float>();
        for (int attempt = 0; attempt < Attempts; attempt++)
        {
            var (current, now, under) = (model, parts, start);
            (byte[] Model, SunkCloth Under)? best = null;
            List<Vector3> worse = [];
            for (int round = 0; round < Rounds && under.Points > 0; round++)
            {
                var (groups, pinned, rim) = Welds(now);
                pinned.UnionWith(rim);
                pinned.UnionWith(groups.Keys.Where(v => Near(left, Point(now, v))));
                Settle(under.Move, groups, pinned);
                var move = Eased(now, under.Move, groups, pinned, rim);
                if (press.Written(current, now, move, log) is not var (written, after, _, _)) break;
                if (!NoWorse(Shown(after, nipples), before))
                {
                    worse = [.. Deep(after, nipples).Where(p => p.Depth > shown[p.Centre].DefaultIfEmpty(0f).Max() + FineFloor)
                                                    .Select(p => p.Centre)];
                    break;
                }
                (current, now) = (written, after);
                under = Sunk(authored, now, pairs, made, nipples, left);
                if (under.Points < (best?.Under ?? start).Points) best = (current, under);
            }
            if (best is { } done)
            {
                worse = [.. done.Under.Faces.Where(f => f.Value.Depth > start.Faces.GetValueOrDefault(f.Key).Depth + FineFloor)
                                            .Select(f => f.Value.At)];
                if (worse.Count == 0)
                {
                    log?.Invoke($"skin press (between corners): {start.Points} -> {done.Under.Points} points of the cloth under the skin"
                                + (left.Count > 0 ? $", left as it was round {left.Count} faces it made worse" : ""));
                    return done.Model;
                }
            }
            if (worse.Count == 0) return null;
            foreach (var at in worse.Distinct()) left[at] = left.GetValueOrDefault(at) + LeftRound;
        }
        log?.Invoke("skin press (between corners): left out, it made other faces worse");
        return null;
    }

    /// <summary>The cloth under the skin: how many points, each face's deepest and centre by its submesh and place in it, and
    /// what each skin vertex has to move for them to be over it again.</summary>
    private sealed record SunkCloth(int Points, Dictionary<(int Part, int Triangle), (float Depth, Vector3 At)> Faces, Vector3[] Move);

    /// <summary>Whether a point is by a face the press made worse, within the distance it is <paramref name="left"/> to.</summary>
    private static bool Near(Dictionary<Vector3, float> left, Vector3 p) => left.Any(l => Vector3.Distance(l.Key, p) <= l.Value);

    /// <summary>Each cloth submesh as made and as refitted, one after the other; none when the refit's differ.</summary>
    private static List<(ModelPart Made, ModelPart Now)> ClothPairs(ModelParts authored, ModelParts refitted)
    {
        var made = authored.Parts.Where(FacePoke.IsCloth).ToList();
        var now = refitted.Parts.Where(FacePoke.IsCloth).ToList();
        return made.Count != now.Count ? []
            : [.. made.Zip(now).Where(p => p.First.Material == p.Second.Material && p.First.Triangles.Length == p.Second.Triangles.Length)];
    }

    /// <summary>The author's skin as each piece of cloth is drawn with it. Skin of another custom attribute that at least
    /// half the cloth's faces by it lie level with is drawn instead of that cloth, never with it.</summary>
    private sealed class MadeSkin
    {
        private readonly BodySurface all;
        private readonly uint custom;
        private readonly Dictionary<uint, BodySurface> drawnWith = [];

        internal MadeSkin(ModelParts authored, IEnumerable<ModelPart> cloth)
        {
            all = new BodySurface(authored, BodySurface.CellFor(SampleStep));
            custom = authored.AttributeNames.Take(32).Select((name, i) => BodyAtrSwitches.IsCustom(name) ? 1u << i : 0u).Aggregate(0u, (a, b) => a | b);
            if (custom == 0 || all.IsEmpty) return;
            var skinTags = new uint[authored.Positions.Length / 3];
            foreach (var skin in authored.Parts.Where(s => s.Island < 0 && SecondSkinWriter.IsBodySkinMaterial(s.Material)))
                foreach (int v in skin.Triangles) skinTags[v] = skin.AttributeMask & custom;
            foreach (var pieces in cloth.GroupBy(c => c.AttributeMask & custom).Where(g => g.Key != 0))
            {
                var faces = new Dictionary<uint, (int Level, int All)>();
                foreach (var piece in pieces)
                    for (int t = 0; t + 2 < piece.Triangles.Length; t += 3)
                    {
                        var at = (Point(authored, piece.Triangles[t]) + Point(authored, piece.Triangles[t + 1]) + Point(authored, piece.Triangles[t + 2])) / 3f;
                        if (!all.Nearest(at, FacePoke.Reach, out var hit)) continue;
                        uint tags = skinTags[hit.A];
                        if ((tags & ~pieces.Key) == 0 || (pieces.Key & ~tags) == 0) continue;
                        var (level, count) = faces.GetValueOrDefault(tags);
                        faces[tags] = (level + (hit.Distance < FineFloor ? 1 : 0), count + 1);
                    }
                uint off = faces.Where(f => f.Value.Level * 2 >= f.Value.All).Aggregate(0u, (bits, f) => bits | f.Key) & ~pieces.Key;
                if (off != 0)
                    drawnWith[pieces.Key] = new BodySurface(
                        BodyRetarget.Without(authored, authored.AttributeNames.Where((_, i) => i < 32 && (off & (1u << i)) != 0).ToHashSet()),
                        BodySurface.CellFor(SampleStep));
            }
        }

        internal bool IsEmpty => all.IsEmpty;

        /// <summary>How far over the author's skin a point of a piece of cloth lay, and whether what lies there is drawn
        /// instead of it; null where no skin was near, or none straight under it.</summary>
        internal (float Height, bool Instead)? Under(ModelPart cloth, Vector3 at)
        {
            if (!all.Nearest(at, FacePoke.Reach, out var hit)) return null;
            if (!drawnWith.TryGetValue(cloth.AttributeMask & custom, out var with)) return Over(at, hit) is { } height ? (height, false) : null;
            return with.Nearest(at, FacePoke.Reach, out var beside) && Over(at, beside) is { } over ? (over, false) : (Margin, true);
        }
    }

    /// <summary>The cloth under the skin now that the author had over it; nothing is moved round <paramref name="left"/>.</summary>
    private static SunkCloth Sunk(ModelParts authored, ModelParts now, List<(ModelPart Made, ModelPart Now)> cloth,
                                  MadeSkin made, IReadOnlyList<Vector3>? nipples, Dictionary<Vector3, float> left)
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
                        if (made.Under(was, before) is not var (had, instead) || had < FineFloor) continue;
                        points++;
                        faces[(p, t)] = (MathF.Max(faces.GetValueOrDefault((p, t)).Depth, -height), centre);
                        if (stay || height < -(instead ? FacePoke.Reach : FacePoke.SmallReach)) continue;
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
    }

    /// <summary>How far over a landing a point stands; null when it is not straight over or under it.</summary>
    private static float? Over(Vector3 p, BodySurface.Hit hit)
    {
        float height = Vector3.Dot(p - hit.Point, hit.Normal);
        return MathF.Abs(height) >= hit.Distance * StraightUnder ? height : null;
    }

    private static Vector3 Point(ModelParts m, int v) => new(m.Positions[v * 3], m.Positions[v * 3 + 1], m.Positions[v * 3 + 2]);
}
