using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using Proteus.Services;
using Xunit;
using Xunit.Abstractions;

namespace Proteus.Tests;

/// <summary>
/// The refit IPC's piercings (<c>SingleRefit.Piercings.cs</c>) on a real mod: "Pierce Me Pretty" draws nipple piercings and
/// hip dermals from its right ring, one file for each of RueXB+'s four nipple shapes. Worn on Rue+ Large as made, a barbell
/// floats 52 to 82 mm off the breast. Refitted, each piece keeps its shape, evenly scaled to the nipple it goes through,
/// crosses the new nipple as it crossed the old one, and follows one set of bones. Real jewellery is refused.
/// </summary>
[Trait("Speed", "Slow")]
public class PiercingRefitLocalTests(ITestOutputHelper output)
{
    private const string Pack = LocalData.Mods + ":[TWV] Pierce Me Pretty - RUEXB+ Piercing Pack";
    private const string Rue = LocalData.Mods + ":Rue+";
    private const string RueXb = LocalData.Mods + ":RUEXB+";
    private const string Basset = LocalData.Mods + ":Elegy - Basset Jewelry";

    /// <summary>A piece may change its own distances by this much (0.02 mm): the rounding of a half-float position.</summary>
    private const float ShapeSlack = 2e-5f;

    [LocalDataTheory(Pack, Rue, RueXb)]
    [Trait("Suite", "Diagnostic")]
    [InlineData("puffy nipples", "barbell", "Puffy")]
    [InlineData("exqb nipples", "barbell", "EXQB")]
    [InlineData("small nipples", "barbell", "Small")]
    [InlineData("innie nipples", "barbell", "Innie Shy")]
    [InlineData("puffy nipples", "teardrop ring", "Puffy")]
    [InlineData("exqb nipples", "teardrop ring", "EXQB")]
    [InlineData("small nipples", "heart shield + barbell", "Small")]
    [InlineData("puffy nipples", "heart shield + barbell", "Puffy")]
    [InlineData("innie nipples", "spiked barbell + cross", "Innie Shy")]
    [InlineData("innie nipples", "star barbell", "Innie Shy")]
    public void Piercings_keep_their_shape_and_sit_in_the_new_skin(string nipples, string option, string madeOn)
    {
        string source = LocalData.Path(RueXb), target = LocalData.Path(Rue);
        var chest = SingleRefit.Sizes(target, "_top", "0201").First(o => o.FullLabel.EndsWith("Large"));
        var legs = SingleRefit.Sizes(target, "_dwn", "0201").First();
        string ring = Path.Combine(LocalData.Path(Pack), nipples, option, "chara", "accessory", "a0012", "model", "c0201a0012_rir.mdl");
        var outcome = SingleRefit.Run(new SingleRefit.Request(ring, "_rir", "0201", source, null, null, target, chest.Rel, null,
                                                              TargetLegs: legs.Rel), null, output.WriteLine);
        output.WriteLine(outcome.Message);
        Assert.NotNull(outcome.Model);
        // "+Buff" differs in the arms alone.
        Assert.Matches($@"· {madeOn}(\+Buff)? onto", outcome.Message);

        var made = ModelPartReader.Read(File.ReadAllBytes(ring))!;
        var fitted = ModelPartReader.Read(outcome.Model!)!;
        Assert.Equal(made.Positions.Length, fitted.Positions.Length);
        var rig = ModelSkinReader.Read(outcome.Model!, null, null)!;
        var catalog = BodySizeCatalog.Read(target);
        var skin = new BodySurface(ModelPartReader.Read(File.ReadAllBytes(catalog.PathOf(chest)))!, BodySurface.CellFor(0.01f));

        // The piercings of the breasts, each side a piece: higher than the hips' dermals.
        foreach (int side in new[] { -1, 1 })
        {
            var piece = made.Parts.Where(p => p.Island < 0).SelectMany(p => p.Triangles).Distinct()
                            .Where(v => At(made, v) is var p && p.Y > 1.1f && MathF.Sign(p.X) == side).ToList();
            Assert.NotEmpty(piece);
            int first = piece[0], last = piece.MaxBy(v => Vector3.Distance(At(made, v), At(made, first)));
            float scale = Vector3.Distance(At(fitted, last), At(fitted, first)) / Vector3.Distance(At(made, last), At(made, first));
            Assert.InRange(scale, 0.35f, 1f);
            foreach (int v in piece)
                Assert.InRange(MathF.Abs(scale * Vector3.Distance(At(made, v), At(made, first)) - Vector3.Distance(At(fitted, v), At(fitted, first))),
                               0f, ShapeSlack);
            var bones = BodyRetarget.Influences(rig, first).OrderBy(i => i.Bone).ToList();
            foreach (int v in piece)
                Assert.Equal(bones, BodyRetarget.Influences(rig, v).OrderBy(i => i.Bone).ToList());

            var off = piece.Select(v => skin.Nearest(At(fitted, v), 0.1f, out var hit)
                                       ? Vector3.Dot(At(fitted, v) - hit.Point, hit.Normal) : 0.1f).OrderBy(d => d).ToList();
            output.WriteLine($"side {side}: {piece.Count} points, off the new skin {off[0] * 1000:0.0} to {off[^1] * 1000:0.0} mm, " +
                             $"{off.Count(d => d < 0) * 100 / off.Count}% inside");
            // Through the nipple: some of it inside the new skin, and some of it showing.
            Assert.InRange(off[0], -0.01f, -0.001f);
            Assert.InRange(off[^1], 0.002f, 0.01f);
        }
    }

    [LocalDataFact(Rue, RueXb, Basset)]
    [Trait("Suite", "Diagnostic")]
    public void Real_jewellery_keeps_its_shape()
    {
        string source = LocalData.Path(RueXb), target = LocalData.Path(Rue), mod = LocalData.Path(Basset);
        var chest = SingleRefit.Sizes(target, "_top", "0201").First(o => o.FullLabel.EndsWith("Large"));
        foreach (string file in Directory.EnumerateFiles(mod, "c0201a*.mdl", SearchOption.AllDirectories))
        {
            string slot = Path.GetFileNameWithoutExtension(file)[^4..];
            var outcome = SingleRefit.Run(new SingleRefit.Request(file, slot, "0201", source, null, null, target, chest.Rel, null), null);
            output.WriteLine($"{Path.GetRelativePath(mod, file)}: {outcome.Message}");
            Assert.Null(outcome.Model);
        }
    }

    private static Vector3 At(ModelParts m, int v) => new(m.Positions[v * 3], m.Positions[v * 3 + 1], m.Positions[v * 3 + 2]);
}
