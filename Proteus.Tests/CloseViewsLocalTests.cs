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
        var unseen = BodyRetarget.WithTuning(new BodyRetarget.Tuning(NoPressSeen: true), () => SingleRefit.Run(request, maps, null));
        var without = RefitCorpus.Read(unseen.Model!);
        output.WriteLine($"OTHER ANGLES author {OtherAngles(author)}, without the seen press {OtherAngles(without)}, with it {OtherAngles(fit)}; "
                         + $"skin exposed by the tips {ClothView.Exposed(without, ClothView.Tips(without))} -> {ClothView.Exposed(fit, ClothView.Tips(without))}");
        Shown(author, "author");
        Shown(fit, "fit");
        output.WriteLine(Sheet(Environment.GetEnvironmentVariable("PROTEUS_CLOSE_SWAP") == "1" ? [author, fit, without] : [author, without, fit], "fit") ?? "set PROTEUS_RENDERS");
    }

    /// <summary>The skin seen through the cloth by the nipples from angles neither the gate nor the refit looks from:
    /// between and past theirs, from a little above and a little below.</summary>
    private static int OtherAngles(ModelParts model)
    {
        var tips = ClothView.Tips(model);
        var front = tips.MaxBy(tip => tip.Z);
        int count = 0;
        foreach (float yaw in new[] { -65f, -37f, -12f, 12f, 37f, 65f })
            foreach (float pitch in new[] { -25f, 20f })
            {
                var view = ClothView.Draw(model, new ClothView.Camera(new Vector3(0f, front.Y, front.Z * 0.5f), ClothView.ChestHalf, yaw, pitch));
                count += ClothView.Through(view).Count(i => tips.Any(t => Vector3.Distance(t, view.CentreAt(i)) < 0.045f));
            }
        return count;
    }

    /// <summary>The skin the tops gate counts, by view and by its place about the nearer nipple tip: how much of it has
    /// cloth facing the camera close behind it, which it came through, and how much has none, an opening in the
    /// garment.</summary>
    private void Shown(ModelParts model, string name)
    {
        var tips = ClothView.Tips(model);
        var front = tips.MaxBy(tip => tip.Z);
        foreach (float angle in ClothView.ChestAngles)
        {
            var view = ClothView.Draw(model, new ClothView.Camera(new Vector3(0f, front.Y, front.Z * 0.5f), ClothView.ChestHalf, angle), clothBeneath: true);
            var seen = ClothView.Through(view).Where(i => tips.Any(t => Vector3.Distance(t, view.CentreAt(i)) < 0.045f))
                .Select(i => (Tip: Array.IndexOf(tips, tips.MinBy(t => Vector3.Distance(t, view.CentreAt(i)))), At: view.CentreAt(i),
                              Behind: view.ClothId![i] < 0 ? float.PositiveInfinity : (view.Depth[i] - view.ClothDepth![i]) * 1000f,
                              Part: view.ClothId![i] < 0 ? "none" : view.Parts[view.Ids[view.ClothId![i]].Part].Label)).ToList();
            if (seen.Count == 0) continue;
            output.WriteLine($"SHOWN {name} at {angle:0}: {seen.Count} px");
            foreach (var g in seen.GroupBy(s => (s.Tip, X: MathF.Round((s.At - tips[s.Tip]).X * 100f) * 10, Y: MathF.Round((s.At - tips[s.Tip]).Y * 100f) * 10))
                                  .OrderByDescending(g => g.Count()).Take(8))
                output.WriteLine($"  SHOWN tip {g.Key.Tip} dx {g.Key.X:0} dy {g.Key.Y:0}: {g.Count()} px, cloth behind within 25 mm {g.Count(s => s.Behind < 25f)}, "
                                 + $"{string.Join(", ", g.GroupBy(s => s.Part).Select(p => $"part {p.Key} {p.Min(s => s.Behind):0.0}..{p.Max(s => s.Behind):0.0} mm"))}");
        }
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
