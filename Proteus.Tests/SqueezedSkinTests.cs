using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Proteus.Services;
using Xunit;

namespace Proteus.Tests;

/// <summary>Cloth over skin its author squeezed (<see cref="BodyRetarget.SqueezedSkin"/>), on a flat patch of body.</summary>
public class SqueezedSkinTests
{
    private const int Side = 21;
    private const float Step = 0.005f;

    /// <summary>How far the author pressed the patch in, and slid it sideways, at its middle.</summary>
    private static readonly Vector3 Squeeze = new(0.012f, 0f, -0.008f);

    /// <summary>A patch of body skin with one uv a vertex, each point moved by <paramref name="move"/>.</summary>
    private static (ModelParts Model, float[] Uv) Patch(Func<Vector3, Vector3> move)
    {
        var rest = Enumerable.Range(0, Side * Side).Select(i => new Vector3(i % Side * Step, i / Side * Step, 0f)).ToArray();
        var corners = Enumerable.Range(0, Side * Side).Where(i => i % Side < Side - 1 && i / Side < Side - 1);
        var part = new ModelPart
        {
            Mesh = 0, Submesh = 0, Island = -1, Label = "0.0", Material = "/mt_c0201b0001_bibo.mtrl",
            Triangles = corners.SelectMany(i => new[] { i, i + 1, i + Side, i + 1, i + Side + 1, i + Side }).ToArray(),
            Ordinals = Enumerable.Range(0, 2 * (Side - 1) * (Side - 1)).ToArray(), AttributeMask = 0,
            Min = Vector3.Zero, Max = Vector3.One, Toggleable = true,
        };
        var model = new ModelParts
        {
            Positions = rest.Select(p => p + move(p)).SelectMany(p => new[] { p.X, p.Y, p.Z }).ToArray(),
            Normals = rest.SelectMany(_ => new[] { 0f, 0f, 1f }).ToArray(),
            MeshSpans = [new MeshSpan(0, 0, rest.Length)], Parts = [part], AttributeNames = [],
            Min = part.Min, Max = part.Max, ShatteredSubmeshes = new Dictionary<string, int>(),
        };
        return (model, rest.SelectMany(p => new[] { p.X, p.Y }).ToArray());
    }

    private static readonly Vector3 Middle = new(Side / 2 * Step, Side / 2 * Step, 0f);

    /// <summary>The new body: the patch grown outward and stretched sideways.</summary>
    private static Vector3 Grown(Vector3 p) => new(0.4f * (p.X - Middle.X), 0f, 0.03f);

    private static BodyRetarget.SqueezedSkin? Read((ModelParts Model, float[] Uv) garment, out (ModelParts Model, float[] Uv) body)
    {
        body = Patch(_ => Vector3.Zero);
        Assert.True(IdentityCorrespondence.TryBuild(body.Model, Patch(Grown).Model, "chest", out var built, out string refusal), refusal);
        var source = BodyRetarget.SourceBody.Build([new BodyRetarget.SlotPair("_top", built!, Patch(Grown).Model)]);
        return BodyRetarget.SqueezedSkin.Back(garment.Model, garment.Uv, body.Model, body.Uv) is { } back
            ? BodyRetarget.SqueezedSkin.Of(garment.Model, back, source) : null;
    }

    [Fact]
    public void Cloth_over_squeezed_skin_goes_where_that_skin_goes()
    {
        var skin = Read(Patch(_ => Squeeze), out _);

        // 1 mm over the squeezed skin's middle. The old body's nearest skin is 12 mm to the side of it, and grows sideways.
        Assert.True(skin!.TryMove(Middle + Squeeze + new Vector3(0f, 0f, 0.001f), out var move, out float share));
        Assert.Equal(1f, share, 3);
        Assert.True(Vector3.Distance(move, Grown(Middle) - Squeeze) < 1e-4f, $"moved {move}");
    }

    [Fact]
    public void Cloth_turns_with_the_squeezed_skin_it_stands_off()
    {
        // The new body slopes 45 degrees where the old one lay flat: 5 mm out over the skin is 5 mm out over the slope.
        var body = Patch(_ => Vector3.Zero);
        var slope = Patch(p => new Vector3(0f, 0f, p.X - Middle.X)).Model;
        Assert.True(IdentityCorrespondence.TryBuild(body.Model, slope, "chest", out var built, out string refusal), refusal);
        var garment = Patch(_ => Squeeze);
        var skin = BodyRetarget.SqueezedSkin.Of(garment.Model, BodyRetarget.SqueezedSkin.Back(garment.Model, garment.Uv, body.Model, body.Uv)!,
                                                BodyRetarget.SourceBody.Build([new BodyRetarget.SlotPair("_top", built!, slope)]));

        var at = Middle + Squeeze + new Vector3(0f, 0f, 0.005f);
        Assert.True(skin.TryMove(at, out var move, out _));
        var wanted = Middle + 0.005f * Vector3.Normalize(new Vector3(-1f, 0f, 1f));
        Assert.True(Vector3.Distance(at + move, wanted) < 1e-4f, $"landed {at + move}, wanted {wanted}");
    }

    [Fact]
    public void Cloth_off_the_squeezed_skin_follows_it_less()
    {
        var skin = Read(Patch(_ => Squeeze), out _)!;
        Assert.True(skin.TryMove(Middle + Squeeze + new Vector3(0f, 0f, 0.02f), out _, out float share));
        Assert.InRange(share, 0.3f, 0.7f);
        Assert.False(skin.TryMove(Middle + Squeeze + new Vector3(0f, 0f, 0.04f), out _, out _));
    }

    /// <summary>The squeezed patch with a strip of cloth 1 mm over its middle, its long rims along x.</summary>
    private static ModelParts WithStrip(ModelParts skin)
    {
        const int rows = 4;
        int first = skin.Positions.Length / 3;
        var strip = Enumerable.Range(0, rows * Side).Select(i => new Vector3(i % Side * Step, Middle.Y + (i / Side - 1.5f) * Step, 0.001f) + Squeeze).ToArray();
        var corners = Enumerable.Range(first, rows * Side).Where(i => (i - first) % Side < Side - 1 && (i - first) / Side < rows - 1);
        var cloth = new ModelPart
        {
            Mesh = 1, Submesh = 0, Island = -1, Label = "1.0", Material = "/mt_c0201e0001_top_a.mtrl",
            Triangles = corners.SelectMany(i => new[] { i, i + 1, i + Side, i + 1, i + Side + 1, i + Side }).ToArray(),
            Ordinals = Enumerable.Range(0, 2 * (rows - 1) * (Side - 1)).ToArray(), AttributeMask = 0,
            Min = Vector3.Zero, Max = Vector3.One, Toggleable = true,
        };
        return new ModelParts
        {
            Positions = [.. skin.Positions, .. strip.SelectMany(p => new[] { p.X, p.Y, p.Z })],
            Normals = [.. skin.Normals, .. strip.SelectMany(_ => new[] { 0f, 0f, 1f })],
            MeshSpans = [new MeshSpan(0, 0, first), new MeshSpan(1, first, strip.Length)], Parts = [skin.Parts[0], cloth],
            AttributeNames = [], Min = skin.Min, Max = skin.Max, ShatteredSubmeshes = new Dictionary<string, int>(),
        };
    }

    /// <summary>The smooth rim points a move makes corners of, turning 45 degrees or more.</summary>
    private static int Corners(BodyRetarget.Sets sets, IEnumerable<BodyRetarget.RimPoint> rims, SecondSkinWriter.Vec3[] delta)
    {
        Vector3 At(int n) => new(sets.NodeAt[n].X + delta[n].X, sets.NodeAt[n].Y + delta[n].Y, sets.NodeAt[n].Z + delta[n].Z);
        return rims.Count(r => Vector3.Dot(Vector3.Normalize(At(r.Node) - At(r.Before)), Vector3.Normalize(At(r.After) - At(r.Node))) < 0.7071f);
    }

    [Fact]
    public void A_rim_lifted_into_zigzags_is_evened_out_with_the_cloth_beside_it()
    {
        var squeezed = Patch(_ => Squeeze);
        var sets = BodyRetarget.Sets.From(WithStrip(squeezed.Model));
        var rims = BodyRetarget.SmoothRims(sets);
        // Both long rims but their end points, which turn or have one neighbour.
        Assert.Equal(2 * (Side - 2), rims.Count(r => MathF.Abs(sets.NodeAt[r.Before].Y - sets.NodeAt[r.After].Y) < 1e-5f));

        // Every other column of the cloth 3 mm further out than the rest, all of it 10 mm out.
        var delta = new SecondSkinWriter.Vec3[sets.NodeCount];
        foreach (int n in sets.ClothNodes)
            delta[n] = new SecondSkinWriter.Vec3(0f, 0f, 0.01f + ((int)MathF.Round((sets.NodeAt[n].X - Squeeze.X) / Step) % 2 == 0 ? 0.003f : 0f));
        Assert.True(Corners(sets, rims, delta) > Side);

        BodyRetarget.EvenRims(sets, delta, null);
        Assert.Equal(0, Corners(sets, rims, delta));
        Assert.All(sets.ClothNodes, n => Assert.InRange(delta[n].Z, 0.009f, 0.014f));

        var stay = Enumerable.Repeat(true, sets.NodeCount).ToArray();
        var held = (SecondSkinWriter.Vec3[])delta.Clone();
        BodyRetarget.EvenRims(sets, delta, stay);
        Assert.Equal(held, delta);
    }

    [Theory]
    [InlineData(0.0015f)]
    [InlineData(0.007f)]
    public void Skin_near_its_place_on_the_old_body_is_not_squeezed(float off)
        => Assert.Null(Read(Patch(_ => new Vector3(off, 0f, 0f)), out _));

    [Fact]
    public void Skin_in_another_texture_layout_is_left_to_the_old_body()
    {
        var garment = Patch(_ => Squeeze);
        Assert.Null(Read((garment.Model, garment.Uv.Select(x => x + 0.37f).ToArray()), out _));
    }
}
