using System.Linq;
using System.Numerics;
using Proteus.Services;
using Xunit;

namespace Proteus.Tests;

/// <summary>
/// <see cref="SkinPress.FollowCloth"/>: a plate of skin rigged 0.6 to the bust bone, its middle point under a sheet of cloth.
/// </summary>
public class SkinPressFollowClothTests
{
    private const string Skin = "/mt_c0201b0001_a.mtrl", Cloth = "/mt_c0201e0001_top_a.mtrl", Bust = "j_mune_l";

    /// <summary>The bust bone's share of the plate's middle point once followed, of its edge and of the cloth; null when
    /// nothing followed.</summary>
    /// <param name="gap">How far the cloth lies before the skin, metres; behind it when negative.</param>
    private static (float Middle, float[] Edge, float[] Cloth)? Followed(float gap, float cloth)
    {
        // Four triangles round the last point, their outer edges open.
        static SyntheticModel.SurfaceMesh Fan(string material, float z, float bust)
        {
            Vector3[] pos = [new(0f, 0f, z), new(0.02f, 0f, z), new(0.02f, 0.02f, z), new(0f, 0.02f, z), new(0.01f, 0.01f, z)];
            return new(material, pos, [.. pos.Select(_ => Vector3.UnitZ)], [.. pos.Select(p => new Vector2(p.X, p.Y))],
                       [.. pos.Select(_ => new[] { (Bust, bust), ("j_sebo_b", 1f - bust) })], [(0u, [0, 1, 4, 1, 2, 4, 2, 3, 4, 3, 0, 4])]);
        }
        byte[] model = SyntheticModel.BuildSurface([], Fan(Skin, 0f, 0.6f), Fan(Cloth, gap, cloth));
        if (SkinPress.FollowCloth(model) is not { } after) return null;

        var parts = ModelPartReader.Read(after)!;
        Assert.Equal(ModelPartReader.Read(model)!.Positions, parts.Positions);
        var rig = ModelSkinReader.Read(after, null, null)!;
        float[] Shares(string material, bool middle)
            => [.. parts.Parts.Single(p => p.Island < 0 && p.Material == material).Triangles.Distinct()
                        .Where(v => (parts.Positions[v * 3] is > 0.005f and < 0.015f) == middle)
                        .Select(v => BodyRetarget.Influences(rig, v).Where(i => i.Bone == Bust).Sum(i => i.W))];
        return (Shares(Skin, true).Distinct().Single(), Shares(Skin, false), [.. Shares(Cloth, true), .. Shares(Cloth, false)]);
    }

    [Theory]
    [InlineData(0.0005f, 0.2f)]   // as near as the press leaves it: the cloth's share whole
    [InlineData(0.002f, 0.4f)]    // half of the way to where it lets go
    public void Skin_right_under_cloth_goes_no_further_with_the_bust_than_the_cloth(float gap, float expected)
    {
        var (middle, edge, cloth) = Followed(gap, cloth: 0.2f)!.Value;
        Assert.Equal(expected, middle, 2);
        Assert.All(edge, w => Assert.Equal(0.6f, w, 2));
        Assert.All(cloth, w => Assert.Equal(0.2f, w, 2));
    }

    [Theory]
    [InlineData(0.004f, 0.2f)]    // room enough
    [InlineData(-0.0005f, 0.2f)]  // cloth behind the skin
    [InlineData(0.0005f, 0.7f)]   // cloth that goes further itself
    public void Other_skin_keeps_its_weights(float gap, float cloth) => Assert.Null(Followed(gap, cloth));
}
