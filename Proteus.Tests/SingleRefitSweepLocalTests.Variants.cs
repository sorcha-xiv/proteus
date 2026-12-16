using System.Collections.Generic;
using System.Linq;
using Proteus.Services;
using Xunit;

namespace Proteus.Tests;

public partial class SingleRefitSweepLocalTests
{
    // The options' IMC masks are independent of the detector. Showing both skin choices at once
    // would measure a bare chest through an absent cup, or an uncovered thigh through a stocking.
    private static (ushort Mask, string Option)[] Options(string mod, string slot) => (mod, slot) switch
    {
        (Empress, "_top") => [(1015, "Bra"), (1019, "Hide bra")],
        (Romance, "_top") => [(1015, "Show all"), (1014, "Hide stomach panel"), (1013, "Hide chest panel"),
                               (1012, "Bra only"), (1017, "Hide bra")],
        (Romance, "_dwn") => [(1019, "Show all"), (1018, "Hide stomach panel"), (1021, "Hide stockings"),
                               (1020, "Panties only"), (1011, "Stockings only")],
        _ => [],
    };

    private void CheckJoin(Dictionary<string, ModelParts> worn, string a, string b)
    {
        // A shoe's skin can cross the stockings even when both pieces clear their own cloth.
        RefitVariantChecks.CheckSurface(output, $"{a} skin through {b}", worn[b], worn[a]);
        RefitVariantChecks.CheckSurface(output, $"{b} skin through {a}", worn[a], worn[b]);
    }

    private void CheckOption(string mod, ModelParts drawn, ModelParts original, string option)
    {
        Assert.Equal(FacePoke.SkinOf(original).Count, FacePoke.SkinOf(drawn).Count);
        if (mod == Romance)
        {
            RefitVariantChecks.CheckFullShape(output, option, drawn, original);
            Assert.Equal("none", Under(drawn, threshold: SkinPress.FineFloor));
        }
        else
        {
            float depth = FacePoke.Find(drawn, whole: true, small: true).Select(p => p.Depth).DefaultIfEmpty().Max();
            output.WriteLine($"   including small faces: {depth * 1000:0.000} mm");
            Assert.True(depth < SkinPress.FineFloor, $"{option}: {depth * 1000} mm through");
            // The Empress cup spans a cutout. Its nearest skin can be on the opposite rim.
            Assert.Equal("none", Under(drawn, BodyRetarget.Without(drawn, new HashSet<string> { "atr_tv_c" })));
        }
    }
}
