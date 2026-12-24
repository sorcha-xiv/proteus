using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using Vec3 = Proteus.Services.SecondSkinWriter.Vec3;

namespace Proteus.Services;

/// <summary>
/// Piercings refitted by themselves (refit IPC 1.40): an accessory that comes with no outfit, as a pack drawing nipple
/// piercings and hip dermals from its right ring. Metal does not bend, so each piercing is carried whole: turned and moved
/// to where the skin it goes through lies on the new body, a bar or ring sized evenly to that skin (<see cref="Carry"/>), set
/// as deep as its author set it (<see cref="Seated"/>), and rigged to that skin with one set of weights, which keeps it rigid
/// while the body moves.
/// <para/>
/// There is no outfit to read the body's size off, so it is the size whose skin the pieces lie closest to. A piece is what
/// is drawn together within <see cref="PiercingGap"/>. Pieces drawn by the same attributes are one author's object: when one
/// of them is larger than <see cref="PiercingLargest"/> (a chain from one side to the other, a necklace) or touches no skin,
/// all of them stay as made. A ring on a finger, an earring, a bracelet or a necklace has no other piece and is refused, so
/// real jewellery keeps its shape.
/// </summary>
internal static partial class SingleRefit
{
    /// <summary>How near two points are drawn as one piece (1.5 mm): a bar and the balls screwed onto it.</summary>
    internal const float PiercingGap = 0.0015f;

    /// <summary>The largest a piece may be to move whole (110 mm; a bar with a cross hanging from RueXB+'s innie nipple is 99):
    /// past it the body's shape changes under its length, and one turn cannot follow it.</summary>
    internal const float PiercingLargest = 0.11f;

    /// <summary>How far off the skin a point still tells sizes apart (20 mm); further, every size reads alike.</summary>
    private const float PiercingReadReach = 0.02f;

    /// <summary>How near the piece's place in the skin the skin that carries it is taken (6 mm at first, and up to
    /// <see cref="PiercingSkinWidest"/> until <see cref="PiercingSkinPoints"/> of its points are).</summary>
    private const float PiercingSkinReach = 0.006f;

    private const float PiercingSkinWidest = 0.024f;

    private const int PiercingSkinPoints = 12;

    /// <summary>How far apart the two ends of one bar may be (40 mm; 32 on RueXB+'s innie nipple), and how deep each goes into the skin at least (3 mm):
    /// a dermal's foot goes 1 mm.</summary>
    private const float PiercingBar = 0.04f;

    private const float PiercingBarDepth = 0.003f;

    /// <summary>How much further off the skin than the closest size a size may lie on average (2 mm) and still be the one its
    /// folder names: nipple shapes of one body differ by less, its sizes by more.</summary>
    private const float PiercingNamedWithin = 0.002f;

    /// <summary>How far apart the places a piece goes through the skin stand (3 mm, a root mean square from their middle) for
    /// it to be a bar or ring sized to what it goes through, not a dermal on its post.</summary>
    private const float PiercingThrough = 0.003f;

    /// <summary>The smallest such a piece is made for narrower skin, before it is seated, and one over it the largest. Rue+
    /// draws its own nipple barbell half the size of those made for RueXB+, over twice as much nipple.</summary>
    private const float PiercingSmallest = 0.5f;

    /// <summary>A piece is seated by steps of half a millimetre, up to 6 mm in or out, read at 200 points either side of the skin.</summary>
    private const float PiercingSeatStep = 0.0005f;

    private const int PiercingSeatSteps = 12;

    private const int PiercingSeatPoints = 200;

    /// <summary>One piece: its cloth points and the attributes that draw it.</summary>
    private sealed record Piercing(uint Attributes, List<int> Points);

    private sealed record PiercedPart(string Slot, BodyOption From, BodyOption To);

    private static Outcome RunPiercings(Request request, BodySizeCatalog src, BodySizeCatalog dst, ModelParts garment,
                                        byte[] garmentBytes, bool male, ushort? race, UVRemapService? uvRemap,
                                        Action<string>? log, CancellationToken cancel)
    {
        var pieces = PiecesOf(garment);
        var kept = pieces.Where(p => Largest(garment, p.Points) > PiercingLargest).Select(p => p.Attributes).ToHashSet();
        pieces.RemoveAll(p => kept.Contains(p.Attributes));
        if (pieces.Count == 0) return new Outcome(null, "It is no piercing, so it keeps its shape.");

        var parts = new List<(PiercedPart Part, float[] Off, bool[] Touches)>();
        foreach (var (slot, targetRel) in new[] { ("_top", (string?)request.TargetSize), ("_dwn", request.TargetLegs) })
        {
            if (targetRel == null) continue;
            if (Find(dst, slot, targetRel, request.TargetSelected) is not { } to)
                return new Outcome(null, $"The target body has no {slot} size \"{targetRel}\".");
            if (PiercedSize(request.Garment, garment, pieces, src, slot, request.Race, cancel) is { } read)
                parts.Add((new PiercedPart(slot, read.Size, to), read.Off, read.Touches));
        }

        // Each piece goes with the part whose skin it lies closest to; a group with a piece on no skin stays whole.
        var on = pieces.Select((_, i) => parts.Where(p => p.Touches[i]).OrderBy(p => p.Off[i]).Select(p => p.Part).FirstOrDefault())
                       .ToList();
        for (int i = 0; i < pieces.Count; i++)
            if (on[i] == null) kept.Add(pieces[i].Attributes);
        var moving = pieces.Select((p, i) => (Piece: p, Part: on[i])).Where(m => !kept.Contains(m.Piece.Attributes)).ToList();
        if (moving.Count == 0) return new Outcome(null, "It goes through no skin of the source body, so it keeps its shape.");

        int vc = garment.Positions.Length / 3;
        var delta = new Vec3[vc];
        var normal = new Vec3[vc];
        var weights = new (string Bone, float W)[]?[vc];
        var bones = new HashSet<string>(StringComparer.Ordinal);
        var pairs = new List<BodyRetarget.SlotPair>();
        var said = new List<string>();
        foreach (var group in moving.GroupBy(m => m.Part!))
        {
            var (slot, from, to) = group.Key;
            if (string.Equals(Path.GetFullPath(src.PathOf(from)), Path.GetFullPath(dst.PathOf(to)), StringComparison.OrdinalIgnoreCase))
                continue;
            if (BodyRetarget.BuildPair(slot, src.PathOf(from), dst.PathOf(to), slot, male,
                                       RefitCore.MaskOf(src.ModRoot, src, slot, request.SourceSelected, race),
                                       RefitCore.MaskOf(dst.ModRoot, dst, slot, request.TargetSelected, race)?.Onto(to),
                                       uvRemap, out var pair) is { } refusal)
                return new Outcome(null, refusal);
            cancel.ThrowIfCancellationRequested();
            if (ModelSkinReader.Read(pair.TargetModel!, null, null) is not { } rig || rig.VertexCount * 3 != pair.Target.Positions.Length)
                return new Outcome(null, $"{to.FullLabel} could not be read.");
            var before = new BodySurface(pair.Correspondence.Source, BodySurface.CellFor(0.01f));
            var after = pair.TargetSurface();
            foreach (var piece in Barred(garment, [.. group.Select(m => m.Piece)], before))
            {
                if (Carry(garment, piece, pair.Correspondence, before, after, rig, log) is not { } carried)
                    return new Outcome(null, $"The skin it goes through has no counterpart on {to.FullLabel}.");
                foreach (int v in piece.Points)
                {
                    var move = carried.At(At(garment, v)) - At(garment, v);
                    var turned = carried.Turned(new Vector3(garment.Normals[v * 3], garment.Normals[v * 3 + 1], garment.Normals[v * 3 + 2]));
                    delta[v] = new Vec3(move.X, move.Y, move.Z);
                    normal[v] = new Vec3(turned.X, turned.Y, turned.Z);
                    weights[v] = carried.Weights;
                }
            }
            bones.UnionWith(SecondSkinWriter.Parse(pair.SourceModel!).BoneNames);
            bones.UnionWith(SecondSkinWriter.Parse(pair.TargetModel!).BoneNames);
            pairs.Add(pair);
            said.Add($"on its {PartName(slot)} from {from.FullLabel} onto {to.FullLabel}");
        }
        if (pairs.Count == 0) return new Outcome(null, $"It already fits {string.Join(" and ", moving.Select(m => m.Part!.To.FullLabel).Distinct())}.");

        var perMesh = garment.MeshSpans.ToDictionary(s => s.Mesh, s => weights[s.BaseVertex..(s.BaseVertex + s.Count)])
                             .Where(m => m.Value.Any(w => w != null)).ToDictionary(m => m.Key, m => m.Value);
        byte[] model;
        try
        {
            model = MeshVolumeService.Inflate(garmentBytes, new RetargetEdit(garment.MeshSpans, delta, normal)).Model;
        }
        catch (ModelAttributeWriter.ModelEditException ex)
        {
            return new Outcome(null, $"It could not be moved: {ex.Message}");
        }
        var plan = new BodyRetarget.WeightPlan(perMesh, weights.Count(w => w != null), 0, bones, pairs.Select(p => p.TargetModel!).ToList());
        // Not as a move across bodies, which drops a garment's piercings for the new body's.
        if (BodyRetarget.Rebuild(model, pairs, swapSkin: false, plan, out _) is not { } rigged)
            return new Outcome(null, "It could not be rigged to the new body.");
        return new Outcome(rigged, $"Refitted as piercings, each moved whole: {string.Join("; ", said)}.");
    }

    /// <summary>The model's cloth as pieces: points no further apart than about <see cref="PiercingGap"/>, or joined by a
    /// triangle, drawn by the same attributes.</summary>
    private static List<Piercing> PiecesOf(ModelParts garment)
    {
        var pieces = new List<Piercing>();
        foreach (var drawn in garment.Parts.Where(p => p.Island < 0 && !SecondSkinWriter.IsBodySkinMaterial(p.Material))
                                           .GroupBy(p => p.AttributeMask))
        {
            var parent = new Dictionary<int, int>();
            int Root(int v)
            {
                while (parent[v] != v) v = parent[v] = parent[parent[v]];
                return v;
            }
            foreach (var part in drawn)
                for (int t = 0; t + 2 < part.Triangles.Length; t += 3)
                {
                    for (int k = 0; k < 3; k++) parent.TryAdd(part.Triangles[t + k], part.Triangles[t + k]);
                    parent[Root(part.Triangles[t + 1])] = Root(part.Triangles[t]);
                    parent[Root(part.Triangles[t + 2])] = Root(part.Triangles[t]);
                }
            // Points in one cell or in cells side by side are near enough.
            var cells = new Dictionary<(int X, int Y, int Z), int>();
            foreach (int v in parent.Keys.Order().ToList())
            {
                var p = At(garment, v) / PiercingGap;
                var (x, y, z) = ((int)MathF.Floor(p.X), (int)MathF.Floor(p.Y), (int)MathF.Floor(p.Z));
                cells.TryAdd((x, y, z), v);
                for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                for (int dz = -1; dz <= 1; dz++)
                    if (cells.TryGetValue((x + dx, y + dy, z + dz), out int near)) parent[Root(v)] = Root(near);
            }
            foreach (var piece in parent.Keys.Order().ToList().GroupBy(Root)) pieces.Add(new Piercing(drawn.Key, [.. piece]));
        }
        return pieces;
    }

    /// <summary>
    /// The pieces with the two ends of each bar put together. Some authors leave out the part of a bar nobody sees, so a
    /// barbell is two balls either side of a nipple; carried apart, each turned with its own flank, by over 50 degrees onto
    /// Rue+ Large.
    /// </summary>
    private static List<Piercing> Barred(ModelParts garment, List<Piercing> pieces, BodySurface skin)
    {
        var deep = pieces.ToDictionary(p => p, p => p.Points.Any(v => Height(skin, At(garment, v)) < -PiercingBarDepth));
        for (int i = 0; i < pieces.Count; i++)
            for (int j = i + 1; j < pieces.Count; j++)
            {
                if (pieces[i].Attributes != pieces[j].Attributes || !deep[pieces[i]] || !deep[pieces[j]]) continue;
                List<int> both = [.. pieces[i].Points, .. pieces[j].Points];
                if (Largest(garment, both) > PiercingLargest
                    || !pieces[i].Points.Any(a => pieces[j].Points.Any(b => Vector3.Distance(At(garment, a), At(garment, b)) < PiercingBar))) continue;
                pieces[i] = pieces[i] with { Points = both };
                deep[pieces[i]] = true;
                pieces.RemoveAt(j);
                j = i;
            }
        return pieces;
    }

    /// <summary>How high over the skin a point is, negative inside it; NaN with no skin in reach.</summary>
    private static float Height(BodySurface skin, Vector3 p)
        => skin.Nearest(p, 0.1f, out var hit) ? Vector3.Dot(p - hit.Point, hit.Normal) : float.NaN;

    /// <summary>Where the piece goes through the skin: the middle of each of its edges with one end inside, moved onto the
    /// skin. None for a piece laid on it.</summary>
    private static List<BodySurface.Hit> Crossings(ModelParts garment, Piercing piece, BodySurface skin)
    {
        var points = piece.Points.ToHashSet();
        var height = piece.Points.ToDictionary(v => v, v => Height(skin, At(garment, v)));
        var crossings = new List<BodySurface.Hit>();
        var seen = new HashSet<(int, int)>();
        foreach (var part in garment.Parts.Where(p => p.Island < 0))
            for (int t = 0; t + 2 < part.Triangles.Length; t += 3)
                for (int k = 0; k < 3; k++)
                {
                    int a = part.Triangles[t + k], b = part.Triangles[t + (k + 1) % 3];
                    if (!points.Contains(a) || !points.Contains(b) || !(height[a] < 0f ^ height[b] < 0f)
                        || !seen.Add((Math.Min(a, b), Math.Max(a, b)))) continue;
                    var at = Vector3.Lerp(At(garment, a), At(garment, b), height[a] / (height[a] - height[b]));
                    if (skin.Nearest(at, OnSkinReach, out var hit)) crossings.Add(hit);
                }
        return crossings;
    }

    private static float Largest(ModelParts model, List<int> points)
    {
        var lo = new Vector3(float.MaxValue);
        var hi = new Vector3(float.MinValue);
        foreach (int v in points)
        {
            lo = Vector3.Min(lo, At(model, v));
            hi = Vector3.Max(hi, At(model, v));
        }
        return Vector3.Distance(lo, hi);
    }

    /// <summary>The source body's size for a part whose skin the pieces lie closest to, with each piece's mean distance off
    /// it and whether it touches it (<see cref="OnSkinReach"/>), the forearm and hand left out. Of sizes that read nearly
    /// alike (<see cref="PiercingNamedWithin"/>), the one the model's folders name is taken: a ring cut for one nipple shape
    /// ("exqb nipples") can hug another more closely. Null when no piece touches any size.</summary>
    private static (BodyOption Size, float[] Off, bool[] Touches)? PiercedSize(string file, ModelParts garment, List<Piercing> pieces,
                                                                                BodySizeCatalog src, string slot, string race, CancellationToken cancel)
    {
        var sizes = new List<(BodyOption Size, float[] Off, bool[] Touches)>();
        var read = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var option in src.For(slot, race))
        {
            string path = src.PathOf(option);
            if (!read.Add(Path.GetFullPath(path)) || !File.Exists(path)) continue;
            cancel.ThrowIfCancellationRequested();
            byte[] bytes = File.ReadAllBytes(path);
            if (ModelPartReader.Read(bytes) is not { } body) continue;
            var forearm = ForearmOrHand(body, ModelSkinReader.Read(bytes, null, path));
            var skin = new BodySurface(body, BodySurface.CellFor(0.01f));
            var off = new float[pieces.Count];
            var touches = new bool[pieces.Count];
            for (int i = 0; i < pieces.Count; i++)
            {
                foreach (int v in pieces[i].Points)
                {
                    bool near = skin.Nearest(At(garment, v), PiercingReadReach, out var hit) && forearm is { } arm && !arm[hit.A];
                    off[i] += near ? hit.Distance : PiercingReadReach;
                    touches[i] |= near && hit.Distance <= OnSkinReach;
                }
                off[i] /= pieces[i].Points.Count;
            }
            if (touches.Contains(true)) sizes.Add((option, off, touches));
        }
        if (sizes.Count == 0) return null;
        var words = Words(Path.GetDirectoryName(file) ?? string.Empty);
        // Read by the pieces of this part alone: another part's are as far off every size of it.
        var here = Enumerable.Range(0, pieces.Count).Where(i => sizes.Any(s => s.Touches[i])).ToList();
        float least = sizes.Min(Mean);
        return sizes.Where(s => Mean(s) <= least + PiercingNamedWithin)
                    .OrderByDescending(s => Words(s.Size.Name).Any(words.Contains)).ThenBy(Mean).First();

        float Mean((BodyOption Size, float[] Off, bool[] Touches) size) => here.Average(i => size.Off[i]);

        static HashSet<string> Words(string name)
            => name.Split([' ', '\\', '/', '+', '-', '_', '(', ')', '[', ']', ','], StringSplitOptions.RemoveEmptyEntries)
                   .Where(w => w.Length > 2).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Where a piece goes, turned about <paramref name="From"/> and put at <paramref name="To"/>, and what it follows there.</summary>
    private sealed record Carried(float[] R, float Scale, Vector3 From, Vector3 To, (string Bone, float W)[] Weights)
    {
        internal Vector3 Turned(Vector3 d) => new(R[0] * d.X + R[1] * d.Y + R[2] * d.Z, R[3] * d.X + R[4] * d.Y + R[5] * d.Z,
                                                  R[6] * d.X + R[7] * d.Y + R[8] * d.Z);

        internal Vector3 At(Vector3 p) => To + Scale * Turned(p - From);
    }

    /// <summary>
    /// The turn that best carries the skin round a piece onto the new body, the move and size of the places it goes through
    /// the skin (<see cref="Crossings"/>), and the weights of that skin there. Left its own size, a barbell made for RueXB+'s
    /// puffy nipple stood clear of Rue+ Large's, its open middle showing. Null when the skin lands nowhere on the new body.
    /// </summary>
    private static Carried? Carry(ModelParts garment, Piercing piece, IBodyCorrespondence bodies, BodySurface before, BodySurface after,
                                  XivLiveMesh.SkinnedMesh rig, Action<string>? log)
    {
        var place = new List<Vector3>();
        foreach (int v in piece.Points)
            if (before.Nearest(At(garment, v), OnSkinReach, out var hit)) place.Add(hit.Point);
        if (place.Count == 0) return null;

        var near = before.SkinVertices.Where(v => bodies.Field[v] != null)
                         .Select(v => (V: v, Far: place.Min(p => Vector3.Distance(p, before.PositionOf(v)))))
                         .Where(s => s.Far <= PiercingSkinWidest).OrderBy(s => s.Far).ToList();
        var skin = near.TakeWhile((s, i) => s.Far <= PiercingSkinReach || i < PiercingSkinPoints).Select(s => s.V).ToList();
        if (skin.Count < 3) return null;

        var from = skin.Select(before.PositionOf).ToList();
        var to = skin.Select(v => before.PositionOf(v) + bodies.Field[v]!.Value).ToList();
        Vector3 cFrom = Mean(from), cTo = Mean(to);
        var turn = BodyRetarget.TurnOf([.. from.Select(ToVec3)], [.. to.Select(ToVec3)], cFrom, cTo, out _);
        var crossed = Crossings(garment, piece, before)
            .Where(h => bodies.Field[h.A] != null && bodies.Field[h.B] != null && bodies.Field[h.C] != null).ToList();
        float scale = 1f;
        if (crossed.Count >= 3)
        {
            var was = crossed.Select(h => h.Point).ToList();
            var now = crossed.Select(h => h.Point + bodies.Field[h.A]!.Value * h.U + bodies.Field[h.B]!.Value * h.V + bodies.Field[h.C]!.Value * h.W).ToList();
            (cFrom, cTo) = (Mean(was), Mean(now));
            if (Spread(was, cFrom) is var wide && wide >= PiercingThrough)
                scale = Math.Clamp(Spread(now, cTo) / wide, PiercingSmallest, 1f / PiercingSmallest);
        }

        var sum = new Dictionary<string, float>(StringComparer.Ordinal);
        foreach (var p in to)
        {
            if (!after.Nearest(p, LayReach, out var hit)) continue;
            foreach (var (corner, share) in new[] { (hit.A, hit.U), (hit.B, hit.V), (hit.C, hit.W) })
                foreach (var (bone, w) in BodyRetarget.Influences(rig, corner))
                    sum[bone] = sum.GetValueOrDefault(bone) + share * w;
        }
        var most = sum.OrderByDescending(b => b.Value).ThenBy(b => b.Key, StringComparer.Ordinal).Take(BodyRetarget.MaxInfluences).ToList();
        float all = most.Sum(b => b.Value);
        if (all <= 0f) return null;
        var carried = Seated(garment, piece, before, after, new Carried(turn, scale, cFrom, cTo, [.. most.Select(b => (b.Key, b.Value / all))]));

        log?.Invoke($"refit piercing: {piece.Points.Count} points, {Largest(garment, piece.Points) * 1000:0} mm, carried by {skin.Count} skin points and {crossed.Count} crossings " +
                    $"moved {Vector3.Distance(cFrom, cTo) * 1000:0.0} mm, scaled {carried.Scale:0.00}, seated {Vector3.Distance(carried.To, cTo) * 1000:0.0} mm, turned {MathF.Acos(Math.Clamp((turn[0] + turn[4] + turn[8] - 1f) / 2f, -1f, 1f)) * 180f / MathF.PI:0.0} deg, " +
                    $"left {MathF.Sqrt(from.Zip(to, (a, b) => Vector3.DistanceSquared(carried.At(a), b)).Average()) * 1000:0.0} mm; " +
                    $"off the skin {Heights(before, p => p)} before, {Heights(after, carried.At)} after");
        return carried;

        string Heights(BodySurface surface, Func<Vector3, Vector3> at)
        {
            var off = piece.Points.Select(v => Height(surface, at(At(garment, v))) * 1000).Order().ToList();
            return $"{off[0]:0.0} to {off[^1]:0.0} mm, {off.Count(d => d < 0) * 100 / off.Count}% inside";
        }
    }

    /// <summary>
    /// The piece moved in or out of the new skin, and made up to a third smaller, until what its author had inside the skin is
    /// inside and what showed shows. A bar drawn without the part nobody sees would otherwise show its open middle beside a
    /// nipple narrower than the one it was made for.
    /// </summary>
    private static Carried Seated(ModelParts garment, Piercing piece, BodySurface before, BodySurface after, Carried carried)
    {
        var inside = new List<Vector3>();
        var outside = new List<Vector3>();
        foreach (int v in piece.Points) (Height(before, At(garment, v)) < 0f ? inside : outside).Add(At(garment, v));
        if (inside.Count == 0 || outside.Count == 0 || !after.Nearest(carried.To, LayReach, out var under)) return carried;
        inside = Some(inside);
        outside = Some(outside);
        // The way out of the skin round the piece, not of the one face under its middle.
        var way = piece.Points.Select(v => after.Nearest(carried.At(At(garment, v)), LayReach, out var hit) ? hit.Normal : Vector3.Zero)
                              .Aggregate(under.Normal, (a, b) => a + b);
        way = way.LengthSquared() > 1e-6f ? Vector3.Normalize(way) : under.Normal;

        var best = carried;
        float least = float.MaxValue;
        foreach (float smaller in carried.Scale != 1f ? new[] { 1f, 0.9f, 0.8f, 0.7f } : [1f])
            for (int step = -PiercingSeatSteps; step <= PiercingSeatSteps; step++)
            {
                float shift = step * PiercingSeatStep;
                var tried = carried with { Scale = carried.Scale * smaller, To = carried.To + way * shift };
                float wrong = (float)inside.Count(p => Height(after, tried.At(p)) >= 0f) / inside.Count
                            + (float)outside.Count(p => Height(after, tried.At(p)) < 0f) / outside.Count
                            + MathF.Abs(shift) * 10f + (1f - smaller) * 0.5f;
                if (wrong < least) (least, best) = (wrong, tried);
            }
        return best;

        static List<Vector3> Some(List<Vector3> points)
            => points.Count <= PiercingSeatPoints ? points : [.. Enumerable.Range(0, PiercingSeatPoints).Select(i => points[i * points.Count / PiercingSeatPoints])];
    }

    /// <summary>How far the points stand from their middle, as a root mean square.</summary>
    private static float Spread(List<Vector3> points, Vector3 middle)
        => MathF.Sqrt(points.Average(p => Vector3.DistanceSquared(p, middle)));

    private static Vector3 Mean(List<Vector3> points) => points.Aggregate(Vector3.Zero, (a, b) => a + b) / points.Count;

    private static Vec3 ToVec3(Vector3 v) => new(v.X, v.Y, v.Z);
}
