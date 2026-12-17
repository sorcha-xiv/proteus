using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using Proteus.Services;

namespace Proteus.Tests;

/// <summary>
/// A top's chest as a camera sees it: the model's own skin and cloth drawn with a depth buffer from the front and from
/// each side at three quarters, 360 px over 0.34 m (about 1 mm a pixel). <see cref="BustShowing"/> counts the skin a
/// viewer sees through the cloth near the nipples; <see cref="Write"/> saves the pictures. It measures what shows, not how
/// the refit reads it: <see cref="FacePoke"/> and <see cref="SkinPress"/> read skin points through cloth faces and missed
/// RueXB+ Puffy's areola rim standing 2-7 mm through a top made for Rue+, which these pictures showed as pink arcs. The
/// game's lighting, textures, transparency, poses and physics are not drawn.
/// </summary>
internal static class ChestRender
{
    private const int Size = 360;
    private const float Half = 0.17f;
    private static readonly float[] Angles = [-50f, 0f, 50f];

    /// <summary>How near a nipple tip skin counts for <see cref="BustShowing"/> (45 mm): the bust, without the neckline's
    /// or the cleavage's design openings.</summary>
    private const float BustReach = 0.045f;

    /// <summary>How far, in pixels, cloth must lie on every side of a skin pixel for it to show through the cloth (10,
    /// about 9 mm): a nipple or a seam poking through counts, an opening wider than that does not.</summary>
    private const int Enclosed = 10;

    private sealed record View(float[] Depth, int[] Id, List<(int Part, int Tri)> Ids);

    /// <summary>Skin pixels, over the three views, with cloth within <see cref="Enclosed"/> pixels on every side and
    /// drawn by a triangle whose centre is within <see cref="BustReach"/> of a nipple tip (the skin's most forward point
    /// on each side at chest height).</summary>
    internal static int BustShowing(ModelParts model)
    {
        var parts = model.Parts.Where(p => p.Island < 0).ToList();
        var tips = new[] { 1, -1 }
            .Select(side => FacePoke.SkinOf(model).Where(s => s.At.Y is > 1.1f and < 1.3f && s.At.X * side > 0.02f)
                                                  .Select(s => (Vector3?)s.At).MaxBy(p => p!.Value.Z))
            .OfType<Vector3>().ToList();
        if (tips.Count == 0) return 0;
        int shown = 0;
        foreach (float angle in Angles)
        {
            var view = Draw(model, parts, angle);
            bool Skin(int i) => view.Id[i] >= 0 && SecondSkinWriter.IsBodySkinMaterial(parts[view.Ids[view.Id[i]].Part].Material);
            bool Cloth(int i) => view.Id[i] >= 0 && FacePoke.IsCloth(parts[view.Ids[view.Id[i]].Part]);
            bool NearTip(int i)
            {
                var (p, t) = view.Ids[view.Id[i]];
                var c = (At(model, parts[p].Triangles[t * 3]) + At(model, parts[p].Triangles[t * 3 + 1])
                         + At(model, parts[p].Triangles[t * 3 + 2])) / 3f;
                return tips.Any(tip => Vector3.Distance(tip, c) < BustReach);
            }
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
                if (Side(1, 0) && Side(-1, 0) && Side(0, 1) && Side(0, -1) && NearTip(i)) shown++;
            }
        }
        return shown;
    }

    /// <summary>The folder <c>PROTEUS_RENDERS</c> names for what a run leaves to read; null when it is not set.</summary>
    internal static string? Folder => Environment.GetEnvironmentVariable("PROTEUS_RENDERS") is { Length: > 0 } folder ? folder : null;

    /// <summary>Writes one row per model, its three views side by side, skin pink and cloth blue, as
    /// <paramref name="name"/>.png into <see cref="Folder"/>, and returns its path; null when that is not set. A null
    /// model leaves its row blank, so the rows of two sheets line up.</summary>
    internal static string? Write(IReadOnlyList<ModelParts?> models, string name)
    {
        if (Folder is not { } folder) return null;
        Directory.CreateDirectory(folder);
        int width = Size * Angles.Length;
        var rgb = Enumerable.Repeat((byte)255, width * Size * models.Count * 3).ToArray();
        for (int row = 0; row < models.Count; row++)
        {
            if (models[row] is not { } model) continue;
            var parts = model.Parts.Where(p => p.Island < 0).ToList();
            for (int v = 0; v < Angles.Length; v++)
            {
                float a = Angles[v] * MathF.PI / 180f;
                var toCamera = new Vector3(MathF.Sin(a), 0f, MathF.Cos(a));
                var view = Draw(model, parts, Angles[v]);
                for (int y = 0; y < Size; y++)
                for (int x = 0; x < Size; x++)
                {
                    int id = view.Id[y * Size + x];
                    if (id < 0) continue;
                    var (p, t) = view.Ids[id];
                    var part = parts[p];
                    var p0 = At(model, part.Triangles[t * 3]);
                    var n = Vector3.Cross(At(model, part.Triangles[t * 3 + 1]) - p0, At(model, part.Triangles[t * 3 + 2]) - p0);
                    float shade = 0.3f + 0.7f * MathF.Abs(Vector3.Dot(Vector3.Normalize(n), toCamera));
                    var (r, g, b) = SecondSkinWriter.IsBodySkinMaterial(part.Material) ? (235, 175, 160) : (70, 105, 215);
                    int o = (((row * Size) + y) * width + v * Size + x) * 3;
                    (rgb[o], rgb[o + 1], rgb[o + 2]) = ((byte)(r * shade), (byte)(g * shade), (byte)(b * shade));
                }
            }
        }
        string path = Path.Combine(folder, name + ".png");
        using var f = File.Create(path);
        new StbImageWriteSharp.ImageWriter().WritePng(rgb, width, Size * models.Count, StbImageWriteSharp.ColorComponents.RedGreenBlue, f);
        return path;
    }

    /// <summary>The nearest triangle at each pixel of one view, by index into <see cref="View.Ids"/>; -1 for none.</summary>
    private static View Draw(ModelParts model, List<ModelPart> parts, float angle)
    {
        float a = angle * MathF.PI / 180f;
        var toCamera = new Vector3(MathF.Sin(a), 0f, MathF.Cos(a));
        var right = new Vector3(MathF.Cos(a), 0f, -MathF.Sin(a));
        var centre = ChestCentre(model);
        float cr = Vector3.Dot(centre, right);
        var view = new View(new float[Size * Size], new int[Size * Size], []);
        Array.Fill(view.Depth, float.NegativeInfinity);
        Array.Fill(view.Id, -1);
        var s = new Vector3[3];
        for (int p = 0; p < parts.Count; p++)
        {
            var part = parts[p];
            for (int t = 0; t + 2 < part.Triangles.Length; t += 3)
            {
                for (int k = 0; k < 3; k++)
                {
                    var q = At(model, part.Triangles[t + k]);
                    s[k] = new Vector3(((Vector3.Dot(q, right) - cr) / Half + 1f) * 0.5f * Size,
                                       (1f - ((q.Y - centre.Y) / Half + 1f) * 0.5f) * Size,
                                       Vector3.Dot(q, toCamera));
                }
                view.Ids.Add((p, t / 3));
                Fill(s, view, view.Ids.Count - 1);
            }
        }
        return view;
    }

    // Framed on the bust: the skin's most forward point at chest height, halfway to the body's middle.
    private static Vector3 ChestCentre(ModelParts model)
    {
        float y = 1.2f, z = 0.1f, best = float.NegativeInfinity;
        foreach (var part in model.Parts.Where(p => p.Island < 0 && SecondSkinWriter.IsBodySkinMaterial(p.Material)))
            foreach (int v in part.Triangles)
            {
                var p = At(model, v);
                if (p.Y is < 1.05f or > 1.4f || p.Z <= best) continue;
                (best, y, z) = (p.Z, p.Y, p.Z);
            }
        return new Vector3(0f, y, z * 0.5f);
    }

    private static void Fill(Vector3[] s, View view, int id)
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
            if (z <= view.Depth[i]) continue;
            view.Depth[i] = z;
            view.Id[i] = id;
        }
    }

    private static Vector3 At(ModelParts m, int v) => new(m.Positions[v * 3], m.Positions[v * 3 + 1], m.Positions[v * 3 + 2]);
}
