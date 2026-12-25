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
/// How the skin of a top meets the skin of its legs at the waist, which two models draw: where the skin a viewer sees passes
/// from one to the other, the step between them and how far apart their shading faces, and how alike the two edges follow
/// the bones (<see cref="Apart"/>, which the outfits gate counts too). Any of these shows as a line across the belly though
/// nothing is open as the models stand. <c>PROTEUS_JOIN_MODELS</c> names the rows, split at '|', each a top and its legs
/// split at ';'.
/// </summary>
[Trait("Speed", "Slow")]
[Trait("Suite", "Diagnostic")]
public class WaistJoinLocalTests(ITestOutputHelper output)
{
    /// <summary>The heights read, a millimetre apart: past where any body mod parts the chest from the legs.</summary>
    private const int Lowest = 980, Highest = 1120;

    private const int AngleStep = 15;

    /// <summary>How near a point of the top's skin and one of the legs' lie to be one point of the body (1.5 mm).</summary>
    private const float Touching = 0.0015f;

    /// <summary>The share of the weights two points of one place may differ by and still move as one (0.02): a bone that
    /// moves 10 mm then parts them by 0.2 mm.</summary>
    private const float Alike = 0.02f;

    /// <summary>The waist's half width at most: the arms hang beside it.</summary>
    private const float HalfWaist = 0.22f;

    /// <summary>A place both edges draw: how far apart the two points lie, and what share of their weights differs.</summary>
    internal sealed record Place(Vector3 At, float Off, float Differs, string Weights);

    private readonly record struct Seen(float Out, Vector3 Normal);

    [Fact]
    public void Waist_join()
    {
        if (Environment.GetEnvironmentVariable("PROTEUS_JOIN_MODELS") is not { Length: > 0 } models) return;
        foreach (string row in models.Split('|'))
        {
            byte[][] files = [.. row.Split(';').Select(File.ReadAllBytes)];
            output.WriteLine($"== {string.Join(" + ", row.Split(';').Select(Path.GetFileName))}");
            var places = Places(files[0], files[1]);
            if (places.Count > 0)
                output.WriteLine($"bones: {places.Count} touching points up to {places.Max(p => p.Off) * 1000f:0.00} mm off, weight apart median "
                                 + $"{places[places.Count / 2].Differs:0.000}, most {places[0].Differs:0.000}, over {Alike} at {places.Count(p => p.Differs > Alike)}");
            foreach (var p in places.Take(3).Concat(places.Where(p => p.At.Z > 0f).OrderBy(p => MathF.Abs(p.At.X)).Take(2)))
                output.WriteLine($"bones at {p.At.X * 1000f:0} {p.At.Y * 1000f:0} {p.At.Z * 1000f:0}, apart {p.Differs:0.000}: {p.Weights}");
            var top = Skin(RefitCorpus.Read(files[0]));
            var legs = Skin(RefitCorpus.Read(files[1]));
            for (int angle = -180; angle < 180; angle += AngleStep)
            {
                float turn = angle * MathF.PI / 180f;
                var outward = new Vector3(MathF.Sin(turn), 0f, MathF.Cos(turn));
                var lines = new List<string>();
                (bool Top, Seen? At)? before = null;
                for (int mm = Lowest; mm < Highest; mm++)
                {
                    Seen? a = Outermost(top, mm / 1000f, outward), b = Outermost(legs, mm / 1000f, outward);
                    bool isTop = a is { } x && (b is not { } y || x.Out >= y.Out);
                    var now = (Top: isTop, At: isTop ? a : b);
                    if (now.At is null) lines.Add($"{mm}: nothing");
                    else if (before is { At: { } was } && before.Value.Top != isTop)
                        lines.Add($"{mm}: step {(now.At.Value.Out - was.Out) * 1000f:0.0} mm, shading {Degrees(was.Normal, now.At.Value.Normal):0} deg");
                    before = now;
                }
                output.WriteLine($"{angle,4} deg: {string.Join("; ", lines)}");
            }
        }
    }

    /// <summary>The places where a top and its legs meet at the waist and part once the body moves, most first.</summary>
    internal static IReadOnlyList<Place> Apart(byte[] top, byte[] legs) => [.. Places(top, legs).Where(p => p.Differs > Alike)];

    /// <summary>Every place both draw at the waist, the most differently weighted first.</summary>
    private static IReadOnlyList<Place> Places(byte[] topFile, byte[] legsFile)
    {
        if (ModelSkinReader.Read(topFile, null, null) is not { } topRig || ModelSkinReader.Read(legsFile, null, null) is not { } legsRig) return [];
        ModelParts top = RefitCorpus.Read(topFile), legs = RefitCorpus.Read(legsFile);
        int[] under = Waist(legs);
        if (under.Length == 0) return [];
        var places = new List<Place>();
        foreach (int v in Waist(top))
        {
            var at = ClothView.At(top, v);
            int l = under.MinBy(o => Vector3.DistanceSquared(at, ClothView.At(legs, o)));
            float off = Vector3.Distance(at, ClothView.At(legs, l));
            if (off > Touching) continue;
            var a = BodyRetarget.Influences(topRig, v).ToDictionary(w => w.Bone, w => w.W);
            var b = BodyRetarget.Influences(legsRig, l).ToDictionary(w => w.Bone, w => w.W);
            float apart = a.Keys.Union(b.Keys).Sum(bone => MathF.Abs(a.GetValueOrDefault(bone) - b.GetValueOrDefault(bone))) / 2f;
            places.Add(new Place(at, off, apart, $"top {List(a)} | legs {List(b)}"));
        }
        return [.. places.OrderByDescending(p => p.Differs)];
    }

    private static string List(Dictionary<string, float> weights)
        => string.Join(' ', weights.OrderByDescending(w => w.Value).Select(w => $"{w.Key} {w.Value:0.00}"));

    private static IEnumerable<ModelPart> Body(ModelParts model)
        => model.Parts.Where(p => p.Island < 0 && SecondSkinWriter.IsBodySkinMaterial(p.Material));

    private static bool AtWaist(Vector3 p) => p.Y > Lowest / 1000f && p.Y < Highest / 1000f && MathF.Abs(p.X) < HalfWaist;

    private static int[] Waist(ModelParts model)
        => [.. Body(model).SelectMany(p => p.Triangles).Distinct().Where(v => AtWaist(ClothView.At(model, v)))];

    private static float Degrees(Vector3 a, Vector3 b)
        => MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.Normalize(a), Vector3.Normalize(b)), -1f, 1f)) * 180f / MathF.PI;

    private static List<(Vector3[] At, Vector3[] Normal)> Skin(ModelParts model)
        => [.. Body(model).SelectMany(p => p.Triangles.Chunk(3))
            .Where(t => t.Any(v => AtWaist(ClothView.At(model, v))) && t.All(v => MathF.Abs(ClothView.At(model, v).X) < HalfWaist))
            .Select(t => (t.Select(v => ClothView.At(model, v)).ToArray(),
                          t.Select(v => new Vector3(model.Normals[v * 3], model.Normals[v * 3 + 1], model.Normals[v * 3 + 2])).ToArray()))];

    /// <summary>The farthest skin out from the body's middle at a height, and its shading there.</summary>
    private static Seen? Outermost(List<(Vector3[] At, Vector3[] Normal)> skin, float height, Vector3 outward)
    {
        var from = new Vector3(0.00002f, height + 0.00003f, 0.01f);   // off the plane and heights corners stand at
        Seen? best = null;
        foreach (var (at, normal) in skin)
        {
            Vector3 ab = at[1] - at[0], ac = at[2] - at[0], cross = Vector3.Cross(outward, ac);
            float det = Vector3.Dot(ab, cross);
            if (MathF.Abs(det) < 1e-12f) continue;
            var to = from - at[0];
            float u = Vector3.Dot(to, cross) / det;
            var q = Vector3.Cross(to, ab);
            float v = Vector3.Dot(outward, q) / det, t = Vector3.Dot(ac, q) / det;
            if (u < 0f || v < 0f || u + v > 1f || t <= 0f || best is { } b && b.Out >= t) continue;
            best = new Seen(t, normal[0] * (1f - u - v) + normal[1] * u + normal[2] * v);
        }
        return best;
    }
}
