using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Proteus.Services;
using Xunit;
using Xunit.Abstractions;

namespace Proteus.Tests;

/// <summary>
/// The refit IPC (<see cref="SingleRefit"/>) on "[HS] Cultist - Not Safe For Work", as Sorcha asks for it: the "Large Rue"
/// top with its bra and the "Watermelon Rue" bottoms with their thigh-high stockings, made on Rue+ Large and Watermelon
/// Crushers A, onto RueXB+ with Gen A legs. The new skin went in without the author's press under the stocking band, and
/// stood 8-10 mm through the band's middles and 5.6-6.6 mm by its faces' rims; onto Puffy the nipples stood 4.8 mm through
/// the bra. Both are pressed back under the cloth now (<see cref="SkinPress"/>), and the check reads each face up to its
/// rims. Its shoes with stockings, and "[HS] Cultist - Rising Star"'s gloves, go
/// by their legs and arms with their feet and hands kept (<c>SingleRefit.Ends.cs</c>): the ankle and wrist seams stretch
/// no more than <see cref="SeamAtMost"/>, where the new body's skin swapped in stretched the wrist by 10.6 mm.
/// </summary>
[Trait("Speed", "Slow")]
public class SingleRefitCultistLocalTests(ITestOutputHelper output)
{
    private const string Cultist = LocalData.Mods + ":[HS] Cultist - Not Safe For Work (Default)";
    private const string Rue = LocalData.Mods + ":Rue+";
    private const string RueXb = LocalData.Mods + ":RUEXB+";
    private const string Files = "files/p1";
    private const string RisingStar = LocalData.Mods + ":[HS] Cultist - Rising Star";

    private static string Model(string option, string slot)
        => Path.Combine(LocalData.Path(Cultist), Files, option, $"chara/equipment/e0038/model/c0201e0038{slot}.mdl");

    [LocalDataFact(Cultist, Rue, RueXb)]
    [Trait("Suite", "Diagnostic")]
    public void Legs_and_tops_onto_RueXB()
    {
        string target = LocalData.Path(RueXb);
        var genA = SingleRefit.Sizes(target, "_dwn", "0201").First(o => o.FullLabel.EndsWith("Gen A"));
        string legs = Model("legs - patrician's bottoms/watermelon rue", "_dwn");

        var bottoms = SingleRefit.Run(new SingleRefit.Request(legs, "_dwn", "0201", LocalData.Path(Rue), null, null,
                                                              target, genA.Rel, null), null, output.WriteLine);
        Assert.NotNull(bottoms.Model);
        var made = ModelPartReader.Read(File.ReadAllBytes(legs))!;
        var fitted = ModelPartReader.Read(bottoms.Model)!;
        // Stockings toggle bits A and D together. The uncovered leg cannot show through the
        // band because selecting it removes the band. Bits B and C independently show the briefs and skirt.
        foreach (ushort mask in new ushort[] { 7, 14, 5, 12, 3, 10, 1, 8 })
        {
            var drawn = RefitVariantChecks.Draw(fitted, "_dwn", mask);
            var original = RefitVariantChecks.Draw(made, "_dwn", mask);
            RefitVariantChecks.CheckFullShape(output, $"_dwn onto Gen A (mask {mask})", drawn, original);
        }

        foreach (string chest in new[] { "Small", "Puffy", "Puffy+Buff" })
        {
            var size = SingleRefit.Sizes(target, "_top", "0201").First(o => o.FullLabel.EndsWith(" " + chest));
            var top = SingleRefit.Run(new SingleRefit.Request(Model("top - patrician's coatee/large rue", "_top"), "_top", "0201",
                                                              LocalData.Path(Rue), null, null, target, size.Rel, null,
                                                              TargetLegs: genA.Rel, OutfitLegs: legs), null, output.WriteLine);
            Report($"_top onto {chest}", top);
        }
    }

    [LocalDataFact(Cultist, RisingStar, Rue, RueXb)]
    [Trait("Suite", "Diagnostic")]
    public void Shoes_and_gloves_onto_RueXB_by_their_legs_and_arms()
    {
        string target = LocalData.Path(RueXb);
        var genA = SingleRefit.Sizes(target, "_dwn", "0201").First(o => o.FullLabel.EndsWith("Gen A"));
        var seams = new List<float>();
        void Line(string line)
        {
            output.WriteLine(line);
            if (Regex.Match(line, @"seam stretched up to ([0-9.]+) mm") is { Success: true } seam)
                seams.Add(float.Parse(seam.Groups[1].Value, CultureInfo.InvariantCulture) / 1000f);
        }
        var shoes = SingleRefit.Run(new SingleRefit.Request(Model("feet - patrician's gaiters/shoes + stockings", "_sho"), "_sho",
                                                            "0201", LocalData.Path(Rue), null, null, target, genA.Rel, null),
                                    null, Line);
        Report("_sho onto Gen A", shoes);

        foreach (var (variant, chest) in new[] { ("default", "Puffy"), ("default", "Puffy+Buff"), ("buff", "Puffy+Buff") })
        {
            var size = SingleRefit.Sizes(target, "_top", "0201").First(o => o.FullLabel.EndsWith(" " + chest));
            string gloves = Path.Combine(LocalData.Path(RisingStar), $"files/new group/{variant}/chara/equipment/e0470/model/c0201e0470_glv.mdl");
            var glv = SingleRefit.Run(new SingleRefit.Request(gloves, "_glv", "0201", LocalData.Path(Rue), null, null, target,
                                                             size.Rel, null), null, Line);
            Report($"_glv ({variant}) onto {chest}", glv);
        }
        Assert.Equal(4, seams.Count);
        Assert.All(seams, seam => Assert.True(seam <= SeamAtMost, $"a seam stretched {seam * 1000:0.0} mm"));
    }

    private const float SeamAtMost = 0.002f;

    private const float ThroughAtMost = 0.001f;

    private void Report(string what, SingleRefit.Outcome outcome)
    {
        output.WriteLine($"## {what}: {outcome.Message}");
        Assert.NotNull(outcome.Model);
        var pokes = FacePoke.Find(ModelPartReader.Read(outcome.Model!)!, whole: true).OrderByDescending(p => p.Depth).ToList();
        output.WriteLine($"faces with skin through: {pokes.Count}, deepest {(pokes.Count == 0 ? 0 : pokes[0].Depth) * 1000:0.0} mm");
        foreach (var p in pokes.Where(p => p.Depth > SkinPress.Floor).Take(20))
            output.WriteLine($"  {p.Depth * 1000:0.0} mm  {p.Part}  at ({p.Centre.X:0.000}, {p.Centre.Y:0.000}, {p.Centre.Z:0.000})");
        Assert.DoesNotContain(pokes, p => p.Depth > ThroughAtMost);
    }
}
