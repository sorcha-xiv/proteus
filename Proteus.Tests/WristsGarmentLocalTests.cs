using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using Proteus.Services;
using Xunit;
using Xunit.Abstractions;

namespace Proteus.Tests;

/// <summary>
/// The refit IPC's garment on the bracelet slot (<c>SingleRefit.Accessory.cs</c>) on real mods, as Sorcha asks for it with
/// the outfit's own top: "[alee] TASTE" draws its sleeves, "[Lacey] e-bebe" its arm warmers and "[Pocky] Laced in Leather"
/// a bolero from the bracelets. Kept as made, RueXB+ Puffy+Buff's wider arms came through them. Refitted, they lie outside
/// it as they did on Rue+. A watch, the Rolex Submariner, is refused with the same outfit and keeps its shape.
/// </summary>
[Trait("Speed", "Slow")]
public class WristsGarmentLocalTests(ITestOutputHelper output)
{
    private const string Taste = LocalData.Mods + ":[alee] TASTE - Rue+";
    private const string Bebe = LocalData.Mods + ":[Lacey] e-bebe Outfit ♥";
    private const string Laced = LocalData.Mods + ":[Pocky] Laced in Leather";
    private const string Rolex = LocalData.Mods + ":Rolex Submariner";

    /// <summary>How far under the skin a cloth point counts as clipped (1 mm).</summary>
    private const float Under = 0.001f;

    /// <summary>The most of a piece's points near the skin that may end clipped, where its author's had none (0.5%).</summary>
    private const float ClippedAtMost = 0.005f;

    [LocalDataFact(Taste, Bebe, Laced, Rolex, RefitCorpus.Rue, RefitCorpus.RueXb)]
    [Trait("Suite", "Diagnostic")]
    public void Sleeves_on_a_bracelet_go_onto_the_new_arms_and_a_watch_keeps_its_shape()
    {
        string source = LocalData.Path(RefitCorpus.Rue), target = LocalData.Path(RefitCorpus.RueXb);
        var chest = SingleRefit.Sizes(target, "_top", "0201").First(o => o.FullLabel.EndsWith(" Puffy+Buff"));
        var small = SingleRefit.Sizes(source, "_top", "0201").First(o => o.FullLabel.EndsWith("Yiggle - Small"));
        var (from, onto) = (Body(BodySizeCatalog.Read(source).PathOf(small)), Body(BodySizeCatalog.Read(target).PathOf(chest)));
        string top = Path.Combine(LocalData.Path(Taste), "dress size", "small", "chara", "equipment", "e6125", "model", "c0201e6125_top.mdl");
        var ask = new SingleRefit.Request("", "_wrs", "0201", source, null, null, target, chest.Rel, null, OutfitTop: top);

        foreach (var (name, mod, rel) in new[]
                 {
                     ("sleeves", Taste, "sleeves/regular/chara/accessory/a0084/model/c0201a0084_wrs.mdl"),
                     ("arm warmers", Bebe, "p1/arm warmers/warmers/chara/accessory/a0140/model/c0201a0140_wrs.mdl"),
                     ("bolero", Laced, "install/bolero on bracelet/chara/accessory/a0135/model/c0201a0135_wrs.mdl"),
                 })
        {
            string file = Path.Combine(LocalData.Path(mod), rel);
            var made = Body(file);
            var outcome = SingleRefit.Run(ask with { Garment = file }, null, output.WriteLine);
            output.WriteLine($"{name}: {outcome.Message}");
            Assert.NotNull(outcome.Model);
            var fitted = ModelPartReader.Read(outcome.Model)!;
            var (authored, kept, moved) = (Clipped(made, from), Clipped(made, onto), Clipped(fitted, onto));
            output.WriteLine($"  clipped: {authored:P1} on the author's body, {kept:P1} kept as made, {moved:P1} refitted");
            Assert.True(authored == 0f && kept > ClippedAtMost, "the piece no longer shows the fault");
            Assert.InRange(moved, 0f, ClippedAtMost);
            Sheet(name, [CrumpleStagesLocalTests.Merge(made, from), CrumpleStagesLocalTests.Merge(made, onto),
                         CrumpleStagesLocalTests.Merge(fitted, onto)], fitted);
        }

        string watch = Path.Combine(LocalData.Path(Rolex), "chara", "accessory", "a0076", "model", "c0201a0076_wrs.mdl");
        var jewellery = SingleRefit.Run(ask with { Garment = watch }, null, output.WriteLine);
        output.WriteLine($"watch: {jewellery.Message}");
        Assert.Null(jewellery.Model);
        Assert.Contains("keeps its shape", jewellery.Message);
    }

    private static ModelParts Body(string path) => ModelPartReader.Read(File.ReadAllBytes(path))!;

    /// <summary>The share of a piece's cloth points near a body's skin that lie under it.</summary>
    private static float Clipped(ModelParts piece, ModelParts body)
    {
        var (cloth, skin) = (BodySurface.OfCloth(piece, BodySurface.CellFor(0.01f)), new BodySurface(body, BodySurface.CellFor(0.01f)));
        int near = 0, under = 0;
        foreach (int v in cloth.SkinVertices)
        {
            if (!skin.Nearest(cloth.PositionOf(v), 0.03f, out var hit)) continue;
            near++;
            if (Vector3.Dot(cloth.PositionOf(v) - hit.Point, hit.Normal) < -Under) under++;
        }
        return near == 0 ? 0f : (float)under / near;
    }

    /// <summary>One arm from the front, outside, behind and inside: a row for each model.</summary>
    private static void Sheet(string name, IReadOnlyList<ModelParts> rows, ModelParts piece)
    {
        var cloth = BodySurface.OfCloth(piece, BodySurface.CellFor(0.01f));
        var arm = cloth.SkinVertices.Select(cloth.PositionOf).Where(p => p.X > 0f).ToList();
        var (low, high) = (arm.Aggregate(Vector3.Min), arm.Aggregate(Vector3.Max));
        float half = Vector3.Distance(low, high) * 0.5f;
        float[] yaws = [0f, 90f, 180f, 270f];
        int size = ClothView.Size;
        var rgb = ClothRender.Blank(size * yaws.Length, size * rows.Count);
        for (int r = 0; r < rows.Count; r++)
            for (int a = 0; a < yaws.Length; a++)
                ClothRender.Paint(ClothView.Draw(rows[r], new ClothView.Camera((low + high) * 0.5f, half, yaws[a], 0f), clothBeneath: true),
                                  null, rgb, size * yaws.Length, a * size, r * size);
        ClothRender.WritePng(rgb, size * yaws.Length, size * rows.Count, "wrists-" + name.Replace(' ', '-'));
    }
}
