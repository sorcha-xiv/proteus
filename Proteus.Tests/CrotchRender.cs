using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Proteus.Services;

namespace Proteus.Tests;

/// <summary>
/// A bottom's crotch as a camera sees it (<see cref="ClothRender"/>), standing and with the thighs turned
/// (<see cref="ThighPose"/>): from the front, from underneath and from behind, each a little from below, 360 px over
/// 0.34 m (about 1 mm a pixel) around the model's own crotch (<see cref="BodyRetarget.FindCrotch"/>).
/// <see cref="Look.Shown"/> counts, pose by pose, the skin a viewer sees where the cloth near the crotch should be, and
/// <see cref="Look.Strip"/> is the picture of it, the counted skin in red. A fit reads clean standing and shows skin
/// over the front of its gusset once the legs move when the refit rigged the cloth unlike the skin under it.
/// </summary>
internal static class CrotchRender
{
    private const float Half = 0.17f;
    private static readonly (float Yaw, float Pitch)[] Angles = [(0f, -20f), (0f, -75f), (180f, -20f)];

    /// <summary>Standing, a stride, the legs spread, and seated with the knees apart.</summary>
    internal static readonly ThighPose.Pose[] Poses =
    [
        new("stand", 0f, 0f, 0f, 0f),
        new("stride", 25f, 0f, -15f, 0f),
        new("spread", 0f, 35f, 0f, 35f),
        new("sit", 80f, 20f, 80f, 20f),
    ];

    /// <summary>How near the crotch, standing, skin counts (100 mm): the gusset, the mound and the inside of the
    /// thighs, without the waistband's or the hips' design openings.</summary>
    private const float Reach = 0.10f;

    internal static int StripWidth => ClothView.Size * Angles.Length * Poses.Length;

    /// <summary>What a model shows at its crotch.</summary>
    /// <param name="Shown">Per pose of <see cref="Poses"/>: skin pixels, over the three views, showing through the cloth
    /// (<see cref="ClothView.Through"/>) or risen over it (<see cref="ClothRender.Over"/>) and drawn by a triangle
    /// whose centre stands within <see cref="Reach"/> of the crotch.</param>
    /// <param name="Over">Per pose: those of them risen over the cloth, which tells a gusset the skin came through from
    /// one pulled open.</param>
    /// <param name="Strip">The views side by side, pose after pose, <see cref="StripWidth"/> pixels wide; null when
    /// not asked for.</param>
    internal sealed record Look(int[] Shown, int[] Over, byte[]? Strip)
    {
        internal int Total => Shown.Sum();

        /// <summary>A model with no skin where the thighs meet: nothing shows in any pose.</summary>
        internal static Look Nothing => new(new int[Poses.Length], new int[Poses.Length], null);
    }

    /// <summary>The look of <paramref name="model"/>, read from <paramref name="bytes"/> (a model with some parts left
    /// out keeps its file's vertices); null for a model with no skin where the thighs meet, which has nothing to
    /// show there.</summary>
    /// <param name="at">The crotch of the body the model was fitted onto. A model's own is read off its skin's bones, and a
    /// refit gives skin under cloth that cloth's: the views would move with them.</param>
    internal static Look? Of(byte[] bytes, ModelParts model, bool draw, BodyRetarget.CrotchAnchor? at = null)
    {
        if (ModelSkinReader.Read(bytes, null, null) is not { } skin
            || BodyRetarget.FindCrotch([(model, skin)]) is not { } own) return null;
        var crotch = at ?? own;
        int[] shown = new int[Poses.Length], over = new int[Poses.Length];
        byte[]? strip = draw ? ClothRender.Blank(StripWidth, ClothView.Size) : null;
        for (int p = 0; p < Poses.Length; p++)
        {
            var posed = ThighPose.Turn(model, skin, crotch, Poses[p]);
            for (int a = 0; a < Angles.Length; a++)
            {
                var view = ClothView.Draw(posed, new ClothView.Camera(crotch.At, Half, Angles[a].Yaw, Angles[a].Pitch), clothBeneath: true);
                // Near the crotch as the model stands: a pose carries the thighs' skin away from it.
                bool Near(int pixel)
                {
                    var (part, tri) = view.Ids[view.Id[pixel]];
                    var t = view.Parts[part].Triangles;
                    var centre = (ClothView.At(model, t[tri * 3]) + ClothView.At(model, t[tri * 3 + 1]) + ClothView.At(model, t[tri * 3 + 2])) / 3f;
                    return Vector3.Distance(centre, crotch.At) < Reach;
                }
                var marked = ClothRender.Over(view).Where(Near).ToHashSet();
                over[p] += marked.Count;
                marked.UnionWith(ClothView.Through(view).Where(Near));
                shown[p] += marked.Count;
                if (strip != null) ClothRender.Paint(view, marked, strip, StripWidth, (p * Angles.Length + a) * ClothView.Size, 0);
            }
        }
        return new Look(shown, over, strip);
    }

    /// <summary>Writes one strip per row, a null one blank, as <paramref name="name"/>.png into
    /// <see cref="ClothRender.Folder"/>.</summary>
    internal static string? Write(IReadOnlyList<byte[]?> strips, string name)
    {
        if (ClothRender.Folder is null) return null;
        int row = StripWidth * ClothView.Size * 3;
        var rgb = ClothRender.Blank(StripWidth, ClothView.Size * strips.Count);
        for (int r = 0; r < strips.Count; r++)
            strips[r]?.CopyTo(rgb, r * row);
        return ClothRender.WritePng(rgb, StripWidth, ClothView.Size * strips.Count, name);
    }
}
