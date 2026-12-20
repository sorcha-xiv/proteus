using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using Proteus.Services;
using Xunit;
using Xunit.Abstractions;

namespace Proteus.Tests;

/// <summary>
/// The refit IPC's accessory lying on the skin (<c>SingleRefit.Accessory.cs</c>) on a real mod, as Sorcha asks for it:
/// "[Anno] Loco Moco Vacation" draws a hip and a thigh tattoo as a skinless shell on its right ring, over the Tre body
/// its outfit was made on. Fitted with the outfit onto RueXB+ Puffy+Buff and Gen A, the ring stayed as made and RueXB+'s
/// wider hip and thigh covered the lower half of the palm trees. Refitted, the shell lies on the new skin. A real ring,
/// Elegy's Eternity Ring, is refused with the same outfit and keeps its shape.
/// </summary>
[Trait("Speed", "Slow")]
public class AccessoryOnSkinLocalTests(ITestOutputHelper output)
{
    private const string Loco = LocalData.Mods + ":[Anno] Loco Moco Vacation";
    private const string Tre = LocalData.Mods + ":Tre";
    private const string RueXb = LocalData.Mods + ":RUEXB+";
    private const string Basset = LocalData.Mods + ":Elegy - Basset Jewelry";

    /// <summary>How far under the new skin a shell point may sit (0.05 mm, the skin press's fine floor): deeper, the skin
    /// draws over it.</summary>
    private const float UnderAtMost = 5e-5f;

    /// <summary>How far off the new skin the shell may stand: no further than a piece lying on the skin stands off the old
    /// one (<see cref="SingleRefit.OnSkinReach"/>). The accessory plan alone left it up to 8 mm off, floating.</summary>
    private const float OffAtMost = SingleRefit.OnSkinReach;

    [LocalDataFact(Loco, Tre, RueXb, Basset)]
    [Trait("Suite", "Diagnostic")]
    public void Ring_tattoos_lie_on_RueXB_and_a_real_ring_keeps_its_shape()
    {
        string mod = LocalData.Path(Loco), target = LocalData.Path(RueXb);
        var chest = SingleRefit.Sizes(target, "_top", "0201").First(o => o.FullLabel.EndsWith(" Puffy+Buff"));
        var genA = SingleRefit.Sizes(target, "_dwn", "0201").First(o => o.FullLabel.EndsWith("Gen A"));
        string ring = Path.Combine(mod, "common", "22", "c0201a0103_rir.mdl");
        string top = Path.Combine(mod, "top size options", "tre", "chara", "equipment", "e6160", "model", "c0201e6160_top.mdl");
        string legs = Path.Combine(mod, "bottom size options", "tre", "chara", "equipment", "e6160", "model", "c0201e6160_dwn.mdl");
        var request = new SingleRefit.Request(ring, "_rir", "0201", LocalData.Path(Tre), null, null, target, chest.Rel, null,
                                              TargetLegs: genA.Rel, OutfitLegs: legs, OutfitTop: top);

        var outcome = SingleRefit.Run(request, null, output.WriteLine);
        output.WriteLine(outcome.Message);
        Assert.NotNull(outcome.Model);

        var catalog = BodySizeCatalog.Read(target);
        var skin = new[] { catalog.PathOf(chest), catalog.PathOf(genA) }
            .Select(p => new BodySurface(ModelPartReader.Read(File.ReadAllBytes(p))!, BodySurface.CellFor(0.01f))).ToList();
        var made = Offsets(ModelPartReader.Read(File.ReadAllBytes(ring))!, skin);
        var fitted = Offsets(ModelPartReader.Read(outcome.Model!)!, skin);
        Report("as made", made);
        Report("refitted", fitted);
        Assert.Contains(made, o => o < -UnderAtMost);
        Assert.DoesNotContain(fitted, o => o < -UnderAtMost);
        Assert.DoesNotContain(fitted, o => o > OffAtMost);

        string eternity = Path.Combine(LocalData.Path(Basset), "options", "eternity ring - right", "chara", "accessory", "a0048",
                                       "model", "c0201a0048_rir.mdl");
        var jewellery = SingleRefit.Run(request with { Garment = eternity }, null, output.WriteLine);
        output.WriteLine(jewellery.Message);
        Assert.Null(jewellery.Model);
        Assert.Contains("does not lie on the skin", jewellery.Message);
    }

    /// <summary>Each cloth point's offset off the nearest skin, along its normal (negative: under it); points with no
    /// skin within 30 mm are left out.</summary>
    private static List<float> Offsets(ModelParts piece, IReadOnlyList<BodySurface> skin)
    {
        var cloth = BodySurface.OfCloth(piece, BodySurface.CellFor(0.01f));
        var offsets = new List<float>();
        foreach (int v in cloth.SkinVertices)
        {
            var p = cloth.PositionOf(v);
            BodySurface.Hit? best = null;
            foreach (var surface in skin)
                if (surface.Nearest(p, 0.03f, out var hit) && (best == null || hit.Distance < best.Value.Distance))
                    best = hit;
            if (best is { } near) offsets.Add(Vector3.Dot(p - near.Point, near.Normal));
        }
        return offsets;
    }

    private void Report(string what, List<float> offsets)
    {
        var sorted = offsets.OrderBy(o => o).ToList();
        float Q(float q) => sorted[(int)(q * (sorted.Count - 1))] * 1000;
        output.WriteLine($"{what}: {sorted.Count} points, {sorted.Count(o => o < -UnderAtMost)} under the skin; off it: " +
                         $"min {Q(0):0.00}, q1 {Q(0.25f):0.00}, median {Q(0.5f):0.00}, q3 {Q(0.75f):0.00}, max {Q(1):0.00} mm");
    }
}
