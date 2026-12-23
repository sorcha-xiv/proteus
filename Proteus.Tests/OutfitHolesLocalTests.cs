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
/// Written models of an outfit from the bust to the hips, drawn close as the game draws them: a face from its front only.
/// Red is where that leaves a hole: a face turned away lies nearest, and what shows instead lies over
/// <see cref="Deep"/> behind it, or nothing does. The first model's skin is grey, the second's (the legs) sand.
/// <c>PROTEUS_HOLES_MODELS</c> names the rows, split at '|', each a top and its legs split at ';';
/// <c>PROTEUS_HOLES_CAMERAS</c> other views, split at '|', each "x y half yaw pitch"; <c>PROTEUS_HOLES_SKIN</c>, set, draws
/// the skin alone, for where it ends under the cloth; <c>PROTEUS_OUTFIT_HIDDEN</c> leaves parts out as
/// <see cref="OutfitViewsLocalTests"/> does.
/// </summary>
[Trait("Speed", "Slow")]
[Trait("Suite", "Diagnostic")]
public class OutfitHolesLocalTests(ITestOutputHelper output)
{
    /// <summary>How far behind a face turned away the next one must lie to be the far side of the body (30 mm), and not the
    /// outside of the same cloth's lining.</summary>
    private const float Deep = 0.03f;

    private static readonly ClothView.Camera[] Cameras = Named() ??
    [
        new(new Vector3(0f, 1.14f, 0f), 0.15f, 0f), new(new Vector3(0f, 1.14f, 0f), 0.15f, 0f, -35f),
        new(new Vector3(0f, 1.14f, 0f), 0.15f, 45f), new(new Vector3(0f, 1.14f, 0f), 0.15f, 90f),
        new(new Vector3(0f, 1.02f, 0f), 0.15f, 0f), new(new Vector3(0f, 1.02f, 0f), 0.15f, 45f),
        new(new Vector3(0f, 1.02f, 0f), 0.15f, 180f),
    ];

    private static ClothView.Camera[]? Named()
        => Environment.GetEnvironmentVariable("PROTEUS_HOLES_CAMERAS") is { Length: > 0 } views
            ? [.. views.Split('|').Select(v => v.Split(' ').Select(n => float.Parse(n, System.Globalization.CultureInfo.InvariantCulture)).ToArray())
                .Select(n => new ClothView.Camera(new Vector3(n[0], n[1], 0f), n[2], n[3], n[4]))]
            : null;

    [LocalDataFact(RefitCorpus.RueXb)]
    public void Outfit_holes()
    {
        var rows = (Environment.GetEnvironmentVariable("PROTEUS_HOLES_MODELS")
                    ?? throw new InvalidOperationException("set PROTEUS_HOLES_MODELS")).Split('|')
            .Select(row => row.Split(';').Select(file => OutfitViewsLocalTests.Drawn(File.ReadAllBytes(file))).ToArray()).ToArray();
        // Four views a line, each row's seven over two lines.
        const int across = 4;
        int width = ClothView.Size * across, lines = (Cameras.Length + across - 1) / across;
        var rgb = ClothRender.Blank(width, ClothView.Size * lines * rows.Length);
        for (int row = 0; row < rows.Length; row++)
        {
            var (top, legs) = (rows[row][0], rows[row][1]);
            if (Environment.GetEnvironmentVariable("PROTEUS_HOLES_SKIN") is { Length: > 0 })
                (top, legs) = (With(top, SkinOnly(top)), With(legs, SkinOnly(legs)));
            // The game may hide a part by its attributes, which these views do only when told.
            foreach (var (name, model) in new[] { ("top", top), ("legs", legs) })
                foreach (var p in SkinOnly(model).Where(p => p.Island < 0))
                    output.WriteLine($"row {row + 1}, {name} skin {p.Label}: {p.Triangles.Length / 3} faces, y {p.Min.Y:F3} to {p.Max.Y:F3}, "
                                     + string.Join(' ', model.AttributeNames.Where((_, i) => (p.AttributeMask & (1u << i)) != 0)));
            var outfit = CrumpleStagesLocalTests.Merge(top, legs);
            int topParts = top.Parts.Count(p => p.Island < 0);
            for (int c = 0; c < Cameras.Length; c++)
            {
                var all = ClothView.Draw(outfit, Cameras[c]);
                var shown = ClothView.Draw(Facing(outfit, Cameras[c].ToCamera), Cameras[c]);
                var holes = Enumerable.Range(0, all.Id.Length)
                    .Where(i => all.Id[i] >= 0 && (shown.Id[i] < 0 || all.Depth[i] - shown.Depth[i] > Deep)).ToHashSet();
                int left = c % across * ClothView.Size, above = (row * lines + c / across) * ClothView.Size;
                ClothRender.Paint(shown, new HashSet<int>(), rgb, width, left, above);
                for (int i = 0; i < shown.Id.Length; i++)
                {
                    int o = ((above + i / ClothView.Size) * width + left + i % ClothView.Size) * 3;
                    if (holes.Contains(i)) (rgb[o], rgb[o + 1], rgb[o + 2]) = (255, 0, 0);
                    else if (shown.Id[i] >= 0 && shown.Ids[shown.Id[i]].Part is var p && p >= topParts && shown.Skin[p])
                        (rgb[o], rgb[o + 1], rgb[o + 2]) = (225, 205, 165);
                }
                output.WriteLine($"row {row + 1}, view {c + 1}: {holes.Count} px of holes");
            }
        }
        output.WriteLine(ClothRender.WritePng(rgb, width, ClothView.Size * lines * rows.Length, "holes") ?? "set PROTEUS_RENDERS");
    }

    /// <summary>
    /// The cloth of <see cref="Outfit_holes"/>'s models that lies up to <see cref="Buried"/> behind the skin a view shows:
    /// <see cref="ClothView.Through"/> leaves out skin that comes over the edge of a cup or a band, which has no cloth
    /// on its far side. Listed by cloth part and by height, 10 mm a step.
    /// </summary>
    [LocalDataFact(RefitCorpus.RueXb)]
    public void Outfit_buried()
    {
        if (Environment.GetEnvironmentVariable("PROTEUS_HOLES_MODELS") is not { Length: > 0 } models) return;
        var rows = models.Split('|').Select(row => row.Split(';').Select(file => OutfitViewsLocalTests.Drawn(File.ReadAllBytes(file)))
            .Aggregate(CrumpleStagesLocalTests.Merge)).ToArray();
        int width = ClothView.Size * Cameras.Length;
        var rgb = ClothRender.Blank(width, ClothView.Size * rows.Length);
        for (int row = 0; row < rows.Length; row++)
            for (int c = 0; c < Cameras.Length; c++)
            {
                var view = ClothView.Draw(Facing(rows[row], Cameras[c].ToCamera), Cameras[c], clothBeneath: true);
                var buried = Enumerable.Range(0, view.Id.Length)
                    .Where(i => view.Id[i] >= 0 && view.Skin[view.Ids[view.Id[i]].Part] && view.Depth[i] - view.ClothDepth![i] < Buried).ToList();
                ClothRender.Paint(view, buried.ToHashSet(), rgb, width, c * ClothView.Size, row * ClothView.Size);
                output.WriteLine($"row {row + 1}, view {c + 1}: {buried.Count} px of buried cloth");
                foreach (var part in buried.GroupBy(i => view.Parts[view.Ids[view.ClothId![i]].Part]).Where(g => g.Count() >= 15).OrderByDescending(g => g.Count()))
                {
                    float Y(int i) => Cameras[c].Centre.Y + (0.5f - (i / ClothView.Size + 0.5f) / ClothView.Size) * 2f * Cameras[c].Half;
                    float X(int i) => ((i % ClothView.Size + 0.5f) / ClothView.Size - 0.5f) * 2f * Cameras[c].Half;
                    output.WriteLine($"  {part.Key.Label} {string.Join(' ', rows[row].AttributeNames.Where((_, i) => (part.Key.AttributeMask & (1u << i)) != 0))}: {part.Count()} px: "
                        + string.Join(", ", part.GroupBy(i => (int)MathF.Floor(Y(i) * 100f)).Where(g => g.Count() >= 5).OrderByDescending(g => g.Key)
                            .Select(g => $"y {g.Key / 100f:F2} {g.Count()} px x {g.Min(X) * 1000f:F0}..{g.Max(X) * 1000f:F0} up to {g.Max(i => view.Depth[i] - view.ClothDepth![i]) * 1000f:F1} mm")));
                }
            }
        output.WriteLine(ClothRender.WritePng(rgb, width, ClothView.Size * rows.Length, "buried") ?? "set PROTEUS_RENDERS");
    }

    /// <summary>How far behind the skin cloth lies at most to be cloth the skin came through (20 mm), and not the far side of
    /// a limb.</summary>
    private const float Buried = 0.02f;

    /// <summary>
    /// The holes of many fits at once, as made, refitted without <see cref="BodyRetarget.Tuning.NoSealedUncut"/>'s rule and
    /// as shipped: the pixels, over views round the chest or the hips, where a face turned away lies nearest and nothing or
    /// the far side shows instead. <c>PROTEUS_HOLES_FITS</c> names a file of lines "garment, tab, size", as the corpus
    /// lists them. An open waist or neck counts alike in all three. A list of up to 12 is drawn too, a sheet per fit with the
    /// three as rows and the holes red.
    /// </summary>
    [LocalDataFact(RefitCorpus.Rue, RefitCorpus.RueXb)]
    public void Hole_counts()
    {
        if (Environment.GetEnvironmentVariable("PROTEUS_HOLES_FITS") is not { Length: > 0 } list) return;
        string source = LocalData.Path(RefitCorpus.Rue), target = LocalData.Path(RefitCorpus.RueXb);
        var lines = new System.Collections.Concurrent.ConcurrentBag<string>();
        var fits = File.ReadAllLines(list);
        System.Threading.Tasks.Parallel.ForEach(fits, new() { MaxDegreeOfParallelism = 6 }, (line, _, number) =>
        {
            var (garment, size) = (line.Split('\t')[0], line.Split('\t')[1]);
            string slot = garment.EndsWith("_dwn.mdl") ? "_dwn" : "_top";
            var onto = SingleRefit.Sizes(target, slot, "0201").First(o => o.FullLabel.EndsWith(" " + size));
            var genA = SingleRefit.Sizes(target, "_dwn", "0201").First(o => o.FullLabel.EndsWith("Gen A"));
            string rel = Path.GetRelativePath(Environment.GetEnvironmentVariable(LocalData.Mods)!, garment).Replace('\\', '/');
            var request = new SingleRefit.Request(garment, slot, "0201", source, null, null, target, onto.Rel, null,
                TargetLegs: slot == "_top" ? genA.Rel : null, SourceHint: SingleRefitSweepLocalTests.Hint(rel[(rel.IndexOf('/') + 1)..]));
            float[] yaws = [0f, 40f, -40f, 180f];
            var rgb = ClothRender.Blank(ClothView.Size * yaws.Length, ClothView.Size * 3);
            int Holes(byte[] bytes, int row)
            {
                var model = RefitCorpus.Read(bytes);
                float y = slot == "_top" ? 1.2f : 0.9f;
                return Enumerable.Range(0, yaws.Length).Sum(v =>
                {
                    var camera = new ClothView.Camera(new Vector3(0f, y, 0f), 0.2f, yaws[v]);
                    var (all, shown) = (ClothView.Draw(model, camera), ClothView.Draw(Facing(model, camera.ToCamera), camera));
                    var holes = Enumerable.Range(0, all.Id.Length).Where(i => all.Id[i] >= 0 && (shown.Id[i] < 0 || all.Depth[i] - shown.Depth[i] > Deep)).ToHashSet();
                    if (fits.Length <= 12)
                    {
                        ClothRender.Paint(shown, new HashSet<int>(), rgb, ClothView.Size * yaws.Length, v * ClothView.Size, row * ClothView.Size);
                        foreach (int i in holes)
                        {
                            int o = ((row * ClothView.Size + i / ClothView.Size) * ClothView.Size * yaws.Length + v * ClothView.Size + i % ClothView.Size) * 3;
                            (rgb[o], rgb[o + 1], rgb[o + 2]) = (255, 0, 0);
                        }
                    }
                    return holes.Count;
                });
            }
            int Of(BodyRetarget.Tuning tuning, int row) => BodyRetarget.WithTuning(tuning, () => SingleRefit.Run(request, null, null)).Model is { } model ? Holes(model, row) : -1;
            lines.Add($"HOLES author {Holes(File.ReadAllBytes(garment), 0)}, without {Of(new(NoSealedUncut: true), 1)}, with {Of(new(), 2)}: {size} {rel}");
            if (fits.Length <= 12) ClothRender.WritePng(rgb, ClothView.Size * yaws.Length, ClothView.Size * 3, $"h{number + 1}");
        });
        foreach (string line in lines.Order()) output.WriteLine(line);
    }

    /// <summary>The model without the faces turned away from a camera.</summary>
    internal static ModelParts Facing(ModelParts model, Vector3 toCamera) => With(model, model.Parts.Select(p =>
    {
        var kept = Enumerable.Range(0, p.Triangles.Length / 3)
            .Where(t => Vector3.Dot(ClothView.Normal(model, p, t), toCamera) > 0f).ToArray();
        return new ModelPart
        {
            Mesh = p.Mesh, Submesh = p.Submesh, Island = p.Island, Label = p.Label, Material = p.Material,
            Triangles = [.. kept.SelectMany(t => p.Triangles[(t * 3)..(t * 3 + 3)])], Ordinals = p.Ordinals,
            AttributeMask = p.AttributeMask, Min = p.Min, Max = p.Max, Toggleable = p.Toggleable,
        };
    }));

    private static IEnumerable<ModelPart> SkinOnly(ModelParts model) => model.Parts.Where(p => SecondSkinWriter.IsBodySkinMaterial(p.Material));

    private static ModelParts With(ModelParts model, IEnumerable<ModelPart> parts) => new()
    {
        Positions = model.Positions, Normals = model.Normals, MeshSpans = model.MeshSpans, AttributeNames = model.AttributeNames,
        Min = model.Min, Max = model.Max, ShatteredSubmeshes = model.ShatteredSubmeshes, Parts = [.. parts],
    };
}
