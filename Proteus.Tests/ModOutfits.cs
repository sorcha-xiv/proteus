using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Proteus.Services;

namespace Proteus.Tests;

/// <summary>
/// The outfits installed mods draw on a Midlander woman, read from each mod's own option file (Penumbra's
/// <c>meta.json</c>), since a model's file name often says nothing ("Cowkini/Top/top.mdl"): every top with the legs and
/// shoes its mod puts on with it, then the legs no top took. An outfit's body is the one its option names, else the
/// option's group, the mod, or the mod's description, as Sorcha reads it; of a text naming several, Rue+ when it is one,
/// and with none named, the body whose skin its models draw (<see cref="BySkin"/>). A pack can draw a top over legs made on
/// another body ("Frilly Bikini": TF3 over Tre). A mod with a version for RueXB+ is left out, since Sorcha offers no fit for it.
/// </summary>
internal static class ModOutfits
{
    /// <summary>What is worn with an outfit's first garment (a top, or legs alone): the body mod's folder they were made
    /// on, that garment's slot, the other two models, null for none, how the mod names their sizes, the attributes the
    /// mod's default options switch off, and the body mod's folder each of the other two was made on.</summary>
    internal sealed record Outfit(string Body, string Slot, string? Legs, string? Shoes, IReadOnlySet<string> Hidden,
                                  string? LegsHint, string? ShoesHint, string? LegsBody = null, string? ShoesBody = null);

    /// <summary>The bodies a mod may name, as Sorcha's BodyMods lists them, each with the folder of the body mod a refit
    /// reads its sizes from; null for one whose outfits are not taken.</summary>
    private static readonly (string Label, string? Folder, Regex Name)[] Bodies =
    [
        ("Eve", "Eve", Word(@"(?<!christmas |year'?s )\beve\b")),
        ("Gen3", "Tight&Firm-Gen3Body-Installer", Word(@"\bgen ?3(?:body)?\b|\btight ?(?:&|and) ?firm\b|\bt(?:n|&)?f ?3\b")),
        ("Tre", "Tre", Word(@"\btre\b")),
        ("Rue+", "Rue+", Word(@"\brue\b")),
        ("RueXB+", null, Word(@"\brue ?xb")),
        ("Bibo+", "[HS] Bibo+ (Bibo+ Base Install)", Word(@"\bbibo")),
        ("Bimbo+", "[HS] Rox+", Word(@"\bbimbo\b|\brox\+")),
        ("YAB", "The Basics _ Rue+ & YAB+", Word(@"\byab\b|\byet another body")), ("Lavabod", null, Word(@"\blavabod")),
        ("LaRue", null, Word(@"\blarue\b")), ("Neolithe", null, Word(@"\bneolithe")), ("TBSE", null, Word(@"\btbse|\bthe body se\b")),
    ];

    private static readonly Regex SizeAfter = Word(@"\G[+\s_-]*(xxs|xs|s|m|l|xl|xxl|small|medium|large)(?![\p{L}\p{N}])");
    private static readonly Regex Model = Word(@"^chara/equipment/(e\d{4})/model/c0201e\d{4}(_top|_dwn|_sho)\.mdl$");

    private static readonly Regex Skin = Word(@"mt_c\d{4}b\d{4}_([a-z0-9_]+)\.mtrl");

    /// <summary>One model a mod serves: its set and slot, its file, the option serving it, the body it names (null when no
    /// text or several name one), and the one it is taken to be made on.</summary>
    private sealed record Served(string Set, string Slot, string File, Option From, string? Body, string? On)
    {
        /// <summary>How the option serving it names its size: its name, then its group's, each after the body's
        /// (<see cref="SizeNames.Named"/>); the body's name alone where no option serves it.</summary>
        public string? Hint => From.Name.Length == 0 ? On : $"{On} {From.Name}\n{On} {From.Group}";
    }

    /// <summary>One option, or the mod's default data (no names): whether it is on by default, whether it is the only one
    /// its group can have on, and what it switches.</summary>
    private sealed record Option(string Group, string Name, bool On, bool Alone, JsonElement Data);

    /// <summary>Every outfit this run takes, once per top's content, by mod, whose body mod is installed. Those made on Rue+
    /// come only with <paramref name="rue"/>: the tops and bottoms gates cover their pieces.</summary>
    internal static IEnumerable<RefitCorpus.Garment> All(string mods, bool rue)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var dir in Directory.EnumerateDirectories(mods).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
        {
            string mod = Path.GetFileName(dir), meta = Path.Combine(dir, "meta.json");
            // A body mod can be clothes as well ("The Basics", which holds YAB's sizes), so one is looked into when asked for.
            if (mod.Contains(" on RueXB+", StringComparison.OrdinalIgnoreCase) || !File.Exists(meta)
                || !rue && Bodies.Any(b => string.Equals(b.Folder, mod, StringComparison.OrdinalIgnoreCase)) || mod == "RUEXB+") continue;
            using var json = JsonDocument.Parse(File.ReadAllBytes(meta));
            foreach (var garment in Of(dir, mod, json.RootElement))
                if ((rue || garment.Outfit!.Body != "Rue+") && Directory.Exists(Path.Combine(mods, garment.Outfit!.Body)) && RefitCorpus.Asked(mod, garment.Rel)
                    && seen.Add(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(garment.Path))))) yield return garment;
        }
    }

    private static IEnumerable<RefitCorpus.Garment> Of(string dir, string mod, JsonElement root)
    {
        var options = Options(root).ToList();
        if (options.Any(o => Named(o.Name).Contains("RueXB+") || Named(o.Group).Contains("RueXB+"))) return [];
        string description = Text(root, "Description");
        var bySkin = new Lazy<string?>(() => BySkin(dir));
        var served = options.SelectMany(option => Files(option).Select(file =>
        {
            string[] texts = [option.Name, option.Group, mod, description];
            string text = texts.FirstOrDefault(t => Named(t).Length > 0) ?? "";
            var named = Named(text);
            string? body = named is [var only] ? only : null;
            return new Served(file.Set, file.Slot, Path.GetFullPath(BodySizeCatalog.ResolveCaseInsensitive(dir, file.File)), option, body,
                              body ?? (named.Contains("Rue+") ? "Rue+" : named.Length == 0 ? bySkin.Value : null));
        })).Where(s => File.Exists(s.File)).ToList();

        // What the mod draws with a garment: its default piece, of the same item first; one named for another body only as
        // the same item's default, with none of the garment's own.
        Served? With(Served worn, string slot) => served
            .Where(s => s.Slot == slot && (s.From.On || s.Set == worn.Set) && (s.Body == worn.Body || s.Body is null))
            .OrderByDescending(s => s.Set == worn.Set).ThenByDescending(s => s.From.On).FirstOrDefault()
            ?? served.FirstOrDefault(s => s.Slot == slot && s.From.On && s.Set == worn.Set && Folder(s.On) is not null);

        string? BodyUnder(Served worn, Served? piece) => piece is null ? null : Folder(piece.Body) ?? Folder(worn.On);

        // The size word after the body's name says the main garment's, as in "Rue+ M", when its option names none.
        RefitCorpus.Garment Worn(Served first, Served? legs) => new(mod, Path.GetRelativePath(dir, first.File).Replace('\\', '/'), first.File,
            string.Join('\n', new[] { first.Hint, Hint(first.On, [mod, description]) }.OfType<string>()) is { Length: > 0 } hint ? hint : null,
            new Outfit(Folder(first.On)!, first.Slot, legs?.File, With(first, "_sho") is { } shoes ? shoes.File : null, Hidden(options, first.From),
                       legs?.Hint, With(first, "_sho")?.Hint, BodyUnder(first, legs), BodyUnder(first, With(first, "_sho"))));

        var made = served.Where(s => Folder(s.On) is not null).ToList();
        var tops = made.Where(s => s.Slot == "_top").DistinctBy(s => s.File, StringComparer.OrdinalIgnoreCase)
            .Select(top => Worn(top, With(top, "_dwn"))).ToList();
        var taken = tops.Select(t => t.Outfit!.Legs).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        return [.. tops, .. made.Where(s => s.Slot == "_dwn" && !taken.Contains(s.File))
            .DistinctBy(s => s.File, StringComparer.OrdinalIgnoreCase).Select(legs => Worn(legs, null))];
    }

    /// <summary>The mod's default data, then its options by their group's priority, a group's first.</summary>
    private static IEnumerable<Option> Options(JsonElement root)
    {
        if (root.TryGetProperty("DefaultData", out var data)) yield return new Option("", "", true, false, data);
        if (!root.TryGetProperty("Groups", out var groups)) yield break;
        foreach (var group in groups.EnumerateArray().OrderBy(g => Number(g, "Priority")))
        {
            if (Text(group, "Type") is not ("Single" or "Multi") || !group.TryGetProperty("Options", out var options)) continue;
            bool alone = Text(group, "Type") == "Single";
            long chosen = Number(group, "DefaultSettings");
            int at = 0;
            foreach (var option in options.EnumerateArray())
            {
                yield return new Option(Text(group, "Name"), Text(option, "Name"), alone ? at == chosen : (chosen >> at & 1) != 0, alone, option);
                at++;
            }
        }
    }

    private static IEnumerable<(string Set, string Slot, string File)> Files(Option option)
    {
        if (!option.Data.TryGetProperty("Files", out var files)) yield break;
        foreach (var file in files.EnumerateObject())
            if (Model.Match(file.Name) is { Success: true } model)
                yield return (model.Groups[1].Value, model.Groups[2].Value.ToLowerInvariant(), file.Value.GetString()!);
    }

    /// <summary>The attributes switched off with the default options and <paramref name="chosen"/> on, which takes the
    /// place of its group's default when only one can be on.</summary>
    private static HashSet<string> Hidden(IEnumerable<Option> options, Option chosen)
    {
        var hidden = new HashSet<string>(StringComparer.Ordinal);
        foreach (var option in options.Where(o => ReferenceEquals(o, chosen) || o.On && !(chosen.Alone && o.Group == chosen.Group)))
        {
            if (!option.Data.TryGetProperty("Manipulations", out var edits)) continue;
            foreach (var edit in edits.EnumerateArray().Where(e => Text(e, "Type") == "Atr"))
            {
                var what = edit.GetProperty("Manipulation");
                if (!what.TryGetProperty("Entry", out var entry)) continue;
                if (entry.ValueKind == JsonValueKind.False) hidden.Add(Text(what, "Attribute"));
                else if (entry.ValueKind == JsonValueKind.True) hidden.Remove(Text(what, "Attribute"));
            }
        }
        return hidden;
    }

    /// <summary>The body of a mod that names none, as Sorcha guesses it (its GarmentSkin): Gen3 and Eve kept the game's own
    /// skin materials, Eve with some of its own, and a dozen bodies share Bibo+'s, which says nothing.</summary>
    private static string? BySkin(string dir)
    {
        var skins = Directory.EnumerateFiles(dir, "*.mdl", SearchOption.AllDirectories).Take(64)
            .SelectMany(file => Skin.Matches(System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(file))).Select(m => m.Groups[1].Value.ToLowerInvariant()))
            .ToHashSet(StringComparer.Ordinal);
        return skins.Any(s => s.StartsWith("bibo", StringComparison.Ordinal)) ? null
            : skins.Any(s => s.StartsWith("eve", StringComparison.Ordinal) || s == "secretgarden") ? "Eve"
            : skins.Contains("a") || skins.Contains("b") ? "Gen3" : null;
    }

    private static string[] Named(string text) => [.. Bodies.Where(b => b.Name.IsMatch(text)).Select(b => b.Label)];

    private static string? Folder(string? body) => Bodies.FirstOrDefault(b => b.Label == body).Folder;

    /// <summary>The size word right after the body's name in the first of the texts that has one.</summary>
    private static string? Hint(string? body, IEnumerable<string> texts)
        => body is null ? null : texts.SelectMany(text => Bodies.First(b => b.Label == body).Name.Matches(text)
                .Select(name => SizeAfter.Match(text, name.Index + name.Length)))
            .FirstOrDefault(size => size.Success)?.Groups[1].Value;

    private static string Text(JsonElement of, string property)
        => of.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : "";

    private static long Number(JsonElement of, string property)
        => of.TryGetProperty(property, out var value) && value.TryGetInt64(out long number) ? number : 0;

    private static Regex Word(string pattern) => new(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
}
