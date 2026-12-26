using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace Proteus.Services;

internal static partial class BodyRetarget
{
    /// <summary>How far under cloth its author's skin is looked for, to read how far the cloth lags it (8 cm): a jacket hangs
    /// farther off a small bust than off the large one it is refitted onto.</summary>
    internal const float BustLagReach = 0.08f;

    /// <summary>
    /// Give cloth over the new bust enough of the bust bones to go with it: as much as the skin beneath it has, less what the
    /// author's cloth lacked of the skin beneath his, that lack shrinking with the room under the cloth. Full within <see cref="WeightFull"/> of the skin, none at
    /// <see cref="WeightReach"/>, and never less than the cloth already has. Only the body's share of the cloth's weight is
    /// shared out anew: a cape or a chain keeps its own bones.
    /// <para/>
    /// The game scales those bones by the character's bust size and swings them in motion. A bust larger than the author's
    /// reaches out under cloth that hung over the ribs, where neither cloth nor skin had any of them, and the change between
    /// the bodies is read at the ribs still: a loose jacket made on Bibo+ came out with 0.22 of the bust bone at the side of
    /// RueXB+'s chest and the skin 10 mm under it with 0.53. Standing as made nothing shows; on a full bust the skin came
    /// through the jacket's side.
    /// <para/>
    /// The skin beneath is the new body's, or the garment's own where that lies nearer: a garment made on a larger bust than
    /// the body it is read as can keep its own skin well off the new body, and that skin takes the new body's weights outright.
    /// </summary>
    /// <param name="result">New weights per vertex, null where the author's stand. Updated in place.</param>
    internal static void FollowBust(ModelParts model, XivLiveMesh.SkinnedMesh own, float[] wasAt, IReadOnlySet<string> bodyBones,
                                   List<(BodySurface Surface, XivLiveMesh.SkinnedMesh Skin)> targets,
                                   List<(BodySurface Surface, XivLiveMesh.SkinnedMesh Skin)> worn,
                                   (string Bone, float W)[]?[] result, IReadOnlySet<int>? held, sbyte[] sides)
    {
        var raised = new HashSet<int>();
        var most = new Dictionary<int, float>();
        var ownSkinNow = new BodySurface(model, BodySurface.CellFor(MeanEdgeOf(model)));
        foreach (int v in ClothVertices(model))
        {
            if (held != null && held.Contains(v)) continue;
            var at = new Vector3(model.Positions[v * 3], model.Positions[v * 3 + 1], model.Positions[v * 3 + 2]);
            var skin = Nearest(targets, at, sides[v], out float far);
            if (ownSkinNow.Nearest(at, far, out var hit, sides[v] != 0 ? BodySides(own) : null, -sides[v])
                && Nearest(targets, hit.Point, sides[v], out _) is { } carried)
                (skin, far) = (carried, hit.Distance);
            if (skin != null) most[v] = BustShare(skin) + BustRamp * far;
            if (skin == null || BustShare(skin) is not (> 0f and var share)) continue;
            var was = new Vector3(wasAt[v * 3], wasAt[v * 3 + 1], wasAt[v * 3 + 2]);
            if (NearestAny(worn, was, sides[v], out float wornFar, BustLagReach) is not { } wornSkin) continue;

            var mine = Influences(own, v);
            float authored = mine.Where(i => bodyBones.Contains(i.Bone)).Sum(i => i.W);
            if (authored <= 1e-3f) continue;
            // A lag his cloth had room for is not one cloth nearer the skin has.
            float lag = MathF.Max(0f, BustShare(wornSkin) - BustShare(mine) / authored) * (far < wornFar ? far / wornFar : 1f);
            var now = result[v] ?? [.. mine];
            float ofBody = now.Where(i => bodyBones.Contains(i.Bone)).Sum(i => i.W), has = BustShare(now);
            float gain = ((share - lag) * ofBody - has) * Fade(far);
            if (gain <= 1e-3f) continue;
            raised.Add(v);

            // Taken from the body's other bones alike.
            float left = (ofBody - has - gain) / (ofBody - has);
            var bust = skin.Where(i => IsBustBone(i.Bone)).Select(i => (i.Bone, W: i.W * gain / share));
            result[v] = MeshMath.BlendWeights([.. now.Select(i => (i.Bone, IsBustBone(i.Bone) || !bodyBones.Contains(i.Bone) ? i.W : i.W * left))], 1f,
                                              [.. bust], 1f, [], 0f, MaxInfluences);
        }
        EaseBustSteps(model, own, bodyBones, result, held, raised, most);
    }

    /// <summary>
    /// How fast cloth may let go of a breast along itself, in bust weight a metre (15: all of it over 67 mm), as authors
    /// ramp it under and beside the cups. A step the author made steeper himself stays.
    /// </summary>
    internal const float BustRamp = 15f;

    /// <summary>
    /// Spread each breast's share of cloth <see cref="FollowBust"/> raised out over the cloth around it, no steeper than
    /// <see cref="BustRamp"/>.
    /// <para/>
    /// Every point takes the share of the skin nearest it, and that skin does not turn from bust to ribs evenly: a full
    /// bust overhangs the ribs, so a bodice spanning the fold beneath went from 0.07 to 0.49 between two neighbours, and
    /// down the middle from all of one breast to all of the other. Once the game scales the bones, that is a sharp fold.
    /// The two breasts' share together only ever rises, so skin that rule covered stays covered. Steps it did not make are
    /// left: spread out too, they lift the edge of a bra off the skin.
    /// </summary>
    /// <param name="raised">The vertices to spread from.</param>
    /// <param name="most">The most share a vertex may take on: that of the skin beneath it and, at the same rate, more the
    /// farther off it hangs, as a hem lying close that leaves its skin opens a gap. None where no skin is near.</param>
    internal static void EaseBustSteps(ModelParts model, XivLiveMesh.SkinnedMesh own, IReadOnlySet<string> bodyBones,
                                      (string Bone, float W)[]?[] result, IReadOnlySet<int>? held, IReadOnlySet<int> raised,
                                      IReadOnlyDictionary<int, float> most)
    {
        if (raised.Count == 0) return;
        static bool OfBreast(string bone, int k) => IsBustBone(bone) && BoneSide(bone) == (k == 0 ? 1 : -1);
        float OfBody(IEnumerable<(string Bone, float W)> w) => w.Where(i => bodyBones.Contains(i.Bone)).Sum(i => i.W);
        IReadOnlyList<(string Bone, float W)> Weights(int v) => result[v] is { } w ? w : Influences(own, v);

        // Per place, as shares of its weight on the body: the left breast's, the right's and both, as found, as authored and
        // as spread, and the place each breast's share was spread from.
        var (members, joined) = ClothPlaces(model);
        int places = members.Count;
        var found = members.Select(m => Weights(m[0])).ToArray();
        var onBody = found.Select(w => OfBody(w) > 1e-3f).ToArray();
        float[][] Shares(Func<int, IReadOnlyList<(string Bone, float W)>> weights)
        {
            float[][] shares = [new float[places], new float[places], new float[places]];
            for (int n = 0; n < places; n++)
            {
                var w = weights(n);
                if (OfBody(w) is not (> 1e-3f and var body)) continue;
                for (int k = 0; k < 2; k++) shares[2][n] += shares[k][n] = w.Where(i => OfBreast(i.Bone, k)).Sum(i => i.W) / body;
            }
            return shares;
        }
        float[][] was = Shares(n => Influences(own, members[n][0])), start = Shares(n => found[n]), now = [.. start.Select(s => (float[])s.Clone())];
        int[][] from = [[.. Enumerable.Range(0, places)], [.. Enumerable.Range(0, places)]];
        var at = members.Select(m => new Vector3(model.Positions[m[0] * 3], model.Positions[m[0] * 3 + 1], model.Positions[m[0] * 3 + 2])).ToArray();

        // From the largest share down, so each place is reached first by the one that gives it most.
        var next = new PriorityQueue<int, float>();
        for (int k = 0; k < 3; k++)
        {
            var share = now[k];
            for (int n = 0; n < places; n++)
                if (share[n] > 1e-3f && members[n].Any(raised.Contains)) next.Enqueue(n, -share[n]);
            while (next.TryDequeue(out int n, out float order))
            {
                if (-order < share[n]) continue;
                foreach (int m in joined[n])
                {
                    if (!onBody[m]) continue;
                    float least = share[n] - MathF.Max(BustRamp * Vector3.Distance(at[n], at[m]), MathF.Abs(was[k][n] - was[k][m]));
                    foreach (int v in members[m]) least = MathF.Min(least, most.GetValueOrDefault(v, 1f));
                    if (least <= share[m] + 1e-3f) continue;
                    share[m] = least;
                    if (k < 2) from[k][m] = from[k][n];
                    next.Enqueue(m, -least);
                }
            }
        }

        for (int n = 0; n < places; n++)
        {
            float breasts = now[0][n] + now[1][n];
            if (breasts <= 1e-3f || Enumerable.Range(0, 3).All(k => now[k][n] == start[k][n])) continue;
            foreach (int v in members[n])
            {
                if (held != null && held.Contains(v)) continue;
                var mine = Weights(v);
                float body = OfBody(mine), others = body - BustShare(mine);
                if (others <= 1e-3f) continue;
                float whole = MathF.Max(now[2][n], 1f - others / body) * body;
                var bust = Enumerable.Range(0, 2).SelectMany(k =>
                {
                    var bones = found[from[k][n]].Where(i => OfBreast(i.Bone, k)).ToList();
                    float sum = bones.Sum(i => i.W);
                    return bones.Select(i => (i.Bone, W: i.W / sum * now[k][n] / breasts * whole));
                });
                // Taken from the body's other bones alike.
                result[v] = MeshMath.BlendWeights([.. mine.Where(i => !IsBustBone(i.Bone)).Select(i => (i.Bone, bodyBones.Contains(i.Bone) ? i.W * (body - whole) / others : i.W))],
                                                  1f, [.. bust], 1f, [], 0f, MaxInfluences);
            }
        }
    }

    internal static bool IsBustBone(string bone) => BustTwins.ContainsKey(bone);

    internal static float BustShare(IEnumerable<(string Bone, float W)> weights) => weights.Where(i => IsBustBone(i.Bone)).Sum(i => i.W);
}
