using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace Proteus.Services;

/// <summary>
/// Specks of a nipple a viewer still sees through the cloth. <see cref="FacePoke"/> reads small faces only up to
/// <see cref="FacePoke.SmallReach"/> through, since deeper skin by a small face is mostly another surface, so where fine
/// cloth lies over RueXB+ Puffy's nipples skin 2 to 15 mm through it was never pressed: "[TiraXIV] Tira's Basic Crop Top",
/// "[alee] Sloppy Fiend" and "Cultist - Confession" kept specks there. A view settles which surface is which: skin drawn
/// before cloth, with cloth all round it, came through that cloth.
/// </summary>
internal sealed partial class SkinPress
{
    /// <summary>The angles it looks from, in degrees about the body's height from its front.</summary>
    private static readonly float[] SeenAngles = [-50f, -25f, 0f, 25f, 50f];

    /// <summary>The model with the skin seen through the cloth by <paramref name="nipples"/> moved behind that cloth, away
    /// from the viewer who sees it; up to <see cref="Rounds"/> times, keeping the round that shows least. Null when none is
    /// seen, or no round shows less.</summary>
    internal static byte[]? PressSeen(byte[] model, IReadOnlyList<Vector3> nipples, Action<string>? log = null)
    {
        var press = new SkinPress(null, null, new Models());
        if (nipples.Count == 0 || press.Read(model) is not { } parts) return null;
        var (first, move) = SeenThrough(parts, nipples);
        int least = first;
        byte[] current = model;
        byte[]? best = null;
        for (int round = 0; round < Rounds && least > 0; round++)
        {
            var (groups, pinned, rim) = Welds(parts);
            Settle(move, groups, pinned);
            if (press.Written(current, parts, Eased(parts, move, groups, pinned, rim), log) is not var (written, after, _, _)) break;
            (current, parts) = (written, after);
            (int seen, move) = SeenThrough(parts, nipples);
            if (seen < least) (least, best) = (seen, written);
        }
        if (first > 0) log?.Invoke($"skin press (seen): {first} -> {least} px of skin seen through the cloth by the nipples");
        return best;
    }

    /// <summary>The skin seen through the cloth by the nipples, over <see cref="SeenAngles"/>: how many pixels, and what
    /// each skin vertex has to move to lie behind the cloth it is seen before.</summary>
    private static (int Pixels, Vector3[] Move) SeenThrough(ModelParts parts, IReadOnlyList<Vector3> nipples)
    {
        var move = new Vector3[parts.Positions.Length / 3];
        int pixels = 0;
        foreach (float angle in SeenAngles)
        {
            var (view, seen) = ClothView.SeenByTips(parts, nipples, angle);
            foreach (int i in seen)
            {
                pixels++;
                float before = view.Depth[i] - view.ClothDepth![i];
                if (view.ClothId![i] < 0 || before > FacePoke.NippleDepth) continue;
                var (part, tri) = view.Ids[view.Id[i]];
                var by = view.Camera.ToCamera * -(before + Margin);
                for (int k = 0; k < 3; k++)
                {
                    int v = view.Parts[part].Triangles[tri * 3 + k];
                    if (by.LengthSquared() > move[v].LengthSquared()) move[v] = by;
                }
            }
        }
        return (pixels, move);
    }
}
