using System.Linq;
using System.Numerics;
using Proteus.Services;
using Xunit;

namespace Proteus.Tests;

/// <summary>
/// <see cref="SkinPress.FollowCloth"/>: a plate of skin rigged 0.6 to the bust bone and the rest to the chest's, its middle
/// point under a sheet of cloth.
/// </summary>
public class SkinPressFollowClothTests
{
    private const string Skin = "/mt_c0201b0001_a.mtrl", Cloth = "/mt_c0201e0001_top_a.mtrl";
    private const string Bust = "j_mune_l", Chest = "j_sebo_b", Spine = "j_sebo_a";

    /// <summary><paramref name="bone"/>'s share of the plate's middle point once followed, of its edge and of the cloth; null
    /// when nothing followed.</summary>
    /// <param name="gap">How far the cloth lies before the skin, metres; behind it when negative.</param>
    /// <param name="body">How much wider than the plate the body it was cut from is, metres each way.</param>
    /// <param name="rigs">Other weights for the cloth and the skin than the bust's and the chest's.</param>
    private static (float Middle, float[] Edge, float[] Cloth)? Followed(float gap, float cloth, string bone = Bust, string other = Chest, float body = 0f,
                                                                          ((string, float)[] Over, (string, float)[] Under)? rigs = null)
    {
        // Four triangles round the last point, their outer edges open; the skin's mesh holds the spine's bone at one corner.
        static SyntheticModel.SurfaceMesh Fan(string material, float z, (string, float)[] rig, (string, float)[] corner, float wider = 0f)
        {
            float low = -wider, high = 0.02f + wider;
            Vector3[] pos = [new(low, low, z), new(high, low, z), new(high, high, z), new(low, high, z), new(0.01f, 0.01f, z)];
            return new(material, pos, [.. pos.Select(_ => Vector3.UnitZ)], [.. pos.Select(p => new Vector2(p.X, p.Y))],
                       [.. pos.Select((_, v) => v == 0 ? corner : rig)], [(0u, [0, 1, 4, 1, 2, 4, 2, 3, 4, 3, 0, 4])]);
        }
        (string, float)[] over = rigs?.Over ?? [(Bust, cloth), (other, 1f - cloth)];
        (string, float)[] under = rigs?.Under ?? [(Bust, 0.6f), (Chest, 0.4f)];
        byte[] model = SyntheticModel.BuildSurface([], Fan(Skin, 0f, under, rigs is null ? [(Bust, 0.6f), (Spine, 0.4f)] : over), Fan(Cloth, gap, over, over));
        var whole = ModelPartReader.Read(SyntheticModel.BuildSurface([], Fan(Skin, 0f, under, under, body)))!;
        if (SkinPress.FollowCloth(model, whole) is not { } after) return null;

        var parts = ModelPartReader.Read(after)!;
        Assert.Equal(ModelPartReader.Read(model)!.Positions, parts.Positions);
        var rig = ModelSkinReader.Read(after, null, null)!;
        float[] Shares(string material, bool middle)
            => [.. parts.Parts.Single(p => p.Island < 0 && p.Material == material).Triangles.Distinct()
                        .Where(v => (parts.Positions[v * 3] is > 0.005f and < 0.015f) == middle)
                        .Select(v => BodyRetarget.Influences(rig, v).Where(i => i.Bone == bone).Sum(i => i.W))];
        return (Shares(Skin, true).Distinct().Single(), Shares(Skin, false), [.. Shares(Cloth, true), .. Shares(Cloth, false)]);
    }

    [Theory]
    [InlineData(0.0005f, 0.2f)]   // as near as the press leaves it: the cloth's share whole
    [InlineData(0.002f, 0.4f)]    // half of the way to where it lets go
    public void Skin_right_under_cloth_goes_with_the_bust_as_the_cloth_does(float gap, float expected)
    {
        var (middle, edge, cloth) = Followed(gap, cloth: 0.2f)!.Value;
        Assert.Equal(expected, middle, 2);
        Assert.All(edge, w => Assert.Equal(0.6f, w, 2));
        Assert.All(cloth, w => Assert.Equal(0.2f, w, 2));
    }

    [Fact]
    public void Skin_right_under_cloth_goes_with_the_spine_as_the_cloth_does()
    {
        // Alike on the bust, apart on the spine: a race whose spine the game draws narrower takes the cloth in alone.
        Assert.Equal(0.4f, Followed(0.0005f, cloth: 0.6f, bone: Spine, other: Spine)!.Value.Middle, 2);
        Assert.Equal(0f, Followed(0.0005f, cloth: 0.6f, bone: Chest, other: Spine)!.Value.Middle, 2);
    }

    [Fact]
    public void An_edge_the_refit_cut_under_the_cloth_goes_with_it_and_the_bodys_own_edge_stays()
    {
        Assert.All(Followed(0.0005f, cloth: 0.2f, body: 0.05f)!.Value.Edge, w => Assert.Equal(0.2f, w, 2));
        Assert.All(Followed(0.0005f, cloth: 0.2f)!.Value.Edge, w => Assert.Equal(0.6f, w, 2));
    }

    [Fact]
    public void A_bone_the_skins_mesh_lacks_leaves_the_skin_its_own_in_that_share()
    {
        // The cloth's fifth of the bust, and for its skirt's four fifths the skin's own balance: 0.2 + 0.8 * 0.6.
        Assert.Equal(0.68f, Followed(0.0005f, cloth: 0.2f, other: "j_sk_f_a_l")!.Value.Middle, 2);
    }

    [Theory]
    [InlineData(0.12f, 0.6f)]   // a gusset, rigged to both thighs: the skin keeps its own
    [InlineData(0f, 0.12f)]     // the hip, rigged to one: it goes with the cloth
    public void Skin_between_the_legs_keeps_its_thigh(float otherThigh, float expected)
    {
        ((string, float)[], (string, float)[]) rigs = ([("j_kosi", 0.88f - otherThigh), ("j_asi_a_l", 0.12f), ("j_asi_a_r", otherThigh)], [("j_kosi", 0.4f), ("j_asi_a_l", 0.6f)]);
        Assert.Equal(expected, Followed(0.0005f, 0f, bone: "j_asi_a_l", rigs: rigs)!.Value.Middle, 2);
    }

    [Theory]
    [InlineData(0.004f, 0.2f)]    // room enough
    [InlineData(-0.0005f, 0.2f)]  // cloth behind the skin
    public void Other_skin_keeps_its_weights(float gap, float cloth) => Assert.Null(Followed(gap, cloth));
}
