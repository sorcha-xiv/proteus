using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Proteus.Services;
using Xunit;

namespace Proteus.Tests;

/// <summary><see cref="FacePoke"/>: skin through the middle of big cloth faces, on hand-built geometry.</summary>
public class FacePokeTests
{
    // One 60 mm cloth face in the z = 0 plane.
    private static readonly FacePoke.Face Cloth = new("1.0", new(-0.03f, -0.02f, 0f), new(0.03f, -0.02f, 0f), new(0f, 0.03f, 0f));

    /// <summary>Skin 4 mm under the cloth, facing it, on a 5 mm grid.</summary>
    private static List<FacePoke.SkinPoint> SkinUnder()
    {
        var skin = new List<FacePoke.SkinPoint>();
        for (float x = -0.04f; x <= 0.04f; x += 0.005f)
        for (float y = -0.03f; y <= 0.04f; y += 0.005f)
            skin.Add(new(new(x, y, -0.004f), Vector3.UnitZ));
        return skin;
    }

    [Fact]
    public void Skin_rising_through_the_middle_is_one_poke_at_its_depth()
    {
        var skin = SkinUnder();
        skin.Add(new(new(0f, 0f, 0.0035f), Vector3.UnitZ));

        var poke = Assert.Single(FacePoke.Find([Cloth], skin));
        Assert.Equal(0.0035f, poke.Depth, 5);
        Assert.Equal("1.0", poke.Part);
    }

    [Fact]
    public void Skin_under_the_cloth_is_no_poke()
        => Assert.Empty(FacePoke.Find([Cloth], SkinUnder()));

    [Fact]
    public void A_cleft_wall_nearest_the_face_neither_flips_it_nor_counts()
    {
        // The wall of a cleft the cloth bridges, nearer the face's centre than any other skin and on its far side. Taking
        // the outer side as away from the nearest skin point read every point under the cloth as 4 mm through.
        var skin = SkinUnder();
        skin.Add(new(new(0f, 0.003f, 0.002f), Vector3.UnitX));

        Assert.Empty(FacePoke.Find([Cloth], skin));
    }

    [Fact]
    public void Skin_facing_away_beyond_the_cloth_does_not_count()
    {
        // The far side of something past the cloth: skin facing away from it.
        var skin = SkinUnder();
        skin.Add(new(new(0f, 0f, 0.006f), -Vector3.UnitZ));

        Assert.Empty(FacePoke.Find([Cloth], skin));
    }

    [Fact]
    public void Skin_at_a_rim_or_past_reach_does_not_count()
    {
        var skin = SkinUnder();
        skin.Add(new(new(0.028f, -0.019f, 0.003f), Vector3.UnitZ));  // at a corner
        skin.Add(new(new(0f, 0f, 0.012f), Vector3.UnitZ));           // 12 mm out: another surface

        Assert.Empty(FacePoke.Find([Cloth], skin));
    }

    [Fact]
    public void Read_whole_skin_by_a_rim_counts()
    {
        // What the skin press reads: skin by a face's corner shows as much as skin through its middle.
        var skin = SkinUnder();
        skin.Add(new(new(0.028f, -0.019f, 0.003f), Vector3.UnitZ));

        Assert.Empty(FacePoke.Find([Cloth], skin));
        Assert.Equal(0.003f, Assert.Single(FacePoke.Find([Cloth], skin, whole: true)).Depth, 5);
    }

    [Fact]
    public void Near_a_nipple_skin_reads_deeper()
    {
        // A Puffy nipple 15 mm through: past Reach, it reads only within NippleReach of a located tip.
        var skin = SkinUnder();
        skin.Add(new(new(0f, 0f, 0.015f), Vector3.UnitZ));

        Assert.Empty(FacePoke.Find([Cloth], skin));
        Assert.Empty(FacePoke.Find([Cloth], skin, nipples: [new Vector3(0.2f, 0f, 0f)]));
        Assert.Equal(0.015f, Assert.Single(FacePoke.Find([Cloth], skin, nipples: [new Vector3(0f, 0f, 0.015f)])).Depth, 5);
    }

    [Fact]
    public void A_face_under_the_skin_is_no_poke()
    {
        // A lining or a hem tucked into the thigh: every corner 3 mm under the skin, which is drawn over it.
        var skin = new List<FacePoke.SkinPoint>();
        for (float x = -0.04f; x <= 0.04f; x += 0.005f)
        for (float y = -0.03f; y <= 0.04f; y += 0.005f)
            skin.Add(new(new(x, y, 0.003f), Vector3.UnitZ));
        Assert.Empty(FacePoke.Find([Cloth], skin));

        // Laid on the skin, its corners half a millimetre under: skin 3 mm through its middle still counts.
        var laid = SkinUnder().Select(s => s with { At = s.At + new Vector3(0f, 0f, 0.0045f) }).ToList();
        laid.Add(new(new(0f, 0f, 0.003f), Vector3.UnitZ));
        Assert.Equal(0.003f, Assert.Single(FacePoke.Find([Cloth], laid)).Depth, 5);
    }

    [Fact]
    public void Small_faces_are_left_out()
    {
        var small = new FacePoke.Face("1.0", new(-0.005f, -0.004f, 0f), new(0.005f, -0.004f, 0f), new(0f, 0.006f, 0f));
        var skin = SkinUnder();
        skin.Add(new(new(0f, 0f, 0.002f), Vector3.UnitZ));

        Assert.Empty(FacePoke.Find([small], skin));
    }

    [Fact]
    public void Small_faces_read_as_small_count_only_shallow_skin()
    {
        var small = new FacePoke.Face("1.0", new(-0.005f, -0.004f, 0f), new(0.005f, -0.004f, 0f), new(0f, 0.006f, 0f));
        var shallow = SkinUnder();
        shallow.Add(new(new(0f, 0f, 0.0003f), Vector3.UnitZ));
        Assert.Equal(0.0003f, Assert.Single(FacePoke.Find([small], shallow, small: true)).Depth, 5);

        // Deeper than SmallReach through so small a face is another surface, such as an open rim beside it.
        var deep = SkinUnder();
        deep.Add(new(new(0f, 0f, 0.005f), Vector3.UnitZ));
        Assert.Empty(FacePoke.Find([small], deep, small: true));
    }
}
