using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Proteus.Services;
using Xunit;

namespace Proteus.Tests;

/// <summary>
/// The seam lock (<see cref="BodyRetarget.Sets.From"/>) on a piece laid exactly 1 mm over another, as "[TiraXIV] Tira's
/// Basic Crop Top" lays its front panel inside its neckband: as stored, 0.141 less 0.14 is 1000.002 um, just past
/// <see cref="BodyRetarget.Sets.SeamWeld"/>. Scene: a sheet 80 mm wide (mesh 0), and a sheet 20 mm wide (mesh 1) over
/// its middle, so no open edge of either lies within <see cref="BodyRetarget.Sets.RimSeamWeld"/> of the other's.
/// </summary>
public partial class BodyRetargetTests
{
    [Fact]
    public void A_piece_laid_exactly_a_millimetre_over_another_joins_it()
    {
        var (garment, under, over) = LaidOver(0.141f);
        Assert.All(over, v => Assert.True(Vector3.Distance(At(garment, v), At(garment, under[v])) > BodyRetarget.Sets.SeamWeld));

        var sets = BodyRetarget.Sets.From(garment);

        Assert.All(over, v => Assert.Equal(sets.NodeOf[under[v]], sets.NodeOf[v]));
    }

    [Fact]
    public void A_piece_laid_further_than_the_slack_over_another_stays_apart()
    {
        var (garment, under, over) = LaidOver(0.141005f);
        Assert.All(over, v => Assert.True(Vector3.Distance(At(garment, v), At(garment, under[v])) > 1.004e-3f));

        var sets = BodyRetarget.Sets.From(garment);

        Assert.All(over, v => Assert.NotEqual(sets.NodeOf[under[v]], sets.NodeOf[v]));
    }

    /// <summary>One piece laid over itself, as "TightAndFirm-Lingerie-3-2-1" tucks its bodice's top edge behind its trim: an
    /// edge the solve pulled off the cloth it is laid on comes back to it, one hardly parted keeps its own move, and the
    /// inside of the layer is no edge.</summary>
    [Fact]
    public void An_open_edge_pulled_off_its_own_piece_comes_back_to_it()
    {
        var (garment, under, over) = LaidOver(0.1405f, onePiece: true);
        int middle = over.Single(v => At(garment, v) is { X: 0.01f, Y: 1.31f });

        var sets = BodyRetarget.Sets.From(garment);

        Assert.Equal(over.Where(v => v != middle).Select(v => (sets.NodeOf[v], sets.NodeOf[under[v]])).Order(),
                     sets.TuckedEdges.Order());

        var moves = new SecondSkinWriter.Vec3[sets.NodeCount];
        var (parted, kept) = (sets.TuckedEdges[0], sets.TuckedEdges[1]);
        moves[parted.On] = new(0f, 0f, 0.004f);
        moves[parted.Edge] = new(0f, -0.01f, 0f);
        moves[kept.Edge] = new(0f, -0.001f, 0f);
        BodyRetarget.CloseTuckedEdges(sets, moves);

        Assert.Equal(moves[parted.On], moves[parted.Edge]);
        Assert.Equal(new(0f, 0f, 0.004f), moves[parted.On]);
        Assert.Equal(new(0f, -0.001f, 0f), moves[kept.Edge]);
    }

    /// <summary>The scene with the small sheet at <paramref name="z"/> over the wide one at 0.14, each small sheet
    /// vertex with the wide sheet's vertex under it, and the small sheet's vertices.</summary>
    private static (ModelParts Garment, Dictionary<int, int> Under, List<int> Over) LaidOver(float z, bool onePiece = false)
    {
        var pos = new List<float>();
        int[,] Sheet(float[] at, float height)
        {
            var index = new int[at.Length, at.Length];
            for (int i = 0; i < at.Length; i++)
                for (int j = 0; j < at.Length; j++)
                {
                    index[i, j] = pos.Count / 3;
                    pos.AddRange([at[i], 1.3f + at[j], height]);
                }
            return index;
        }
        List<int> Quads(int[,] index)
        {
            var tris = new List<int>();
            for (int i = 0; i + 1 < index.GetLength(0); i++)
                for (int j = 0; j + 1 < index.GetLength(1); j++)
                    tris.AddRange([index[i, j], index[i + 1, j], index[i + 1, j + 1], index[i, j], index[i + 1, j + 1], index[i, j + 1]]);
            return tris;
        }

        float[] wide = [-0.03f, 0f, 0.01f, 0.02f, 0.05f];
        float[] small = [0f, 0.01f, 0.02f];
        var lower = Sheet(wide, 0.14f);
        int lowerCount = pos.Count / 3;
        var upper = Sheet(small, z);
        int vc = pos.Count / 3;

        var under = new Dictionary<int, int>();
        for (int i = 0; i < small.Length; i++)
            for (int j = 0; j < small.Length; j++)
                under[upper[i, j]] = lower[i + 1, j + 1];

        var nrm = new float[vc * 3];
        for (int v = 0; v < vc; v++) nrm[v * 3 + 2] = 1f;
        var min = new Vector3(-0.03f, 1.27f, 0.14f);
        var max = new Vector3(0.05f, 1.35f, z);
        ModelPart Part(int mesh, List<int> tris) => new()
        {
            Mesh = mesh,
            Submesh = 0,
            Island = -1,
            Label = $"{mesh}.0",
            Material = ClothMaterial,
            Triangles = [.. tris],
            Ordinals = [.. Enumerable.Range(0, tris.Count / 3)],
            AttributeMask = 0,
            Min = min,
            Max = max,
            Toggleable = true,
        };
        var garment = new ModelParts
        {
            Positions = [.. pos],
            Normals = nrm,
            MeshSpans = [new MeshSpan(0, 0, lowerCount), new MeshSpan(1, lowerCount, vc - lowerCount)],
            Parts = onePiece ? [Part(0, [.. Quads(lower), .. Quads(upper)])] : [Part(0, Quads(lower)), Part(1, Quads(upper))],
            AttributeNames = [],
            Min = min,
            Max = max,
            ShatteredSubmeshes = new Dictionary<string, int>(),
        };
        return (garment, under, [.. under.Keys]);
    }
}
