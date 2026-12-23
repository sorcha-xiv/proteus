using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Proteus.Services;
using Xunit;
using static Proteus.Tests.SkinTuckSheet;

namespace Proteus.Tests;

/// <summary>
/// The author's skin run to the end of the body it was made on, onto a body that ends lower (see
/// <c>BodyRetarget.GrowToBodyEnd</c>): Eve's chest stops 27 mm above RueXB+'s, and a top made on it left that band undrawn,
/// between the top's skin and the legs'. The skin goes on to the new body's end; an edge the author cut stays one.
/// </summary>
public partial class BodyRetargetTests
{
    /// <summary>The author's skin starts at this row, and so does the shorter body it was made on.</summary>
    private const int ShortEnd = 5;

    /// <summary>The whole sheet as the new body, for a garment made on <paramref name="source"/>, which lies on it as it
    /// is.</summary>
    private static BodyRetarget.SlotPair EndingPair(byte[] source)
    {
        var target = ModelPartReader.Read(Body())!;
        return new BodyRetarget.SlotPair("_top", new Still(ModelPartReader.Read(source)!), target, Body(), source);
    }

    private sealed class Still(ModelParts source) : IBodyCorrespondence
    {
        public ModelParts Source => source;
        public IReadOnlyList<Vector3?> Field { get; } = [.. Enumerable.Repeat<Vector3?>(Vector3.Zero, source.Positions.Length / 3)];
        public string Describe() => "still";
    }

    private static byte[] SwapEnding(byte[] garment, byte[] source, bool bodyEnds = true)
    {
        var model = BodyRetarget.WithTuning(new BodyRetarget.Tuning(NoBodyEnds: !bodyEnds), () => BodyRetarget.Rebuild(
            garment, [EndingPair(source)], swapSkin: true, weights: null, out _, cutHidden: true, made: ModelPartReader.Read(garment)));
        Assert.NotNull(model);
        return model!;
    }

    [Theory]
    [InlineData(ShortEnd)]   // cloth over the author's own skin only: the band is in the open
    [InlineData(0)]          // cloth 1 mm over the band as well, which would pull a cut's overhang back to the author's edge
    public void Skin_run_to_the_old_bodys_end_goes_on_to_the_new_bodys(int clothFrom)
    {
        var garment = Top(_ => 0.001f, clothFrom, skinFrom: ShortEnd);
        var shorter = Top(_ => 0.001f, ShortEnd, skinFrom: ShortEnd);
        Assert.DoesNotContain(DrawnRows(SwapEnding(garment, shorter, bodyEnds: false)).Keys, r => r < ShortEnd - 1);

        var now = SwapEnding(garment, shorter);
        Assert.Equal(DrawnRows(Body()), DrawnRows(now));
        // Every corner where the body has it: none pulled back to the author's edge.
        var read = ModelPartReader.Read(now)!;
        var rows = read.Parts.Where(p => p.Island < 0 && SecondSkinWriter.IsBodySkinMaterial(p.Material)).SelectMany(p => p.Triangles)
                       .Select(v => (read.Positions[v * 3 + 1] - Bottom) / Step);
        Assert.All(rows, row => Assert.Equal(float.Round(row), row, 2));
    }

    [Fact]
    public void Skin_the_author_cut_short_of_the_old_bodys_end_stays_cut()
    {
        var garment = Top(_ => 0.001f, ShortEnd, skinFrom: ShortEnd);
        Assert.Equal(SwapEnding(garment, Body(), bodyEnds: false), SwapEnding(garment, Body()));
    }
}
