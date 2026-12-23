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
/// A whole outfit from chest to thigh as Sorcha asks for it onto RueXB+ Puffy+Buff, Gen A: its author's top and legs and
/// the fit as shipped, one row each. <c>PROTEUS_OUTFIT_APART</c> set to 1 adds a row between them, the fit with each piece
/// kept from knowing the other and open holes left, which takes as long again. The top is
/// blue, the legs green, and legs cloth the author's top covered orange. <c>PROTEUS_OUTFIT_TOP</c> and
/// <c>PROTEUS_OUTFIT_LEGS</c> name the two models, <c>PROTEUS_CRUMPLE_SOURCE</c> the body mod they were made on (default
/// Rue+). <c>PROTEUS_OUTFIT_HIDDEN</c> names attributes the wearer's options switch off, split at '|': their parts are
/// fitted but not drawn or counted. The shipped fit's models are left beside the sheet for <see cref="OutfitHolesLocalTests"/>.
/// </summary>
[Trait("Speed", "Slow")]
[Trait("Suite", "Diagnostic")]
public class OutfitViewsLocalTests(ITestOutputHelper output)
{
    private static readonly ClothView.Camera[] Cameras =
        [.. new[] { 1.22f, 1.02f, 0.80f }.SelectMany(y => new[] { 0f, 50f, 180f, -50f }
            .Select(yaw => new ClothView.Camera(new Vector3(0f, y, 0f), 0.17f, yaw)))];

    [LocalDataFact(RefitCorpus.Rue, RefitCorpus.RueXb, LocalData.UvMaps)]
    public void Outfit_views()
    {
        string top = Named("PROTEUS_OUTFIT_TOP"), legs = Named("PROTEUS_OUTFIT_LEGS");
        string source = CrumpleStagesLocalTests.Source();
        string target = LocalData.Path(RefitCorpus.RueXb);
        var maps = new UVRemapService(NSubstitute.Substitute.For<Dalamud.Plugin.Services.IPluginLog>(), LocalData.Path(LocalData.UvMaps));
        var chest = SingleRefit.Sizes(target, "_top", "0201").First(o => o.FullLabel.EndsWith(" Puffy+Buff"));
        var genA = SingleRefit.Sizes(target, "_dwn", "0201").First(o => o.FullLabel.EndsWith("Gen A"));
        SingleRefit.Request[] requests =
        [
            new(top, "_top", "0201", source, null, null, target, chest.Rel, null, TargetLegs: genA.Rel, OutfitLegs: legs),
            new(legs, "_dwn", "0201", source, null, null, target, genA.Rel, null),
        ];

        var author = requests.Select(r => Drawn(File.ReadAllBytes(r.Garment))).ToArray();
        ModelParts[] Fit(BodyRetarget.Tuning tuning, bool keep = false)
        {
            var kept = new SingleRefit.KeptLegs(TimeProvider.System);
            return [.. requests.Select(r =>
            {
                var outcome = BodyRetarget.WithTuning(tuning, () => SingleRefit.Run(r, maps, output.WriteLine, kept: kept));
                output.WriteLine(outcome.Message);
                Assert.NotNull(outcome.Model);
                if (keep && ClothRender.Folder is { } folder)
                    File.WriteAllBytes(System.IO.Path.Combine(folder, $"fit{r.Slot}.mdl"), outcome.Model);
                return Drawn(outcome.Model);
            })];
        }
        var rows = new List<(string Name, ModelParts[] Pieces)> { ("author", author) };
        if (Environment.GetEnvironmentVariable("PROTEUS_OUTFIT_APART") == "1")
            rows.Add(("apart", Fit(new(NoOutfitOrder: true, NoSealedHoles: true))));
        rows.Add(("fit", Fit(new(), keep: true)));

        // Legs cloth a viewer would see on the legs alone and the author's top covers from every side.
        HashSet<(int, int)> LegsCloth(ModelParts model, int skip) => [.. Cameras.SelectMany(camera =>
        {
            var view = ClothView.Draw(model, camera);
            return view.Id.Where(id => id >= 0 && view.Cloth[view.Ids[id].Part]).Distinct()
                .Select(id => (view.Cloth.Take(view.Ids[id].Part).Count(c => c) - skip, view.Ids[id].Tri)).Where(f => f.Item1 >= 0);
        })];
        int topParts = author[0].Parts.Count(FacePoke.IsCloth);
        var covered = LegsCloth(author[1], 0);
        covered.ExceptWith(LegsCloth(CrumpleStagesLocalTests.Merge(author[0], author[1]), topParts));
        output.WriteLine($"{covered.Count} legs cloth faces covered by the top as made");

        int width = ClothView.Size * Cameras.Length;
        var rgb = ClothRender.Blank(width, ClothView.Size * rows.Count);
        for (int row = 0; row < rows.Count; row++)
        {
            var pieces = rows[row].Pieces;
            for (int g = 0; g < pieces.Length; g++)
                Assert.Equal(author[g].Parts.Where(FacePoke.IsCloth).Select(p => p.Triangles.Length),
                             pieces[g].Parts.Where(FacePoke.IsCloth).Select(p => p.Triangles.Length));
            var outfit = CrumpleStagesLocalTests.Merge(pieces[0], pieces[1]);
            for (int c = 0; c < Cameras.Length; c++)
            {
                var view = ClothView.Draw(outfit, Cameras[c]);
                int left = c * ClothView.Size, above = row * ClothView.Size;
                ClothRender.Paint(view, new HashSet<int>(), rgb, width, left, above);
                var clothIndex = new int[view.Parts.Count];
                for (int p = 0, cloth = 0; p < view.Parts.Count; p++) clothIndex[p] = view.Cloth[p] ? cloth++ : -1;
                int uncovered = 0;
                for (int i = 0; i < view.Id.Length; i++)
                {
                    if (view.Id[i] < 0) continue;
                    var (part, face) = view.Ids[view.Id[i]];
                    if (clothIndex[part] < 0) continue;
                    int o = ((above + i / ClothView.Size) * width + left + i % ClothView.Size) * 3;
                    if (covered.Contains((clothIndex[part] - topParts, face)))
                    {
                        uncovered++;
                        (rgb[o], rgb[o + 1], rgb[o + 2]) = (255, 140, 0);
                    }
                    else if (clothIndex[part] >= topParts)
                        (rgb[o], rgb[o + 1], rgb[o + 2]) = (rgb[o], rgb[o + 2], rgb[o + 1]);   // the legs in green
                }
                output.WriteLine($"{rows[row].Name}, view {c + 1}: {uncovered} px of legs cloth the top covered, {ClothView.Through(view).Count()} px of skin through the cloth, {Holes(view)} px of holes");
            }
        }
        output.WriteLine(ClothRender.WritePng(rgb, width, ClothView.Size * rows.Count, "outfit") ?? "set PROTEUS_RENDERS");
    }

    /// <summary>A model without the parts <c>PROTEUS_OUTFIT_HIDDEN</c>'s attributes switch.</summary>
    internal static ModelParts Drawn(byte[] model)
        => BodyRetarget.Without(RefitCorpus.Read(model), (Environment.GetEnvironmentVariable("PROTEUS_OUTFIT_HIDDEN") ?? "")
            .Split('|', StringSplitOptions.RemoveEmptyEntries).ToHashSet());

    /// <summary>Pixels with nothing drawn and the outfit close by on every side: a hole in the skin.</summary>
    private static int Holes(ClothView.View view)
    {
        const int reach = 12;
        int count = 0;
        for (int y = reach; y < ClothView.Size - reach; y++)
            for (int x = reach; x < ClothView.Size - reach; x++)
            {
                int i = y * ClothView.Size + x;
                if (view.Id[i] < 0 && new[] { 1, -1, ClothView.Size, -ClothView.Size }.All(step => Enumerable.Range(1, reach).Any(k => view.Id[i + step * k] >= 0)))
                    count++;
            }
        return count;
    }

    private static string Named(string variable)
        => Environment.GetEnvironmentVariable(variable) is { Length: > 0 } value ? value : throw new InvalidOperationException($"set {variable}");
}
