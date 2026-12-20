using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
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
/// With <c>PROTEUS_RENDERS</c> set, the run leaves there <c>corpus.tsv</c>, one line per fit, to compare two runs by
/// (what shows, a hash of the fitted model that tells whether a change to the refit moved anything, and where the
/// refit's seconds went), and one picture per top: its author's model on Rue+ above its fit onto each chest, since a
/// count cannot tell a nipple pressed into a pit or a breast the cloth left bare. <c>PROTEUS_CORPUS_MODS</c> keeps only
/// some tops; <c>PROTEUS_CORPUS_PARALLEL</c> sets how many fits run at once.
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

        // A refit runs on one thread and some take minutes, so the fits are one queue, handed out one by one: a top's
        // chests cost unlike (a proud one up to several times the flat one), and a mod's tops sit together and cost
        // alike, so shares of the list would leave threads idle. A top's picture is drawn by the last of its fits to
        // end, and its models are let go then.
        var made = files.Select(file => new Lazy<Made>(() =>
        {
            var model = Read(File.ReadAllBytes(file.Path));
            var options = BodyRetarget.SwitchedSkin(model, "_top");
            var author = Showing(model, options);
            return new Made(options, author.Shown, author.Drawn);
        })).ToArray();
        var fits = files.Select(_ => new (Row Row, ModelParts? Drawn)[chests.Count]).ToArray();
        int[] left = [.. files.Select(_ => chests.Count)];
        Parallel.ForEach(Partitioner.Create(Enumerable.Range(0, files.Count * chests.Count), EnumerablePartitionerOptions.NoBuffering),
                         new ParallelOptions { MaxDegreeOfParallelism = AtOnce() }, job =>
        {
            int top = job / chests.Count, size = job % chests.Count;
            var (file, chest, author) = (files[top], chests[size], made[top].Value);
            var request = new SingleRefit.Request(file.Path, "_top", "0201", source, null, null, target, chest.Rel, null,
                                                  TargetLegs: genA.Rel, SourceHint: SingleRefitSweepLocalTests.Hint(file.Rel));
            SingleRefit.Outcome outcome;
            var stages = new List<string>();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                outcome = SingleRefit.Run(request, null, line =>
                {
                    if (!line.Contains(" timing (s): ", StringComparison.Ordinal)) return;
                    lock (stages) stages.Add(line);
                });
            }
            catch (Exception ex) { outcome = new SingleRefit.Outcome(null, $"{ex.GetType().Name}: {ex.Message}"); }
            double seconds = clock.Elapsed.TotalSeconds;
            (int Shown, ModelParts Drawn)? fit = outcome.Model is { } bytes ? Showing(Read(bytes), author.Options) : null;
            string hash = outcome.Model is { } fitted ? Convert.ToHexString(SHA256.HashData(fitted))[..12] : string.Empty;
            fits[top][size] = (new Row(file, chest.FullLabel.Split('·').Last().Trim(), fit?.Shown, author.Shown, seconds,
                                       outcome.Message, hash, string.Join(" | ", stages)), fit?.Drawn);
            if (Interlocked.Decrement(ref left[top]) > 0) return;
            // Failing tops sort first in the folder.
            ChestRender.Write([author.Drawn, .. fits[top].Select(f => f.Drawn)], (fits[top].Any(f => f.Row.Fails) ? "FAIL-" : "")
                + $"{Safe(file.Mod)}-{Safe(SingleRefitSweepLocalTests.Option(file.Rel))}-{System.IO.Path.GetFileNameWithoutExtension(file.Path)}");
            for (int k = 0; k < chests.Count; k++) fits[top][k].Drawn = null;
            made[top] = null!;
        });
        var rows = fits.SelectMany(top => top.Select(f => f.Row)).ToList();

        var failed = new List<string>();
        foreach (var row in rows)
        {
            string name = $"{row.File.Mod} / {SingleRefitSweepLocalTests.Option(row.File.Rel)} -> {row.Chest}";
            if (row.Shown is not { } px)
            {
                output.WriteLine($"refused  {name}: {row.Message}");
                continue;
            }
            output.WriteLine($"{row.Result,-8} {name}: {px} px showing near the nipples [author on Rue+: {row.Author} px]");
            if (row.Fails) failed.Add($"{name}: {px} px [author {row.Author} px]");
        }
        int fitted = rows.Count(r => r.Shown is not null);
        output.WriteLine($"{fitted} fits, {failed.Count} failed");
        if (ChestRender.Folder is { } folder)
        {
            Directory.CreateDirectory(folder);
            File.WriteAllLines(System.IO.Path.Combine(folder, "corpus.tsv"), rows.Select(r => string.Join('\t',
                r.Result, r.File.Mod, r.File.Rel, r.Chest, r.Shown, r.Author,
                r.Seconds.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture), r.Message.ReplaceLineEndings(" ").Replace('\t', ' '),
                r.Hash, r.Stages))
                .Prepend("result\tmod\tfile\tchest\tshown\tauthor\tseconds\tmessage\thash\tstages"));
        }
        Assert.True(fitted > 0, "no Rue+ top was refitted");
        Assert.True(failed.Count == 0, "skin shows through the cloth near the nipples:\n" + string.Join("\n", failed));
    }

    private sealed record Top(string Mod, string Rel, string Path);

    /// <summary>A top as its author made it: its switched skins, the skin it shows on Rue+, and the model drawn so.</summary>
    private sealed record Made(BodyRetarget.SkinVariants? Options, int Shown, ModelParts Drawn);

    /// <summary>How many fits run at once: <c>PROTEUS_CORPUS_PARALLEL</c>, or three quarters of the processors.</summary>
    private static int AtOnce()
        => int.TryParse(Environment.GetEnvironmentVariable("PROTEUS_CORPUS_PARALLEL"), out int asked) && asked > 0
            ? asked : Math.Max(1, Environment.ProcessorCount * 3 / 4);

    /// <summary>One top onto one chest: the skin it shows (null when the refit refused it) beside its author's, how
    /// long the refit took while the others ran, the start of the fitted model's SHA-256 (empty when refused) and the
    /// refit's own account of its stages.</summary>
    private sealed record Row(Top File, string Chest, int? Shown, int Author, double Seconds, string Message, string Hash,
                              string Stages)
    {
        public bool Fails => Shown > Author + Tolerance;
        public string Result => Shown is null ? "refused" : Fails ? "FAIL" : "ok";
    }

    private static IEnumerable<Top> Corpus()
    {
        string mods = LocalData.Path(LocalData.Mods);
        // PROTEUS_CORPUS_MODS, when set, keeps only the tops whose "<mod>/<path inside it>" contains one of its parts,
        // split at '|', to rerun a few: a mod's name takes all of its tops, more of the path one option's.
        string[]? only = Environment.GetEnvironmentVariable("PROTEUS_CORPUS_MODS") is { Length: > 0 } o
            ? o.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) : null;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var dir in Directory.EnumerateDirectories(mods).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
        {
            string mod = System.IO.Path.GetFileName(dir);
            // The body mods themselves, and the fits Sorcha installed from these tops.
            if (mod is "Rue+" or "RUEXB+" || mod.Contains(" on RueXB+", StringComparison.OrdinalIgnoreCase)) continue;
            foreach (var path in Directory.EnumerateFiles(dir, "c0201e*_top.mdl", SearchOption.AllDirectories)
                                          .OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
            {
                string rel = System.IO.Path.GetRelativePath(dir, path).Replace('\\', '/');
                string lower = rel.ToLowerInvariant();
                if (!lower.Contains("rue") || lower.Contains("ruexb") || lower.StartsWith("proteus/")
                    || lower.Contains("meshvolume-backup") || lower.Contains("/e0000/")) continue;
                if (only != null && !only.Any(part => $"{mod}/{rel}".Contains(part, StringComparison.OrdinalIgnoreCase))) continue;
                if (!seen.Add(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))))) continue;
                yield return new Top(mod, rel, path);
            }
        }
    }

    /// <summary>The most a model shows with either of its switched skins drawn alone, and the model drawn so: drawn
    /// together, the bare chest reads through the cups of the covered one.</summary>
    private static (int Shown, ModelParts Drawn) Showing(ModelParts model, BodyRetarget.SkinVariants? options)
    {
        if (options is null) return (ChestRender.BustShowing(model), model);
        ModelParts one = BodyRetarget.Without(model, options.Bare), other = BodyRetarget.Without(model, options.Covered);
        int first = ChestRender.BustShowing(one), second = ChestRender.BustShowing(other);
        return first >= second ? (first, one) : (second, other);
    }

    private static ModelParts Read(byte[] model) => ModelPartReader.Read(model) ?? throw new InvalidDataException("unreadable model");

    private static string Safe(string text) => string.Concat(text.Select(c => char.IsLetterOrDigit(c) ? c : '-'));
}
