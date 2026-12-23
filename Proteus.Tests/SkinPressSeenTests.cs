using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Proteus.Services;
using Xunit;

namespace Proteus.Tests;

/// <summary>
/// <see cref="SkinPress.PressSeen"/>: cloth of 5 mm squares, 1 mm over a skin plate of 5 mm squares that stands 6 mm out at
/// one point. The faces are too small, and the point too far through, for the press that reads faces.
/// </summary>
public class SkinPressSeenTests
{
    private const string Cloth = "/mt_c0201e6100_top_a.mtrl";
    private const int N = 21;
    private const float Step = 0.005f, Over = 0.001f, Raised = 0.006f;
    private static readonly Vector3 Tip = new(0f, 0f, Raised);

    [Fact]
    public void A_speck_seen_through_fine_cloth_goes_behind_it()
    {
        byte[] refit = Garment(_ => true);
        var before = Read(refit);
        Assert.True(ClothView.NearTips(before, [Tip]) > 0);

        byte[]? pressed = SkinPress.PressSeen(refit, [Tip]);

        Assert.NotNull(pressed);
        var after = Read(pressed!);
        Assert.Equal(0, ClothView.NearTips(after, [Tip]));
        for (int v = 0; v < before.Positions.Length / 3; v++)
        {
            Assert.True(At(after, v).Z <= At(before, v).Z + 1e-6f);
            if (v >= N * N) Assert.Equal(At(before, v), At(after, v));
        }
    }

    [Fact]
    public void Skin_no_cloth_lies_behind_stays()
    {
        // A hole in the cloth round the point: what shows there is an opening.
        Assert.Null(SkinPress.PressSeen(Garment(p => MathF.Max(MathF.Abs(p.X), MathF.Abs(p.Y)) > 0.012f), [Tip]));
        // The point far from every nipple.
        Assert.Null(SkinPress.PressSeen(Garment(_ => true), [Tip + new Vector3(0.2f, 0f, 0f)]));
    }

    /// <param name="covered">Which squares, by their middle, the cloth covers.</param>
    private static byte[] Garment(Func<Vector3, bool> covered)
    {
        static Vector3 Point(int r, int c) => new((c - N / 2) * Step, (r - N / 2) * Step, 0f);
        List<Vector3> skin = [], cloth = [];
        List<int> skinTris = [], clothTris = [];
        for (int r = 0; r < N; r++)
            for (int c = 0; c < N; c++)
            {
                skin.Add(Point(r, c) + (r == N / 2 && c == N / 2 ? Tip : Vector3.Zero));
                cloth.Add(Point(r, c) with { Z = Over });
            }
        for (int r = 0; r + 1 < N; r++)
            for (int c = 0; c + 1 < N; c++)
            {
                int a = r * N + c;
                int[] square = [a, a + 1, a + N, a + 1, a + N + 1, a + N];
                skinTris.AddRange(square);
                if (covered(Point(r, c) + new Vector3(Step / 2f, Step / 2f, 0f))) clothTris.AddRange(square);
            }
        return SyntheticModel.BuildSurface([], Mesh(SyntheticChest.Skin, skin, skinTris), Mesh(Cloth, cloth, clothTris));
    }

    private static SyntheticModel.SurfaceMesh Mesh(string material, List<Vector3> pos, List<int> tris)
        => new(material, [.. pos], [.. pos.Select(_ => Vector3.UnitZ)], [.. pos.Select(p => new Vector2(p.X, p.Y))],
               new (string, float)[]?[pos.Count], [(0u, tris.ToArray())]);

    private static ModelParts Read(byte[] model) => ModelPartReader.Read(model)!;

    private static Vector3 At(ModelParts m, int v) => new(m.Positions[v * 3], m.Positions[v * 3 + 1], m.Positions[v * 3 + 2]);
}
