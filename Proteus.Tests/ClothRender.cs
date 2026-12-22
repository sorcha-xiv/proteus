using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using static Proteus.Services.ClothView;

namespace Proteus.Tests;

/// <summary>
/// The pictures the gates leave of a <see cref="ClothView"/>: <see cref="Over"/> finds the skin risen over the cloth, and
/// <see cref="Paint"/> and <see cref="WritePng"/> draw what to read.
/// </summary>
internal static class ClothRender
{
    /// <summary>How far behind a skin pixel cloth may lie for the skin to have risen over it (0.5 to 10 mm): nearer is
    /// the two drawn at one depth, farther is cloth on another fold of the body.</summary>
    private const float BeneathMin = 0.0005f, BeneathMax = 0.010f;

    /// <summary>How alike skin and the cloth beneath it must face for the skin to have risen over it (the cosine of
    /// 45 degrees): a thigh or a buttock closing over a gusset faces across it.</summary>
    private const float BeneathFacing = 0.7f;

    /// <summary>The folder <c>PROTEUS_RENDERS</c> names for what a run leaves to read; null when it is not set.</summary>
    internal static string? Folder => Environment.GetEnvironmentVariable("PROTEUS_RENDERS") is { Length: > 0 } folder ? folder : null;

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

}
