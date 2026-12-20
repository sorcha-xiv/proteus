using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Proteus.Services;

namespace Proteus.Tests;

/// <summary>
/// A top's chest as a camera sees it (<see cref="ClothRender"/>): from the front and from each side at three quarters,
/// 360 px over 0.34 m (about 1 mm a pixel). <see cref="BustShowing"/> counts the skin a viewer sees through the cloth
/// near the nipples; <see cref="Write"/> saves the pictures. <see cref="FacePoke"/> and <see cref="SkinPress"/> read skin
/// points through cloth faces and missed RueXB+ Puffy's areola rim standing 2-7 mm through a top made for Rue+, which
/// these pictures showed as pink arcs. Poses are not drawn.
/// </summary>
internal static class ChestRender
{
    private const float Half = 0.17f;
    private static readonly float[] Angles = [-50f, 0f, 50f];

    /// <summary>How near a nipple tip skin counts for <see cref="BustShowing"/> (45 mm): the bust, without the neckline's
    /// or the cleavage's design openings.</summary>
    private const float BustReach = 0.045f;

    /// <summary>Skin pixels, over the three views, showing through the cloth (<see cref="ClothRender.Through"/>) and
    /// drawn by a triangle whose centre is within <see cref="BustReach"/> of a nipple tip (the skin's most forward point
    /// on each side at chest height).</summary>
    internal static int BustShowing(ModelParts model)
    {
        var tips = new[] { 1, -1 }
            .Select(side => FacePoke.SkinOf(model).Where(s => s.At.Y is > 1.1f and < 1.3f && s.At.X * side > 0.02f)
                                                  .Select(s => (Vector3?)s.At).MaxBy(p => p!.Value.Z))
            .OfType<Vector3>().ToList();
        if (tips.Count == 0) return 0;
        var centre = ChestCentre(model);
        int shown = 0;
        foreach (float angle in Angles)
        {
            var view = ClothRender.Draw(model, new ClothRender.Camera(centre, Half, angle));
            shown += ClothRender.Through(view).Count(i => tips.Any(tip => Vector3.Distance(tip, view.CentreAt(i)) < BustReach));
        }
        return shown;
    }

    /// <summary>Writes one row per model, its three views side by side, skin pink and cloth blue, as
    /// <paramref name="name"/>.png into <see cref="ClothRender.Folder"/>, and returns its path; null when that is not
    /// set. A null model leaves its row blank, so the rows of two sheets line up.</summary>
    internal static string? Write(IReadOnlyList<ModelParts?> models, string name)
    {
        if (ClothRender.Folder is null) return null;
        int width = ClothRender.Size * Angles.Length;
        var rgb = ClothRender.Blank(width, ClothRender.Size * models.Count);
        for (int row = 0; row < models.Count; row++)
        {
            if (models[row] is not { } model) continue;
            var centre = ChestCentre(model);
            for (int v = 0; v < Angles.Length; v++)
                ClothRender.Paint(ClothRender.Draw(model, new ClothRender.Camera(centre, Half, Angles[v])), null, rgb, width,
                                  v * ClothRender.Size, row * ClothRender.Size);
        }
        return ClothRender.WritePng(rgb, width, ClothRender.Size * models.Count, name);
    }

    // Framed on the bust: the skin's most forward point at chest height, halfway to the body's middle.
    private static Vector3 ChestCentre(ModelParts model)
    {
        float y = 1.2f, z = 0.1f, best = float.NegativeInfinity;
        foreach (var part in model.Parts.Where(p => p.Island < 0 && SecondSkinWriter.IsBodySkinMaterial(p.Material)))
            foreach (int v in part.Triangles)
            {
                var p = ClothRender.At(model, v);
                if (p.Y is < 1.05f or > 1.4f || p.Z <= best) continue;
                (best, y, z) = (p.Z, p.Y, p.Z);
            }
        return new Vector3(0f, y, z * 0.5f);
    }
}
