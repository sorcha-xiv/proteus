using System;
using Proteus.Services;
using Xunit;

namespace Proteus.Tests;

/// <summary>A mesh exported with more vertices than its 16-bit count can hold (<see cref="SingleRefit.OverfullMesh"/>).</summary>
public class OverfullMeshTests
{
    private static byte[] Garment() => SyntheticModel.Build([],
        new SyntheticModel.Mesh("/mt_c0201e6100_top_a.mtrl", new SyntheticModel.Sub(0, TrianglesPerIsland: 4)),
        new SyntheticModel.Mesh("/mt_c0201e6100_top_b.mtrl", new SyntheticModel.Sub(0, TrianglesPerIsland: 4)));

    private static string? Refused(byte[] garment) => SingleRefit.OverfullMesh(ModelPartReader.Read(garment)!, garment);

    [Fact]
    public void A_mesh_within_its_count_is_sound() => Assert.Null(Refused(Garment()));

    [Fact]
    public void A_mesh_drawing_past_its_count_is_refused_by_name()
    {
        byte[] garment = Garment();
        // Twelve vertices, of which the count keeps five.
        BitConverter.GetBytes((ushort)5).CopyTo(garment, SecondSkinWriter.Parse(garment).MeshStart);
        Assert.Contains("mesh 0 draws vertices past the 5", Refused(garment));
    }
}
