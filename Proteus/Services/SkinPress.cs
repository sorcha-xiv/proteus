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
/// A fine pass follows (<see cref="FineFloor"/>): "Cultist - Confession" draws its stockings as a copy of the leg skin
/// 0.4 mm over it, and the new skin rose 0.05-0.5 mm through it in spots across the thigh, below the press's floor and
/// often through faces too small to read.
/// <para/>
/// The cloth stays where the refit put it. Skin moves behind the cloth, with a correction along
/// the original face for full skin variants to avoid turning a triangle over. A vertex sewn to
/// the cloth stays put. At an open skin edge only a direct crossing moves the edge.
/// </summary>
internal sealed partial class SkinPress(IReadOnlySet<string>? hidden, BodyRetarget.SkinVariants? variants, SkinPress.Models models)
{
    /// <summary>The models one press parses, each once: a round's result is read to measure it and again as the next
    /// round's start, and the press reads its start and its end once more; parsing was most of what it allocated. Held
    /// weakly by the array's reference, as <see cref="SecondSkinWriter"/> holds its parses, so a round left behind takes
    /// its parse with it. Sound because the press writes each model into a new array, never into one it has read.</summary>
    internal sealed class Models
    {
        private readonly System.Runtime.CompilerServices.ConditionalWeakTable<byte[], ModelParts> parsed = new();

        internal ModelParts? Read(byte[] model)
        {
            if (parsed.TryGetValue(model, out var parts)) return parts;
            var read = ModelPartReader.Read(model);
            if (read != null) parsed.AddOrUpdate(model, read);
            return read;
        }
    }

    /// <summary>A face whose skin comes through by less than this (0.5 mm) is left to the fine pass.</summary>
    internal const float Floor = BodyRetarget.ExcessFloor;

    /// <summary>The fine pass presses skin through by this (0.01 mm, a point's own rounding) up to <see cref="FacePoke.SmallReach"/>, through any
    /// face, small ones too: on a layer drawn flush with the skin any more shows in game, as on "Cultist - Confession"'s
    /// stockings onto RueXB+; left level with the cloth, 0.04 mm through, it still shows as a speck at the back of the
    /// thigh on "Cultist - Not Safe For Work"'s. It runs after the main press, apart: run with it, the shallow presses around RueXB+ Puffy's
    /// nipples left them 6.1 mm through that outfit's dress instead of 0.4 mm.</summary>
    internal const float FineFloor = 1e-5f;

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

    // Rigid details can take several rounds to clear while alternating between adjacent faces.
    // Bound the combined pass by the same budget as the main, fine and repeat main passes.
    private const int VariantRounds = 3 * Rounds;

    // A tight fan of fine triangles can take many small corrections shared across its edges.
    private const int FacingPasses = 128;

    // Exclude the other option from both measurements and welds.
    private ModelParts? Read(byte[] model)
        => models.Read(model) is { } parts ? BodyRetarget.Without(parts, hidden) : null;

    /// <summary>The model with its skin pressed under every face it comes through by <see cref="Floor"/> or more, again
    /// while some still does, up to <see cref="Rounds"/> times, keeping the round that leaves least showing; then the fine
    /// pass the same way, kept only when it leaves no more showing past <see cref="Floor"/>. Null when nothing comes
    /// through, or the press cannot be written or leaves no less showing. Left is how far skin still comes through as the
    /// main press reads it. Paired options include small faces and rigid details in every round.
    /// A round may show more for the next to press: cloth the refit sank wholly under the skin is not read (<see cref="FacePoke.Buried"/>) until
    /// the skin over it moves in. Near <paramref name="nipples"/>,
    /// the tips the refit located, skin is read deeper (<see cref="FacePoke.NippleDepth"/>): the refit's smoothing leaves
    /// RueXB+ Puffy's nipples as proud as they are, 15-19 mm through a top made for Rue+ ("[alee] Sloppy Fiend",
    /// "Midnight Empress"), past what the press read elsewhere.</summary>
    internal static Pressed? Press(byte[] model, Action<string>? log = null, IReadOnlyList<Vector3>? nipples = null,
                                   BodyRetarget.SkinVariants? pair = null)
    {
        var models = new Models();
        var done = PressWith(model, log, nipples, pair, models);
        // Skin still deeper through than any face is read elsewhere can be cloth the refit left inside the breast, not a
        // nipple under it: pressing toward it only digs into the breast. The breast is then pressed as the rest of the
        // body is too, and the deeper press kept only where a viewer sees less skin with it: how deep skin stands
        // through a face does not say, since a fold or another layer can hide it.
        if (nipples is { Count: > 0 } && done is { Left: > FacePoke.Reach })
        {
            var plain = PressWith(model, log, null, pair, models);
            int deepSeen = Seen(done.Model, nipples, pair, models), plainSeen = Seen(plain?.Model ?? model, nipples, pair, models);
            log?.Invoke($"skin press: {done.Left * 1000:0.0} mm still through by the nipples, {deepSeen} px seen, {plainSeen} px pressed without reading them deeper");
            if (plainSeen <= deepSeen) done = plain;
        }
        return done;
    }

    /// <summary>The skin a viewer sees through the cloth by the nipples (<see cref="ClothView.NearTips"/>), over both options
    /// of a pair.</summary>
    private static int Seen(byte[] model, IReadOnlyList<Vector3> nipples, BodyRetarget.SkinVariants? pair, Models models)
    {
        if (models.Read(model) is not { } parts) return int.MaxValue;
        return pair is null
            ? ClothView.NearTips(parts, nipples)
            : ClothView.NearTips(BodyRetarget.Without(parts, pair.Bare), nipples)
              + ClothView.NearTips(BodyRetarget.Without(parts, pair.Covered), nipples);
    }

    private static Pressed? PressWith(byte[] model, Action<string>? log, IReadOnlyList<Vector3>? nipples,
                                      BodyRetarget.SkinVariants? pair, Models models)
    {
        var done = new SkinPress(pair?.Bare, pair, models).PressVisible(model, log, nipples);
        if (pair != null)
        {
            // Shared cloth can cross the bare skin even with the bra or stockings off.
            var bare = new SkinPress(pair.Covered, pair, models).PressVisible(done?.Model ?? model, log, nipples);
            done = bare ?? done;
        }
        if (done is null) return null;
        if (models.Read(model) is not { } from || models.Read(done.Model) is not { } to
            || from.Positions.Length != to.Positions.Length)
            return done;
        if (pair != null)
        {
            float LeftWithout(IReadOnlySet<string> off)
                => Showing(BodyRetarget.Without(to, off), fine: true, nipples, pair);
            float left = MathF.Max(LeftWithout(pair.Bare), LeftWithout(pair.Covered));
            done = done with { Left = left };
        }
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

    private Pressed? PressVisible(byte[] model, Action<string>? log, IReadOnlyList<Vector3>? nipples)
    {
        // Both options keep their original skin. Check both directions together, since clearing a rigid
        // detail can expose a skin point through a small face on the other side of that detail.
        if (variants != null) return InRounds(model, fine: true, log, nipples);
        var main = InRounds(model, fine: false, log, nipples);
        var start = main?.Model ?? model;
        var before = Shown(Read(start), nipples);
        var fine = Fine(start, before, log, nipples, nipples);
        // Where the fine pass leaves skin deeper through than it reads (FacePoke.SmallReach), its middles by a nipple
        // (FineSkin) can have sent the rounds after it another way, each round answering the last. The vertices alone
        // are pressed too, and kept when they leave less.
        if (nipples is { Count: > 0 } && (fine is null || fine.Value.After.Deepest > FacePoke.SmallReach)
            && Fine(start, before, log, nipples, null) is { } plain
            && (fine is null || Less(plain.After, fine.Value.After)))
            fine = plain;
        return fine is { } kept ? kept.Pressed with { Left = kept.After.Deepest } : main;
    }

    /// <summary>The fine pass from the main press's <paramref name="start"/>, reading the middles by
    /// <paramref name="dimpled"/> (<see cref="FineSkin"/>), and what it leaves showing past <see cref="Floor"/>; null when
    /// it presses nothing or leaves more than <paramref name="before"/>.</summary>
    private (Pressed Pressed, (float Deepest, int Faces) After)? Fine(byte[] start, (float Deepest, int Faces) before,
                                                                      Action<string>? log, IReadOnlyList<Vector3>? nipples,
                                                                      IReadOnlyList<Vector3>? dimpled)
    {
        if (InRounds(start, fine: true, log, nipples, dimpled) is not { } fine) return null;

        // A shallow press can uncover deeply buried cloth. Try the main press again before rejecting it.
        var after = Shown(Read(fine.Model), nipples);
        if (!NoWorse(after, before) && InRounds(fine.Model, fine: false, log, nipples) is { } again)
            (fine, after) = (again, Shown(Read(again.Model), nipples));
        if (NoWorse(after, before)) return (fine, after);
        log?.Invoke($"skin press: fine pass left out, it left {after.Faces} faces showing, up to {after.Deepest * 1000:0.0} mm");
        return null;
    }

    /// <summary>Whether <paramref name="a"/> leaves skin less deep through than <paramref name="b"/>, or as deep through
    /// fewer faces.</summary>
    private static bool Less((float Deepest, int Faces) a, (float Deepest, int Faces) b)
        => a.Deepest < b.Deepest - 1e-5f || a.Deepest <= b.Deepest + 1e-5f && a.Faces < b.Faces;

    /// <summary>The main press (<paramref name="fine"/> false) or the fine pass in rounds, keeping the round that leaves
    /// least showing as that pass reads it; null when it presses nothing or leaves no less showing. The fine pass reads
    /// the middles of the skin by <paramref name="dimpled"/> (<see cref="FineSkin"/>).</summary>
    private Pressed? InRounds(byte[] model, bool fine, Action<string>? log, IReadOnlyList<Vector3>? nipples,
                              IReadOnlyList<Vector3>? dimpled = null)
    {
        Pressed? done = null;
        float first = 0f;
        var current = model;
        var start = variants is { Cutout: false } ? BodyRetarget.Without(variants.Source, hidden) : null;
        int limit = variants == null ? Rounds : VariantRounds;
        for (int round = 0; round < limit; round++)
        {
            var (next, before) = Once(current, fine, log, nipples, start, dimpled);
            // Compare like for like. On a full variant the first pass can defer checks between
            // skin vertices while clearing buried cloth, but every candidate is scored with them.
            if (round == 0)
                first = start != null && next != null && Read(model) is { } initial
                    ? Showing(initial, fine, nipples, variants, dimpled) : before;
            if (next is null) break;
            if (done is null || next.Left < done.Left) done = next;
            if (next.Left < (fine ? FineFloor : Floor)) break;
            current = next.Model;
        }
        return done is null || done.Left >= first ? null : done;
    }

    /// <summary>How far skin comes through past <see cref="Floor"/>, as the main press reads it: the deepest, and through
    /// how many faces.</summary>
    private static (float Deepest, int Faces) Shown(ModelParts? parts, IReadOnlyList<Vector3>? nipples)
    {
        if (parts is null) return (0f, 0);
        var deep = Deep(parts, nipples);
        return (deep.Select(p => p.Depth).DefaultIfEmpty(0f).Max(), deep.Count);
    }

    private static List<FacePoke.Poke> Deep(ModelParts parts, IReadOnlyList<Vector3>? nipples)
        => FacePoke.Find(parts, whole: true, nipples).Where(p => p.Depth >= Floor).ToList();

    /// <summary>Whether the fine pass leaves skin no deeper through, and through no more faces, past <see cref="Floor"/>:
    /// on "Midnight Empress" onto RueXB+ Puffy, whose cloth sits inside the breast, it doubled the faces at the same
    /// depth.</summary>
    private static bool NoWorse((float Deepest, int Faces) after, (float Deepest, int Faces) before)
        => after.Deepest <= before.Deepest + 1e-5f && after.Faces <= before.Faces;

    // Switched skin takes the main and fine passes together. FacePoke already limits the reach of small faces.
    private static float Showing(ModelParts parts, bool fine, IReadOnlyList<Vector3>? nipples, BodyRetarget.SkinVariants? variants,
                                 IReadOnlyList<Vector3>? dimpled = null)
    {
        float detail = variants == null ? 0f : VariantClearance.Measure(parts, variants);
        var skin = variants == null && fine ? FineSkin(parts, dimpled) : FacePoke.SkinOf(parts, interior: variants is { Cutout: false });
        return FacePoke.Find(FacePoke.ClothOf(parts), skin, whole: true, nipples, small: fine).Select(p => p.Depth)
                       .Where(d => !fine || variants != null || d <= FacePoke.SmallReach).Append(detail).Max();
    }

    /// <summary>One round of a pass, whatever it leaves showing as that pass reads it, and how far skin came through
    /// before it; null when nothing is pressed or written.</summary>
    private (Pressed? Pressed, float Before) Once(byte[] model, bool fine, Action<string>? log,
                                                  IReadOnlyList<Vector3>? nipples, ModelParts? start,
                                                  IReadOnlyList<Vector3>? dimpled)
    {
        if (Read(model) is not { } parts) return (null, 0f);
        int vc = parts.Positions.Length / 3;
        var press = new Vector3[vc];
        float before = variants != null ? VariantClearance.Measure(parts, variants, press) : 0f;
        // Clear a buried detail first. Pulling whole triangle edges after the points it crosses
        // while it is still buried can fold the skin around the detail.
        var skin = variants == null && fine
            ? FineSkin(parts, dimpled)
            : FacePoke.SkinOf(parts, interior: variants is { Cutout: false } && before < FineFloor);
        foreach (var through in FacePoke.Through(FacePoke.ClothOf(parts), skin, whole: true, nipples, small: fine))
        {
            IReadOnlyList<(int Skin, float Depth)> points = fine && variants == null
                ? [.. through.Points.Where(p => p.Depth <= FacePoke.SmallReach)] : through.Points;
            if (points.Count == 0) continue;
            float deepest = points.Max(p => p.Depth);
            before = MathF.Max(before, deepest);
            if (deepest < (fine ? FineFloor : Floor)) continue;
            foreach (var (i, depth) in points)
            {
                // Across a tight fold, following a detail's face can drive skin into its other side.
                var point = skin[i];
                var want = -(variants == null ? through.Out : point.Normal) * (depth + Margin);
                Push(point.Vertex);
                Push(point.B);
                Push(point.C);

                void Push(int v)
                {
                    if (v >= 0 && v < vc && want.LengthSquared() > press[v].LengthSquared()) press[v] = want;
                }
            }
        }
        if (press.All(p => p == Vector3.Zero)) return (null, before);

        var (groups, pinned, rim) = Welds(parts);
        int held = pinned.Count(v => press[v] != Vector3.Zero);
        if (held > 0) log?.Invoke($"skin press: {held} skin vertices through the cloth stay, joined to cloth");
        Settle(press, groups, pinned);
        if (start != null) rim.UnionWith(pinned);
        press = Eased(parts, press, groups, pinned, rim, start);

        if (Written(model, parts, press, log) is not var (written, after, moved, worst)) return (null, before);
        float left = Showing(after, fine, nipples, variants, dimpled);
        log?.Invoke(fine
            ? $"skin press ({(variants == null ? "fine" : "switched")}): {moved} skin vertices in by up to {worst * 1000:0.00} mm; skin through {before * 1000:0.00} -> {left * 1000:0.00} mm"
            : $"skin press: {moved} skin vertices in by up to {worst * 1000:0.0} mm; skin through {before * 1000:0.0} -> {left * 1000:0.0} mm");
        return (new Pressed(written, moved, worst, left), before);
    }

    /// <summary>A press eased into the skin around it (<see cref="SpreadPasses"/>); on a switched skin, from
    /// <paramref name="start"/>, kept from turning a triangle over.</summary>
    private static Vector3[] Eased(ModelParts parts, Vector3[] press, Dictionary<int, List<int>> groups, HashSet<int> pinned,
                                   HashSet<int> rim, ModelParts? start = null)
    {
        int vc = press.Length;
        var neighbours = SkinNeighbours(parts, vc);
        for (int pass = 0; pass < SpreadPasses; pass++)
        {
            var next = (Vector3[])press.Clone();
            for (int v = 0; v < vc; v++)
            {
                if (rim.Contains(v) || neighbours[v] is not { Count: > 0 } near) continue;
                var sum = Vector3.Zero;
                foreach (int k in near)
                {
                    sum += press[k];
                    if (start != null)
                        next[v] = VariantClearance.Follow(parts, v, k, next[v], press[k]);
                }
                var eased = sum / near.Count * 0.5f;
                if (eased.LengthSquared() > next[v].LengthSquared()) next[v] = eased;
            }
            press = next;
            if (start != null)
                for (int i = 0; i < FacingPasses; i++)
                {
                    if (!VariantClearance.KeepFacing(start, parts, press, rim)) break;
                    Settle(press, groups, pinned);
                }
            Settle(press, groups, pinned);
        }
        return press;
    }

    /// <summary>The model with its skin moved by a press, how many vertices moved and how far the deepest; null when none
    /// did or it cannot be written.</summary>
    private (byte[] Model, ModelParts Parts, int Moved, float Worst)? Written(byte[] model, ModelParts parts, Vector3[] press,
                                                                              Action<string>? log)
    {
        int vc = press.Length;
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
        if (moved == 0) return null;

        byte[] written;
        try
        {
            written = MeshVolumeService.Inflate(model, new RetargetEdit(parts.MeshSpans, delta, new Vec3[vc])).Model;
        }
        catch (ModelAttributeWriter.ModelEditException ex)
        {
            log?.Invoke($"skin press: left as it was — {ex.Message}");
            return null;
        }
        return Read(written) is { } after ? (written, after, moved, worst) : null;
    }

    /// <summary>The skin the fine pass reads: its vertices, and by a located nipple the middles of its edges and faces too.
    /// Coarse cloth laid onto a pressed nipple dimples there, and skin triangles bridging the dimple stand through it
    /// between corners that do not: "[Pocky] Laced in Leather" onto RueXB+ Puffy+Buff kept 0.2-0.3 mm of skin through
    /// so, which shows in game. Elsewhere the middles are left out: read over the legs too, they left more skin showing
    /// through "[HS] Cultist - Rising Star"'s trousers, not less. Where they leave skin deeper through than the pass reads,
    /// the vertices alone are pressed too (<see cref="PressVisible"/>): on "Cultist - Confession" (large Rue+) onto RueXB+
    /// Puffy, whose nipple the main press left 7 mm through, the middles had the fine pass press 500 vertices 2.5 mm in
    /// each round, and the main press run again after it left 2.6 mm through, the vertices alone 0.9 mm.</summary>
    private static List<FacePoke.SkinPoint> FineSkin(ModelParts parts, IReadOnlyList<Vector3>? nipples)
    {
        if (nipples is not { Count: > 0 }) return FacePoke.SkinOf(parts);
        return FacePoke.SkinOf(parts, interior: true)
                       .Where(p => p.B < 0 || nipples.Any(t => Vector3.Distance(t, p.At) <= SingleRefit.NippleReach))
                       .ToList();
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
