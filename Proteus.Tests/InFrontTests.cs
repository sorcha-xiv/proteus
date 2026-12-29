using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Proteus.Services;
using Xunit;
using Vec3 = Proteus.Services.SecondSkinWriter.Vec3;

namespace Proteus.Tests;

/// <summary>
/// A loose piece stays in front of the one it lay over (<see cref="BodyRetarget.KeepInFront"/>). Reported on a sweater with a
/// scarf over it: onto a larger bust the sweater came through the scarf's hanging ends.
/// </summary>
public class InFrontTests
{
    private const float Step = 0.02f;
    private const int Wide = 13, Tall = 13, Strip = 3;
    private const float Gap = 0.02f;

    /// <summary>A sheet 240 mm square facing +Z, and a strip of the same height 20 mm before it whose normals point sideways,
    /// as those of a strip modelled on both sides come out.</summary>
    /// <param name="behind">How many of the strip's rows, from the bottom, are made as far behind the sheet as the rest is before it.</param>
    private static ModelParts Scarf(int behind = 0)
    {
        var pos = new List<float>();
        var nrm = new List<float>();
        int[] Sheet(int wide, float left, float z, Vector3 normal, int behindRows = 0)
        {
            int start = pos.Count / 3;
            for (int y = 0; y < Tall; y++)
                for (int x = 0; x < wide; x++)
                {
                    pos.AddRange([left + x * Step, y * Step, y < behindRows ? -z : z]);
                    nrm.AddRange([normal.X, normal.Y, normal.Z]);
                }
            var tris = new List<int>();
            for (int y = 0; y + 1 < Tall; y++)
                for (int x = 0; x + 1 < wide; x++)
                {
                    int a = start + y * wide + x;
                    tris.AddRange([a, a + 1, a + wide + 1, a, a + wide + 1, a + wide]);
                }
            return [.. tris];
        }
        var sweater = Sheet(Wide, 0f, 0f, Vector3.UnitZ);
        var scarf = Sheet(Strip, 5 * Step, Gap, Vector3.UnitX, behind);
        var max = new Vector3((Wide - 1) * Step, (Tall - 1) * Step, Gap);
        ModelPart Part(int sub, int[] tris) => new()
        {
            Mesh = 0, Submesh = sub, Island = -1, Label = $"1.{sub + 1}", Material = $"/mt_c0201e6143_top_{(char)('a' + sub)}.mtrl",
            Triangles = tris, Ordinals = Enumerable.Range(0, tris.Length / 3).ToArray(), AttributeMask = 0,
            Min = Vector3.Zero, Max = max, Toggleable = true,
        };
        return new ModelParts
        {
            Positions = [.. pos], Normals = [.. nrm], MeshSpans = [new MeshSpan(0, 0, pos.Count / 3)],
            Parts = [Part(0, sweater), Part(1, scarf)], AttributeNames = [], Min = Vector3.Zero, Max = max,
            ShatteredSubmeshes = new Dictionary<string, int>(),
        };
    }

    private static (BodyRetarget.Sets Sets, bool[] Layered, Vec3[] Delta, ModelParts Garment) Pushed(float sweater, int behind = 0)
    {
        var garment = Scarf(behind);
        var sets = BodyRetarget.Sets.From(garment);
        var delta = new Vec3[sets.NodeCount];
        for (int v = 0; v < Wide * Tall; v++) delta[sets.NodeOf[v]] = new Vec3(0f, 0f, sweater);
        return (sets, BodyRetarget.GarmentCloth(garment, sets), delta, garment);
    }

    [Fact]
    public void A_strip_left_behind_the_cloth_pushed_out_under_it_goes_back_in_front()
    {
        var (sets, layered, delta, garment) = Pushed(0.035f);
        Assert.True(BodyRetarget.KeepInFront(garment, sets, delta, null, layered) > 0);

        for (int v = 0; v < Wide * Tall; v++) Assert.Equal(0.035f, delta[sets.NodeOf[v]].Z);
        for (int v = Wide * Tall; v < Wide * Tall + Strip * Tall; v++)
        {
            float before = Gap + delta[sets.NodeOf[v]].Z - 0.035f;
            Assert.InRange(before, BodyRetarget.LayerOrderGap - 2e-4f, 0.003f);
        }
    }

    [Fact]
    public void A_strip_still_in_front_is_left_where_it_is()
    {
        var (sets, layered, delta, garment) = Pushed(0.015f);
        Assert.Equal(0, BodyRetarget.KeepInFront(garment, sets, delta, null, layered));
    }

    /// <summary>Only the middle of the sheet is pushed out, so few of the strip's points sink: they rise clear, and the strip
    /// rises around them no faster than it may bend.</summary>
    [Fact]
    public void A_strip_sunk_at_one_place_alone_rises_there()
    {
        var (sets, layered, delta, garment) = Pushed(0f);
        for (int y = 5; y < 8; y++)
            for (int x = 0; x < Wide; x++) delta[sets.NodeOf[y * Wide + x]] = new Vec3(0f, 0f, 0.035f);
        Assert.True(BodyRetarget.KeepInFront(garment, sets, delta, null, layered) > 0);

        int At(int x, int y) => sets.NodeOf[Wide * Tall + y * Strip + x];
        for (int x = 0; x < Strip; x++)
        {
            for (int y = 5; y < 8; y++) Assert.True(Gap + delta[At(x, y)].Z > 0.035f);
            for (int y = 0; y + 1 < Tall; y++) Assert.InRange(System.MathF.Abs(delta[At(x, y)].Z - delta[At(x, y + 1)].Z), 0f, 0.012f);
        }
    }

    [Fact]
    public void A_strip_made_through_the_sheet_has_no_order_to_keep()
    {
        var (sets, layered, delta, garment) = Pushed(0.035f, behind: 3);
        Assert.Equal(0, BodyRetarget.KeepInFront(garment, sets, delta, null, layered));
    }

    /// <summary>A face 100 mm across may be moved by what it sags; one the test reads whole keeps the budget it had.</summary>
    [Fact]
    public void The_coarsest_faces_may_move_further()
    {
        float Budget(float edge) => BodyRetarget.ClearFaceBudget(BodyRetarget.ClearFaceCap(edge), edge);
        Assert.Equal(BodyRetarget.ClearFaceMost, Budget(0.020f));
        Assert.Equal(BodyRetarget.ClearFaceBudget(BodyRetarget.ClearFaceCap(0.04f)), Budget(0.04f));
        Assert.Equal(BodyRetarget.ClearFaceWidest, Budget(0.1f));
    }
}
