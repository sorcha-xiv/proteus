using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Vec3 = Proteus.Services.SecondSkinWriter.Vec3;

namespace Proteus.Services;

/// <summary>
/// The refit IPC's last pass (<see cref="SingleRefit"/>): a refitted garment's own skin pressed in under the cloth faces it
/// still comes through (<see cref="FacePoke"/>), as an author presses a thigh in under a stocking band. The new body's
/// skin goes in shaped as that body is, without the presses the author gave the old skin, so a band or a bra drawn tight
/// into the old skin cuts across the new one between its corners. "[HS] Cultist - Not Safe For Work" onto RueXB+: the
/// thigh stood 8-10 mm through the stocking band's middles on Gen A, and the nipples 4.8 mm through the bra on Puffy. It
/// reads each face up to its rims (<see cref="FacePoke.Through"/>): by the band's rims the thigh still stood 6.6 mm through.
/// <para/>
/// Only skin moves, and only inward, behind the face it came through: nothing that was clear comes through, and the cloth
/// stays where the refit put it. A skin vertex that shares its place with a cloth vertex (a hem sewn to the skin) stays,
/// and one on the skin's open rim (where another model's skin carries on, or a piece such as RueXB+ Puffy's areola lies on
/// the breast) moves only under the face it came through, never to ease a press beside it: a seam opens only under cloth.
/// Under the cloth the press is not seen.
/// </summary>
internal static class SkinPress
{
    /// <summary>A face whose skin comes through by less than this (0.5 mm) is left as it is: authors leave as much.</summary>
    internal const float Floor = BodyRetarget.ExcessFloor;

    /// <summary>How far behind the face a pressed point ends (0.5 mm).</summary>
    internal const float Margin = 5e-4f;

    /// <summary>Passes easing a press into the skin around it, one edge further each, so it is not a pit at a vertex.</summary>
    internal const int SpreadPasses = 2;

    /// <summary>Points closer than this (10 µm) are one point split by a seam, and move together.</summary>
    private const float Weld = 1e-5f;

    /// <summary>The pressed model, how many vertices moved, how far the deepest went, and how far skin still comes through
    /// any face (<see cref="FacePoke"/>) once pressed.</summary>
    internal sealed record Pressed(byte[] Model, int Moved, float Deepest, float Left);

    /// <summary>Presses at most (4): skin pressed in behind one face can still stand through the next, or past
    /// <see cref="FacePoke.Reach"/> it was not read, as on a stocking band 10 mm into the thigh; a Puffy nipple 19 mm
    /// through "[alee] Sloppy Fiend" takes four.</summary>
    internal const int Rounds = 4;

    /// <summary>The model with its skin pressed under every face it comes through by <see cref="Floor"/> or more, again
    /// while some still does, up to <see cref="Rounds"/> times, keeping the round that leaves least showing; null when
    /// nothing comes through that far, or the press cannot be written or leaves no less showing. A round may show more
    /// for the next to press: cloth the refit sank wholly under the skin is not read (<see cref="FacePoke.Buried"/>) until
    /// the skin over it moves in. Near <paramref name="nipples"/>,
    /// the tips the refit located, skin is read deeper (<see cref="FacePoke.NippleDepth"/>): the refit's smoothing leaves
    /// RueXB+ Puffy's nipples as proud as they are, 15-19 mm through a top made for Rue+ ("[alee] Sloppy Fiend",
    /// "Midnight Empress"), past what the press read elsewhere.</summary>
    internal static Pressed? Press(byte[] model, Action<string>? log = null, IReadOnlyList<Vector3>? nipples = null)
    {
        Pressed? done = null;
        float first = 0f;
        var current = model;
        for (int round = 0; round < Rounds; round++)
        {
            var (next, before) = Once(current, log, nipples);
            if (round == 0) first = before;
            if (next is null) break;
            if (done is null || next.Left < done.Left) done = next;
            if (next.Left < Floor) break;
            current = next.Model;
        }
        if (done is null || done.Left >= first) return null;
        if (ModelPartReader.Read(model) is not { } from || ModelPartReader.Read(done.Model) is not { } to
            || from.Positions.Length != to.Positions.Length)
            return done;
        int moved = 0;
        float deepest = 0f;
        for (int v = 0; v + 2 < from.Positions.Length; v += 3)
        {
            float d = new Vector3(to.Positions[v] - from.Positions[v], to.Positions[v + 1] - from.Positions[v + 1],
                                  to.Positions[v + 2] - from.Positions[v + 2]).Length();
            if (d <= 0f) continue;
            moved++;
            deepest = MathF.Max(deepest, d);
        }
        return done with { Moved = moved, Deepest = deepest };
    }

    /// <summary>One round of <see cref="Press"/>, whatever it leaves showing, and how far skin came through before it;
    /// null when nothing is pressed or written.</summary>
    private static (Pressed? Pressed, float Before) Once(byte[] model, Action<string>? log, IReadOnlyList<Vector3>? nipples)
    {
        if (ModelPartReader.Read(model) is not { } parts) return (null, 0f);
        int vc = parts.Positions.Length / 3;
        var skin = FacePoke.SkinOf(parts);
        float before = 0f;
        var press = new Vector3[vc];
        foreach (var through in FacePoke.Through(FacePoke.ClothOf(parts), skin, whole: true, nipples))
        {
            float deepest = through.Points.Max(p => p.Depth);
            before = MathF.Max(before, deepest);
            if (deepest < Floor) continue;
            foreach (var (i, depth) in through.Points)
            {
                var want = -through.Out * (depth + Margin);
                int v = skin[i].Vertex;
                if (v >= 0 && v < vc && want.LengthSquared() > press[v].LengthSquared()) press[v] = want;
            }
        }
        if (press.All(p => p == Vector3.Zero)) return (null, before);

        var (groups, pinned, rim) = Welds(parts);
        int held = pinned.Count(v => press[v] != Vector3.Zero);
        if (held > 0) log?.Invoke($"skin press: {held} skin vertices through the cloth stay, joined to cloth");
        Settle(press, groups, pinned);
        var neighbours = SkinNeighbours(parts, vc);
        for (int pass = 0; pass < SpreadPasses; pass++)
        {
            var next = (Vector3[])press.Clone();
            for (int v = 0; v < vc; v++)
            {
                if (rim.Contains(v) || neighbours[v] is not { Count: > 0 } near) continue;
                var sum = Vector3.Zero;
                foreach (int k in near) sum += press[k];
                var eased = sum / near.Count * 0.5f;
                if (eased.LengthSquared() > next[v].LengthSquared()) next[v] = eased;
            }
            press = next;
            Settle(press, groups, pinned);
        }

        var delta = new Vec3[vc];
        int moved = 0;
        float worst = 0f;
        for (int v = 0; v < vc; v++)
        {
            if (press[v] == Vector3.Zero) continue;
            delta[v] = new Vec3(press[v].X, press[v].Y, press[v].Z);
            worst = MathF.Max(worst, press[v].Length());
            moved++;
        }
        if (moved == 0) return (null, before);

        byte[] written;
        try
        {
            written = MeshVolumeService.Inflate(model, new RetargetEdit(parts.MeshSpans, delta, new Vec3[vc])).Model;
        }
        catch (ModelAttributeWriter.ModelEditException ex)
        {
            log?.Invoke($"skin press: left as it was — {ex.Message}");
            return (null, before);
        }
        if (ModelPartReader.Read(written) is not { } after) return (null, before);
        float left = FacePoke.Find(after, whole: true, nipples).Select(p => p.Depth).DefaultIfEmpty(0f).Max();
        log?.Invoke($"skin press: {moved} skin vertices in by up to {worst * 1000:0.0} mm; skin through {before * 1000:0.0} -> "
                  + $"{left * 1000:0.0} mm");
        return (new Pressed(written, moved, worst, left), before);
    }

    /// <summary>Each skin vertex's group of skin vertices at its place, the skin vertices at a cloth vertex's place, and
    /// those on an edge only one skin triangle has.</summary>
    private static (Dictionary<int, List<int>> Groups, HashSet<int> Pinned, HashSet<int> Rim) Welds(ModelParts parts)
    {
        var skinAt = new Dictionary<(long, long, long), List<int>>();
        var clothAt = new HashSet<(long, long, long)>();
        foreach (var part in parts.Parts.Where(p => p.Island < 0))
        {
            bool isSkin = SecondSkinWriter.IsBodySkinMaterial(part.Material);
            foreach (int v in part.Triangles.Distinct())
            {
                var key = Key(parts, v);
                if (!isSkin) clothAt.Add(key);
                else if (!skinAt.TryGetValue(key, out var group)) skinAt[key] = [v];
                else if (!group.Contains(v)) group.Add(v);
            }
        }
        var edges = new Dictionary<((long, long, long), (long, long, long)), int>();
        foreach (var part in parts.Parts.Where(p => p.Island < 0 && SecondSkinWriter.IsBodySkinMaterial(p.Material)))
            for (int t = 0; t + 2 < part.Triangles.Length; t += 3)
                for (int k = 0; k < 3; k++)
                {
                    var a = Key(parts, part.Triangles[t + k]);
                    var b = Key(parts, part.Triangles[t + (k + 1) % 3]);
                    var edge = a.CompareTo(b) < 0 ? (a, b) : (b, a);
                    edges[edge] = edges.GetValueOrDefault(edge) + 1;
                }
        var rimAt = new HashSet<(long, long, long)>();
        foreach (var ((a, b), count) in edges)
            if (count == 1) rimAt.UnionWith([a, b]);

        var groups = new Dictionary<int, List<int>>();
        var pinned = new HashSet<int>();
        var rim = new HashSet<int>();
        foreach (var (key, group) in skinAt)
        {
            foreach (int v in group) groups[v] = group;
            if (clothAt.Contains(key)) pinned.UnionWith(group);
            if (rimAt.Contains(key)) rim.UnionWith(group);
        }
        return (groups, pinned, rim);
    }

    /// <summary>Every vertex of a place takes the deepest press of its place; a pinned place takes none.</summary>
    private static void Settle(Vector3[] press, Dictionary<int, List<int>> groups, HashSet<int> pinned)
    {
        foreach (var group in groups.Values.Distinct())
        {
            var deepest = Vector3.Zero;
            if (!group.Any(pinned.Contains))
                foreach (int v in group)
                    if (press[v].LengthSquared() > deepest.LengthSquared()) deepest = press[v];
            foreach (int v in group) press[v] = deepest;
        }
    }

    /// <summary>Per vertex, the skin vertices it shares a skin triangle edge with.</summary>
    private static List<int>?[] SkinNeighbours(ModelParts parts, int vc)
    {
        var near = new List<int>?[vc];
        foreach (var part in parts.Parts.Where(p => p.Island < 0 && SecondSkinWriter.IsBodySkinMaterial(p.Material)))
            for (int t = 0; t + 2 < part.Triangles.Length; t += 3)
                for (int k = 0; k < 3; k++)
                {
                    int a = part.Triangles[t + k], b = part.Triangles[t + (k + 1) % 3];
                    if (a < 0 || b < 0 || a >= vc || b >= vc) continue;
                    if (!(near[a] ??= []).Contains(b)) near[a]!.Add(b);
                    if (!(near[b] ??= []).Contains(a)) near[b]!.Add(a);
                }
        return near;
    }

    private static (long, long, long) Key(ModelParts parts, int v)
        => ((long)MathF.Round(parts.Positions[v * 3] / Weld), (long)MathF.Round(parts.Positions[v * 3 + 1] / Weld),
            (long)MathF.Round(parts.Positions[v * 3 + 2] / Weld));
}
