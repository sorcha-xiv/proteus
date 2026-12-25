using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace Proteus.Services;

internal static partial class BodyRetarget
{
    /// <summary>How near an edge point of the chest and one of the legs lie to be one place of the body (1.5 mm): body mods
    /// give both the same points there.</summary>
    internal const float WaistTouching = 0.0015f;

    /// <summary>The share of the weights that may differ at such a place and still move as one (0.01).</summary>
    internal const float WaistAlike = 0.01f;

    /// <summary>How far up the chest the legs' weights at the join fade into its own (40 mm).</summary>
    internal const float WaistFade = 0.04f;

    /// <summary>
    /// The chest a top is refitted onto, following the bones at the waist as the legs worn with it do.
    /// <para/>
    /// The two are separate models that meet edge to edge, and a body mod's chest and legs options are chosen apart. Rue+'s
    /// Yiggle legs give up to 0.075 of the weight at the front of the waist to a belly bone its plain chests lack, and the
    /// other way round: standing as made the edges meet, but the bone moves one alone, and a dark line opens across the
    /// belly. The chest takes the legs' weights at the places both draw, fading out over <see cref="WaistFade"/>; its skin and the
    /// cloth over it are then rigged by it like any other chest.
    /// </summary>
    /// <returns><paramref name="chest"/> itself when the two already move as one there, or when either cannot be read.</returns>
    internal static SlotPair JoinWaist(SlotPair chest, byte[] legsModel, Action<string>? log = null)
    {
        if (Tuned.NoWaistJoin || chest.TargetModel is not { } chestModel
            || ModelPartReader.Read(chestModel) is not { } body || ModelPartReader.Read(legsModel) is not { } legs
            || ModelSkinReader.Read(chestModel, null, null) is not { } chestSkin || chestSkin.VertexCount * 3 != body.Positions.Length
            || ModelSkinReader.Read(legsModel, null, null) is not { } legsSkin || legsSkin.VertexCount * 3 != legs.Positions.Length)
            return chest;

        var legsEdge = OpenSkinPoints(legs);
        var places = new List<(Vector3 At, Dictionary<string, float> Change)>();
        float most = 0f;
        foreach (int v in OpenSkinPoints(body))
        {
            var at = At(body, v);
            int nearest = -1;
            float reach = WaistTouching * WaistTouching;
            foreach (int l in legsEdge)
                if (Vector3.DistanceSquared(at, At(legs, l)) is var d && d <= reach)
                    (nearest, reach) = (l, d);
            if (nearest < 0) continue;
            var change = Totals(Influences(legsSkin, nearest));
            foreach (var (bone, w) in Influences(chestSkin, v)) change[bone] = change.GetValueOrDefault(bone) - w;
            most = MathF.Max(most, change.Values.Sum(MathF.Abs) / 2f);
            places.Add((at, change));
        }
        if (most <= WaistAlike) return chest;

        int vc = body.Positions.Length / 3, moved = 0;
        var weights = new (string Bone, float W)[]?[vc];
        for (int v = 0; v < vc; v++)
        {
            // Every place in reach has its say by its nearness, so a point on the edge takes its own place's change whole.
            var at = At(body, v);
            float closest = float.MaxValue, total = 0f;
            var change = new Dictionary<string, float>(StringComparer.Ordinal);
            foreach (var place in places)
            {
                float far = Vector3.Distance(at, place.At);
                if (far >= WaistFade) continue;
                closest = MathF.Min(closest, far);
                float say = 1f / (far * far + 1e-10f);
                total += say;
                foreach (var (bone, w) in place.Change) change[bone] = change.GetValueOrDefault(bone) + w * say;
            }
            if (total <= 0f) continue;
            float kept = 1f - closest / WaistFade;
            float share = kept * kept * (3f - 2f * kept) / total;
            var now = Totals(Influences(chestSkin, v));
            foreach (var (bone, w) in change) now[bone] = now.GetValueOrDefault(bone) + w * share;
            weights[v] = [.. Normalised([.. now.Where(b => b.Value > 1e-4f).OrderByDescending(b => b.Value).ThenBy(b => b.Key, StringComparer.Ordinal)
                                               .Take(MaxInfluences).Select(b => (b.Key, b.Value))], 1f)];
            moved++;
        }

        var perMesh = body.MeshSpans.ToDictionary(s => s.Mesh, s => weights[s.BaseVertex..(s.BaseVertex + s.Count)])
                          .Where(m => m.Value.Any(w => w != null)).ToDictionary(m => m.Key, m => m.Value);
        var bones = new HashSet<string>(chestSkin.BoneNames, StringComparer.Ordinal);
        bones.UnionWith(legsSkin.BoneNames);
        // Written again without the points no triangle draws, so what it draws is held to the chest it was.
        if (Rebuild(chestModel, [], swapSkin: false, new WeightPlan(perMesh, moved, 0, bones, [chestModel, legsModel]), out _) is not { } joined
            || ModelPartReader.Read(joined) is not { } read || !DrawsAlike(body, read))
        {
            log?.Invoke($"waist join: left {most:0.000} of the weight apart, the chest could not be written again");
            return chest;
        }
        log?.Invoke($"waist join: the chest follows the bones as the legs do at {places.Count} places, up to {most:0.000} of the weight apart; {moved} points");
        return chest with { Target = Without(read, chest.TargetHidden), TargetModel = joined };
    }

    /// <summary>Whether two readings of a body draw the same parts under the same attributes, triangle for triangle in the
    /// same places.</summary>
    private static bool DrawsAlike(ModelParts a, ModelParts b)
    {
        var (was, now) = (a.Parts.Where(p => p.Island < 0).ToList(), b.Parts.Where(p => p.Island < 0).ToList());
        static IEnumerable<string> Names(ModelParts of, ModelPart part)
            => of.AttributeNames.Where((_, i) => i < 32 && (part.AttributeMask >> i & 1) != 0).Order(StringComparer.Ordinal);
        return was.Count == now.Count && was.Zip(now).All(p => p.First.Material == p.Second.Material
            && Names(a, p.First).SequenceEqual(Names(b, p.Second))
            && p.First.Triangles.Length == p.Second.Triangles.Length
            && p.First.Triangles.Zip(p.Second.Triangles).All(t => Vector3.DistanceSquared(At(a, t.First), At(b, t.Second)) < 1e-10f));
    }

    /// <summary>The vertices on the open edges of a body's skin: its waist, neck, wrists or ankles.</summary>
    private static List<int> OpenSkinPoints(ModelParts body)
    {
        var edges = SkinEdges.Of(body);
        return [.. body.Parts.Where(p => p.Island < 0 && SecondSkinWriter.IsBodySkinMaterial(p.Material))
                             .SelectMany(p => p.Triangles).Distinct().Where(edges.OnBoundary)];
    }
}
