using System.Collections.Generic;
using System.Numerics;
using Proteus.Services;
using Xunit;

namespace Proteus.Tests;

/// <summary><see cref="FacePoke"/>'s whole reading at a fold of the cloth, on hand-built geometry: skin out past the bend
/// lies over no face.</summary>
public class FacePokeFoldTests
{
    // A ridge along x at y = 0, z = 0: two 40 mm faces sloping 10 mm down to either side, wound alike.
    private static readonly FacePoke.Face Near = new("1.0", new(-0.03f, 0f, 0f), new(0.03f, 0f, 0f), new(0f, -0.04f, -0.01f));
    private static readonly FacePoke.Face Far = new("1.0", new(0.03f, 0f, 0f), new(-0.03f, 0f, 0f), new(0f, 0.04f, -0.01f));

    /// <summary>Skin under the cloth, facing out, on a 5 mm grid at <paramref name="z"/>.</summary>
    private static List<FacePoke.SkinPoint> SkinUnder(float z)
    {
        var skin = new List<FacePoke.SkinPoint>();
        for (float x = -0.03f; x <= 0.03f; x += 0.005f)
        for (float y = -0.04f; y <= 0.04f; y += 0.005f)
            skin.Add(new(new(x, y, z), Vector3.UnitZ));
        return skin;
    }

    [Fact]
    public void Skin_out_past_a_fold_is_read_whole_by_its_distance_to_the_fold()
    {
        var skin = SkinUnder(-0.012f);
        skin.Add(new(new(0f, 0f, 0.003f), Vector3.UnitZ));

        Assert.Empty(FacePoke.Find([Near, Far], skin));
        Assert.Equal(0.003f, Assert.Single(FacePoke.Find([Near, Far], skin, whole: true)).Depth, 5);
    }

    [Fact]
    public void Skin_past_an_open_edge_is_bare_not_through()
    {
        var skin = SkinUnder(-0.012f);
        skin.Add(new(new(0f, 0.004f, 0.002f), Vector3.UnitZ));

        Assert.Empty(FacePoke.Find([Near], skin, whole: true));
    }

    [Fact]
    public void Skin_beside_a_strap_drawn_front_and_back_is_bare_not_through()
    {
        // The back face turns under the front at their shared edge: the strap ends there, it does not go on.
        FacePoke.Face front = new("1.0", new(-0.03f, 0f, 0f), new(0.03f, 0f, 0f), new(0f, -0.04f, 0f));
        FacePoke.Face back = new("1.0", new(0.03f, 0f, 0f), new(-0.03f, 0f, 0f), new(0f, -0.04f, -0.002f));
        var skin = SkinUnder(-0.006f);
        skin.Add(new(new(0f, 0.004f, 0.001f), Vector3.UnitZ));

        Assert.Empty(FacePoke.Find([front, back], skin, whole: true));
    }

    [Fact]
    public void A_nearer_small_face_covers_the_fold()
    {
        // A 6 mm patch 1 mm over the skin point, nearer it than the fold: what shows there is the patch.
        FacePoke.Face patch = new("1.0", new(-0.003f, -0.002f, 0.004f), new(0.003f, -0.002f, 0.004f), new(0f, 0.003f, 0.004f));
        var skin = SkinUnder(-0.012f);
        skin.Add(new(new(0f, 0f, 0.003f), Vector3.UnitZ));

        Assert.Empty(FacePoke.Find([Near, Far, patch], skin, whole: true));
    }
}
