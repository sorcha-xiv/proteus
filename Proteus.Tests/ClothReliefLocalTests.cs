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
/// Where the front of a chest stands out of the breast's own curve: the drawn surface against a quadric fitted to it in a
/// ring round each spot. Skin through cloth is another fault (<see cref="ClothView.NearTips"/>); here the cloth itself
/// holds a shape, a nipple's most of all. <c>PROTEUS_CLOSE_MODELS</c> names the model files, split at '|'.
/// </summary>
[Trait("Speed", "Slow")]
[Trait("Suite", "Diagnostic")]
public class ClothReliefLocalTests(ITestOutputHelper output)
{
    /// <summary>How far each edge of a breast's view lies from its middle (120 mm, 1.5 pixels a millimetre).</summary>
    private const float Half = 0.12f;
    private const float Pixel = 2f * Half / ClothView.Size;

    /// <summary>The spots read lie this close to the middle (75 mm), 3 mm apart, and two listed ones 15 mm apart.</summary>
    private const float Reach = 0.075f, Step = 0.003f, Apart = 0.015f;

    /// <summary>The least mean height listed (1 mm).</summary>
    private const float Listed = 0.001f;

    [Fact]
    public void Cloth_relief()
    {
        if (Environment.GetEnvironmentVariable("PROTEUS_CLOSE_MODELS") is not { Length: > 0 } files) return;
        foreach (string file in files.Split('|'))
        {
            var model = RefitCorpus.Read(File.ReadAllBytes(file));
            output.WriteLine($"MODEL {Path.GetFileName(file)}");
            foreach (int side in new[] { 1, -1 })
                output.WriteLine($"  side {side}: {string.Join("; ", Spots(model, side).Select(s => $"{s.At.X * 1000f:F0} {s.At.Y * 1000f:F0} {s.At.Z * 1000f:F0}: {s.Mean * 1000f:F1} mm, peak {s.Most * 1000f:F1}, ring {s.Ring * 1000f:F1}"))}");
        }
    }

    /// <summary>A bodysuit whose author drew Eve's nipples into it. Without <see cref="ClothRelief"/> it stands 7.8 mm proud
    /// over RueXB+ Puffy+Buff's, on average within 4 mm.</summary>
    [LocalDataFact(RefitCorpus.RueXb, LocalData.UvMaps, LocalData.Mods + ":Eve", LocalData.Mods + ":" + Suit)]
    public void A_bodysuit_does_not_show_the_nipples_under_it()
    {
        string mods = LocalData.Path(LocalData.Mods), target = LocalData.Path(RefitCorpus.RueXb);
        var request = new SingleRefit.Request(Path.Combine(mods, Suit), "_top", "0201", Path.Combine(mods, "Eve"), null, null, target,
            SingleRefit.Sizes(target, "_top", "0201").First(o => o.FullLabel.EndsWith(" Puffy+Buff")).Rel, null,
            TargetLegs: SingleRefit.Sizes(target, "_dwn", "0201").First(o => o.FullLabel.EndsWith("Gen A")).Rel);
        var maps = new UVRemapService(NSubstitute.Substitute.For<Dalamud.Plugin.Services.IPluginLog>(), LocalData.Path(LocalData.UvMaps));

        var outcome = SingleRefit.Run(request, maps);

        Assert.True(outcome.Model != null, outcome.Message);
        var proudest = new[] { 1, -1 }.SelectMany(side => Spots(RefitCorpus.Read(outcome.Model!), side)).Select(s => s.Mean).DefaultIfEmpty().Max();
        Assert.True(proudest < 0.0025f, $"the cloth stands {proudest * 1000f:F1} mm out of the breast's curve");
    }

    private const string Suit = "Bnuuy Suit/Bnuuy Suit/top.mdl";

    /// <summary>The spots of one breast that stand out of it, proudest first.</summary>
    internal static List<(Vector3 At, float Mean, float Most, float Ring)> Spots(ModelParts model, int side)
    {
        // Each breast points a little to its own side; its front lies about 200 mm before the body's middle.
        var view = ClothView.Draw(model, new ClothView.Camera(new Vector3(side * 0.1f, 1.2f, 0.2f), Half, side * 20f));
        var camera = view.Camera;
        List<(Vector3 At, float Mean, float Most, float Ring)> spots = [], listed = [];
        for (float v = -Reach; v <= Reach; v += Step)
        for (float u = -Reach; u <= Reach; u += Step)
        {
            int x = (int)((u + Half) / Pixel), y = (int)((Half - v) / Pixel);
            if (Relief(view.Depth, x, y) is not { Ring: < 0.002f } read || read.Mean < Listed) continue;
            float along = view.Depth[y * ClothView.Size + x] - Vector3.Dot(camera.Centre, camera.ToCamera);
            spots.Add((camera.Centre + camera.Right * u + camera.Up * v + camera.ToCamera * along, read.Mean, read.Most, read.Ring));
        }
        foreach (var spot in spots.OrderByDescending(s => s.Mean))
            if (listed.All(l => Vector3.Distance(l.At, spot.At) >= Apart)) listed.Add(spot);
        return listed;
    }

    /// <summary>How far the surface stands off its own curve within 4 mm of a pixel, on average, and at most within
    /// 14 mm; and how far off the curve the ring it was read from lies (20 to 34 mm). Null without a surface all round.</summary>
    private static (float Mean, float Most, float Ring)? Relief(float[] depth, int cx, int cy)
    {
        List<(double U, double V, double H)> ring = [], middle = [];
        int reach = (int)(0.034f / Pixel);
        for (int y = cy - reach; y <= cy + reach; y += 2)
        for (int x = cx - reach; x <= cx + reach; x += 2)
        {
            float u = (x - cx) * Pixel, v = (cy - y) * Pixel, r = MathF.Sqrt(u * u + v * v);
            if (r > 0.034f || r is > 0.014f and < 0.020f) continue;
            if (x < 0 || y < 0 || x >= ClothView.Size || y >= ClothView.Size || !float.IsFinite(depth[y * ClothView.Size + x])) return null;
            (r > 0.014f ? ring : middle).Add((u, v, depth[y * ClothView.Size + x]));
        }
        if (MeshMath.FitQuadric(ring) is not { } q) return null;
        double Off((double U, double V, double H) p)
            => p.H - (q[0] + q[1] * p.U + q[2] * p.V + q[3] * p.U * p.U + q[4] * p.U * p.V + q[5] * p.V * p.V);
        return ((float)middle.Where(p => p.U * p.U + p.V * p.V <= 0.004 * 0.004).Average(Off), (float)middle.Max(Off),
                (float)Math.Sqrt(ring.Average(p => Off(p) * Off(p))));
    }
}
