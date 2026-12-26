using System;
using System.Collections.Generic;
using System.Linq;
using Proteus.Services;
using Xunit;

namespace Proteus.Tests;

/// <summary>Loose cloth a refit carries over a bust larger than its author's (<see cref="BodyRetarget.FollowBust"/>).</summary>
public class BustFollowTests
{
    private const string Skin = "/mt_c0201b0001_a.mtrl", Cloth = "/mt_c0201e0001_top_a.mtrl";

    /// <summary>The bust bone's share of cloth 10 mm off the skin. The author's skin is rigged <paramref name="authorSkin"/>
    /// to it and his cloth not at all, <paramref name="chain"/> of it hanging from a chain of its own; the refit carries the
    /// cloth onto skin rigged 0.6 to it. With <paramref name="lift"/> it hangs that far off the new body, its own skin
    /// carried along 2 mm under it.</summary>
    private static float OverTheNewBust(float authorSkin, float chain = 0f, float lift = 0f, BodyRetarget.Tuning? tuning = null)
    {
        static SyntheticModel.Sub Sheet(float bust, float x = 0f, float z = 0f, float chain = 0f)
            => new(0, TrianglesPerIsland: 3, OffsetX: x, OffsetZ: z,
                   Weights: [.. new[] { ("j_mune_l", bust), ("j_sk_b_a_l", chain), ("j_sebo_b", 1f - bust - chain) }.Where(i => i.Item2 > 0f)]);
        // Two places of the body: where the cloth hung, and where the new bust reaches.
        static byte[] Body(float here, float there) => SyntheticModel.Build([], new SyntheticModel.Mesh(Skin, Sheet(here), Sheet(there, x: 20f)));
        byte[] Garment(float clothAt) => SyntheticModel.Build([],
            new SyntheticModel.Mesh(Skin, lift > 0f ? Sheet(authorSkin, clothAt, lift - 0.002f) : Sheet(authorSkin)),
            new SyntheticModel.Mesh(Cloth, Sheet(0f, clothAt, lift > 0f ? lift : 0.01f, chain)));

        byte[] source = Body(authorSkin, authorSkin), target = Body(authorSkin, 0.6f);
        var body = ModelPartReader.Read(target)!;
        Assert.True(IdentityCorrespondence.TryBuild(body, body, "chest", out var built, out string why), why);
        BodyRetarget.SlotPair[] pairs = [new("_top", built!, body, target, source)];
        byte[] garment = Garment(20f);
        var plan = BodyRetarget.WithTuning(tuning ?? new(), () => BodyRetarget.PlanWeights(garment, pairs, acrossBodies: true, before: Garment(0f)));
        var rebuilt = BodyRetarget.Rebuild(garment, pairs, swapSkin: false, plan, out _, acrossBodies: true)!;

        var rig = ModelSkinReader.Read(rebuilt, null, null)!;
        return ModelPartReader.Read(rebuilt)!.Parts.Single(p => p.Island < 0 && p.Material == Cloth).Triangles
            .Min(v => BodyRetarget.Influences(rig, v).Where(i => i.Bone == "j_mune_l").Sum(i => i.W));
    }

    [Fact]
    public void Cloth_rigged_as_the_skin_under_it_follows_the_new_bust_as_its_skin_does()
        => Assert.Equal(0.6f, OverTheNewBust(authorSkin: 0f), 2);

    [Fact]
    public void Cloth_its_author_let_lag_the_bust_lags_it_no_more()
        => Assert.Equal(0.4f, OverTheNewBust(authorSkin: 0.2f), 2);

    [Fact]
    public void Cloth_hanging_from_its_own_bones_follows_the_bust_with_the_rest_of_its_weight()
        => Assert.Equal(0.3f, OverTheNewBust(authorSkin: 0f, chain: 0.5f), 2);

    [Fact]
    public void Cloth_on_the_garments_own_skin_far_off_the_new_body_follows_the_bust_as_that_skin_does()
        => Assert.Equal(0.6f, OverTheNewBust(authorSkin: 0f, lift: 0.037f), 2);

    /// <summary>Cloth 5 mm off a bust rigged on the plain skeleton, rigged by its author on a YAS body's bone.</summary>
    [Fact]
    public void The_bust_bone_of_another_rig_is_not_taken_for_the_garments_own_near_the_body()
    {
        static byte[] Sheet(string material, float z, string bust, float share) => SyntheticModel.Build([], new SyntheticModel.Mesh(material,
            new SyntheticModel.Sub(0, TrianglesPerIsland: 3, OffsetZ: z, Weights: [(bust, share), ("j_sebo_b", 1f - share)])));
        byte[] source = Sheet(Skin, 0f, "j_mune_l", 0.5f), target = Sheet(Skin, 0f, "j_mune_l", 0.6f), garment = Sheet(Cloth, 0.005f, "iv_c_mune_l", 0.5f);
        var body = ModelPartReader.Read(target)!;
        Assert.True(IdentityCorrespondence.TryBuild(body, body, "chest", out var built, out string why), why);
        BodyRetarget.SlotPair[] pairs = [new("_top", built!, body, target, source)];
        var plan = BodyRetarget.PlanWeights(garment, pairs, acrossBodies: true, before: garment);
        var rebuilt = BodyRetarget.Rebuild(garment, pairs, swapSkin: false, plan, out _, acrossBodies: true)!;

        var rig = ModelSkinReader.Read(rebuilt, null, null)!;
        Assert.All(Enumerable.Range(0, rig.VertexCount), v =>
            Assert.True(BodyRetarget.Influences(rig, v).Where(i => i.Bone == "j_mune_l").Sum(i => i.W) > 0.58f));
    }

    /// <summary>The left and right breast's shares along a strip of cloth, a place every 10 mm from x 0, once spread. The
    /// author rigged it <paramref name="authored"/> and the refit <paramref name="found"/>, each by place, raising it where
    /// the two differ.</summary>
    private static (float Left, float Right)[] AlongTheCloth(Func<int, (float Left, float Right)> authored, Func<int, (float Left, float Right)> found,
                                                                      float most = 1f)
    {
        const int Cells = 8;
        static (string Bone, float W)[] Rig((float Left, float Right) bust)
            => [.. new[] { ("j_mune_l", bust.Left), ("j_mune_r", bust.Right), ("j_sebo_b", 1f - bust.Left - bust.Right) }.Where(i => i.Item2 > 0f)];
        byte[] cloth = SyntheticModel.Build([], new SyntheticModel.Mesh(Cloth, [.. Enumerable.Range(0, Cells).Select(i => new SyntheticModel.Sub(0, Weights: Rig(authored(i)), Corners:
        [
            (i * 0.01f, 0f, 0f), (i * 0.01f + 0.01f, 0f, 0f), (i * 0.01f, 0.01f, 0f),
            (i * 0.01f + 0.01f, 0f, 0f), (i * 0.01f + 0.01f, 0.01f, 0f), (i * 0.01f, 0.01f, 0f),
        ]))]));
        var model = ModelPartReader.Read(cloth)!;
        var own = ModelSkinReader.Read(cloth, null, null)!;
        int Place(int v) => (int)MathF.Round(model.Positions[v * 3] * 100f);
        var result = new (string Bone, float W)[]?[own.VertexCount];
        for (int v = 0; v < result.Length; v++) result[v] = Rig(found(Place(v)));
        BodyRetarget.EaseBustSteps(model, own, new HashSet<string> { "j_mune_l", "j_mune_r", "j_sebo_b" }, result, null,
                                   Enumerable.Range(0, result.Length).Where(v => found(Place(v)) != authored(Place(v))).ToHashSet(),
                                   Enumerable.Range(0, result.Length).ToDictionary(v => v, _ => most));
        return [.. Enumerable.Range(0, Cells + 1).Select(x => result[Enumerable.Range(0, result.Length).First(v => Place(v) == x)]!)
                             .Select(w => (w.Where(i => i.Bone == "j_mune_l").Sum(i => i.W), w.Where(i => i.Bone == "j_mune_r").Sum(i => i.W)))];
    }

    [Fact]
    public void Cloth_beside_the_bust_lets_go_of_it_a_little_at_a_time()
    {
        var along = AlongTheCloth(_ => (0f, 0f), x => (x >= 5 ? 0.45f : 0f, 0f));
        Assert.Equal([0f, 0f, 0f, 0.15f, 0.3f, 0.45f, 0.45f, 0.45f, 0.45f], along.Select(w => MathF.Round(w.Left, 2)));
    }

    [Fact]
    public void Cloth_lying_close_stays_with_the_skin_beneath_it()
    {
        var along = AlongTheCloth(_ => (0f, 0f), x => (x >= 5 ? 0.45f : 0f, 0f), most: 0.1f);
        Assert.Equal([0f, 0f, 0f, 0f, 0.1f, 0.45f, 0.45f, 0.45f, 0.45f], along.Select(w => MathF.Round(w.Left, 2)));
    }

    [Theory]
    [InlineData(0.4f)]
    [InlineData(0.45f)]
    public void A_step_the_author_made_stays(float authored)
    {
        var along = AlongTheCloth(x => (x >= 5 ? authored : 0f, 0f), x => (x > 5 ? 0.45f : 0f, 0f));
        Assert.Equal(authored == 0.45f ? 0f : 0.05f, along[5].Left, 2);
        Assert.All(along.Take(5), w => Assert.Equal(0f, w.Left, 2));
    }

    [Fact]
    public void Cloth_between_the_breasts_turns_from_one_to_the_other_evenly()
    {
        var along = AlongTheCloth(_ => (0f, 0f), x => x >= 4 ? (0.45f, 0f) : (0f, 0.45f));
        Assert.All(along, w => Assert.Equal(0.45f, w.Left + w.Right, 2));
        Assert.All(along.Zip(along.Skip(1)), w => Assert.InRange(w.Second.Left - w.First.Left, -1e-3f, 0.151f));
    }

    [Fact]
    public void Without_the_rule_the_cloth_stays_behind()
        => Assert.Equal(0f, OverTheNewBust(authorSkin: 0f, tuning: new(NoBustFollow: true)), 2);
}
