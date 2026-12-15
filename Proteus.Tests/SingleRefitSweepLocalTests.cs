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
/// The refit IPC (<see cref="SingleRefit"/>) swept over five Rue+ outfits onto RueXB+, as Sorcha asks for them: each top
/// with the outfit's legs, a shoe by its legs, a glove by its arms. Each refit is measured for clipping, and the author's
/// model as made on Rue+ alongside it, so what the refit brings apart from what the author left:
/// <list type="bullet">
/// <item>skin through the cloth's faces, read up to their rims (<see cref="FacePoke"/>, as <see cref="SkinPress"/> reads);</item>
/// <item>cloth vertices more than 1 mm under the model's own skin (skin over the cloth there);</item>
/// <item>the outfit's other refitted models: legs skin through the top's cloth, the top's skin through the legs' cloth,
/// the legs' skin through the shoes' cloth.</item>
/// </list>
/// It reports and asserts nothing: a QA read before trying the fits in game. It does not see textures (lace, alpha),
/// poses, physics, or the attributes that hide one model's skin under another's.
/// </summary>
[Trait("Speed", "Slow")]
public class SingleRefitSweepLocalTests(ITestOutputHelper output)
{
    private const string Rue = LocalData.Mods + ":Rue+";
    private const string RueXb = LocalData.Mods + ":RUEXB+";
    private const string Hellbound = LocalData.Mods + ":Lith's Hellbound - Rue, LaRue";
    private const string Fiend = LocalData.Mods + ":[alee] Sloppy Fiend- Rue SML";
    private const string Shift = LocalData.Mods + ":Eclipse's Industrial Shift for YAB & Rue v1.0";
    private const string Empress = LocalData.Mods + ":Midnight Empress";
    private const string Corvette = LocalData.Mods + ":Corvette, Outfit";

    private const float Shows = 0.0005f;
    private const float UnderSkin = 0.001f;

    private sealed record Outfit(string Name, string Mod, string[] Tops, string[] Legs, string? Shoes = null, string? Gloves = null);

    private static readonly Outfit[] Outfits =
    [
        new("Hellbound", Hellbound,
            ["top size/rue large/chara/equipment/e6114/model/c0201e6114_top.mdl",
             "top size/rue medium/chara/equipment/e6114/model/c0201e6114_top.mdl"],
            ["skirt size/rue wc/chara/equipment/e6114/model/c0201e6114_dwn.mdl"],
            Shoes: "shoes/chara/equipment/e6114/model/c0201e6114_sho.mdl"),
        new("Sloppy Fiend", Fiend,
            ["top/rue l/chara/equipment/e6120/model/c0201e6120_top.mdl",
             "top/rue m/chara/equipment/e6120/model/c0201e6120_top.mdl",
             "top/rue s/chara/equipment/e6120/model/c0201e6120_top.mdl"],
            ["bottoms/rue wc/chara/equipment/e6120/model/c0201e6120_dwn.mdl"],
            Gloves: "install/gloves/chara/equipment/e0351/model/c0201e0351_glv.mdl"),
        new("Industrial Shift", Shift,
            ["top size/rue large/chara/equipment/e6165/model/c0201e6165_top.mdl",
             "top size/rue medium - buff/chara/equipment/e6165/model/c0201e6165_top.mdl",
             "top size/rue small/chara/equipment/e6165/model/c0201e6165_top.mdl"],
            ["shorts model/rue watermelon crushers/chara/equipment/e6153/model/c0201e6153_dwn.mdl",
             "shorts model/rue skull crushers/chara/equipment/e6153/model/c0201e6153_dwn.mdl"],
            Shoes: "boots/chara/equipment/e6096/model/c0201e6096_sho.mdl"),
        new("Midnight Empress", Empress,
            ["top size/rue+ l/chara/equipment/e6108/model/c0201e6108_top.mdl",
             "top size/rue+ m/chara/equipment/e6108/model/c0201e6108_top.mdl",
             "top size/rue+ s/chara/equipment/e6108/model/c0201e6108_top.mdl"],
            ["bottom size/rue wc/chara/equipment/e6010/model/c0201e6010_dwn.mdl",
             "bottom size/rue sc/chara/equipment/e6010/model/c0201e6010_dwn.mdl"]),
        new("Corvette", Corvette,
            ["top/rue large/chara/equipment/e6162/model/c0201e6162_top.mdl",
             "top/rue medium/chara/equipment/e6162/model/c0201e6162_top.mdl",
             "top/rue small/chara/equipment/e6162/model/c0201e6162_top.mdl"],
            ["bottoms/skirt rue wc/chara/equipment/e6162/model/c0201e6162_dwn.mdl",
             "bottoms/skirt rue sc/chara/equipment/e6162/model/c0201e6162_dwn.mdl",
             "panties/rue wc/chara/equipment/e6161/model/c0201e6161_dwn.mdl"]),
    ];

    private static readonly string[] Chests = ["Small", "Puffy", "Puffy+Buff"];

    [LocalDataFact(Hellbound, Fiend, Shift, Empress, Corvette, Rue, RueXb)]
    [Trait("Suite", "Diagnostic")]
    public void Five_Rue_outfits_onto_RueXB()
    {
        string target = LocalData.Path(RueXb), source = LocalData.Path(Rue);
        var tops = SingleRefit.Sizes(target, "_top", "0201");
        var legs = SingleRefit.Sizes(target, "_dwn", "0201").Where(o => o.FullLabel.Split('·').Last().Trim().StartsWith("Gen ")).ToList();
        output.WriteLine($"RueXB+ tops: {string.Join(", ", tops.Select(o => o.FullLabel))}");
        output.WriteLine($"RueXB+ legs: {string.Join(", ", legs.Select(o => o.FullLabel))}");
        var genA = legs.First(o => o.FullLabel.EndsWith("Gen A"));

        foreach (var outfit in Outfits)
        {
            string root = LocalData.Path(outfit.Mod);
            string Full(string rel) => Path.Combine(root, rel);
            output.WriteLine("");
            output.WriteLine($"######## {outfit.Name}");

            // Legs first: every legs size, and the Gen A ones kept for the tops and shoes.
            var legsOnGenA = new List<(string Option, byte[] Model, byte[] Author)>();
            foreach (string rel in outfit.Legs)
                foreach (var size in legs)
                {
                    var made = Refit(outfit, rel, "_dwn", size.Rel, size.FullLabel, source, target);
                    if (made is { } m && size.Rel == genA.Rel) legsOnGenA.Add((Option(rel), m, File.ReadAllBytes(Full(rel))));
                }
            string? outfitLegs = outfit.Legs.Length > 0 ? Full(outfit.Legs[0]) : null;

            foreach (string rel in outfit.Tops)
                foreach (string chest in Chests)
                {
                    var size = tops.First(o => o.FullLabel.EndsWith(" " + chest));
                    var made = Refit(outfit, rel, "_top", size.Rel, size.FullLabel, source, target, genA.Rel, outfitLegs);
                    if (made is null) continue;
                    var authorTop = File.ReadAllBytes(Full(rel));
                    foreach (var (option, legsModel, authorLegs) in legsOnGenA)
                    {
                        Across($"   legs ({option}) skin through the top's cloth", made, legsModel, authorTop, authorLegs);
                        Across($"   top skin through the legs' ({option}) cloth", legsModel, made, authorLegs, authorTop);
                    }
                }

            if (outfit.Shoes is { } shoes)
            {
                var made = Refit(outfit, shoes, "_sho", genA.Rel, genA.FullLabel, source, target);
                if (made is not null)
                    foreach (var (option, legsModel, authorLegs) in legsOnGenA)
                        Across($"   legs ({option}) skin through the shoes' cloth", made, legsModel, File.ReadAllBytes(Full(shoes)), authorLegs);
            }
            if (outfit.Gloves is { } gloves)
                foreach (string chest in Chests)
                {
                    var size = tops.First(o => o.FullLabel.EndsWith(" " + chest));
                    Refit(outfit, gloves, "_glv", size.Rel, size.FullLabel, source, target);
                }
        }
    }

    private static string Option(string rel) => rel[..Math.Max(0, rel.IndexOf("/chara/", StringComparison.Ordinal))];

    /// <summary>One refit, reported with its clipping beside the author's; the refitted model, or null when refused.</summary>
    private byte[]? Refit(Outfit outfit, string rel, string slot, string targetSize, string targetLabel, string source, string target,
                          string? targetLegs = null, string? outfitLegs = null)
    {
        string garment = Path.Combine(LocalData.Path(outfit.Mod), rel);
        var seams = new List<string>();
        var outcome = SingleRefit.Run(new SingleRefit.Request(garment, slot, "0201", source, null, null, target, targetSize, null,
                                                              TargetLegs: targetLegs, OutfitLegs: outfitLegs,
                                                              SourceHint: Hint(rel)),
                                      null, line => { if (line.Contains("seam stretched")) seams.Add(line); });
        string sizeName = targetLabel.Split('·').Last().Trim();
        output.WriteLine($"## {slot} {Option(rel)} -> {sizeName}");
        output.WriteLine($"   {outcome.Message}");
        foreach (string seam in seams) output.WriteLine($"   {seam.Trim()}");
        if (outcome.Model is not { } model) return null;

        var after = Read(model);
        var made = Read(File.ReadAllBytes(garment));
        output.WriteLine($"   skin through cloth: {Through(after)}   [author on Rue+: {Through(made)}]");
        output.WriteLine($"   cloth under its skin: {Under(after)}   [author on Rue+: {Under(made)}]");
        return model;
    }

    /// <summary>The size word after "rue" in an option's folder, as Sorcha's hint reads a mod's own size name; none when
    /// no size word follows ("rue wc").</summary>
    private static string? Hint(string rel)
        => System.Text.RegularExpressions.Regex.Match(Option(rel), @"rue\+?[\s_-]*(xxs|xs|s|m|l|xl|xxl|small|medium|large)(?![\p{L}\p{N}])",
                                                      System.Text.RegularExpressions.RegexOptions.IgnoreCase) is { Success: true } m
            ? m.Groups[1].Value
            : null;

    private static ModelParts Read(byte[] model) => ModelPartReader.Read(model) ?? throw new InvalidDataException("unreadable model");

    private void Across(string what, byte[] clothModel, byte[] skinModel, byte[] authorCloth, byte[] authorSkin)
    {
        var cloth = Read(clothModel);
        var skin = Read(skinModel);
        var pokes = FacePoke.Find(FacePoke.ClothOf(cloth), FacePoke.SkinOf(skin), whole: true);
        var author = FacePoke.Find(FacePoke.ClothOf(Read(authorCloth)), FacePoke.SkinOf(Read(authorSkin)), whole: true);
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

    /// <summary>Cloth vertices more than <see cref="UnderSkin"/> under the nearest skin point within 10 mm, along its normal.</summary>
    private static string Under(ModelParts model)
    {
        var skin = FacePoke.SkinOf(model);
        var grid = new Dictionary<(int, int, int), List<int>>();
        for (int i = 0; i < skin.Count; i++)
        {
            var key = Cell(skin[i].At);
            if (!grid.TryGetValue(key, out var bucket)) grid[key] = bucket = [];
            bucket.Add(i);
        }
        var under = new List<(Vector3 At, float Depth)>();
        var cloth = model.Parts.Where(p => p.Island < 0 && !SecondSkinWriter.IsBodySkinMaterial(p.Material)
                                           && !BodyRetarget.IsBodyAdornmentMaterial(p.Material)
                                           && !BodyRetarget.IsBodyExtraMaterial(p.Material))
                         .SelectMany(p => p.Triangles).Distinct();
        foreach (int v in cloth)
        {
            var p = new Vector3(model.Positions[v * 3], model.Positions[v * 3 + 1], model.Positions[v * 3 + 2]);
            var (x, y, z) = Cell(p);
            int best = -1;
            float bestSq = 0.01f * 0.01f;
            for (int dx = -1; dx <= 1; dx++)
            for (int dy = -1; dy <= 1; dy++)
            for (int dz = -1; dz <= 1; dz++)
                if (grid.TryGetValue((x + dx, y + dy, z + dz), out var bucket))
                    foreach (int i in bucket)
                    {
                        float d = Vector3.DistanceSquared(skin[i].At, p);
                        if (d < bestSq) (bestSq, best) = (d, i);
                    }
            if (best < 0) continue;
            float depth = -Vector3.Dot(p - skin[best].At, skin[best].Normal);
            if (depth > UnderSkin) under.Add((p, depth));
        }
        if (under.Count == 0) return "none";
        var spots = under.GroupBy(u => Where(u.At)).OrderByDescending(g => g.Count()).Take(4)
                         .Select(g => $"{g.Key} {g.Max(u => u.Depth) * 1000:0.0} mm ({g.Count()})");
        return $"{under.Count} vertices, max {under.Max(u => u.Depth) * 1000:0.0} mm: {string.Join("; ", spots)}";
    }

    private static (int, int, int) Cell(Vector3 p)
        => ((int)MathF.Floor(p.X / 0.01f), (int)MathF.Floor(p.Y / 0.01f), (int)MathF.Floor(p.Z / 0.01f));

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
