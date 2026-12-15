using System.IO;
using System.Linq;
using Proteus.Services;
using Xunit;
using Xunit.Abstractions;

namespace Proteus.Tests;

/// <summary>
/// The refit IPC's hips on a real mod (<see cref="SingleRefit"/>), as Sorcha asks for them: "[Pocky] Laced in Leather"'s
/// dress top, made on Rue+ Medium (the mod's "M") with a hem that ties Watermelon Crushers B and C, onto RueXB+ Small with
/// Gen A legs. Before the tie was taken, the hips stayed where they were and the dress sank up to 9.5 mm into RueXB+'s.
/// </summary>
[Trait("Speed", "Slow")]
public class SingleRefitHipsLocalTests(ITestOutputHelper output)
{
    private const string Laced = LocalData.Mods + ":[Pocky] Laced in Leather";
    private const string Rue = LocalData.Mods + ":Rue+";
    private const string RueXb = LocalData.Mods + ":RUEXB+";

    [LocalDataFact(Laced, Rue, RueXb)]
    [Trait("Suite", "Diagnostic")]
    public void A_tied_hem_still_brings_the_hips()
    {
        string target = LocalData.Path(RueXb);
        var small = SingleRefit.Sizes(target, "_top", "0201").First(o => o.FullLabel.EndsWith("Small"));
        var genA = SingleRefit.Sizes(target, "_dwn", "0201").First(o => o.FullLabel.EndsWith("Gen A"));
        var request = new SingleRefit.Request(
            Path.Combine(LocalData.Path(Laced), "install/dress/chara/equipment/e6166/model/c0201e6166_top.mdl"), "_top", "0201",
            LocalData.Path(Rue), null, null, target, small.Rel, null, TargetLegs: genA.Rel, SourceHint: "M");

        var outcome = SingleRefit.Run(request, null);
        output.WriteLine(outcome.Message);
        Assert.NotNull(outcome.Model);
        Assert.Contains("Hips from Legs - Smallclothes / None · Watermelon Crushers - ", outcome.Message);
        Assert.Contains("Ambiguous, the closest of", outcome.Message);

        var pokes = FacePoke.Find(ModelPartReader.Read(outcome.Model!)!);
        float deepest = pokes.Count == 0 ? 0f : pokes.Max(p => p.Depth);
        output.WriteLine($"faces with skin through: {pokes.Count}, deepest {deepest * 1000:0.0} mm");
        // Below the hips: the chest's own pokes (the author's, up to 3.4 mm on Rue+) are the nipple pass's business.
        Assert.DoesNotContain(pokes, p => p.Centre.Y < 1.1f && p.Depth > 0.002f);
    }
}
