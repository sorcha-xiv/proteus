using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Proteus.Services;
using Xunit;

namespace Proteus.Tests;

/// <summary>
/// The two versions of itself a garment draws by custom attributes (<see cref="SingleRefit.VersionsOf"/>): a chest squeezed
/// into a worn bra, and the same chest bare over the bra pulled down, as "Cowkini" ships them.
/// </summary>
public class SingleRefitVersionsTests
{
    private const string Cloth = "/mt_c0201e6100_top_a.mtrl";
    private const string Worn = "atrx_bra_on", Down = "atrx_bra_down", Sleeves = "atrx_sleeves";
    private const int N = 4;

    [Fact]
    public void Two_copies_of_the_same_skin_are_two_versions_however_far_one_is_squeezed()
        => Assert.Equal(new SingleRefit.Versions(Worn, Down), Of(Garment(squeezed: 0.02f)));

    [Fact]
    public void Skin_only_partly_drawn_twice_is_one_version()
        => Assert.Null(Of(Garment(rowsDown: 1)));   // the band left under a sleeve, beside the arm drawn without it

    [Fact]
    public void Switches_that_can_draw_a_part_together_are_no_versions()
        => Assert.Null(Of(Garment(sharedMask: 3u)));

    [Fact]
    public void Versions_an_imc_variant_switches_are_not_these()
        => Assert.Null(Of(Garment(names: ["atr_tv_a", "atr_tv_b", Sleeves])));

    [Fact]
    public void Each_version_is_fitted_without_the_others_parts()
    {
        var bytes = Garment();
        var garment = Read(bytes);

        var worn = Read(SingleRefit.WithoutVersion(bytes, garment, Down));

        // Its own chest and bra, and the sleeve and the trim either version has.
        Assert.Equal([Down], garment.Parts.Where(p => p.Island < 0).SelectMany(p => Tags(garment, p)).Distinct()
            .Except(worn.Parts.Where(p => p.Island < 0).SelectMany(p => Tags(worn, p))));
        Assert.Equal(4, worn.Parts.Count(p => p.Island < 0));
    }

    [Fact]
    public void Joined_fits_draw_each_version_alone_as_it_was_fitted()
    {
        var bytes = Garment(squeezed: 0.02f);
        var garment = Read(bytes);
        byte[] worn = SingleRefit.WithoutVersion(bytes, garment, Down), down = SingleRefit.WithoutVersion(bytes, garment, Worn);

        var joined = Read(SingleRefit.Join(worn, down, new SingleRefit.Versions(Worn, Down))!);

        Assert.Equal(Drawn(garment, Down), Drawn(joined, Down));
        Assert.Equal(Drawn(garment, Worn), Drawn(joined, Worn));
        // A switch of the author's own still switches its part, in both.
        Assert.Equal(Drawn(garment, Down, Sleeves), Drawn(joined, Down, Sleeves));
        Assert.All(joined.Parts.Where(p => p.Island < 0), p => Assert.Single(Tags(joined, p).Intersect([Worn, Down])));
    }

    /// <summary>Every triangle drawn with some attributes off, by material and corners, in no order.</summary>
    private static List<string> Drawn(ModelParts model, params string[] off)
        => [.. BodyRetarget.Without(model, off.ToHashSet()).Parts.Where(p => p.Island < 0).SelectMany(p => p.Triangles.Chunk(3)
            .Select(t => p.Material + string.Join(' ', t.Select(v => $"{model.Positions[v * 3]:F4},{model.Positions[v * 3 + 1]:F4},{model.Positions[v * 3 + 2]:F4}")))).Order()];

    private static IEnumerable<string> Tags(ModelParts model, ModelPart part)
        => model.AttributeNames.Where((_, i) => (part.AttributeMask & (1u << i)) != 0);

    private static SingleRefit.Versions? Of(byte[] model) => SingleRefit.VersionsOf(Read(model), BodyRetarget.Uv(model));

    private static ModelParts Read(byte[] model) => ModelPartReader.Read(model)!;

    /// <summary>A chest in two copies, a bra with each, a sleeve on a switch of its own and an untagged trim.</summary>
    /// <param name="squeezed">How far the worn bra presses its chest in.</param>
    /// <param name="rowsDown">How many of the chest's rows the second copy draws.</param>
    /// <param name="sharedMask">The trim's mask.</param>
    private static byte[] Garment(float squeezed = 0f, int rowsDown = N - 1, uint sharedMask = 0u, string[]? names = null)
        => SyntheticModel.BuildSurface(names ?? [Worn, Down, Sleeves],
            Sheet(SyntheticChest.Skin, 1u, -squeezed, N - 1), Sheet(SyntheticChest.Skin, 2u, 0f, rowsDown),
            Sheet(Cloth, 1u, 0.002f, 1), Sheet(Cloth, 2u, 0.004f, 1), Sheet(Cloth, 4u, 0.006f, 1), Sheet(Cloth, sharedMask, 0.008f, 1));

    private static SyntheticModel.SurfaceMesh Sheet(string material, uint mask, float z, int rows)
    {
        var pos = new List<Vector3>();
        var tris = new List<int>();
        for (int r = 0; r <= rows; r++)
            for (int c = 0; c < N; c++) pos.Add(new Vector3(c * 0.02f, 1.2f + r * 0.02f, z));
        for (int r = 0; r < rows; r++)
            for (int c = 0; c + 1 < N; c++)
            {
                int a = r * N + c;
                tris.AddRange([a, a + 1, a + N, a + 1, a + N + 1, a + N]);
            }
        return new SyntheticModel.SurfaceMesh(material, [.. pos], [.. pos.Select(_ => Vector3.UnitZ)],
            [.. pos.Select(p => new Vector2(p.X, p.Y - 1f))], new (string, float)[]?[pos.Count], [(mask, [.. tris])]);
    }
}
