using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Proteus.Services;
using Xunit;

namespace Proteus.Tests;

/// <summary>
/// <see cref="SkinPress.BetweenCorners"/>: a strap 4 mm wide, 0.5 mm over a skin plate of 25 mm squares, crosses the middle
/// of the edge between two skin points the new body raises 1 mm, so the skin comes through it with no skin point under it.
/// </summary>
public class SkinPressBetweenCornersTests
{
    private const string Cloth = "/mt_c0201e6100_top_a.mtrl";
    private const int N = 5;
    private const float Step = 0.025f;
    private const float Raised = 0.001f;

    [Fact]
    public void Skin_through_a_strap_between_its_corners_goes_behind_it()
    {
        var authored = Garment(raised: 0f, strap: 0.0005f);
        var refit = Garment(raised: Raised, strap: 0.0005f);
        Assert.Null(SkinPress.Press(refit));

        var pressed = SkinPress.BetweenCorners(refit, Read(authored));

        Assert.NotNull(pressed);
        var (before, after) = (Read(refit), Read(pressed!));
        Assert.True(StrapHeight(before) < -0.0004f);
        Assert.True(StrapHeight(after) > 0f);
        for (int v = 0; v < before.Positions.Length / 3; v++)
        {
            Assert.True(Z(after, v) <= Z(before, v) + 1e-6f);
            if (v >= N * N) Assert.Equal(Z(before, v), Z(after, v));
        }
    }

    [Fact]
    public void Cloth_its_author_had_under_the_skin_stays_there()
        => Assert.Null(SkinPress.BetweenCorners(Garment(Raised, strap: 0.0005f), Read(Garment(0f, strap: -0.0005f))));

    [Theory]
    [InlineData(1u, 2u, true)]    // stockings drawn instead of the bare leg, as "Cowkini"'s are
    [InlineData(1u, 0u, false)]   // skin drawn whether the cloth is or not
    [InlineData(1u, 1u, false)]   // skin drawn with it
    public void Cloth_level_with_skin_drawn_instead_of_it_goes_back_over(uint cloth, uint skin, bool pressed)
    {
        var after = SkinPress.BetweenCorners(Garment(Raised, strap: 0f), Read(Garment(0f, strap: 0f, masks: (cloth, skin))));
        Assert.Equal(pressed, after != null);
        if (after != null) Assert.True(StrapHeight(Read(after)) > 0f);
    }

    [Theory]
    [InlineData(1u, 2u, true)]    // the thigh swells over the stocking's band only while the stocking is off
    [InlineData(1u, 0u, false)]
    public void Cloth_partly_under_skin_drawn_instead_of_it_goes_back_over(uint cloth, uint skin, bool pressed)
    {
        var authored = Garment(0f, strap: 0f, masks: (cloth, skin), tucked: 0.0005f);
        var after = SkinPress.BetweenCorners(Garment(Raised, strap: 0f, tucked: 0.0005f), Read(authored));
        Assert.Equal(pressed, after != null);
        if (after != null) Assert.True(StrapHeight(Read(after)) > 0f);
    }

    [Fact]
    public void An_open_skin_edge_stays()
        => Assert.Null(SkinPress.BetweenCorners(Garment(Raised, strap: 0.0005f, row: 0), Read(Garment(0f, strap: 0.0005f, row: 0))));

    /// <param name="row">The row of skin points the strap crosses and whose middle two the body raises; the first is the
    /// plate's open edge.</param>
    /// <param name="masks">The strap's and the skin's attributes, two custom switches.</param>
    /// <param name="tucked">How far the strap lies lower than two more beside it, which stay at <paramref name="strap"/>.</param>
    private static byte[] Garment(float raised, float strap, int row = N / 2, (uint Cloth, uint Skin) masks = default, float tucked = 0f)
    {
        var skin = new List<Vector3>();
        var tris = new List<int>();
        for (int r = 0; r < N; r++)
            for (int c = 0; c < N; c++)
                skin.Add(new Vector3(c * Step, r * Step, r == row && c is 1 or 2 ? raised : 0f));
        for (int r = 0; r + 1 < N; r++)
            for (int c = 0; c + 1 < N; c++)
            {
                int a = r * N + c;
                tris.AddRange([a, a + 1, a + N, a + 1, a + N + 1, a + N]);
            }
        float x = 1.5f * Step, y = row * Step;
        List<Vector3> band = [];
        List<int> faces = [];
        for (int s = 0; s < (tucked > 0f ? 3 : 1); s++)
        {
            float z = s == 0 ? strap - tucked : strap, low = y + s * 0.004f;
            faces.AddRange([.. new[] { 0, 1, 2, 0, 2, 3 }.Select(i => band.Count + i)]);
            band.AddRange([new(x - 0.002f, low, z), new(x + 0.002f, low, z), new(x + 0.002f, low + 0.003f, z), new(x - 0.002f, low + 0.003f, z)]);
        }
        return SyntheticModel.BuildSurface(masks == default ? [] : ["atrx_stockings", "atrx_legs"],
            Mesh(SyntheticChest.Skin, skin, tris, masks.Skin), Mesh(Cloth, band, faces, masks.Cloth));
    }

    /// <summary>The least the strap's points stand over the skin.</summary>
    private static float StrapHeight(ModelParts m)
    {
        var skin = new BodySurface(m, 0.01f);
        return Enumerable.Range(N * N, 4).Min(v =>
        {
            var p = new Vector3(m.Positions[v * 3], m.Positions[v * 3 + 1], m.Positions[v * 3 + 2]);
            Assert.True(skin.Nearest(p, 0.01f, out var hit));
            return Vector3.Dot(p - hit.Point, hit.Normal);
        });
    }

    private static SyntheticModel.SurfaceMesh Mesh(string material, List<Vector3> pos, List<int> tris, uint mask = 0u)
        => new(material, [.. pos], [.. pos.Select(_ => Vector3.UnitZ)], [.. pos.Select(p => new Vector2(p.X, p.Y))],
               new (string, float)[]?[pos.Count], [(mask, tris.ToArray())]);

    private static ModelParts Read(byte[] model) => ModelPartReader.Read(model)!;

    private static float Z(ModelParts m, int v) => m.Positions[v * 3 + 2];
}
