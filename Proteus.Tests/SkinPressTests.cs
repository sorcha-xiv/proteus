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

    [Fact]
    public void Cup_presses_only_its_own_torso_even_where_the_copies_coincide()
    {
        var bytes = SwitchedModel();
        var before = ModelPartReader.Read(bytes)!;
        var torso = BodyRetarget.SwitchedSkin(before, "_top");
        Assert.NotNull(torso);
        Assert.Contains("atr_tv_d", torso.Bare);
        Assert.Contains("atr_tv_c", torso.Covered);

        var pressed = SkinPress.Press(bytes, pair: torso);
        Assert.NotNull(pressed);
        var after = ModelPartReader.Read(pressed.Model)!;
        Assert.Empty(FacePoke.Find(BodyRetarget.Without(after, torso.Bare), whole: true));
        Assert.Equal(FacePoke.SkinOf(BodyRetarget.Without(before, torso.Covered)),
                     FacePoke.SkinOf(BodyRetarget.Without(after, torso.Covered)));
    }

    [Fact]
    public void A_shared_detail_inside_a_skin_triangle_clears_both_torsos_without_moving_the_detail()
    {
        // No skin vertex projects onto this tiny face. Only the reverse check can see it.
        Vector3[] plane = [new(-Step, -Step, 0), new(Step, -Step, 0), new(0, Step, 0)];
        var cut = Mesh(SyntheticChest.Skin, plane, []);
        var full = Mesh(SyntheticChest.Skin, [.. plane, new(0, -2 * Step, 0)], []);
        var cup = Mesh(Cloth, [.. plane.Select(p => p + Vector3.UnitZ * Lift)], []);
        var detail = Mesh(Cloth, [new(-Lift, 0, -0.003f), new(Lift, 0, -0.003f), new(0, Lift, -0.003f)], [0, 1, 2]);
        var bytes = SyntheticModel.BuildSurface(["atr_tv_c", "atr_tv_d"],
            cut with { Submeshes = [(1u, [0, 1, 2])] },
            full with { Submeshes = [(2u, [0, 1, 2, 0, 3, 1])] },
            cup with { Submeshes = [(1u, [0, 1, 2])] }, detail);
        var before = ModelPartReader.Read(bytes)!;
        var torso = BodyRetarget.SwitchedSkin(before, "_top");
        Assert.NotNull(torso);
        Assert.Empty(FacePoke.Find(before, whole: true, small: true));

        var pressed = SkinPress.Press(bytes, pair: torso);
        Assert.NotNull(pressed);
        var after = ModelPartReader.Read(pressed.Model)!;
        Assert.Equal(FacePoke.ClothOf(before), FacePoke.ClothOf(after));
        foreach (var off in new[] { torso.Bare, torso.Covered })
        {
            var skin = FacePoke.SkinOf(BodyRetarget.Without(after, off));
            Assert.Equal(3, skin.Count(p => p.At.Z < -0.003f));
        }
    }

    [Theory]
    [InlineData(0, 0f)] // No cloth switch.
    [InlineData(3, 0f)] // Cloth requires both switches.
    [InlineData(1, 0.1f)] // Unrelated skin pieces.
    [InlineData(2, 0f)] // Cloth is paired with the larger skin.
    public void Independent_switches_do_not_prevent_a_skin_swap(int clothMask, float offset)
        => Assert.Null(BodyRetarget.SwitchedSkin(ModelPartReader.Read(SwitchedModel((uint)clothMask, offset))!, "_top"));

    [Fact]
    public void Equally_detailed_torsos_shaped_under_the_bra_still_switch()
    {
        var before = ModelPartReader.Read(SwitchedModel(offset: 0.0001f, sameSize: true))!;
        Assert.False(BodyRetarget.SwitchedSkin(before, "_top")?.Cutout);
    }

    [Fact]
    public void Stockings_can_add_skin_under_the_band_without_pressing_the_bare_leg()
    {
        var bytes = SwitchedModel(clothMask: 2, legs: true);
        var before = ModelPartReader.Read(bytes)!;
        var pair = BodyRetarget.SwitchedSkin(before, "_dwn");
        Assert.NotNull(pair);
        Assert.False(pair.Cutout);
        Assert.Contains("atr_dv_d", pair.Covered);
        Assert.Null(BodyRetarget.SwitchedSkin(before, "_top"));

        var pressed = SkinPress.Press(bytes, pair: pair);
        Assert.NotNull(pressed);
        var after = ModelPartReader.Read(pressed.Model)!;
        Assert.Empty(FacePoke.Find(BodyRetarget.Without(after, pair.Bare), whole: true));
        Assert.Equal(FacePoke.SkinOf(BodyRetarget.Without(before, pair.Covered)),
                     FacePoke.SkinOf(BodyRetarget.Without(after, pair.Covered)));
    }

    [Fact]
    public void A_band_crossing_between_skin_corners_moves_only_the_covered_shape()
    {
        // Two narrow strips at right angles. No skin corner projects onto the band, and no
        // band corner is close enough to the skin to be caught by the reverse check.
        Vector3[] strip = [new(-0.03f, -Lift, 0), new(0.03f, -Lift, 0), new(-0.03f, Lift, 0), new(0.03f, Lift, 0)];
        int[] indices = [0, 1, 2, 1, 3, 2];
        var skin = Mesh(SyntheticChest.Skin, strip, []);
        var band = Mesh(Cloth, [.. strip.Select(p => new Vector3(-p.Y, p.X, -Lift / 2))], []);
        var bytes = SyntheticModel.BuildSurface(["atr_dv_b", "atr_dv_c"],
            skin with { Submeshes = [(1u, indices)] }, skin with { Submeshes = [(2u, indices)] },
            band with { Submeshes = [(1u, indices)] });
        var before = ModelPartReader.Read(bytes)!;
        var pair = BodyRetarget.SwitchedSkin(before, "_dwn");
        Assert.NotNull(pair);
        var on = BodyRetarget.Without(before, pair.Bare);
        Assert.Empty(FacePoke.Find(on, whole: true, small: true));
        Assert.Equal(0f, VariantClearance.Measure(on, pair));
        Assert.NotEmpty(Interior(on));

        var pressed = SkinPress.Press(bytes, pair: pair);
        Assert.NotNull(pressed);
        var after = ModelPartReader.Read(pressed.Model)!;
        Assert.Empty(Interior(BodyRetarget.Without(after, pair.Bare)));
        Assert.Equal(FacePoke.SkinOf(BodyRetarget.Without(before, pair.Covered)),
                     FacePoke.SkinOf(BodyRetarget.Without(after, pair.Covered)));

        static List<FacePoke.Poke> Interior(ModelParts m)
            => FacePoke.Find(FacePoke.ClothOf(m), FacePoke.SkinOf(m, interior: true), whole: true, small: true);
    }

    [Fact]
    public void A_press_that_would_turn_a_skin_face_keeps_its_fixed_edge()
    {
        var plate = Mesh(SyntheticChest.Skin, [new(-Step, 0, 0), new(Step, 0, 0), new(0, Step, 0)], [0, 1, 2]);
        var model = ModelPartReader.Read(SyntheticModel.BuildSurface([], plate))!;
        Vector3[] move = [Vector3.Zero, Vector3.Zero, new(0, -2 * Step, -Lift)];

        VariantClearance.KeepFacing(model, model, move, [0, 1]);

        Assert.Equal(Vector3.Zero, move[0]);
        Assert.Equal(Vector3.Zero, move[1]);
        Assert.True(Step + move[2].Y > 0);
        Assert.Equal(-Lift, move[2].Z);
    }

    [Fact]
    public void Variant_motion_keeps_the_open_seam_and_a_fold_free_fit()
    {
        var model = ModelPartReader.Read(SwitchedModel(sameSize: true))!;
        var pair = BodyRetarget.SwitchedSkin(model, "_top")!;
        var sets = BodyRetarget.Sets.From(model);
        var delta = new SecondSkinWriter.Vec3[sets.NodeCount];
        int edge = sets.NodeOf[0];
        delta[edge] = new(0, 0, Lift);
        var good = delta.ToArray();

        Assert.Equal(0, BodyRetarget.SmoothVariantMotion(model, pair, sets, delta));
        Assert.Equal(good, delta);

        delta[sets.NodeOf[3]] = new(0, -Step * 1.2f, 0);
        int folded = BodyRetarget.FoldedTriangles(sets, delta);
        Assert.True(folded > 0);
        Assert.True(BodyRetarget.SmoothVariantMotion(model, pair, sets, delta) < folded);
        Assert.Equal(good[edge], delta[edge]);
    }

    private static byte[] SwitchedModel(uint clothMask = 1, float offset = 0f, bool sameSize = false, bool legs = false)
    {
        Vector3[] points = [new(-Step, -Step, 0), new(Step, -Step, 0), new(0, Step, 0), new(0, 0, 0.004f)];
        int[] triangles = [0, 1, 3, 1, 2, 3, 2, 0, 3];
        var cut = Mesh(SyntheticChest.Skin, points, []);
        var full = Mesh(SyntheticChest.Skin, [.. points.Select(p => p + Vector3.UnitX * offset), new(0, -2 * Step, 0)], []);
        var cup = Mesh(Cloth, [new(-0.03f, -0.025f, Lift), new(0.03f, -0.025f, Lift), new(0, 0.035f, Lift)], []);
        return SyntheticModel.BuildSurface(legs ? ["atr_dv_c", "atr_dv_d"] : ["atr_tv_c", "atr_tv_d"],
            cut with { Submeshes = [(1u, triangles)] },
            full with { Submeshes = [(2u, sameSize ? triangles : [.. triangles, 0, 4, 1])] },
            cup with { Submeshes = [(clothMask, [0, 1, 2])] });
    }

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
