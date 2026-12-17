using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Proteus.Services;
using Xunit;
using Xunit.Abstractions;

namespace Proteus.Tests;

/// <summary>
/// Every Rue+ top installed under <c>PROTEUS_MODS</c>, refitted through the refit IPC onto RueXB+ Small, Puffy and
/// Puffy+Buff as Sorcha asks for it (Gen A hips, its size read off the model and settled by the option's size word), and
/// drawn as a camera sees the chest (<see cref="ChestRender.BustShowing"/>): no fit may show more skin through its cloth
/// near the nipples than the author's own model does on Rue+, past <see cref="Tolerance"/>. A top is any
/// <c>c0201e*_top.mdl</c> whose path inside its mod names Rue and not RueXB, once per file content; the body mods, the
/// fits Sorcha installed and Proteus's backups are left out. A top the refit refuses (not made on Rue+, or a size it
/// cannot tell) is listed, not failed.
/// <para/>
/// The tuned cases each fixed one outfit and measured it with the press's own reading, which could not see what it
/// missed: "[Adonis] Justice - Lotus Dust" onto Puffy+Buff read clean and showed the areola's rim through the cloth in
/// game. This reads every top the same way, by what shows.
/// </summary>
[Trait("Speed", "Slow")]
[Trait("Suite", "Diagnostic")]
public class RueTopsCorpusLocalTests(ITestOutputHelper output)
{
    private const string Rue = LocalData.Mods + ":Rue+";
    private const string RueXb = LocalData.Mods + ":RUEXB+";

    /// <summary>Skin pixels (about 1 mm² each) a fit may show near the nipples past its author's model (20).</summary>
    private const int Tolerance = 20;

    private static readonly string[] Chests = ["Small", "Puffy", "Puffy+Buff"];

    [LocalDataFact(Rue, RueXb)]
    public void Every_Rue_top_onto_RueXB_shows_no_more_bust_skin_than_its_author()
    {
        string target = LocalData.Path(RueXb), source = LocalData.Path(Rue);
        var tops = SingleRefit.Sizes(target, "_top", "0201");
        var chests = Chests.Select(chest => tops.First(o => o.FullLabel.EndsWith(" " + chest))).ToList();
        var genA = SingleRefit.Sizes(target, "_dwn", "0201").First(o => o.FullLabel.EndsWith("Gen A"));
        var files = Corpus().ToList();
        output.WriteLine($"{files.Count} Rue+ tops in {files.Select(f => f.Mod).Distinct().Count()} mods");

        var made = files.AsParallel().WithDegreeOfParallelism(4).ToDictionary(f => f.Path, f =>
        {
            var author = Read(File.ReadAllBytes(f.Path));
            var options = BodyRetarget.SwitchedSkin(author, "_top");
            return (Options: options, Shown: Showing(author, options));
        });
        var authors = made.ToDictionary(m => m.Key, m => m.Value.Shown);
        var rows = files.SelectMany(f => chests.Select(c => (File: f, Chest: c))).AsParallel().AsOrdered()
            .WithDegreeOfParallelism(4).Select(job =>
            {
                var (file, chest) = job;
                var request = new SingleRefit.Request(file.Path, "_top", "0201", source, null, null, target, chest.Rel, null,
                                                      TargetLegs: genA.Rel, SourceHint: SingleRefitSweepLocalTests.Hint(file.Rel));
                SingleRefit.Outcome outcome;
                try { outcome = SingleRefit.Run(request, null); }
                catch (Exception ex) { outcome = new SingleRefit.Outcome(null, $"{ex.GetType().Name}: {ex.Message}"); }
                int? shown = outcome.Model is { } bytes ? Showing(Read(bytes), made[file.Path].Options) : null;
                if (shown > authors[file.Path] + Tolerance && outcome.Model is { } model)
                    ChestRender.Write(Read(model), $"{Safe(file.Mod)}-{Safe(SingleRefitSweepLocalTests.Option(file.Rel))}-{Safe(chest.Label)}");
                return (job.File, Chest: chest.FullLabel.Split('·').Last().Trim(), Shown: shown, outcome.Message);
            });

        var failed = new List<string>();
        int fitted = 0;
        foreach (var (file, chest, shown, message) in rows)
        {
            string name = $"{file.Mod} / {SingleRefitSweepLocalTests.Option(file.Rel)} -> {chest}";
            if (shown is not { } px)
            {
                output.WriteLine($"refused  {name}: {message}");
                continue;
            }
            fitted++;
            int author = authors[file.Path];
            bool fails = px > author + Tolerance;
            output.WriteLine($"{(fails ? "FAIL" : "ok"),-8} {name}: {px} px showing near the nipples [author on Rue+: {author} px]");
            if (fails) failed.Add($"{name}: {px} px [author {author} px]");
        }
        output.WriteLine($"{fitted} fits, {failed.Count} failed");
        Assert.True(fitted > 0, "no Rue+ top was refitted");
        Assert.True(failed.Count == 0, "skin shows through the cloth near the nipples:\n" + string.Join("\n", failed));
    }

    private sealed record Top(string Mod, string Rel, string Path);

    private static IEnumerable<Top> Corpus()
    {
        string mods = LocalData.Path(LocalData.Mods);
        // PROTEUS_CORPUS_MODS, when set, keeps only the mods whose names contain it, to rerun a few rows.
        string? only = Environment.GetEnvironmentVariable("PROTEUS_CORPUS_MODS") is { Length: > 0 } o ? o : null;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var dir in Directory.EnumerateDirectories(mods).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
        {
            string mod = System.IO.Path.GetFileName(dir);
            // The body mods themselves, and the fits Sorcha installed from these tops.
            if (mod is "Rue+" or "RUEXB+" || mod.Contains(" on RueXB+", StringComparison.OrdinalIgnoreCase)) continue;
            if (only != null && !mod.Contains(only, StringComparison.OrdinalIgnoreCase)) continue;
            foreach (var path in Directory.EnumerateFiles(dir, "c0201e*_top.mdl", SearchOption.AllDirectories)
                                          .OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
            {
                string rel = System.IO.Path.GetRelativePath(dir, path).Replace('\\', '/');
                string lower = rel.ToLowerInvariant();
                if (!lower.Contains("rue") || lower.Contains("ruexb") || lower.StartsWith("proteus/")
                    || lower.Contains("meshvolume-backup") || lower.Contains("/e0000/")) continue;
                if (!seen.Add(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))))) continue;
                yield return new Top(mod, rel, path);
            }
        }
    }

    /// <summary>The most a model shows with either of its switched skins drawn alone: drawn together, the bare chest
    /// reads through the cups of the covered one.</summary>
    private static int Showing(ModelParts model, BodyRetarget.SkinVariants? options)
        => options is null ? ChestRender.BustShowing(model)
            : Math.Max(ChestRender.BustShowing(BodyRetarget.Without(model, options.Bare)),
                       ChestRender.BustShowing(BodyRetarget.Without(model, options.Covered)));

    private static ModelParts Read(byte[] model) => ModelPartReader.Read(model) ?? throw new InvalidDataException("unreadable model");

    private static string Safe(string text) => string.Concat(text.Select(c => char.IsLetterOrDigit(c) ? c : '-'));
}
