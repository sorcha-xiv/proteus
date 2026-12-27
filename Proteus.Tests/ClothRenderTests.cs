using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Proteus.Services;
using Xunit;

namespace Proteus.Tests;

/// <summary>What <see cref="ClothRender"/> counts, on flat squares of skin and cloth seen from the front, and where
/// <see cref="ThighPose"/> carries a leg.</summary>
public class ClothRenderTests
{
    private const string SkinMaterial = "/mt_c0201b0001_bibo.mtrl";
    private const string ClothMaterial = "/mt_c0201e6255_dwn_a.mtrl";

    private static readonly ClothView.Camera Front = new(Vector3.Zero, 0.17f, 0f);

    /// <summary>Squares facing the front, each of a half-width at a depth, wound to face the camera or away from it.</summary>
    private static ModelParts Squares(params (string Material, float Half, float Z, bool Faces)[] squares)
    {
        var positions = new List<float>();
        var parts = new List<ModelPart>();
        foreach (var (material, h, z, faces) in squares)
        {
            int b = positions.Count / 3;
            positions.AddRange([-h, -h, z, h, -h, z, h, h, z, -h, h, z]);
            parts.Add(new ModelPart
            {
                Mesh = parts.Count, Submesh = 0, Island = -1, Label = $"{parts.Count + 1}.1", Material = material,
                Triangles = faces ? [b, b + 1, b + 2, b, b + 2, b + 3] : [b, b + 2, b + 1, b, b + 3, b + 2],
                Ordinals = [0, 1], AttributeMask = 0, Min = new Vector3(-h, -h, z), Max = new Vector3(h, h, z), Toggleable = true,
            });
        }
        return new ModelParts
        {
            Positions = [.. positions],
            Normals = new float[positions.Count],
            MeshSpans = [],
            Parts = parts,
            AttributeNames = [],
            Min = default,
            Max = default,
            ShatteredSubmeshes = new Dictionary<string, int>(),
        };
    }

    private static (int Over, int Through) Count(ModelParts model)
    {
        var view = ClothView.Draw(model, Front, clothBeneath: true);
        return (ClothRender.Over(view).Count(), ClothView.Through(view).Count());
    }

    [Fact]
    public void Cloth_laid_over_the_skin_shows_none_of_it()
        => Assert.Equal((0, 0), Count(Squares((SkinMaterial, 0.05f, 0f, true), (ClothMaterial, 0.03f, 0.002f, true))));

    [Fact]
    public void Skin_risen_over_the_cloth_is_counted_by_its_area()
    {
        // 40 mm of skin 2 mm before the cloth, at 0.94 mm a pixel: about 42 pixels a side, too wide for any of it to
        // have cloth near on every side, so it does not read as showing through.
        var (over, through) = Count(Squares((ClothMaterial, 0.05f, 0f, true), (SkinMaterial, 0.02f, 0.002f, true)));
        Assert.InRange(over, 1700, 1900);
        Assert.Equal(0, through);
    }

    [Fact]
    public void A_spot_of_skin_through_the_cloth_reads_both_ways()
    {
        var (over, through) = Count(Squares((ClothMaterial, 0.05f, 0f, true), (SkinMaterial, 0.004f, 0.002f, true)));
        Assert.InRange(over, 50, 100);
        Assert.Equal(over, through);
    }

    /// <summary>What the outfits gate counts of the skin between cloth (<see cref="OutfitsCorpusLocalTests.ThroughCloth"/>),
    /// for a spot of skin of a half-width that far before the cloth: 4 mm is 8.5 pixels across, 1 mm is two.</summary>
    [Theory]
    [InlineData(0.004f, 0.002f, true)]
    [InlineData(0.004f, 0.04f, false)]
    [InlineData(0.001f, 0.04f, true)]
    public void Bare_skin_that_cloth_frames_is_not_through_it_but_an_opened_seam_is(float half, float before, bool counted)
    {
        var view = ClothView.Draw(Squares((ClothMaterial, 0.05f, 0f, true), (SkinMaterial, half, before, true)), Front, clothBeneath: true);
        var between = ClothView.Through(view).ToList();
        Assert.NotEmpty(between);
        Assert.Equal(counted ? between.Count : 0, between.Count(i => OutfitsCorpusLocalTests.ThroughCloth(view, i)));
    }

    [Fact]
    public void Inspection_shows_depth_only_where_skin_breaks_through()
    {
        static byte[] Centre(float z, string material = ClothMaterial)
        {
            var view = ClothView.Draw(Squares((material, 0.05f, 0f, true), (SkinMaterial, 0.02f, z, true)),
                                      Front, clothBeneath: true);
            const int size = ClothView.Size, pixel = (size / 2 * size + size / 2) * 3;
            var rgb = ClothRender.Blank(size, size);
            ClothRender.Paint(view, null, rgb, size, 0, 0);
            return rgb[pixel..(pixel + 3)];
        }
        Assert.Equal(new byte[] { 70, 105, 215 }, Centre(-0.002f));
        Assert.Equal(new byte[] { 215, 160, 70 }, Centre(-0.002f, "/mt_c0201b0001_piercing.mtrl"));
        // The body's own hair lies on its skin and counts as it.
        Assert.Equal(new byte[] { 190, 195, 200 }, Centre(-0.002f, "/mt_c0201b0001_bibopube.mtrl"));
        Assert.Equal(new byte[] { 190, 195, 200 }, Centre(0.02f));
        var shallow = Centre(0.002f);
        var deep = Centre(0.008f);
        Assert.Equal(255, shallow[0]);
        Assert.Equal(255, deep[0]);
        Assert.True(deep[1] < shallow[1]);
    }

    [Fact]
    public void Skin_seen_from_its_inside_is_told_from_skin_only_when_asked()
    {
        static byte[] Centre(bool faces, bool inside)
        {
            var view = ClothView.Draw(Squares((SkinMaterial, 0.05f, 0f, faces)), Front, clothBeneath: true);
            const int size = ClothView.Size, pixel = (size / 2 * size + size / 2) * 3;
            var rgb = ClothRender.Blank(size, size);
            ClothRender.Paint(view, null, rgb, size, 0, 0, inside);
            return rgb[pixel..(pixel + 3)];
        }
        byte[] skin = [190, 195, 200];
        Assert.Equal(skin, Centre(faces: true, inside: true));
        Assert.Equal(skin, Centre(faces: false, inside: false));
        Assert.Equal(new byte[] { 200, 0, 200 }, Centre(faces: false, inside: true));
    }

    [Fact]
    public void A_wide_opening_cannot_pass_as_a_repaired_spot()
    {
        var spot = Squares((ClothMaterial, 0.05f, 0f, true), (SkinMaterial, 0.004f, 0.002f, true));
        var open = Squares((ClothMaterial, 0.05f, 0f, true), (SkinMaterial, 0.02f, 0.002f, true));
        Vector3[] tips = [new(0f, 0f, 0.002f)];
        Assert.True(ClothView.NearTips(open, tips) < ClothView.NearTips(spot, tips));
        Assert.True(ClothView.Exposed(open, tips) > ClothView.Exposed(spot, tips));
    }

    [Fact]
    public void Skin_through_the_cloth_counts_by_a_nipple_only()
    {
        var model = Squares((ClothMaterial, 0.05f, 0f, true), (SkinMaterial, 0.004f, 0.002f, true));
        Assert.InRange(ClothView.NearTips(model, [new(0f, 0f, 0.002f)]), 50, 300);   // three views
        Assert.Equal(0, ClothView.NearTips(model, [new(0f, 0.1f, 0.002f)]));
        Assert.Equal(0, ClothView.NearTips(model, []));
    }

    [Fact]
    public void Cloth_far_behind_the_skin_is_another_fold_of_the_body()
        => Assert.Equal(0, Count(Squares((ClothMaterial, 0.05f, 0f, true), (SkinMaterial, 0.02f, 0.02f, true))).Over);

    [Fact]
    public void Cloth_wound_away_from_the_camera_is_not_under_the_skin()
        => Assert.Equal(0, Count(Squares((ClothMaterial, 0.05f, 0f, false), (SkinMaterial, 0.02f, 0.002f, true))).Over);

    /// <summary>One vertex on the hips and one on each thigh, 30 cm below hips placed from a crotch at 0.8 m.</summary>
    private static (ModelParts Model, XivLiveMesh.SkinnedMesh Skin, BodyRetarget.CrotchAnchor Crotch) Legs()
    {
        var model = new ModelParts
        {
            Positions = [0f, 1f, 0f, 0.09f, 0.58f, 0f, -0.09f, 0.58f, 0f],
            Normals = new float[9],
            MeshSpans = [],
            Parts = [],
            AttributeNames = [],
            Min = default,
            Max = default,
            ShatteredSubmeshes = new Dictionary<string, int>(),
        };
        return (model, SyntheticSkeleton.Leaning("j_kosi", "j_asi_a_l", "j_asi_a_r"),
                new BodyRetarget.CrotchAnchor(0.8f, 0f, 1f, new Vector3(0f, 0.8f, 0f)));
    }

    private static Vector3 At(ModelParts model, int v) => ClothView.At(model, v);

    [Fact]
    public void A_standing_pose_is_the_model_itself()
    {
        var (model, skin, crotch) = Legs();
        Assert.Same(model, ThighPose.Turn(model, skin, crotch, new ThighPose.Pose("stand", 0f, 0f, 0f, 0f)));
    }

    [Fact]
    public void A_thigh_bends_forward_and_spreads_outward_about_its_hip_and_the_hips_stay()
    {
        var (model, skin, crotch) = Legs();
        var forward = ThighPose.Turn(model, skin, crotch, new ThighPose.Pose("", 90f, 0f, 0f, 90f));
        Assert.Equal(At(model, 0), At(forward, 0));
        // The left thigh, bent forward a quarter turn, lies level with its hip, 30 cm before it.
        Assert.True(Vector3.Distance(At(forward, 1), new Vector3(0.09f, 0.88f, 0.30f)) < 1e-4f, At(forward, 1).ToString());
        // The right one, spread a quarter turn, lies level with its hip, 30 cm out to its own side.
        Assert.True(Vector3.Distance(At(forward, 2), new Vector3(-0.39f, 0.88f, 0f)) < 1e-4f, At(forward, 2).ToString());
        Assert.NotSame(model.Positions, forward.Positions);
    }

    [Fact]
    public void Worn_the_lower_spine_draws_a_side_in_from_where_the_chest_carries_it()
    {
        // One place on the right side of the waist, by the chest's bone, the spine's below it and a jacket's own.
        var worn = Worn(new Vector3(-0.159f, 1.173f, 0.114f), "j_sebo_b", "j_sebo_a", "j_ex_top_a_r");
        Assert.InRange(Vector3.Distance(worn[0], worn[1]), 0.005f, 0.03f);
        Assert.True(worn[1].X > worn[0].X, $"{worn[0]} {worn[1]}");
        Assert.Equal(worn[0], worn[2]);
    }

    [Fact]
    public void Worn_the_bust_stands_out_and_a_body_mods_bust_bone_goes_with_the_games()
    {
        var worn = Worn(new Vector3(0.09f, 1.22f, 0.15f), "j_sebo_b", "j_mune_l", "iv_c_mune_l");
        Assert.True(worn[1].Z > worn[0].Z + 0.01f, $"{worn[0]} {worn[1]}");
        Assert.Equal(worn[1], worn[2]);
    }

    /// <summary>Where one place goes by each of three bones.</summary>
    private static Vector3[] Worn(Vector3 at, string first, string second, string third)
    {
        var model = Legs().Model;
        for (int v = 0; v < 3; v++) (model.Positions[v * 3], model.Positions[v * 3 + 1], model.Positions[v * 3 + 2]) = (at.X, at.Y, at.Z);
        var worn = BonePose.Worn(model, SyntheticSkeleton.Leaning(first, second, third));
        return [At(worn, 0), At(worn, 1), At(worn, 2)];
    }

    [Fact]
    public void A_seated_pose_opens_the_knees()
    {
        var (model, skin, crotch) = Legs();
        var knee = At(ThighPose.Turn(model, skin, crotch, new ThighPose.Pose("sit", 80f, 20f, 80f, 20f)), 1);
        Assert.True(knee.X > 0.18f && knee.Z > 0.25f, knee.ToString());
    }
}
