using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace Proteus.Services;

/// <summary>
/// Skin lying right under cloth goes no further with the breasts than that cloth. The press moves skin half a millimetre
/// behind the cloth and leaves its bones: the new body's, read where the skin stood before. The game scales the bust bones
/// by the character's bust size, and a few hundredths more of them carry the skin back out: "Frostfang Shirtless Edit" onto
/// RueXB+ Small, its right breast pressed in by up to 44 mm, showed a patch of it through the jacket's side on a full bust.
/// The skin is what gives way, as in the press itself: the cloth is laid, and more of the bone there would lift its edges.
/// </summary>
internal sealed partial class SkinPress
{
    /// <summary>How near the cloth before it skin takes the cloth's bust weight whole (1 mm), and how near it takes any of it
    /// (3 mm): with more room than that, a bust scaled up by a fifth brings no skin through.</summary>
    internal const float FollowWhole = 0.001f, FollowReach = 0.003f;

    /// <summary>The model with skin that has more of the bust bones than the cloth right before it given that cloth's; null
    /// when none has. An open skin edge stays, since another piece's skin meets it, and so does skin sewn to cloth.</summary>
    internal static byte[]? FollowCloth(byte[] model, Action<string>? log = null)
    {
        if (ModelPartReader.Read(model) is not { } parts || ModelSkinReader.Read(model, null, null) is not { } bones) return null;
        var cloth = BodySurface.OfCloth(parts, BodySurface.CellFor(FollowReach));
        if (cloth.IsEmpty) return null;

        var (groups, pinned, rim) = Welds(parts);
        var given = new Dictionary<int, Dictionary<string, float>>();
        foreach (var group in groups.Values.Distinct())
        {
            int v = group[0];
            if (pinned.Contains(v) || rim.Contains(v)) continue;
            (string Bone, float W)[] mine = [.. BodyRetarget.Influences(bones, v)];
            float has = BodyRetarget.BustShare(mine);
            if (has <= 0f) continue;
            var at = Point(parts, v);
            var normal = new Vector3(parts.Normals[v * 3], parts.Normals[v * 3 + 1], parts.Normals[v * 3 + 2]);
            if (!cloth.Nearest(at, FollowReach, out var hit) || Vector3.Dot(hit.Point - at, normal) < 0f) continue;
            var over = MeshMath.BlendWeights([.. BodyRetarget.Influences(bones, hit.A)], hit.U, [.. BodyRetarget.Influences(bones, hit.B)], hit.V,
                                             [.. BodyRetarget.Influences(bones, hit.C)], hit.W);
            float most = BodyRetarget.BustShare(over);
            if (most >= has) continue;

            // Its other bones stay in their balance; skin that has none takes the cloth's.
            var rest = has < 1f - 1e-3f ? mine : over;
            float ofRest = 1f - BodyRetarget.BustShare(rest);
            if (ofRest <= 1e-3f) continue;
            (string Bone, float W)[] follows = [.. over.Where(i => BodyRetarget.IsBustBone(i.Bone)),
                                                .. rest.Where(i => !BodyRetarget.IsBustBone(i.Bone)).Select(i => (i.Bone, i.W * (1f - most) / ofRest))];
            float share = Math.Clamp((FollowReach - hit.Distance) / (FollowReach - FollowWhole), 0f, 1f);
            var now = MeshMath.BlendWeights(mine, 1f - share, follows, share, [], 0f).ToDictionary(i => i.Bone, i => i.W);
            foreach (int w in group) given[w] = now;
        }
        if (given.Count == 0) return null;
        var written = (byte[])model.Clone();
        int changed = VertexWeights.Rewrite(written, given.GetValueOrDefault);
        log?.Invoke($"skin press: {changed} skin vertices follow the bust as the cloth over them does");
        return changed > 0 ? written : null;
    }
}
