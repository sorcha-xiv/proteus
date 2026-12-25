using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using Vec3 = Proteus.Services.SecondSkinWriter.Vec3;

namespace Proteus.Services;

/// <summary>
/// A piece on an accessory slot that lies on the skin, refitted with the outfit it comes with (refit IPC 1.16). Authors
/// put tattoos, body paint and decals on a ring or bracelet slot as a thin skinless shell over the body they made the
/// outfit on: "[Anno] Loco Moco Vacation" draws a hip and a thigh tattoo from its right ring. Left as made, a wider body's
/// skin rises through the shell and hides part of the tattoo.
/// <para/>
/// Such a piece has no skin to read a size off, and it covers too little of the body for the automatic refit's cover test
/// (<see cref="AccessoryCover"/>) to call it a garment. So each part's source size is read off the outfit's own top and
/// legs (<see cref="Request.OutfitTop"/>, <see cref="Request.OutfitLegs"/>), the piece must lie on that body's skin
/// (<see cref="OnSkinReach"/>, <see cref="OnSkinAtLeast"/>), and it is refitted as the automatic refit refits an
/// accessory garment (<see cref="RefitCore.PlanAccessoryRefit"/>), by the parts it lies on, then laid on the new skin at
/// the height its author gave it (<see cref="LaidOnSkin"/>). Sleeves, arm warmers and harnesses drawn from the bracelets
/// stand off the skin and are refitted as the garments they are (<see cref="CoversAsGarment"/>). Real jewellery, which lies on
/// a finger, an ear or a forearm, or hangs off the body, is refused and keeps its shape.
/// </summary>
internal static partial class SingleRefit
{
    /// <summary>How far off the source body's skin a point of the piece counts as lying on it (3 mm): a decal shell sits a
    /// fraction of a millimetre over the skin, a necklace's chain or a jacket's cloth further.</summary>
    internal const float OnSkinReach = 0.003f;

    /// <summary>The share of the piece's cloth points that must lie on the skin, off the forearm and hand (90%).</summary>
    internal const float OnSkinAtLeast = 0.9f;

    /// <summary>The share of the piece's cloth points that must lie on a part for that part's body pair to be taken (5%):
    /// a tattoo over the waist lies on both the chest's and the legs' skin, and each moves with its own pair.</summary>
    internal const float OnPartAtLeast = 0.05f;

    /// <summary>The least height over the new skin a laid point keeps (0.2 mm), so a shell its author sank into the old
    /// skin is drawn over the new one rather than through it.</summary>
    internal const float LaidAtLeast = 0.0002f;

    /// <summary>How far from a point the skin is looked for when laying the piece on it (30 mm).</summary>
    private const float LayReach = 0.03f;

    private static Outcome RunAccessory(Request request, BodySizeCatalog src, BodySizeCatalog dst, ModelParts garment,
                                        byte[] garmentBytes, bool male, ushort? race, bool acrossBodies,
                                        UVRemapService? uvRemap, Action<string>? log, CancellationToken cancel)
    {
        var parts = new List<(string Slot, BodyOption From, BodyOption To, string How)>();
        var unread = new List<string>();
        foreach (var (slot, outfit, targetRel) in new[] { ("_top", request.OutfitTop, (string?)request.TargetSize),
                                                          ("_dwn", request.OutfitLegs, request.TargetLegs) })
        {
            if (outfit == null || targetRel == null) continue;
            if (Find(dst, slot, targetRel, request.TargetSelected) is not { } to)
                return new Outcome(null, $"The target body has no {slot} size \"{targetRel}\".");
            var options = src.For(slot, request.Race);
            byte[] bytes = File.ReadAllBytes(outfit);
            var (from, how) = options.Count == 0 ? (null, "the source body has no sizes there")
                            : ModelPartReader.Read(bytes) is { } model ? MadeOn(model, bytes, options, src, slot == "_dwn" ? request.OutfitLegsHint : request.SourceHint)
                            : (null, "the outfit's model could not be read");
            cancel.ThrowIfCancellationRequested();
            if (from == null) unread.Add($"{PartName(slot)}: {how}");
            else parts.Add((slot, from, to, how));
        }
        if (parts.Count == 0)
            return new Outcome(null, $"Could not tell what the outfit was made on ({string.Join("; ", unread)}).");

        var cloth = BodySurface.OfCloth(garment, BodySurface.CellFor(0.01f));
        if (cloth.IsEmpty) return new Outcome(null, "The piece has no cloth to refit.");
        var points = cloth.SkinVertices;
        var onAny = new bool[points.Count];
        var onPart = new int[parts.Count];
        var covered = new bool[parts.Count];
        for (int i = 0; i < parts.Count; i++)
        {
            string path = src.PathOf(parts[i].From);
            byte[] bytes = File.ReadAllBytes(path);
            if (ModelPartReader.Read(bytes) is not { } body) return new Outcome(null, $"{parts[i].From.FullLabel} could not be read.");
            var rig = ModelSkinReader.Read(bytes, null, path);
            var forearm = ForearmOrHand(body, rig);
            covered[i] = CoversAsGarment(request.Slot, parts[i].Slot, garment, body, rig, path, log);
            var skin = new BodySurface(body, BodySurface.CellFor(0.01f));
            for (int j = 0; j < points.Count; j++)
            {
                if (!skin.Nearest(cloth.PositionOf(points[j]), OnSkinReach, out var hit)) continue;
                int corner = hit.U >= hit.V && hit.U >= hit.W ? hit.A : hit.V >= hit.W ? hit.B : hit.C;
                if (forearm == null || forearm[corner]) continue;
                onPart[i]++;
                onAny[j] = true;
            }
            cancel.ThrowIfCancellationRequested();
        }
        float share = (float)onAny.Count(on => on) / points.Count;
        string bodies = string.Join(" and ", parts.Select(p => p.From.FullLabel));
        log?.Invoke($"refit accessory: {share:P1} of its {points.Count} cloth points lie on the skin of {bodies} " +
                    $"({string.Join(", ", parts.Select((p, i) => $"{PartName(p.Slot)} {onPart[i]}"))})");
        // Sleeves, arm warmers or a harness: a garment of the one part it covers, which its cloth clears as made. Refitted by
        // that part alone, and not laid on the skin.
        bool worn = share < OnSkinAtLeast && covered.Count(c => c) == 1;
        if (share < OnSkinAtLeast && !worn)
            return new Outcome(null, $"It does not lie on the skin ({share:P0} of it within {OnSkinReach * 1000:0} mm of " +
                                     $"{bodies}), so it keeps its shape.");

        var pairs = new List<BodyRetarget.SlotPair>();
        var used = new List<(string Slot, BodyOption From, BodyOption To, string How)>();
        for (int i = 0; i < parts.Count; i++)
        {
            var (slot, from, to, _) = parts[i];
            if (worn ? !covered[i] : onPart[i] < OnPartAtLeast * points.Count) continue;
            if (string.Equals(Path.GetFullPath(src.PathOf(from)), Path.GetFullPath(dst.PathOf(to)), StringComparison.OrdinalIgnoreCase))
                continue;
            if (BodyRetarget.BuildPair(slot, src.PathOf(from), dst.PathOf(to), slot, male,
                                       RefitCore.MaskOf(src.ModRoot, src, slot, request.SourceSelected, race),
                                       RefitCore.MaskOf(dst.ModRoot, dst, slot, request.TargetSelected, race)?.Onto(to),
                                       uvRemap, out var pair) is { } refusal)
                return new Outcome(null, refusal);
            pairs.Add(pair);
            used.Add(parts[i]);
            cancel.ThrowIfCancellationRequested();
        }
        if (pairs.Count == 0) return new Outcome(null, $"It already {(worn ? "fits" : "lies on")} {bodies}.");

        var planned = RefitCore.PlanAccessoryRefit(garment, garmentBytes, pairs, used.Any(p => p.Slot == "_top") ? "_top" : null,
                                                   acrossBodies, out _, log, log);
        cancel.ThrowIfCancellationRequested();
        if (!worn) planned = planned with
        {
            Model = LaidOnSkin(garment, planned.Model, parts.Select(p => src.PathOf(p.From)).ToList(),
                               parts.Select(p => dst.PathOf(p.To)).ToList(), log),
        };
        string refitted = $"Refitted as a {(worn ? "garment worn on the wrists" : "piece lying on the skin")}, " + string.Join("; ", used.Select(p =>
            $"its {PartName(p.Slot)} from {p.From.FullLabel} (outfit {(p.Slot == "_top" ? "top" : "legs")}, {p.How}) onto {p.To.FullLabel}")) + ".";
        return Delivered(planned, garment, refitted, log);
    }

    /// <summary>
    /// Whether a piece on the bracelet slot is a garment of a body part rather than jewellery: it covers
    /// <see cref="AccessoryCover.SizeSetGarment"/> of the source body off the forearm and hand, and its cloth clears that body
    /// (<see cref="AccessoryCover.ClearsSource"/>), as the size set tells them apart. Left as made, a wider arm comes through
    /// it: the sleeves "[alee] TASTE" draws from its bracelets, onto RueXB+ Puffy+Buff, by up to 6 mm. Only the bracelet slot,
    /// where the rule was measured: a necklace covers as much of the chest as a garment does.
    /// </summary>
    private static bool CoversAsGarment(string slot, string part, ModelParts piece, ModelParts body, XivLiveMesh.SkinnedMesh? rig,
                                        string bodyPath, Action<string>? log)
    {
        if (slot != "_wrs") return false;
        float cover = AccessoryCover.ShareAboveForearm(piece, body, rig, chest: part == "_top", log);
        log?.Invoke($"refit accessory: covers {cover:P1} of the {PartName(part)} off the forearm");
        return cover >= AccessoryCover.SizeSetGarment && AccessoryCover.ClearsSource(piece, bodyPath);
    }

    /// <summary>
    /// The planned piece laid on the new skin at the height its author gave it over the old one: each cloth point goes to
    /// the new skin nearest where the plan put it, as high over it as it stood over the old skin as made (at least
    /// <see cref="LaidAtLeast"/>). The accessory plan clears cloth of the body by a jacket's margin, which left Loco Moco's
    /// tattoos 0.5-8 mm off RueXB+'s hip and thigh, floating. A point with no skin within <see cref="LayReach"/> stays as
    /// planned, and so does the whole piece when the model cannot be written.
    /// </summary>
    private static byte[] LaidOnSkin(ModelParts made, byte[] planned, IReadOnlyList<string> sourceBodies,
                                     IReadOnlyList<string> targetBodies, Action<string>? log)
    {
        if (ModelPartReader.Read(planned) is not { } moved || moved.Positions.Length != made.Positions.Length) return planned;
        var before = SkinOf(sourceBodies);
        var after = SkinOf(targetBodies);
        int vc = moved.Positions.Length / 3;
        var delta = new Vec3[vc];
        int laid = 0;
        float worst = 0f;
        foreach (int v in BodySurface.OfCloth(made, BodySurface.CellFor(0.01f)).SkinVertices)
        {
            var was = At(made, v);
            var at = At(moved, v);
            if (Nearest(before, was) is not { } under || Nearest(after, at) is not { } onto) continue;
            float height = MathF.Max(Vector3.Dot(was - under.Point, under.Normal), LaidAtLeast);
            var move = onto.Point + onto.Normal * height - at;
            delta[v] = new Vec3(move.X, move.Y, move.Z);
            worst = MathF.Max(worst, move.Length());
            laid++;
        }
        if (laid == 0) return planned;
        try
        {
            var written = MeshVolumeService.Inflate(planned, new RetargetEdit(moved.MeshSpans, delta, new Vec3[vc])).Model;
            log?.Invoke($"refit accessory: {laid} cloth points laid on the new skin, moved up to {worst * 1000:0.0} mm");
            return written;
        }
        catch (ModelAttributeWriter.ModelEditException ex)
        {
            log?.Invoke($"refit accessory: left as planned, not laid on the new skin: {ex.Message}");
            return planned;
        }
    }

    private static List<BodySurface> SkinOf(IEnumerable<string> bodies)
        => bodies.Select(path => ModelPartReader.Read(File.ReadAllBytes(path)))
                 .OfType<ModelParts>()
                 .Select(body => new BodySurface(body, BodySurface.CellFor(0.01f)))
                 .ToList();

    private static BodySurface.Hit? Nearest(IReadOnlyList<BodySurface> skin, Vector3 p)
    {
        BodySurface.Hit? best = null;
        foreach (var surface in skin)
            if (surface.Nearest(p, LayReach, out var hit) && (best == null || hit.Distance < best.Value.Distance))
                best = hit;
        return best;
    }

    private static Vector3 At(ModelParts m, int v) => new(m.Positions[v * 3], m.Positions[v * 3 + 1], m.Positions[v * 3 + 2]);

    /// <summary>Per body vertex, whether it is the forearm's or the hand's (<see cref="AccessoryCover.IsForearmOrHand"/>):
    /// a bracelet hugs the wrist and is no tattoo. Null when the body's weights cannot be trusted, so nothing counts as
    /// lying on that body.</summary>
    private static bool[]? ForearmOrHand(ModelParts body, XivLiveMesh.SkinnedMesh? skin)
    {
        int vc = body.Positions.Length / 3;
        if (skin == null || skin.VertexCount != vc || skin.BoneWeights.Length != vc * XivLiveMesh.SkinnedMesh.MaxInfluences)
            return null;
        var forearm = new bool[vc];
        for (int v = 0; v < vc; v++)
            forearm[v] = BodyRetarget.EndShareOf(skin, v, AccessoryCover.IsForearmOrHand) >= AccessoryCover.ForearmShare;
        return forearm;
    }

    private static string PartName(string slot) => slot == "_top" ? "chest" : "legs";
}
