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
/// Models drawn close: the chest, each nipple from the front and from outside, and the cleavage's lower end. The chest
/// sheets (<see cref="ChestRender"/>) draw about a millimetre a pixel, where a crease or a speck of skin at a nipple is
/// a dot. <c>PROTEUS_CLOSE_MODELS</c> names the model files, split at '|', one row each.
/// </summary>
[Trait("Speed", "Slow")]
[Trait("Suite", "Diagnostic")]
public class CloseViewsLocalTests(ITestOutputHelper output)
{
    /// <summary>How far each edge of a close view lies from its centre (45 mm, 4 pixels a millimetre).</summary>
    private const float Half = 0.045f;

    [LocalDataFact(RefitCorpus.Rue, RefitCorpus.RueXb)]
    public void Close_views()
    {
        var files = (Environment.GetEnvironmentVariable("PROTEUS_CLOSE_MODELS")
                     ?? throw new InvalidOperationException("set PROTEUS_CLOSE_MODELS")).Split('|');
        var models = files.Select(file => RefitCorpus.Read(File.ReadAllBytes(file))).ToList();
        for (int row = 0; row < files.Length; row++)
            output.WriteLine($"row {row + 1}: {ChestRender.BustShowing(models[row])} px");
        output.WriteLine(Sheet(models, "close") ?? "set PROTEUS_RENDERS");
    }

    /// <summary>Uses the stage diagnostic's exact request, including its source body and texture layout maps.
    /// The rows compare the original garment with the final written model, including the skin press.</summary>
    [LocalDataFact(RefitCorpus.Rue, RefitCorpus.RueXb)]
    public void Close_fit()
    {
        var request = CrumpleStagesLocalTests.TopRequest();
        var maps = CrumpleStagesLocalTests.Maps();
        var outcome = SingleRefit.Run(request, maps, output.WriteLine);
        output.WriteLine(outcome.Message);
        Assert.NotNull(outcome.Model);
        var author = RefitCorpus.Read(File.ReadAllBytes(request.Garment));
        var fit = RefitCorpus.Read(outcome.Model);
        output.WriteLine($"plan {outcome.PlanIndex + 1}, model {Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(outcome.Model))[..12]}");
        output.WriteLine($"shown {ChestRender.BustShowing(fit)} px, author {ChestRender.BustShowing(author)} px");
        output.WriteLine(Sheet([author, fit], "fit") ?? "set PROTEUS_RENDERS");
    }

    /// <summary>One row per model: the chest, each nipple from the front and from outside, the cleavage's lower end.</summary>
    private string? Sheet(IReadOnlyList<ModelParts> models, string name)
    {
        const int columns = 6;
        int width = ClothView.Size * columns;
        var rgb = ClothRender.Blank(width, ClothView.Size * models.Count);
        for (int row = 0; row < models.Count; row++)
        {
            var tips = ClothView.Tips(models[row]);
            Assert.Equal(2, tips.Length);
            var middle = (tips[0] + tips[1]) / 2f;
            ClothView.Camera[] cameras =
            [
                new(middle with { Z = middle.Z / 2f }, ClothView.ChestHalf, 0f),
                new(tips[0], Half, 0f), new(tips[0], Half, 45f),
                new(tips[1], Half, 0f), new(tips[1], Half, -45f),
                new(middle - new Vector3(0f, 0.06f, 0f), 0.07f, 0f),
            ];
            for (int c = 0; c < columns; c++)
            {
                var view = ClothView.Draw(models[row], cameras[c], clothBeneath: true);
                var over = ClothRender.Over(view).ToHashSet();
                float depth = over.Select(i => view.Depth[i] - view.ClothDepth![i]).DefaultIfEmpty().Max();
                over.UnionWith(ClothView.Through(view));
                output.WriteLine($"row {row + 1}, view {c + 1}: {over.Count} highlighted px, peak overlap {depth * 1000:0.00} mm");
                ClothRender.Paint(view, over, rgb, width, c * ClothView.Size, row * ClothView.Size);
            }
        }
        return ClothRender.WritePng(rgb, width, ClothView.Size * models.Count, name);
    }
}
