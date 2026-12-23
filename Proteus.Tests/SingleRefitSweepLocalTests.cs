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
/// The refit IPC (<see cref="SingleRefit"/>) swept over Rue+ outfits onto RueXB+, as Sorcha asks for them: each top
/// with the outfit's legs, a shoe by its legs, a glove by its arms. Each refit is measured for clipping, and the author's
/// model as made on Rue+ alongside it, so what the refit brings apart from what the author left:
/// <list type="bullet">
/// <item>skin through the cloth's faces, read up to their rims (<see cref="FacePoke"/>, as <see cref="SkinPress"/> reads);</item>
/// <item>cloth vertices more than 1 mm under the model's own skin (skin over the cloth there);</item>
/// <item>the outfit's other refitted models: legs skin through the top's cloth, the top's skin through the legs' cloth,
/// the legs' skin through the shoes' cloth.</item>
/// </list>
/// Switched skin is checked with each of the outfit's actual option masks. These measurements cannot see textures (lace, alpha),
/// poses, physics, or the attributes that hide one model's skin under another's.
/// </summary>
[Trait("Speed", "Slow")]
[Trait("Suite", "Diagnostic")]
public partial class SingleRefitSweepLocalTests(ITestOutputHelper output)
{
    private const string Rue = LocalData.Mods + ":Rue+";
    private const string RueXb = LocalData.Mods + ":RUEXB+";
    private const string Hellbound = LocalData.Mods + ":Lith's Hellbound - Rue, LaRue";
    private const string Fiend = LocalData.Mods + ":[alee] Sloppy Fiend- Rue SML";
    private const string Shift = LocalData.Mods + ":Eclipse's Industrial Shift for YAB & Rue v1.0";
    private const string Empress = LocalData.Mods + ":Midnight Empress";
    private const string Romance = LocalData.Mods + ":Cultist - Dark Romance - HD textures";
    private const string Corvette = LocalData.Mods + ":Corvette, Outfit";

    private const float Shows = 0.0005f;
    private const float UnderSkin = 0.001f;

    private sealed record Outfit(string Name, string Mod, string[] Tops, string[] Legs, string? Shoes = null, string? Gloves = null);

    [LocalDataFact(Hellbound, Rue, RueXb)]
    public void Hellbound_onto_RueXB()
        => Sweep(new("Hellbound", Hellbound,
            ["top size/rue large/chara/equipment/e6114/model/c0201e6114_top.mdl",
             "top size/rue medium/chara/equipment/e6114/model/c0201e6114_top.mdl"],
            ["skirt size/rue wc/chara/equipment/e6114/model/c0201e6114_dwn.mdl"],
            Shoes: "shoes/chara/equipment/e6114/model/c0201e6114_sho.mdl"));

    [LocalDataFact(Fiend, Rue, RueXb)]
    public void Sloppy_Fiend_onto_RueXB()
        => Sweep(new("Sloppy Fiend", Fiend,
            ["top/rue l/chara/equipment/e6120/model/c0201e6120_top.mdl",
             "top/rue m/chara/equipment/e6120/model/c0201e6120_top.mdl",
             "top/rue s/chara/equipment/e6120/model/c0201e6120_top.mdl"],
            ["bottoms/rue wc/chara/equipment/e6120/model/c0201e6120_dwn.mdl"],
            Gloves: "install/gloves/chara/equipment/e0351/model/c0201e0351_glv.mdl"));

    [LocalDataFact(Shift, Rue, RueXb)]
    public void Industrial_Shift_onto_RueXB()
        => Sweep(new("Industrial Shift", Shift,
            ["top size/rue large/chara/equipment/e6165/model/c0201e6165_top.mdl",
             "top size/rue medium - buff/chara/equipment/e6165/model/c0201e6165_top.mdl",
             "top size/rue small/chara/equipment/e6165/model/c0201e6165_top.mdl"],
            ["shorts model/rue watermelon crushers/chara/equipment/e6153/model/c0201e6153_dwn.mdl",
             "shorts model/rue skull crushers/chara/equipment/e6153/model/c0201e6153_dwn.mdl"],
            Shoes: "boots/chara/equipment/e6096/model/c0201e6096_sho.mdl"));

    [LocalDataFact(Empress, Rue, RueXb)]
    public void Midnight_Empress_onto_RueXB()
        => Sweep(new("Midnight Empress", Empress,
            ["top size/rue+ l/chara/equipment/e6108/model/c0201e6108_top.mdl",
             "top size/rue+ m/chara/equipment/e6108/model/c0201e6108_top.mdl",
             "top size/rue+ s/chara/equipment/e6108/model/c0201e6108_top.mdl"],
            ["bottom size/rue wc/chara/equipment/e6010/model/c0201e6010_dwn.mdl",
             "bottom size/rue sc/chara/equipment/e6010/model/c0201e6010_dwn.mdl"]));

    [LocalDataFact(Romance, Rue, RueXb)]
    public void Dark_Romance_onto_RueXB()
        => Sweep(new("Dark Romance", Romance,
            ["chest - thavnairian bustier/large rue/chara/equipment/e0205/model/c0201e0205_top.mdl",
             "chest - thavnairian bustier/medium rue/chara/equipment/e0205/model/c0201e0205_top.mdl",
             "chest - thavnairian bustier/small rue/chara/equipment/e0205/model/c0201e0205_top.mdl"],
            ["legs - thavnairian tights/watermelon rue/chara/equipment/e0205/model/c0201e0205_dwn.mdl"],
            Shoes: "feet - thavnairian sandals/stockings only/chara/equipment/e0205/model/c0201e0205_sho.mdl",
            Gloves: "chest - thavnairian bustier/flat/chara/equipment/e0205/model/c0201e0205_glv.mdl"));

    [LocalDataFact(Corvette, Rue, RueXb)]
    public void Corvette_onto_RueXB()
        => Sweep(new("Corvette", Corvette,
            ["top/rue large/chara/equipment/e6162/model/c0201e6162_top.mdl",
             "top/rue medium/chara/equipment/e6162/model/c0201e6162_top.mdl",
             "top/rue small/chara/equipment/e6162/model/c0201e6162_top.mdl"],
            ["bottoms/skirt rue wc/chara/equipment/e6162/model/c0201e6162_dwn.mdl",
             "bottoms/skirt rue sc/chara/equipment/e6162/model/c0201e6162_dwn.mdl",
             "panties/rue wc/chara/equipment/e6161/model/c0201e6161_dwn.mdl"]));

    private static readonly string[] Chests = ["Small", "Puffy", "Puffy+Buff"];

    private void Sweep(Outfit outfit)
    {
        string target = LocalData.Path(RueXb), source = LocalData.Path(Rue), root = LocalData.Path(outfit.Mod);
        var tops = SingleRefit.Sizes(target, "_top", "0201");
        var chests = Chests.Select(chest => tops.First(o => o.FullLabel.EndsWith(" " + chest))).ToList();
        var legs = SingleRefit.Sizes(target, "_dwn", "0201").Where(o => o.FullLabel.Split('·').Last().Trim().StartsWith("Gen ")).ToList();
        var genA = legs.First(o => o.FullLabel.EndsWith("Gen A"));
        string? outfitLegs = outfit.Legs.Length > 0 ? Path.Combine(root, outfit.Legs[0]) : null;
        output.WriteLine($"######## {outfit.Name}");

        // Report legs first so every top and shoe can be compared with the same parsed Gen A models.
        IEnumerable<(string Rel, string Slot, BodyOption Size)> Jobs()
        {
            foreach (string rel in outfit.Legs)
                foreach (var size in legs) yield return (rel, "_dwn", size);
            foreach (string rel in outfit.Tops)
                foreach (var size in chests) yield return (rel, "_top", size);
            if (outfit.Shoes is { } shoes) yield return (shoes, "_sho", genA);
            if (outfit.Gloves is { } gloves)
                foreach (var size in chests) yield return (gloves, "_glv", size);
        }

        // Bound simultaneous model builds. Only the reader below writes test output or keeps models across rows.
        var rows = Jobs().AsParallel().AsOrdered().WithDegreeOfParallelism(4).Select(job =>
        {
            var (rel, slot, size) = job;
            var seams = new List<string>();
            var request = new SingleRefit.Request(Path.Combine(root, rel), slot, "0201", source, null, null, target, size.Rel, null,
                                                 TargetLegs: slot == "_top" ? genA.Rel : null,
                                                 OutfitLegs: slot is "_top" or "_sho" ? outfitLegs : null, SourceHint: Hint(rel));
            var result = SingleRefit.Run(request, null, line => { if (line.Contains("seam stretched")) seams.Add(line); });
            return (job, result, seams);
        });

        var legsOnGenA = new List<(string Option, ModelParts Model, ModelParts Author)>();
        var originals = new Dictionary<string, ModelParts>();
        var worn = new Dictionary<string, ModelParts>();
        foreach (var ((rel, slot, size), result, seams) in rows)
        {
            output.WriteLine($"## {slot} {Option(rel)} -> {size.FullLabel.Split('·').Last().Trim()}");
            output.WriteLine($"   {result.Message}");
            foreach (string seam in seams) output.WriteLine($"   {seam.Trim()}");
            var options = Options(outfit.Mod, slot);
            if (options.Length != 0 || outfit.Mod == Romance) Assert.NotNull(result.Model);
            if (result.Model is not { } bytes) continue;

            var model = Read(bytes);
            if (!originals.TryGetValue(rel, out var author))
                originals[rel] = author = Read(File.ReadAllBytes(Path.Combine(root, rel)));
            void Compare(ModelParts piece, ModelParts original, string optionName = "")
            {
                if (slot == "_dwn" && size.Rel == genA.Rel)
                    legsOnGenA.Add(($"{Option(rel)} {optionName}".TrimEnd(), piece, original));
                Report(piece, original);
                // Retain the first authored size and the "Show all" mask for the complete outfit.
                if (outfit.Mod == Romance && (options.Length == 0 || optionName == options[0].Option)
                    && (size.Rel == genA.Rel || size.FullLabel.EndsWith(" Puffy+Buff", StringComparison.Ordinal)))
                    worn.TryAdd(slot, piece);
                if (slot is not ("_top" or "_sho")) return;
                foreach (var (option, leg, originalLeg) in legsOnGenA)
                {
                    string name = slot == "_top" ? "top" : "shoes";
                    Across($"   legs ({option}) skin through the {name}'s cloth", piece, leg, original, originalLeg);
                    if (slot == "_top")
                        Across($"   top skin through the legs' ({option}) cloth", leg, piece, originalLeg, original);
                }
            }

            if (options.Length == 0)
            {
                Compare(model, author);
                if (outfit.Mod == Romance) RefitVariantChecks.CheckSurface(output, slot, model, model);
            }
            foreach (var (mask, option) in options)
            {
                var drawn = RefitVariantChecks.Draw(model, slot, mask);
                var original = RefitVariantChecks.Draw(author, slot, mask);
                output.WriteLine($"   {option}");
                Compare(drawn, original, option);
                CheckOption(outfit.Mod, drawn, original, option);
            }
        }
        if (outfit.Mod == Romance)
        {
            CheckJoin(worn, "_top", "_dwn");
            CheckJoin(worn, "_top", "_glv");
            CheckJoin(worn, "_dwn", "_sho");
        }
    }

    private void Report(ModelParts after, ModelParts made)
    {
        output.WriteLine($"   skin through cloth: {Through(after)}   [author on Rue+: {Through(made)}]");
        output.WriteLine($"   cloth under its skin: {Under(after)}   [author on Rue+: {Under(made)}]");
    }

    internal static string Option(string rel) => rel[..Math.Max(0, rel.IndexOf("/chara/", StringComparison.Ordinal))];

    /// <summary>The size word after "rue" in an option's folder, as Sorcha's hint reads a mod's own size name; none when
    /// no size word follows ("rue wc").</summary>
    internal static string? Hint(string rel) => SizeWord(Option(rel));

    /// <summary>The size word right after "rue" in a text, else none.</summary>
    internal static string? SizeWord(string text)
        => System.Text.RegularExpressions.Regex.Match(text, @"rue\+?[\s_-]*(xxs|xs|s|m|l|xl|xxl|small|medium|large)(?![\p{L}\p{N}])",
                                                      System.Text.RegularExpressions.RegexOptions.IgnoreCase) is { Success: true } m
            ? m.Groups[1].Value
            : null;

    private static ModelParts Read(byte[] model) => ModelPartReader.Read(model) ?? throw new InvalidDataException("unreadable model");

    private void Across(string what, ModelParts cloth, ModelParts skin, ModelParts authorCloth, ModelParts authorSkin)
    {
        var pokes = FacePoke.Find(FacePoke.ClothOf(cloth), FacePoke.SkinOf(skin), whole: true);
        var author = FacePoke.Find(FacePoke.ClothOf(authorCloth), FacePoke.SkinOf(authorSkin), whole: true);
        if (pokes.All(p => p.Depth < Shows) && author.All(p => p.Depth < Shows)) return;
        output.WriteLine($"{what}: {Summary(pokes)}   [author on Rue+: {Summary(author)}]");
    }

    private static string Through(ModelParts model) => Summary(FacePoke.Find(model, whole: true));

    private static string Summary(List<FacePoke.Poke> pokes)
    {
        var shown = pokes.Where(p => p.Depth >= Shows).ToList();
        if (shown.Count == 0) return "none";
        var spots = shown.GroupBy(p => Where(p.Centre))
                         .OrderByDescending(g => g.Max(p => p.Depth)).Take(4)
                         .Select(g => $"{g.Key} {g.Max(p => p.Depth) * 1000:0.0} mm ({g.Count()})");
        return $"{shown.Count} faces, max {shown.Max(p => p.Depth) * 1000:0.0} mm: {string.Join("; ", spots)}";
    }

    /// <summary>Cloth vertices under the nearest skin triangle within 10 mm, measured along its normal.</summary>
    private static string Under(ModelParts model, ModelParts? clothModel = null, float threshold = UnderSkin)
    {
        var skin = new BodySurface(model, BodySurface.CellFor(BodyRetarget.MeanEdgeOf(model)));
        var under = new List<(Vector3 At, float Depth)>();
        var cloth = (clothModel ?? model).Parts.Where(FacePoke.IsCloth).SelectMany(p => p.Triangles).Distinct();
        foreach (int v in cloth)
        {
            var p = new Vector3(model.Positions[v * 3], model.Positions[v * 3 + 1], model.Positions[v * 3 + 2]);
            if (!skin.Nearest(p, 0.01f, out var hit)) continue;
            float depth = Vector3.Dot(hit.Point - p, hit.Normal);
            if (depth > threshold) under.Add((p, depth));
        }
        if (under.Count == 0) return "none";
        var spots = under.GroupBy(u => Where(u.At)).OrderByDescending(g => g.Count()).Take(4)
                         .Select(g => $"{g.Key} {g.Max(u => u.Depth) * 1000:0.0} mm ({g.Count()})");
        return $"{under.Count} vertices, max {under.Max(u => u.Depth) * 1000:0.0} mm: {string.Join("; ", spots)}";
    }

    /// <summary>A rough body region for a point on a standing Midlander-height female: by height, side and front or back.</summary>
    private static string Where(Vector3 p)
    {
        string side = MathF.Abs(p.X) < 0.03f ? "mid" : p.X > 0 ? "+x" : "-x";
        string face = p.Z >= 0 ? "front" : "back";
        string part = p.Y switch
        {
            _ when p.Y > 1.0f && MathF.Abs(p.X) > 0.2f => "arm",
            > 1.32f => "neck/shoulders",
            > 1.13f => "chest",
            > 0.98f => "waist",
            > 0.82f => "hips/crotch",
            > 0.55f => "thigh",
            > 0.38f => "knee",
            > 0.1f => "calf",
            _ => "foot",
        };
        return $"{part} {side} {face} y{p.Y:0.00}";
    }
}
