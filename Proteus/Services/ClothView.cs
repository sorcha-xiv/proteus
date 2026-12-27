using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace Proteus.Services;

/// <summary>
/// A model's own skin and cloth as a camera sees them: every drawn part rasterized with a depth buffer, without
/// perspective, into a square of <see cref="Size"/> pixels. <see cref="Through"/> finds the skin a viewer sees through the
/// cloth. <see cref="FacePoke"/> says how deep skin comes through a face, whatever hides it; this says what shows, which is
/// what <see cref="SkinPress"/> picks between two presses by. The game's lighting, textures, transparency and physics are
/// not drawn.
/// </summary>
internal static class ClothView
{
    internal const int Size = 360;

    /// <summary>Allow for rasterization along edges across three views, in pixels above the author's own.</summary>
    internal const int Tolerance = 20;

    /// <summary>The views <see cref="NearTips"/> looks from: the front, and each side at three quarters.</summary>
    internal static readonly float[] ChestAngles = [-50f, 0f, 50f];

    /// <summary>How far each edge of a chest's view lies from its centre (0.17 m, about 1 mm a pixel).</summary>
    internal const float ChestHalf = 0.17f;

    /// <summary>How near a nipple tip skin counts for <see cref="NearTips"/> (45 mm): the bust, without the neckline's or
    /// the cleavage's design openings.</summary>
    private const float TipReach = 0.045f;

    /// <summary>How far, in pixels, cloth must lie on every side of a skin pixel for it to show through the cloth (10,
    /// about 9 mm at a millimetre a pixel): a nipple or a seam poking through counts, an opening wider than that does
    /// not.</summary>
    private const int Enclosed = 10;

    /// <summary>Where a view looks from: turned <paramref name="Yaw"/> degrees about the body's height from its front,
    /// raised <paramref name="Pitch"/> degrees (negative: from below), and framed on <paramref name="Centre"/> with
    /// <paramref name="Half"/> metres to each edge.</summary>
    internal readonly record struct Camera(Vector3 Centre, float Half, float Yaw, float Pitch = 0f)
    {
        private float YawRad => Yaw * MathF.PI / 180f;
        private float PitchRad => Pitch * MathF.PI / 180f;

        internal Vector3 ToCamera => new(MathF.Sin(YawRad) * MathF.Cos(PitchRad), MathF.Sin(PitchRad), MathF.Cos(YawRad) * MathF.Cos(PitchRad));
        internal Vector3 Right => new(MathF.Cos(YawRad), 0f, -MathF.Sin(YawRad));
        internal Vector3 Up => new(-MathF.Sin(YawRad) * MathF.Sin(PitchRad), MathF.Cos(PitchRad), -MathF.Cos(YawRad) * MathF.Sin(PitchRad));
    }

    /// <summary>One view of a model: the nearest triangle at each pixel, by index into <see cref="Ids"/> (-1 for none),
    /// each a part of <see cref="Parts"/> and a triangle of it.</summary>
    internal sealed record View(ModelParts Model, IReadOnlyList<ModelPart> Parts, Camera Camera, float[] Depth, int[] Id,
                                List<(int Part, int Tri)> Ids)
    {
        /// <summary>The same for the cloth alone that faces the camera, whatever is drawn before it; null unless
        /// <see cref="Draw"/> was asked for it.</summary>
        internal float[]? ClothDepth { get; init; }
        internal int[]? ClothId { get; init; }

        /// <summary>Per part: whether it is body skin, and whether it is cloth. The body's own hair lies on its skin and shows
        /// where that does; a piercing or another of the body's extras is neither.</summary>
        internal bool[] Skin { get; } = [.. Parts.Select(p => SecondSkinWriter.IsBodySkinMaterial(p.Material) || BodyRetarget.IsBodyPubeMaterial(p.Material))];
        internal bool[] Cloth { get; } = [.. Parts.Select(FacePoke.IsCloth)];

        /// <summary>The centre of the triangle drawn at a pixel that has one, on <paramref name="other"/> where given: the same
        /// model in another pose.</summary>
        internal Vector3 CentreAt(int pixel, ModelParts? other = null)
        {
            var model = other ?? Model;
            var (p, t) = Ids[Id[pixel]];
            var triangles = Parts[p].Triangles;
            return (At(model, triangles[t * 3]) + At(model, triangles[t * 3 + 1]) + At(model, triangles[t * 3 + 2])) / 3f;
        }
    }

    /// <summary>One view of a model; <paramref name="clothBeneath"/> also keeps the cloth under whatever is drawn, which
    /// the bottoms gate reads; <paramref name="frontOnly"/> leaves out faces turned away, as the game does.</summary>
    internal static View Draw(ModelParts model, Camera camera, bool clothBeneath = false, bool frontOnly = false)
    {
        var parts = model.Parts.Where(p => p.Island < 0).ToList();
        Vector3 toCamera = camera.ToCamera, right = camera.Right, up = camera.Up;
        float cr = Vector3.Dot(camera.Centre, right), cu = Vector3.Dot(camera.Centre, up);
        var view = new View(model, parts, camera, new float[Size * Size], new int[Size * Size], [])
        {
            ClothDepth = clothBeneath ? new float[Size * Size] : null,
            ClothId = clothBeneath ? new int[Size * Size] : null,
        };
        Array.Fill(view.Depth, float.NegativeInfinity);
        Array.Fill(view.Id, -1);
        if (view.ClothDepth != null) Array.Fill(view.ClothDepth, float.NegativeInfinity);
        if (view.ClothId != null) Array.Fill(view.ClothId, -1);
        var s = new Vector3[3];
        for (int p = 0; p < parts.Count; p++)
        {
            var part = parts[p];
            for (int t = 0; t + 2 < part.Triangles.Length; t += 3)
            {
                for (int k = 0; k < 3; k++)
                {
                    var q = At(model, part.Triangles[t + k]);
                    s[k] = new Vector3(((Vector3.Dot(q, right) - cr) / camera.Half + 1f) * 0.5f * Size,
                                       (1f - ((Vector3.Dot(q, up) - cu) / camera.Half + 1f) * 0.5f) * Size,
                                       Vector3.Dot(q, toCamera));
                }
                view.Ids.Add((p, t / 3));
                if (frontOnly && Vector3.Dot(Normal(model, part, t / 3), toCamera) <= 0f) continue;
                Fill(s, view.Depth, view.Id, view.Ids.Count - 1);
                if (view.ClothDepth != null && view.Cloth[p] && Vector3.Dot(Normal(model, part, t / 3), toCamera) > 0f)
                    Fill(s, view.ClothDepth, view.ClothId!, view.Ids.Count - 1);
            }
        }
        return view;
    }

    /// <summary>The skin pixels of a view with cloth within <see cref="Enclosed"/> pixels on every side: skin showing
    /// through the cloth, not an opening its author cut.</summary>
    internal static IEnumerable<int> Through(View view)
    {
        bool Skin(int i) => view.Id[i] >= 0 && view.Skin[view.Ids[view.Id[i]].Part];
        bool Cloth(int i) => view.Id[i] >= 0 && view.Cloth[view.Ids[view.Id[i]].Part];
        for (int y = 0; y < Size; y++)
        for (int x = 0; x < Size; x++)
        {
            int i = y * Size + x;
            if (!Skin(i)) continue;
            bool Side(int dx, int dy)
            {
                for (int k = 1; k <= Enclosed; k++)
                {
                    int xx = x + dx * k, yy = y + dy * k;
                    if (xx < 0 || yy < 0 || xx >= Size || yy >= Size) return false;
                    int j = yy * Size + xx;
                    if (Cloth(j)) return true;
                    if (view.Id[j] < 0) return false;
                }
                return false;
            }
            if (Side(1, 0) && Side(-1, 0) && Side(0, 1) && Side(0, -1)) yield return i;
        }
    }

    /// <summary>Use the final skin's frontmost point on each side, since the press may have moved both tips.</summary>
    internal static Vector3[] Tips(ModelParts model)
        => new[] { 1, -1 }
            .Select(side => FacePoke.SkinOf(model).Where(s => s.At.Y is > 1.1f and < 1.3f && s.At.X * side > 0.02f)
                                                  .Select(s => (Vector3?)s.At).MaxBy(p => p!.Value.Z))
            .OfType<Vector3>().ToArray();

    internal static int BustShowing(ModelParts model) => NearTips(model, Tips(model));

    /// <summary>Count all visible skin around the same points on both fits. A tear wider than the enclosure
    /// test looks like an intentional opening to Through and must not win by reporting less clipping.</summary>
    internal static int Exposed(ModelParts model, IReadOnlyList<Vector3> tips)
    {
        int count = 0;
        foreach (var tip in tips)
        {
            var view = Draw(model, new Camera(tip, TipReach, 0f));
            foreach (int id in view.Id)
                if (id >= 0 && view.Skin[view.Ids[id].Part]) count++;
        }
        return count;
    }

    /// <summary>Skin pixels, over <see cref="ChestAngles"/>, showing through the cloth (<see cref="Through"/>) and drawn by a
    /// triangle whose centre is within <see cref="TipReach"/> of a nipple tip.</summary>
    internal static int NearTips(ModelParts model, IReadOnlyList<Vector3> tips)
    {
        return tips.Count == 0 ? 0 : ChestAngles.Sum(angle => SeenByTips(model, tips, angle, clothBeneath: false).Seen.Count);
    }

    /// <summary>The bust from <paramref name="angle"/> degrees off its front, and the pixels <see cref="NearTips"/> counts
    /// in that view.</summary>
    internal static (View View, List<int> Seen) SeenByTips(ModelParts model, IReadOnlyList<Vector3> tips, float angle,
                                                           bool clothBeneath = true)
    {
        var front = tips.MaxBy(tip => tip.Z);
        // Framed on the bust, halfway to the body's middle.
        var view = Draw(model, new Camera(new Vector3(0f, front.Y, front.Z * 0.5f), ChestHalf, angle), clothBeneath);
        return (view, [.. Through(view).Where(i => tips.Any(tip => Vector3.Distance(tip, view.CentreAt(i)) < TipReach))]);
    }

    /// <summary>A triangle's face, the way it is wound: out of the garment or the body, not unit.</summary>
    internal static Vector3 Normal(ModelParts model, ModelPart part, int tri)
    {
        var p0 = At(model, part.Triangles[tri * 3]);
        return Vector3.Cross(At(model, part.Triangles[tri * 3 + 1]) - p0, At(model, part.Triangles[tri * 3 + 2]) - p0);
    }

    /// <summary>Draws one triangle, its corners in pixels with their height towards the viewer, over whatever is lower.</summary>
    internal static void Fill(Vector3[] s, float[] depth, int[] ids, int id)
    {
        int minX = Math.Max(0, (int)MathF.Floor(MathF.Min(s[0].X, MathF.Min(s[1].X, s[2].X))));
        int maxX = Math.Min(Size - 1, (int)MathF.Ceiling(MathF.Max(s[0].X, MathF.Max(s[1].X, s[2].X))));
        int minY = Math.Max(0, (int)MathF.Floor(MathF.Min(s[0].Y, MathF.Min(s[1].Y, s[2].Y))));
        int maxY = Math.Min(Size - 1, (int)MathF.Ceiling(MathF.Max(s[0].Y, MathF.Max(s[1].Y, s[2].Y))));
        float area = (s[1].X - s[0].X) * (s[2].Y - s[0].Y) - (s[2].X - s[0].X) * (s[1].Y - s[0].Y);
        if (MathF.Abs(area) < 1e-9f) return;
        for (int y = minY; y <= maxY; y++)
        for (int x = minX; x <= maxX; x++)
        {
            float px = x + 0.5f, py = y + 0.5f;
            float w0 = ((s[1].X - px) * (s[2].Y - py) - (s[2].X - px) * (s[1].Y - py)) / area;
            float w1 = ((s[2].X - px) * (s[0].Y - py) - (s[0].X - px) * (s[2].Y - py)) / area;
            float w2 = 1f - w0 - w1;
            if (w0 < 0f || w1 < 0f || w2 < 0f) continue;
            float z = w0 * s[0].Z + w1 * s[1].Z + w2 * s[2].Z;
            int i = y * Size + x;
            if (z <= depth[i]) continue;
            depth[i] = z;
            ids[i] = id;
        }
    }

    internal static Vector3 At(ModelParts m, int v) => new(m.Positions[v * 3], m.Positions[v * 3 + 1], m.Positions[v * 3 + 2]);
}
