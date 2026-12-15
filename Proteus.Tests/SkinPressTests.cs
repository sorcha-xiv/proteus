using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Proteus.Services;
using Xunit;

namespace Proteus.Tests;

/// <summary>
/// <see cref="SkinPress"/>: a refitted garment's skin pressed in under the cloth faces it comes through. The garment is
/// a skin plate 80 mm square with one vertex raised at its middle, under one cloth face 60 mm across laid 1 mm over the
/// plate, as a stocking band's coarse face lies over a rounder thigh.
/// </summary>
public class SkinPressTests
{
    private const string Cloth = "/mt_c0201e6100_top_a.mtrl";
    private const int N = 9;
    private const float Step = 0.01f;
    private const float Lift = 0.001f;
    private static readonly int Middle = N / 2 * N + N / 2;

    [Fact]
    public void Skin_through_a_face_goes_behind_it_and_nothing_else_comes_out()
    {
        var model = Garment(bump: 0.004f);
        var before = ModelPartReader.Read(model)!;
        Assert.Equal(0.003f, Assert.Single(FacePoke.Find(before)).Depth, 4);

        var pressed = SkinPress.Press(model);

        Assert.NotNull(pressed);
        var after = ModelPartReader.Read(pressed!.Model)!;
        Assert.Empty(FacePoke.Find(after));
        Assert.True(pressed.Left < SkinPress.Floor);
        Assert.Equal(0.0035f, pressed.Deepest, 4);
        Assert.True(Z(after, Middle) < Lift - SkinPress.Margin + 1e-5f);
        // Skin only goes in, and the cloth stays where it was.
        for (int v = 0; v < before.Positions.Length / 3; v++)
        {
            Assert.True(Z(after, v) <= Z(before, v) + 1e-6f);
            if (v >= N * N) Assert.Equal(Z(before, v), Z(after, v));
        }
    }

    [Fact]
    public void Skin_through_by_less_than_the_fine_floor_is_left()
        => Assert.Null(SkinPress.Press(Garment(bump: Lift + SkinPress.FineFloor * 0.6f)));

    [Fact]
    public void Skin_just_through_goes_behind_in_the_fine_pass()
    {
        // 0.3 mm through, under the main press's floor: a stocking drawn flush with the skin shows it.
        var pressed = SkinPress.Press(Garment(bump: Lift + 0.0003f));

        Assert.NotNull(pressed);
        var after = ModelPartReader.Read(pressed!.Model)!;
        Assert.Empty(FacePoke.Find(after, small: true));
        Assert.True(Z(after, Middle) < Lift - SkinPress.Margin + 1e-5f);
    }

    [Fact]
    public void Skin_sewn_to_cloth_stays()
        => Assert.Null(SkinPress.Press(Garment(bump: 0.004f, sewn: true)));

    /// <param name="sewn">A second, small cloth face has a corner on the raised vertex: a hem sewn to the skin there.</param>
    private static byte[] Garment(float bump, bool sewn = false)
    {
        var pos = new List<Vector3>();
        var tris = new List<int>();
        for (int r = 0; r < N; r++)
            for (int c = 0; c < N; c++)
                pos.Add(new Vector3((c - N / 2) * Step, (r - N / 2) * Step, r * N + c == Middle ? bump : 0f));
        for (int r = 0; r + 1 < N; r++)
            for (int c = 0; c + 1 < N; c++)
            {
                int a = r * N + c;
                tris.AddRange([a, a + 1, a + N, a + 1, a + N + 1, a + N]);
            }
        var meshes = new List<SyntheticModel.SurfaceMesh>
        {
            Mesh(SyntheticChest.Skin, pos, tris),
            Mesh(Cloth, [new(-0.03f, -0.025f, Lift), new(0.03f, -0.025f, Lift), new(0f, 0.035f, Lift)], [0, 1, 2]),
        };
        if (sewn)
            meshes.Add(Mesh(Cloth, [pos[Middle], pos[Middle] + new Vector3(0.004f, 0f, 0f), pos[Middle] + new Vector3(0f, 0.004f, 0f)],
                            [0, 1, 2]));
        return SyntheticModel.BuildSurface([], [.. meshes]);
    }

    private static SyntheticModel.SurfaceMesh Mesh(string material, IReadOnlyList<Vector3> pos, List<int> tris)
        => new(material, [.. pos], [.. pos.Select(_ => Vector3.UnitZ)], [.. pos.Select(p => new Vector2(p.X + 0.5f, p.Y + 0.5f))],
               new (string, float)[]?[pos.Count], [(0u, tris.ToArray())]);

    private static float Z(ModelParts m, int v) => m.Positions[v * 3 + 2];
}
