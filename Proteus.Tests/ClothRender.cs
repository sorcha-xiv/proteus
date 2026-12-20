using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using Proteus.Services;

namespace Proteus.Tests;

/// <summary>
/// A model's own skin and cloth as a camera sees them: every drawn part rasterized with a depth buffer, without
/// perspective, into a square of <see cref="Size"/> pixels. <see cref="Through"/> finds the skin a viewer sees through
/// the cloth and <see cref="Over"/> the skin risen over it, and <see cref="Paint"/> and <see cref="WritePng"/> leave the
/// pictures to read. It measures what shows, not how the refit reads it. The game's lighting, textures, transparency
/// and physics are not drawn.
/// </summary>
internal static class ClothRender
{
    internal const int Size = 360;

    /// <summary>How far, in pixels, cloth must lie on every side of a skin pixel for it to show through the cloth (10,
    /// about 9 mm at a millimetre a pixel): a nipple or a seam poking through counts, an opening wider than that does
    /// not.</summary>
    private const int Enclosed = 10;

    /// <summary>How far behind a skin pixel cloth may lie for the skin to have risen over it (0.5 to 10 mm): nearer is
    /// the two drawn at one depth, farther is cloth on another fold of the body.</summary>
    private const float BeneathMin = 0.0005f, BeneathMax = 0.010f;

    /// <summary>How alike skin and the cloth beneath it must face for the skin to have risen over it (the cosine of
    /// 45 degrees): a thigh or a buttock closing over a gusset faces across it.</summary>
    private const float BeneathFacing = 0.7f;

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

        /// <summary>Per part: whether it is body skin, and whether it is cloth. A piercing or the body's own extras are
        /// neither.</summary>
        internal bool[] Skin { get; } = [.. Parts.Select(p => SecondSkinWriter.IsBodySkinMaterial(p.Material))];
        internal bool[] Cloth { get; } = [.. Parts.Select(FacePoke.IsCloth)];

        /// <summary>The centre of the triangle drawn at a pixel that has one.</summary>
        internal Vector3 CentreAt(int pixel)
        {
            var (p, t) = Ids[Id[pixel]];
            var triangles = Parts[p].Triangles;
            return (At(Model, triangles[t * 3]) + At(Model, triangles[t * 3 + 1]) + At(Model, triangles[t * 3 + 2])) / 3f;
        }
    }

    /// <summary>The folder <c>PROTEUS_RENDERS</c> names for what a run leaves to read; null when it is not set.</summary>
    internal static string? Folder => Environment.GetEnvironmentVariable("PROTEUS_RENDERS") is { Length: > 0 } folder ? folder : null;

    /// <summary>One view of a model; <paramref name="clothBeneath"/> also keeps the cloth under whatever is drawn, which
    /// <see cref="Over"/> reads.</summary>
    internal static View Draw(ModelParts model, Camera camera, bool clothBeneath = false)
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
                Fill(s, view.Depth, view.Id, view.Ids.Count - 1);
                if (view.ClothDepth != null && view.Cloth[p] && Vector3.Dot(Normal(model, part, t / 3), toCamera) > 0f)
                    Fill(s, view.ClothDepth, view.ClothId!, view.Ids.Count - 1);
            }
        }
        return view;
    }

    /// <summary>The skin pixels of a view drawn with <c>clothBeneath</c> that have cloth facing the camera, and facing
    /// as the skin does, just behind them (<see cref="BeneathMin"/> to <see cref="BeneathMax"/>): skin risen over the
    /// cloth that covered it, which the game draws as bare skin and which may join the skin beside the garment, so that
    /// <see cref="Through"/> reads an opening.</summary>
    internal static IEnumerable<int> Over(View view)
    {
        if (view.ClothDepth is not { } clothDepth || view.ClothId is not { } clothId) yield break;
        for (int i = 0; i < Size * Size; i++)
        {
            if (view.Id[i] < 0 || clothId[i] < 0) continue;
            var (p, t) = view.Ids[view.Id[i]];
            if (!view.Skin[p]) continue;
            float behind = view.Depth[i] - clothDepth[i];
            if (behind is < BeneathMin or > BeneathMax) continue;
            var (cp, ct) = view.Ids[clothId[i]];
            var skin = Normal(view.Model, view.Parts[p], t);
            var cloth = Normal(view.Model, view.Parts[cp], ct);
            if (Vector3.Dot(Vector3.Normalize(skin), Vector3.Normalize(cloth)) >= BeneathFacing) yield return i;
        }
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

    /// <summary>Paints a view into a white picture <paramref name="width"/> pixels wide, its corner at
    /// <paramref name="left"/>, <paramref name="top"/>: skin pink, everything else blue, shaded by how it faces the
    /// camera, and the <paramref name="marked"/> pixels plain red.</summary>
    internal static void Paint(View view, IReadOnlySet<int>? marked, byte[] rgb, int width, int left, int top)
    {
        var toCamera = view.Camera.ToCamera;
        for (int y = 0; y < Size; y++)
        for (int x = 0; x < Size; x++)
        {
            int i = y * Size + x, id = view.Id[i];
            if (id < 0) continue;
            int o = ((top + y) * width + left + x) * 3;
            if (marked?.Contains(i) == true)
            {
                (rgb[o], rgb[o + 1], rgb[o + 2]) = (230, 20, 20);
                continue;
            }
            var (p, t) = view.Ids[id];
            var part = view.Parts[p];
            var p0 = At(view.Model, part.Triangles[t * 3]);
            var n = Vector3.Cross(At(view.Model, part.Triangles[t * 3 + 1]) - p0, At(view.Model, part.Triangles[t * 3 + 2]) - p0);
            float shade = 0.3f + 0.7f * MathF.Abs(Vector3.Dot(Vector3.Normalize(n), toCamera));
            var (r, g, b) = view.Skin[p] ? (235, 175, 160) : (70, 105, 215);
            (rgb[o], rgb[o + 1], rgb[o + 2]) = ((byte)(r * shade), (byte)(g * shade), (byte)(b * shade));
        }
    }

    /// <summary>A white picture of <paramref name="width"/> by <paramref name="height"/> pixels to paint views into.</summary>
    internal static byte[] Blank(int width, int height) => Enumerable.Repeat((byte)255, width * height * 3).ToArray();

    /// <summary>Writes a painted picture as <paramref name="name"/>.png into <see cref="Folder"/> and returns its
    /// path; null when that is not set.</summary>
    internal static string? WritePng(byte[] rgb, int width, int height, string name)
    {
        if (Folder is not { } folder) return null;
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, name + ".png");
        using var f = File.Create(path);
        new StbImageWriteSharp.ImageWriter().WritePng(rgb, width, height, StbImageWriteSharp.ColorComponents.RedGreenBlue, f);
        return path;
    }

    /// <summary>A triangle's face, the way it is wound: out of the garment or the body, not unit.</summary>
    private static Vector3 Normal(ModelParts model, ModelPart part, int tri)
    {
        var p0 = At(model, part.Triangles[tri * 3]);
        return Vector3.Cross(At(model, part.Triangles[tri * 3 + 1]) - p0, At(model, part.Triangles[tri * 3 + 2]) - p0);
    }

    private static void Fill(Vector3[] s, float[] depth, int[] ids, int id)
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
