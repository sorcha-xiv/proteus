using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Proteus.Services;
using Xunit;
using static Proteus.Tests.SkinTuckSheet;

namespace Proteus.Tests;

/// <summary>
/// Holes the author never made (see <c>BodyRetarget.SealedHoles</c>): the new body stands further off the author's laid
/// skin than the cut reaches, inside skin the author drew whole and under cloth. RueXB+ Puffy's nipples, 18 mm proud, under
/// a bra made on Rue+'s flat chest were cut out, and the game drew them as empty space through the lace. Drawn, laid flat.
/// </summary>
public partial class BodyRetargetTests
{
    /// <summary>
    /// A garment whose skin is a coarse grid over rows 4-13 (corners at rows 4, 7, 10 and 13, columns 0, 2, 4, 6, 8: chord
    /// 36 mm, so the cut allows 7.2 mm) at z = 0, with cloth over rows <paramref name="clothFrom"/>-<paramref name="clothTo"/>
    /// standing <paramref name="clothZ"/> off (10 mm).
    /// </summary>
    /// <param name="hole">The author deleted the skin over rows 7-10, columns 2-6: right over the bump.</param>
    /// <param name="coarse">The skin is two triangles, 120 mm across, instead.</param>
    /// <param name="switched">The cloth is a part the wearer's settings may hide.</param>
    /// <param name="facing">The way the skin's vertices say it faces; +Z, the way it does, by default.</param>
    /// <param name="back">The garment closes round the body: its far side stands 100 mm behind, facing away.</param>
    private static byte[] BraOverFlatSkin(bool hole = false, int clothFrom = 2, int clothTo = Rows - 1, float clothZ = 0.01f,
                                          bool coarse = false, bool switched = false, Vector3? facing = null,
                                          bool back = false, bool lined = false)
    {
        int[] cols = coarse ? [0, 8] : [0, 2, 4, 6, 8];
        int[] rows = coarse ? [4, 13] : [4, 7, 10, 13];
        var pos = rows.SelectMany(r => cols.Select(c => new Vector3(X(c), Y(r), 0f))).ToList();
        var tris = new List<int>();
        for (int j = 0; j + 1 < rows.Length; j++)
            for (int k = 0; k + 1 < cols.Length; k++)
            {
                if (hole && j == 1 && k is 1 or 2) continue;
                int a = j * cols.Length + k, b = a + 1, d = a + cols.Length, e = d + 1;
                tris.AddRange([a, b, e, a, e, d]);
            }
        var skin = new SyntheticModel.SurfaceMesh(Skin, [.. pos], [.. pos.Select(_ => facing ?? Vector3.UnitZ)],
                                                  [.. pos.Select(_ => Vector2.Zero)],
                                                  [.. pos.Select(_ => ((string, float)[]?)[("j_sebo_c", 1f)])],
                                                  [(0u, [.. tris])]);
        var cpos = new List<Vector3>();
        for (int r = clothFrom; r <= clothTo; r++)
            for (int c = 0; c < Columns; c++) cpos.Add(new Vector3(X(c), Y(r), clothZ));
        var ctris = new List<int>();
        for (int r = 0; r < clothTo - clothFrom; r++)
            for (int c = 0; c + 1 < Columns; c++)
            {
                int a = r * Columns + c, b = a + 1, d = a + Columns, e = d + 1;
                ctris.AddRange([a, b, e, a, e, d]);
            }
        int front = cpos.Count;
        if (back)
        {
            foreach (float y in new[] { 0.8f, 1.4f })
                foreach (float x in new[] { -0.3f, 0.3f }) cpos.Add(new Vector3(x, y, -0.1f));
            ctris.AddRange([front, front + 3, front + 1, front, front + 2, front + 3]);
        }
        if (lined)
        {
            // The reverse of a second layer 0.1 mm before the cloth, nearer the viewer than the outside behind it.
            int over = cpos.Count, sheet = (clothTo - clothFrom) * (Columns - 1) * 6;
            cpos.AddRange(cpos.Take(front).Select(p => p + new Vector3(0f, 0f, 0.0001f)).ToList());
            ctris.AddRange(ctris.Take(sheet).Chunk(3).SelectMany(t => new[] { t[0] + over, t[2] + over, t[1] + over }).ToList());
        }
        var cloth = new SyntheticModel.SurfaceMesh(Cloth, [.. cpos], [.. cpos.Select((_, i) => i < front ? Vector3.UnitZ : -Vector3.UnitZ)],
                                                   [.. cpos.Select(_ => Vector2.Zero)],
                                                   [.. cpos.Select(_ => ((string, float)[]?)[("j_sebo_c", 1f)])],
                                                   [(switched ? 1u : 0u, [.. ctris])]);
        return SyntheticModel.BuildSurface(switched ? ["atr_tv_b"] : [], skin, cloth);
    }

    /// <summary>The body: the grid with rows 8-9, columns 3-5 standing 16 mm out, through the cloth 10 mm off: a nipple
    /// far prouder than the flat chest the garment was made on.</summary>
    private static byte[] NippleBody(float proud = 0.016f) => Body(z: (r, c) => r is 8 or 9 && c is >= 3 and <= 5 ? proud : 0f);

    private static (byte[] Model, BodyRetarget.SwapReport Report) SwapNipple(byte[] garment, bool sealedHoles = true,
                                                                             string? tuckSlot = null, float proud = 0.016f,
                                                                             bool drawUncut = false)
    {
        BodyRetarget.SwapReport report = default;
        var model = BodyRetarget.WithTuning(new BodyRetarget.Tuning(NoSealedHoles: !sealedHoles), () => BodyRetarget.Rebuild(
            garment, [SkinTuckSheet.Resized(NippleBody(proud))], swapSkin: true, weights: null, out report, cutHidden: true,
            tuckSlot: tuckSlot, drawUncut: drawUncut));
        Assert.NotNull(model);
        return (model!, report);
    }

    /// <summary>The drawn skin's corners standing off the plane, and its triangles wound away from +Z.</summary>
    private static (float Proudest, int Turned) DrawnSkin(byte[] model)
    {
        var read = ModelPartReader.Read(model)!;
        Vector3 P(int v) => new(read.Positions[v * 3], read.Positions[v * 3 + 1], read.Positions[v * 3 + 2]);
        var skin = read.Parts.Where(p => p.Island < 0 && SecondSkinWriter.IsBodySkinMaterial(p.Material)).ToList();
        float proudest = skin.SelectMany(p => p.Triangles).Max(v => P(v).Z);
        int turned = skin.Sum(p => Enumerable.Range(0, p.Triangles.Length / 3).Count(t =>
            Vector3.Cross(P(p.Triangles[t * 3 + 1]) - P(p.Triangles[t * 3]), P(p.Triangles[t * 3 + 2]) - P(p.Triangles[t * 3])).Z <= 0f));
        return (proudest, turned);
    }

    [Fact]
    public void A_nipple_the_author_never_cut_is_drawn_laid_flat_under_the_cloth()
    {
        var now = SwapNipple(BraOverFlatSkin());
        var before = SwapNipple(BraOverFlatSkin(), sealedHoles: false);
        // The bump's four triangles: cut before, drawn now. The rows below the author's skin stay cut either way.
        Assert.False(DrawsDip(before.Model));
        Assert.Equal(before.Report.Cut - 4, now.Report.Cut);
        Assert.Equal(before.Report.Added + 4, now.Report.Added);
        Assert.DoesNotContain(DrawnRows(now.Model).Keys, r => r < 3);
        // Laid flat across the skin around it: nothing left standing through the cloth, nothing turned over, facing out.
        var (proudest, turned) = DrawnSkin(now.Model);
        Assert.True(proudest < 0.001f, $"the drawn nipple still stands {proudest * 1000:0.0} mm out");
        Assert.Equal(0, turned);
        // The laid skin and the ring holding it face out, as the plane does: none keeps the nipple's sideways normal.
        var read = ModelPartReader.Read(now.Model)!;
        foreach (var part in read.Parts.Where(p => p.Island < 0 && SecondSkinWriter.IsBodySkinMaterial(p.Material)))
            foreach (int v in part.Triangles.Where(v => MathF.Abs(read.Positions[v * 3]) <= Step * 2.5f
                                                      && read.Positions[v * 3 + 1] is > 1.065f and < 1.105f))
                Assert.True(read.Normals[v * 3 + 2] > 0.99f, $"a vertex at {read.Positions[v * 3]:0.000},{read.Positions[v * 3 + 1]:0.000} faces {read.Normals[v * 3]:0.00},{read.Normals[v * 3 + 1]:0.00},{read.Normals[v * 3 + 2]:0.00}");
    }

    [Fact]
    public void A_hole_the_author_cut_over_the_nipple_stays_cut()
    {
        var now = SwapNipple(BraOverFlatSkin(hole: true));
        var before = SwapNipple(BraOverFlatSkin(hole: true), sealedHoles: false);
        Assert.Equal(before.Model, now.Model);
        Assert.Equal(before.Report.Cut, now.Report.Cut);
    }

    [Fact]
    public void A_nipple_laid_flat_through_tighter_cloth_goes_on_back_behind_it()
    {
        // The cloth 2 mm into the skin round the hole: laid flat across the ring, the nipple would still stand through it,
        // where the old cut left nothing to see. It goes on back to half a millimetre behind the cloth.
        var now = SwapNipple(BraOverFlatSkin(clothZ: -0.002f));
        Assert.True(DrawsDip(now.Model), "the bump was left cut: the test checks nothing");
        var read = ModelPartReader.Read(now.Model)!;
        var laid = read.Parts.Where(p => p.Island < 0 && SecondSkinWriter.IsBodySkinMaterial(p.Material))
                       .SelectMany(p => p.Triangles).Distinct()
                       .Where(v => MathF.Abs(read.Positions[v * 3]) <= Step * 1.5f && read.Positions[v * 3 + 1] is > 1.075f and < 1.095f)
                       .Select(v => read.Positions[v * 3 + 2]).ToList();
        Assert.Equal(6, laid.Count);
        Assert.All(laid, z => Assert.InRange(z, -0.0026f, -0.0024f));
        Assert.Equal(0, DrawnSkin(now.Model).Turned);
    }

    [Fact]
    public void A_nipple_in_the_open_stays_cut()
    {
        // Cloth below the author's skin only, and a bump far prouder than its 36 mm triangles could sag: the body's own detail.
        var now = SwapNipple(BraOverFlatSkin(clothFrom: 0, clothTo: 3));
        var before = SwapNipple(BraOverFlatSkin(clothFrom: 0, clothTo: 3), sealedHoles: false);
        Assert.False(DrawsDip(before.Model), "the bump was not cut: the test checks nothing");
        Assert.Equal(before.Model, now.Model);
    }

    [Fact]
    public void A_rounder_body_out_of_coarse_skin_in_the_open_is_drawn_as_it_stands()
    {
        // 14 mm out of 120 mm triangles: a thigh rounder than the one the garment was made on, past the cut's 12 mm.
        var garment = BraOverFlatSkin(clothFrom: 0, clothTo: 3, coarse: true);
        var now = SwapNipple(garment, proud: 0.014f);
        var before = SwapNipple(garment, sealedHoles: false, proud: 0.014f);
        Assert.False(DrawsDip(before.Model), "the bump was not cut: the test checks nothing");
        Assert.Equal(before.Report.Cut - 4, now.Report.Cut);
        Assert.Equal(before.Report.Added + 4, now.Report.Added);
        Assert.Equal(0.014f, DrawnSkin(now.Model).Proudest, 4);   // nothing laid flat
    }

    [Theory]
    [InlineData(3)]   // cloth below the author's skin only: the dip lies in the open
    [InlineData(8)]   // cloth up to the dip's lower half: a cup's edge crossing the skin round it
    public void A_body_further_in_than_the_authors_skin_is_drawn_as_it_stands(int clothTo)
    {
        // 16 mm behind 36 mm triangles, past what they could sag: a breast lying further in than the one the skin was made on.
        var garment = BraOverFlatSkin(clothFrom: 0, clothTo: clothTo);
        var now = SwapNipple(garment, proud: -0.016f, drawUncut: true);
        var before = SwapNipple(garment, sealedHoles: false, proud: -0.016f);
        Assert.False(DrawsDip(before.Model), "the dip was not cut: the test checks nothing");
        Assert.Equal(before.Model, SwapNipple(garment, proud: -0.016f).Model);   // every other refit keeps the cut
        Assert.Equal(before.Report.Cut - 4, now.Report.Cut);
        Assert.Equal(before.Report.Added + 4, now.Report.Added);
        var read = ModelPartReader.Read(now.Model)!;
        float deepest = read.Parts.Where(p => p.Island < 0 && SecondSkinWriter.IsBodySkinMaterial(p.Material))
                            .SelectMany(p => p.Triangles).Min(v => read.Positions[v * 3 + 2]);
        Assert.Equal(-0.016f, deepest, 4);   // nothing laid flat
    }

    [Fact]
    public void A_dip_the_author_cut_out_stays_cut()
    {
        var garment = BraOverFlatSkin(hole: true, clothFrom: 0, clothTo: 3);
        Assert.Equal(SwapNipple(garment, sealedHoles: false, proud: -0.016f).Model, SwapNipple(garment, proud: -0.016f, drawUncut: true).Model);
    }

    [Theory]
    [InlineData(3, 0.04f, 0.04f)]     // a fuller breast, far out of skin made on a smaller one
    [InlineData(3, 0.016f, 0.016f)]   // cloth below the author's skin only: nothing for the nipple to come through
    [InlineData(8, 0.016f, 0f)]       // cloth up to the nipple's lower half: it would stand through it, so it is laid flat
    public void A_bare_nipple_the_author_never_cut_is_drawn_for_the_refit_ipc(int clothTo, float stands, float proud)
    {
        var garment = BraOverFlatSkin(clothFrom: 0, clothTo: clothTo);
        var now = SwapNipple(garment, drawUncut: true, proud: stands);
        Assert.Equal(SwapNipple(garment, sealedHoles: false, proud: stands).Report.Cut - 4, now.Report.Cut);   // the bump's four triangles
        Assert.Equal(proud, DrawnSkin(now.Model).Proudest, 3);
        Assert.Equal(0, DrawnSkin(now.Model).Turned);
    }

    [Fact]
    public void Bare_skin_with_a_strap_just_before_part_of_it_is_drawn_as_it_stands()
    {
        // Cloth 2 mm before the bump's lower half: it covers the skin it lies over, so none of the bump comes through it.
        var garment = BraOverFlatSkin(clothFrom: 0, clothTo: 8, clothZ: 0.018f);
        var now = SwapNipple(garment, drawUncut: true);
        Assert.False(DrawsDip(SwapNipple(garment).Model), "the bump was not cut: the test checks nothing");
        Assert.True(DrawsDip(now.Model));
        Assert.Equal(0.016f, DrawnSkin(now.Model).Proudest, 4);   // nothing laid flat
    }

    [Fact]
    public void Which_side_of_the_authors_skin_the_body_stands_is_read_from_its_triangles()
    {
        // Skin laid under a lower breast keeps normals that no longer face the way it does: here they lean 100 degrees off.
        var garment = BraOverFlatSkin(clothFrom: 0, clothTo: 3, facing: new Vector3(0f, 0.985f, -0.174f));
        Assert.False(DrawsDip(SwapNipple(garment, proud: -0.016f).Model), "the dip was not cut: the test checks nothing");
        Assert.True(DrawsDip(SwapNipple(garment, proud: -0.016f, drawUncut: true).Model));
    }

    [Fact]
    public void A_nipple_under_cloth_the_wearer_can_switch_on_is_not_bare()
    {
        var garment = BraOverFlatSkin(switched: true);
        Assert.False(DrawsDip(SwapNipple(garment, drawUncut: true).Model));
    }

    [Fact]
    public void A_bare_nipple_the_author_cut_out_stays_cut()
    {
        var garment = BraOverFlatSkin(hole: true, clothFrom: 0, clothTo: 3);
        Assert.Equal(SwapNipple(garment, sealedHoles: false).Model, SwapNipple(garment, drawUncut: true).Model);
    }

    [Fact]
    public void A_hole_in_the_open_is_left_to_the_tuck_where_it_runs()
    {
        var garment = BraOverFlatSkin(clothFrom: 0, clothTo: 3, coarse: true);
        var now = SwapNipple(garment, tuckSlot: "_top", proud: 0.014f);
        var before = SwapNipple(garment, sealedHoles: false, tuckSlot: "_top", proud: 0.014f);
        Assert.Equal(before.Model, now.Model);
    }
}
