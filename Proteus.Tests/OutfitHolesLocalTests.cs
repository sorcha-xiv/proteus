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
/// the skin alone, for where it ends under the cloth.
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
            .Select(row => row.Split(';').Select(file => RefitCorpus.Read(File.ReadAllBytes(file))).ToArray()).ToArray();
        // Four views a line, each row's seven over two lines.
        const int across = 4;
        int width = ClothView.Size * across, lines = (Cameras.Length + across - 1) / across;
        var rgb = ClothRender.Blank(width, ClothView.Size * lines * rows.Length);
        for (int row = 0; row < rows.Length; row++)
        {
            var (top, legs) = (rows[row][0], rows[row][1]);
            if (Environment.GetEnvironmentVariable("PROTEUS_HOLES_SKIN") is { Length: > 0 })
                (top, legs) = (With(top, SkinOnly(top)), With(legs, SkinOnly(legs)));
            // The game may hide a part by its attributes, which these views do not.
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

    /// <summary>The model without the faces turned away from a camera.</summary>
    private static ModelParts Facing(ModelParts model, Vector3 toCamera) => With(model, model.Parts.Select(p =>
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
