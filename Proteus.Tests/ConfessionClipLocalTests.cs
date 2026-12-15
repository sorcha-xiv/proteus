using System.Collections.Generic;
using System.IO;
using System.Linq;
using Proteus.Services;
using Xunit;
using Xunit.Abstractions;

namespace Proteus.Tests;

/// <summary>
/// "Cultist - Confession" refitted through the refit IPC as Sorcha asks for it: the "Large Rue" dress, the "Watermelon
/// Rue" culottes and the "Shoes and stockings" boots, made on Rue+ Large and Watermelon Crushers A, onto RueXB+
/// Puffy+Buff with Gen A legs. In game the thigh showed through the stockings under their band, and skin through the
/// crotch cover. Measures each model's skin against its own cloth and against the other models' cloth, beside the
/// author's models as made on Rue+. The culottes' stockings are a copy of the leg skin 0.4 mm over it, and the new skin
/// rose 0.05-0.5 mm through them, under the main press's floor; the fine pass (<see cref="SkinPress.FineFloor"/>) presses
/// it. The crotch cover's 5 mm faces read one skin point 5.6-7.6 mm off, as made too: another surface, left alone.
/// </summary>
[Trait("Speed", "Slow")]
public class ConfessionClipLocalTests(ITestOutputHelper output)
{
    private const string Confession = LocalData.Mods + ":Cultist - Confession";
    private const string Rue = LocalData.Mods + ":Rue+";
    private const string RueXb = LocalData.Mods + ":RUEXB+";

    private static string Model(string group, string option, string slot)
        => Path.Combine(LocalData.Path(Confession), "p1", group, option, $"chara/equipment/e6144/model/c0201e6144{slot}.mdl");

    [LocalDataFact(Confession, Rue, RueXb)]
    [Trait("Suite", "Diagnostic")]
    public void Outfit_onto_RueXB_against_its_own_and_each_others_cloth()
    {
        string target = LocalData.Path(RueXb);
        var genA = SingleRefit.Sizes(target, "_dwn", "0201").First(o => o.FullLabel.EndsWith("Gen A"));
        var chest = SingleRefit.Sizes(target, "_top", "0201").First(o => o.FullLabel.EndsWith(" Puffy+Buff"));
        string dwn = Model("legs - valentione emissary's culottes", "watermelon rue", "_dwn");
        string sho = Model("shoes - valentione emissary's dress boots", "shoes and stockings", "_sho");
        string top = Model("top - valentione emissary's ruffled dress", "large rue", "_top");

        var made = new Dictionary<string, ModelParts>
        {
            ["_top"] = ModelPartReader.Read(File.ReadAllBytes(top))!,
            ["_dwn"] = ModelPartReader.Read(File.ReadAllBytes(dwn))!,
            ["_sho"] = ModelPartReader.Read(File.ReadAllBytes(sho))!,
        };
        var fitted = new Dictionary<string, ModelParts>();
        void Fit(string slot, SingleRefit.Request request)
        {
            var outcome = SingleRefit.Run(request, null, output.WriteLine);
            output.WriteLine($"## {slot}: {outcome.Message}");
            Assert.NotNull(outcome.Model);
            fitted[slot] = ModelPartReader.Read(outcome.Model!)!;
        }
        Fit("_top", new SingleRefit.Request(top, "_top", "0201", LocalData.Path(Rue), null, null, target, chest.Rel, null,
                                            TargetLegs: genA.Rel, OutfitLegs: dwn));
        Fit("_dwn", new SingleRefit.Request(dwn, "_dwn", "0201", LocalData.Path(Rue), null, null, target, genA.Rel, null));
        Fit("_sho", new SingleRefit.Request(sho, "_sho", "0201", LocalData.Path(Rue), null, null, target, genA.Rel, null));
        foreach (var (slot, model) in fitted)
            Assert.DoesNotContain(FacePoke.Find(model, whole: true, small: true), p => p.Depth > ThroughAtMost);

        foreach (var (what, models) in new[] { ("as made on Rue+", made), ("refitted onto RueXB+", fitted) })
        {
            output.WriteLine($"# {what}");
            foreach (var parts in models)
            {
                output.WriteLine($"  {parts.Key} parts:");
                foreach (var p in parts.Value.Parts.Where(p => p.Island < 0))
                    output.WriteLine($"    {p.Label} [{Path.GetFileNameWithoutExtension(p.Material)}] {p.Triangles.Length / 3} tris, attributes "
                                     + string.Join(" ", parts.Value.AttributeNames.Where((_, bit) => (p.AttributeMask & (1u << bit)) != 0))
                                     + Gap(parts.Value, p));
            }
            var legs = models["_dwn"];
            output.WriteLine("  _dwn skin through _dwn cloth, every face, by depth: " + string.Join(", ",
                FacePoke.Find(FacePoke.ClothOf(legs).ToList(), FacePoke.SkinOf(legs), whole: true, small: true)
                    .GroupBy(p => p.Part).Select(g => $"{g.Key}: {g.Count(p => p.Depth > 5e-5f)} > 0.05 mm, "
                                                      + $"{g.Count(p => p.Depth > 2e-4f)} > 0.2 mm, {g.Count(p => p.Depth > 5e-4f)} > 0.5 mm")));
            foreach (var through in FacePoke.Through(FacePoke.ClothOf(legs).ToList(), FacePoke.SkinOf(legs), whole: true, small: true)
                         .Where(t => t.Points.Max(p => p.Depth) > 5e-4f))
            {
                var (_, a, b, c) = through.Face;
                float longest = System.MathF.Max(System.Numerics.Vector3.Distance(a, b),
                    System.MathF.Max(System.Numerics.Vector3.Distance(b, c), System.Numerics.Vector3.Distance(c, a)));
                output.WriteLine($"    {through.Face.Part} face, longest edge {longest * 1000:0.0} mm: {through.Points.Count} skin points, "
                                 + $"deepest {through.Points.Max(p => p.Depth) * 1000:0.0} mm, at y {(a.Y + b.Y + c.Y) / 3:0.000}");
            }
            foreach (var skin in new[] { "_top", "_dwn", "_sho" })
            foreach (var cloth in new[] { "_top", "_dwn", "_sho" })
            {
                var points = FacePoke.SkinOf(models[skin]);
                var faces = FacePoke.ClothOf(models[cloth]).ToList();
                Report($"{skin} skin through {cloth} cloth, faces over 15 mm", FacePoke.Find(faces, points, whole: true));
                Report($"{skin} skin through {cloth} cloth, small faces too", FacePoke.Find(faces, points, whole: true, small: true));
            }
        }
    }

    private const float ThroughAtMost = 1e-4f;

    /// <summary>A cloth part's vertices against the model's skin: how far out along the nearest skin point's normal, as
    /// quartiles and the least (negative: under the skin).</summary>
    private static string Gap(ModelParts model, ModelPart part)
    {
        if (SecondSkinWriter.IsBodySkinMaterial(part.Material)) return string.Empty;
        var skin = FacePoke.SkinOf(model);
        if (skin.Count == 0) return string.Empty;
        var gaps = new List<float>();
        foreach (int v in part.Triangles.Distinct())
        {
            var at = new System.Numerics.Vector3(model.Positions[v * 3], model.Positions[v * 3 + 1], model.Positions[v * 3 + 2]);
            var near = skin.MinBy(s => System.Numerics.Vector3.DistanceSquared(s.At, at));
            if (System.Numerics.Vector3.Distance(near.At, at) < 0.02f)
                gaps.Add(System.Numerics.Vector3.Dot(at - near.At, near.Normal));
        }
        if (gaps.Count == 0) return "; no skin within 20 mm";
        gaps.Sort();
        float Q(float q) => gaps[(int)(q * (gaps.Count - 1))] * 1000;
        return $"; {gaps.Count} verts within 20 mm of skin, off it: min {Q(0):0.00}, q1 {Q(0.25f):0.00}, median {Q(0.5f):0.00}, q3 {Q(0.75f):0.00} mm";
    }

    private void Report(string what, List<FacePoke.Poke> pokes)
    {
        var shown = pokes.Where(p => p.Depth > SkinPress.Floor).OrderByDescending(p => p.Depth).ToList();
        output.WriteLine($"  {what}: {shown.Count} faces over 0.5 mm, deepest {(shown.Count == 0 ? 0 : shown[0].Depth) * 1000:0.0} mm");
        foreach (var group in shown.GroupBy(p => p.Part))
            output.WriteLine($"    {group.Key}: {group.Count()} faces, deepest {group.Max(p => p.Depth) * 1000:0.0} mm at y "
                             + $"{group.OrderByDescending(p => p.Depth).First().Centre.Y:0.000}");
    }
}
