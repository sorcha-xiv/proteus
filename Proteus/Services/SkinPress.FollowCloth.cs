using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace Proteus.Services;

/// <summary>
/// Skin lying right under cloth moves as that cloth does. The press moves skin half a millimetre behind the cloth and leaves
/// its bones: the new body's, read where the skin stood before. The game then moves every bone: it scales the bust by the
/// character's bust size, bends a Midlander model onto the wearer's race and turns the spine with the stance. Bones a few
/// hundredths apart bring the skin back out: "Frostfang Shirtless Edit" onto RueXB+ Small, its right breast pressed in by up
/// to 44 mm, showed a patch of it through the jacket's side on a Viera, whose lower spine the game draws a tenth narrower:
/// the cloth there had 0.1 of that bone and the skin none. At the hips the skin came whole through the back of "Elegy - Ivette
/// Bra &amp; Panties".
/// The skin is what gives way, as in the press itself: the cloth is laid, and other bones there would lift its edges.
/// </summary>
internal sealed partial class SkinPress
{
    /// <summary>How near the cloth before it skin takes the cloth's weights whole (1 mm), and how near it takes any of them
    /// (3 mm): with more room than that, neither a bust scaled up by a fifth nor another race's build brings skin through.</summary>
    internal const float FollowWhole = 0.001f, FollowReach = 0.003f;

    /// <summary>How much of each thigh cloth goes with where it lies between the legs (5%), so the skin there keeps its own.</summary>
    private const float BothThighs = 0.05f;

    /// <summary>How near an open edge of the new body an open skin edge is that body's own, and not one the refit cut under
    /// the cloth (5 mm).</summary>
    private const float SeamReach = 0.005f;

    /// <summary>The model with skin given the weights of the cloth right before it; null when none lies so near. The skin
    /// edges <paramref name="body"/>, the body refitted onto, ends at stay, since another piece's skin meets them there, and
    /// so does skin sewn to cloth.</summary>
    internal static byte[]? FollowCloth(byte[] model, ModelParts body, Action<string>? log = null)
    {
        if (ModelPartReader.Read(model) is not { } parts || ModelSkinReader.Read(model, null, null) is not { } bones) return null;
        var cloth = BodySurface.OfCloth(parts, BodySurface.CellFor(FollowReach));
        if (cloth.IsEmpty) return null;

        // A mesh can only be given bones it holds: a skirt's own the skin beneath it cannot follow.
        var held = new HashSet<string>[parts.MeshSpans.Count];
        var meshOf = new int[parts.Positions.Length / 3];
        for (int m = 0; m < held.Length; m++)
        {
            var span = parts.MeshSpans[m];
            Array.Fill(meshOf, m, span.BaseVertex, span.Count);
            held[m] = [.. Enumerable.Range(span.BaseVertex, span.Count).SelectMany(v => BodyRetarget.Influences(bones, v)).Select(i => i.Bone)];
        }

        var (groups, pinned, rim) = Welds(parts);
        Vector3[] seams = [.. Welds(body).Rim.Select(v => Point(body, v)).Distinct()];
        var given = new Dictionary<int, Dictionary<string, float>>();
        foreach (var group in groups.Values.Distinct())
        {
            int v = group[0];
            var at = Point(parts, v);
            if (pinned.Contains(v) || rim.Contains(v) && seams.Any(s => Vector3.Distance(s, at) < SeamReach)) continue;
            (string Bone, float W)[] mine = [.. BodyRetarget.Influences(bones, v)];
            if (mine.Length == 0) continue;
            var normal = new Vector3(parts.Normals[v * 3], parts.Normals[v * 3 + 1], parts.Normals[v * 3 + 2]);
            if (!cloth.Nearest(at, FollowReach, out var hit) || Vector3.Dot(hit.Point - at, normal) < 0f) continue;
            var over = MeshMath.BlendWeights([.. BodyRetarget.Influences(bones, hit.A)], hit.U, [.. BodyRetarget.Influences(bones, hit.B)], hit.V,
                                             [.. BodyRetarget.Influences(bones, hit.C)], hit.W);
            over = KeepThighs(mine, over);
            // What the cloth has of bones the skin cannot be given stays the skin's own.
            (string Bone, float W)[] shared = [.. over.Where(i => group.All(w => held[meshOf[w]].Contains(i.Bone)))];
            float share = Math.Clamp((FollowReach - hit.Distance) / (FollowReach - FollowWhole), 0f, 1f);
            var now = MeshMath.BlendWeights(mine, 1f - share * shared.Sum(i => i.W), shared, share, [], 0f).ToDictionary(i => i.Bone, i => i.W);
            foreach (int w in group) given[w] = now;
        }
        if (given.Count == 0) return null;
        var written = (byte[])model.Clone();
        int changed = VertexWeights.Rewrite(written, given.GetValueOrDefault);
        log?.Invoke($"skin press: {changed} skin vertices move as the cloth over them does");
        return changed > 0 ? written : null;
    }

    /// <summary>
    /// The cloth's weights with the skin's own share of the legs where the cloth goes with both of them. A thigh bent to sit
    /// swings skin centimetres, not the millimetres a bust or another race's build does: beside skin a little deeper, which
    /// keeps 0.65 of its thigh, skin gone with the gusset tore the face between them out through it on "Midnight Empress"
    /// (190 to 270 pixels seated, 4 with its own share).
    /// </summary>
    private static (string Bone, float W)[] KeepThighs((string Bone, float W)[] mine, (string Bone, float W)[] over)
    {
        static float Thigh((string Bone, float W)[] of, int side)
            => of.Where(i => BodyRetarget.IsLegBone(i.Bone) && BodyRetarget.BoneSide(i.Bone) == side).Sum(i => i.W);
        float keep = Math.Clamp(MathF.Min(Thigh(over, 1), Thigh(over, -1)) / BothThighs, 0f, 1f);
        float body = over.Where(i => !BodyRetarget.IsLegBone(i.Bone)).Sum(i => i.W);
        if (keep == 0f || body <= 0f) return over;
        var legs = mine.Where(i => BodyRetarget.IsLegBone(i.Bone)).ToArray();
        float left = 1f - legs.Sum(i => i.W);
        (string Bone, float W)[] kept = [.. over.Where(i => !BodyRetarget.IsLegBone(i.Bone)).Select(i => (i.Bone, i.W / body * left)), .. legs];
        return MeshMath.BlendWeights(over, 1f - keep, kept, keep, [], 0f);
    }
}
