using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Proteus.Services;
using Xunit;

namespace Proteus.Tests;

/// <summary>
/// Legs that end in bare feet, drawn as one skin mesh: the legs body has no feet, so the foot is parted from the mesh and
/// the legs are swapped (<see cref="BodyRetarget.SkinApart"/>). Built on a flat plate at real scale, the foot another plate
/// carried on past its lower edge.
/// </summary>
public class SkinApartTests
{
    private const string Skin = SkinTuckSheet.Skin;
    private const string Cloth = SkinTuckSheet.Cloth;
    private const int Cols = 16, Rows = 21, FootRows = 9;
    private const float Step = 0.02f, Bottom = 0.15f;

    private static IEnumerable<Vector3> Plate(int rows, float top, float z = 0f)
        => Enumerable.Range(0, rows * Cols).Select(k => new Vector3((k % Cols - (Cols - 1) / 2f) * Step, top - k / Cols * Step, z));

    private static int[] Faces(int rows, int first = 0)
        => [.. from j in Enumerable.Range(0, rows - 1)
               from i in Enumerable.Range(0, Cols - 1)
               let a = first + j * Cols + i
               from v in new[] { a, a + Cols + 1, a + 1, a, a + Cols, a + Cols + 1 }
               select v];

    private static SyntheticModel.SurfaceMesh Mesh(string material, IEnumerable<Vector3> at, params (uint, int[])[] submeshes)
    {
        Vector3[] pos = [.. at];
        return new(material, pos, [.. pos.Select(_ => Vector3.UnitZ)], [.. pos.Select(_ => Vector2.Zero)],
                   new (string Bone, float W)[]?[pos.Length], submeshes);
    }

    private const float Top = Bottom + (Rows - 1) * Step;

    private static byte[] Body() => SyntheticModel.BuildSurface([], Mesh(Skin, Plate(Rows, Top), (0u, Faces(Rows))));

    /// <summary>Legs and a foot in one skin mesh, the foot in a submesh of its own or welded into the legs', with cloth 3 mm
    /// over the legs.</summary>
    private static byte[] Garment(bool ownSubmesh)
    {
        var skin = Plate(Rows, Top).Concat(Plate(FootRows, Bottom));
        int[] legs = Faces(Rows), foot = Faces(FootRows, Rows * Cols);
        return SyntheticModel.BuildSurface(["atr_leg", "atr_foot"],
            ownSubmesh ? Mesh(Skin, skin, (1u, legs), (2u, foot)) : Mesh(Skin, skin, (1u, [.. legs, .. foot])),
            Mesh(Cloth, Plate(Rows, Top, 0.003f), (0u, Faces(Rows))));
    }

    private static BodyRetarget.SlotPair Legs()
    {
        var body = Body();
        var parts = ModelPartReader.Read(body)!;
        Assert.True(IdentityCorrespondence.TryBuild(parts, parts, "_dwn", out var built, out string refusal), refusal);
        return new BodyRetarget.SlotPair("_dwn", built!, parts, body);
    }

    private static IEnumerable<ModelPart> SkinOf(ModelParts model)
        => model.Parts.Where(p => p.Island < 0 && SecondSkinWriter.IsBodySkinMaterial(p.Material));

    [Fact]
    public void A_foot_beside_the_legs_is_parted_and_the_legs_are_swapped()
    {
        var garment = Garment(ownSubmesh: true);
        var made = ModelPartReader.Read(garment)!;
        var pair = Legs();
        Assert.Empty(BodyRetarget.SwappedSkinMeshes(made, [pair], feetRule: false));

        var apart = Assert.IsType<BodyRetarget.PartedGarment>(BodyRetarget.SkinApart(made, garment, [pair], "_dwn"));
        var skin = SkinOf(apart.Parts).ToList();
        Assert.Equal(2, skin.Select(p => p.Mesh).Distinct().Count());
        // Every triangle once, each half with its own tag, its points where they were.
        Assert.Equal([Faces(Rows).Length, Faces(FootRows).Length], skin.Select(p => p.Triangles.Length));
        Assert.Equal(["atr_leg", "atr_foot"], skin.Select(p => apart.Parts.AttributeNames[BitOperations.TrailingZeroCount(p.AttributeMask)]));
        Assert.Equal([Bottom, Bottom - (FootRows - 1) * Step], skin.Select(p => p.Min.Y), (a, b) => System.MathF.Abs(a - b) < 1e-5f);

        var plan = BodyRetarget.Plan(apart.Parts, apart.Model, [pair], "_dwn", replaceSkin: true);
        var swap = Assert.NotNull(plan.Report.Swap);
        Assert.Equal((Faces(Rows).Length / 3, 1), (swap.Removed, swap.Kept));
        Assert.Contains(SkinOf(ModelPartReader.Read(plan.Model)!), p => p.Triangles.Length == Faces(FootRows).Length);
    }

    [Theory]
    [InlineData(false, "_dwn")]   // welded into the legs' own submesh
    [InlineData(true, "_sho")]    // a shoe's posed foot stays with its leg
    public void A_mesh_with_no_part_to_leave_behind_stays_whole(bool ownSubmesh, string slot)
    {
        var garment = Garment(ownSubmesh);
        Assert.Null(BodyRetarget.SkinApart(ModelPartReader.Read(garment)!, garment, [Legs()], slot));
    }

    [Fact]
    public void Skin_that_is_all_the_bodys_is_not_touched()
    {
        var garment = SyntheticModel.BuildSurface([], Mesh(Skin, Plate(Rows, Top).Concat(Plate(2, Top, 0.001f)),
                                                           (0u, Faces(Rows)), (0u, Faces(2, Rows * Cols))));
        Assert.Null(BodyRetarget.SkinApart(ModelPartReader.Read(garment)!, garment, [Legs()], "_dwn"));
    }
}
