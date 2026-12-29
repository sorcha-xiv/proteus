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
/// What the corpus gates share. Every garment a <see cref="Gate{TAuthor, TFit}"/> lists from the mods under
/// <c>PROTEUS_MODS</c> is refitted through the refit IPC onto several RueXB+ sizes and read beside its author's own model;
/// the gate says which sizes, how a model is read and what fails. The tops and bottoms gates take Rue+ garments
/// (<see cref="Garments"/>), the outfits gate whole outfits made on other bodies (<see cref="ModOutfits"/>).
/// <para/>
/// A Rue+ garment is any <c>c0201e*</c> model of the slot whose path inside its mod names Rue and not RueXB, or names no body while its mod's description names Rue and no
/// other body (Sorcha reads "[Pocky] Laced in Leather" so: "Fit for RUE M WC"), once per file content; the body mods,
/// the fits Sorcha installed and Proteus's backups are left out. Its size hint is the size word after Rue where Rue is
/// named, as Sorcha sends it. A garment the refit refuses (not made on Rue+, or a size it cannot tell) is listed, not
/// failed.
/// <para/>
/// With <c>PROTEUS_RENDERS</c> set, a run leaves there the gate's result file, one line per fit, to compare two runs by
/// (what shows, a hash of the fitted model that tells whether a change to the refit moved anything, and where the
/// refit's seconds went), and one picture per garment: its author's model above its fit onto each size, since a count
/// cannot tell what a picture does. <c>PROTEUS_CORPUS_MODS</c> keeps only some garments;
/// <c>PROTEUS_CORPUS_SHARE</c> keeps one PC's share of them; <c>PROTEUS_CORPUS_PARALLEL</c> sets how many fits run at
/// once.
/// </summary>
internal static class RefitCorpus
{
    internal const string Rue = LocalData.Mods + ":Rue+";
    internal const string RueXb = LocalData.Mods + ":RUEXB+";

    /// <summary>The xunit collection of the gates: each fills the processors with its own fits, so they run one after
    /// the other.</summary>
    internal const string Collection = "Refit corpus";

    /// <summary>One garment: its mod, its path inside the mod and on disk, and the size its mod names for it
    /// (<see cref="SingleRefit.Request.SourceHint"/>); <paramref name="Outfit"/> what is worn with it, for the outfits
    /// gate.</summary>
    internal sealed record Garment(string Mod, string Rel, string Path, string? Hint, ModOutfits.Outfit? Outfit = null)
    {
        /// <summary>What tells it from its mod's other garments: its option's folder, or its path without one.</summary>
        internal string Label => SingleRefitSweepLocalTests.Option(Rel) is { Length: > 0 } option ? option
            : System.IO.Path.ChangeExtension(Rel, null);
    }

    /// <summary>What a fit shows beside its author's model, whether that fails it, and the gate's own columns of the
    /// result file, split at tabs.</summary>
    internal sealed record Reading(int Shown, int Author, bool Fails, string More = "");

    /// <summary>One corpus gate. <typeparamref name="TAuthor"/> is a garment as its author made it, read once and
    /// shared by its fits; <typeparamref name="TFit"/> one fit of it, kept until the garment's picture is drawn.</summary>
    internal sealed class Gate<TAuthor, TFit> where TFit : class
    {
        /// <summary>Lists the corpus.</summary>
        internal required Func<IEnumerable<Garment>> Garments { get; init; }

        /// <summary>What the garments are called in the run's output: "Rue+ tops".</summary>
        internal required string Kind { get; init; }

        /// <summary>Where the gate looks, for the output: "near the nipples".</summary>
        internal required string Where { get; init; }

        /// <summary>The result file's name, the heading of its size column, and the headings of the gate's own
        /// columns, split at tabs (empty for none).</summary>
        internal required string ResultFile { get; init; }
        internal required string SizeColumn { get; init; }
        internal string MoreColumns { get; init; } = "";

        /// <summary>The target body's sizes every garment is fitted onto.</summary>
        internal required IReadOnlyList<BodyOption> Sizes { get; init; }

        internal required Func<Garment, TAuthor> Author { get; init; }

        /// <summary>What the author's own model shows, for a fit the refit refused.</summary>
        internal required Func<TAuthor, int> AuthorShown { get; init; }

        /// <summary>The refits that make one fit, the garment's own first: with that one refused the fit is refused, while
        /// a refusal of a later one (a shoe that reaches no leg) leaves its piece as made.</summary>
        internal required Func<Garment, BodyOption, IReadOnlyList<SingleRefit.Request>> Requests { get; init; }

        /// <summary>The texture-layout maps, for garments made on a body of another layout.</summary>
        internal UVRemapService? Maps { get; init; }

        /// <summary>One fit from its models, one per request, null for one refused.</summary>
        internal required Func<TAuthor, IReadOnlyList<byte[]?>, TFit> Fit { get; init; }
        internal required Func<TAuthor, TFit, Reading> Read { get; init; }

        /// <summary>Draws a garment's picture under the given name: its author's model, then its fit onto each size, null
        /// for one the refit refused. The name is unique and sorts failing garments first.</summary>
        internal required Action<TAuthor, IReadOnlyList<TFit?>, string> Sheet { get; init; }
    }

    /// <summary>Runs a gate over its corpus and fails when no garment was refitted or any fit fails.</summary>
    internal static void Run<TAuthor, TFit>(Gate<TAuthor, TFit> gate, ITestOutputHelper output) where TFit : class
    {
        var files = Share(gate.Garments()).ToList();
        var sizes = gate.Sizes;
        output.WriteLine($"{files.Count} {gate.Kind} in {files.Select(f => f.Mod).Distinct().Count()} mods");

        // A refit runs on one thread and some take minutes, so the fits are one queue, handed out one by one: a
        // garment's sizes cost unlike (a proud chest up to several times the flat one), and a mod's garments sit
        // together and cost alike, so shares of the list would leave threads idle. A garment's picture is drawn by the
        // last of its fits to end, and its models are let go then.
        var made = files.Select(file => new Lazy<TAuthor>(() => gate.Author(file))).ToArray();
        var fits = files.Select(_ => new (Row Row, TFit? Fit)[sizes.Count]).ToArray();
        int[] left = [.. files.Select(_ => sizes.Count)];
        Parallel.ForEach(Partitioner.Create(Enumerable.Range(0, files.Count * sizes.Count), EnumerablePartitionerOptions.NoBuffering),
                         new ParallelOptions { MaxDegreeOfParallelism = AtOnce() }, job =>
        {
            int garment = job / sizes.Count, size = job % sizes.Count;
            var (file, onto, author) = (files[garment], sizes[size], made[garment].Value);
            var stages = new List<string>();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            // As the IPC keeps an outfit's fitted legs for the pieces worn over them. They go first: fitted within another
            // piece's refit, their solves would be counted as that piece's.
            var legs = new SingleRefit.KeptLegs(TimeProvider.System);
            var requests = gate.Requests(file, onto);
            var pieces = new (SingleRefit.Outcome Outcome, Bent? Kept)[requests.Count];
            foreach (int piece in Enumerable.Range(0, requests.Count).OrderByDescending(p => requests[p].Slot == "_dwn"))
                pieces[piece] = Refit(requests[piece], gate.Maps, legs, stages);
            double seconds = clock.Elapsed.TotalSeconds;
            var models = pieces.Select(p => p.Outcome.Model).ToList();
            bool refused = models[0] is null;
            var fit = refused ? null : gate.Fit(author, models);
            var reading = fit is null ? null : gate.Read(author, fit);
            string hash = refused ? string.Empty
                : Convert.ToHexString(SHA256.HashData([.. models.SelectMany(m => m ?? [])]))[..12];
            var kept = refused ? [] : pieces.Select(p => p.Kept).OfType<Bent>().ToList();
            fits[garment][size] = (new Row(file, onto.FullLabel.Split('·').Last().Trim(), reading?.Shown,
                                           reading?.Author ?? gate.AuthorShown(author), reading?.Fails ?? false, seconds,
                                           string.Join(" / ", pieces.Select(p => p.Outcome.Message)), hash,
                                           kept.Count == 0 ? null : kept.Sum(k => k.Creases), kept.Count == 0 ? null : kept.Sum(k => k.Teeth),
                                           string.Join("; ", kept.SelectMany(k => k.Places).OrderByDescending(p => p.Creases).Take(4)
                                               .Select(p => $"{p.Creases} creases at {p.At.X * 1000f:F0} {p.At.Y * 1000f:F0} {p.At.Z * 1000f:F0}")),
                                           string.Join(" | ", stages), reading?.More ?? ""), fit);
            if (Interlocked.Decrement(ref left[garment]) > 0) return;
            // Failing garments sort first in the folder.
            gate.Sheet(author, [.. fits[garment].Select(f => f.Fit)], (fits[garment].Any(f => f.Row.Fails) ? "FAIL-" : "")
                + $"{Safe(file.Mod)}-{Safe(file.Label)}-{Path.GetFileNameWithoutExtension(file.Path)}");
            for (int k = 0; k < sizes.Count; k++) fits[garment][k].Fit = null;
            made[garment] = null!;
        });
        var rows = fits.SelectMany(garment => garment.Select(f => f.Row)).ToList();

        var failed = new List<string>();
        foreach (var row in rows)
        {
            string name = $"{row.File.Mod} / {row.File.Label} -> {row.Onto}";
            if (row.Shown is not { } px)
            {
                output.WriteLine($"refused  {name}: {row.Message}");
                continue;
            }
            string more = row.More.Length > 0 ? $" ({row.More.Replace("\t", ": ")})" : "";
            output.WriteLine($"{row.Result,-8} {name}: {px} px showing {gate.Where} [author: {row.Author} px]{more}");
            if (row.Fails) failed.Add($"{name}: {px} px [author {row.Author} px]{more}");
        }
        int fitted = rows.Count(r => r.Shown is not null);
        output.WriteLine($"{fitted} fits, {failed.Count} failed");
        if (ClothRender.Folder is { } folder)
        {
            Directory.CreateDirectory(folder);
            File.WriteAllLines(Path.Combine(folder, gate.ResultFile), rows.Select(r => string.Join('\t',
                r.Result, r.File.Mod, r.File.Rel, r.Onto, r.Shown, r.Author,
                r.Seconds.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture), r.Message.ReplaceLineEndings(" ").Replace('\t', ' '),
                r.Hash, r.Creases, r.Teeth, r.Crumpled, r.Stages) + (r.More.Length > 0 ? "\t" + r.More : ""))
                .Prepend($"result\tmod\tfile\t{gate.SizeColumn}\tshown\tauthor\tseconds\tmessage\thash\tcreases\tteeth\tcrumpled\tstages"
                         + (gate.MoreColumns.Length > 0 ? "\t" + gate.MoreColumns : "")));
        }
        Assert.True(fitted > 0, $"none of the {gate.Kind} was refitted");
        Assert.True(failed.Count == 0, $"skin shows through the cloth {gate.Where}:\n" + string.Join("\n", failed));
    }

    /// <summary>What a fit bent sharply: its creases and teeth (<see cref="Creases"/>) and where the creases lie closest.</summary>
    private sealed record Bent(int Creases, int Teeth, List<(int Creases, System.Numerics.Vector3 At)> Places);

    private static readonly BodyRetarget.Tuning Switches = RetargetInputs.ParseTune(Environment.GetEnvironmentVariable("PROTEUS_REFIT_TUNING"));

    /// <summary>One refit, its stages' timings added to <paramref name="stages"/>, with the creases and teeth of the plan
    /// it kept, of both versions of a garment that draws one of two (null when refused). With <c>PROTEUS_CORPUS_AS_MADE</c>
    /// set every garment is worn as made instead: what a fit has to beat, a refused one above all.
    /// <c>PROTEUS_REFIT_TUNING</c> names <see cref="BodyRetarget.Tuning"/> switches to turn on for the run, to tell which
    /// rule changed a fit.</summary>
    private static (SingleRefit.Outcome Outcome, Bent? Kept) Refit(
        SingleRefit.Request request, UVRemapService? maps, SingleRefit.KeptLegs legs, List<string> stages)
    {
        if (Environment.GetEnvironmentVariable("PROTEUS_CORPUS_AS_MADE") is { Length: > 0 })
            return (new SingleRefit.Outcome(File.ReadAllBytes(request.Garment), "As made."), null);
        // Each plan's, as it solved.
        var solved = new List<Bent>();
        BodyRetarget.SolvedTrace.Value = (sets, delta) =>
        {
            var found = Creases.Find(sets, delta) ?? [];
            lock (solved) solved.Add(new Bent(found.Count, Creases.Teeth(sets, delta) ?? 0, Creases.Places(found)));
        };
        try
        {
            var outcome = BodyRetarget.WithTuning(Switches, () => SingleRefit.Run(request, maps, line =>
            {
                if (!line.Contains(" timing (s): ", StringComparison.Ordinal)) return;
                lock (stages) stages.Add(line);
            }, kept: legs));
            if (outcome.Model is null || solved.Count == 0) return (outcome, null);
            var first = solved[outcome.PlanIndex];
            if (outcome.OtherPlanIndex is not { } other) return (outcome, first);
            var second = solved[other];
            return (outcome, new Bent(first.Creases + second.Creases, first.Teeth + second.Teeth, [.. first.Places, .. second.Places]));
        }
        catch (Exception ex) { return (new SingleRefit.Outcome(null, $"{ex.GetType().Name}: {ex.Message}"), null); }
        finally { BodyRetarget.SolvedTrace.Value = null; }
    }

    /// <summary>One garment onto one size: the skin it shows (null when the refit refused it) beside its author's, how
    /// long the refit took while the others ran, the start of the fitted model's SHA-256 (empty when refused), its creased
    /// cloth edges and sharpened hem corners (<see cref="Creases"/>; null when refused), where it creased most, the refit's
    /// own account of its stages and the gate's own columns.</summary>
    private sealed record Row(Garment File, string Onto, int? Shown, int Author, bool Fails, double Seconds, string Message,
                              string Hash, int? Creases, int? Teeth, string Crumpled, string Stages, string More)
    {
        public string Result => Shown is null ? "refused" : Fails ? "FAIL" : "ok";
    }

    /// <summary>How many fits run at once: <c>PROTEUS_CORPUS_PARALLEL</c>, or three quarters of the processors.</summary>
    private static int AtOnce()
        => int.TryParse(Environment.GetEnvironmentVariable("PROTEUS_CORPUS_PARALLEL"), out int asked) && asked > 0
            ? asked : Math.Max(1, Environment.ProcessorCount * 3 / 4);

    /// <summary>The garments this run takes: all of them, or with <c>PROTEUS_CORPUS_SHARE</c> set to "first-last/of"
    /// those in places first to last, counted from 0, of every <c>of</c> in a row ("0-5/10" and "6-9/10" make a whole
    /// corpus). A mod's garments sit together and cost alike, so taking them in turn keeps the shares even.</summary>
    private static IEnumerable<Garment> Share(IEnumerable<Garment> garments)
    {
        if (Environment.GetEnvironmentVariable("PROTEUS_CORPUS_SHARE") is not { Length: > 0 } asked) return garments;
        int[] share = [.. asked.Split('-', '/').Select(int.Parse)];
        return garments.Where((_, place) => place % share[2] >= share[0] && place % share[2] <= share[1]);
    }

    /// <summary>Whether this run takes a garment: <c>PROTEUS_CORPUS_MODS</c>, when set, keeps only those whose "&lt;mod>/&lt;path
    /// inside it>" contains one of its parts, split at '|', to rerun a few: a mod's name takes all of its garments, more
    /// of the path one option's.</summary>
    internal static bool Asked(string mod, string rel)
        => Environment.GetEnvironmentVariable("PROTEUS_CORPUS_MODS") is not { Length: > 0 } only
           || only.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                  .Any(part => $"{mod}/{rel}".Contains(part, StringComparison.OrdinalIgnoreCase));

    /// <summary>Every Rue+ garment of a slot (<c>_top</c> or <c>_dwn</c>).</summary>
    internal static IEnumerable<Garment> Garments(string slot)
    {
        string mods = LocalData.Path(LocalData.Mods);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var dir in Directory.EnumerateDirectories(mods).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
        {
            string mod = Path.GetFileName(dir);
            // The body mods themselves, and the fits Sorcha installed from these garments.
            if (mod is "Rue+" or "RUEXB+" || mod.Contains(" on RueXB+", StringComparison.OrdinalIgnoreCase)) continue;
            var described = new Lazy<(bool Rue, string? Hint)>(() => DescribedRue(dir));
            // In the order of Windows' separators on every system: '/' sorts elsewhere among the names, and the PCs sharing
            // a run must count the same places.
            foreach (var path in Directory.EnumerateFiles(dir, $"c0201e*{slot}.mdl", SearchOption.AllDirectories)
                                          .OrderBy(p => p.Replace('/', '\\'), StringComparer.OrdinalIgnoreCase))
            {
                string rel = Path.GetRelativePath(dir, path).Replace('\\', '/');
                string lower = rel.ToLowerInvariant();
                if (lower.Contains("ruexb") || lower.StartsWith("proteus/")
                    || lower.Contains("meshvolume-backup") || lower.Contains("/e0000/")) continue;
                string? hint;
                if (lower.Contains("rue")) hint = SingleRefitSweepLocalTests.Hint(rel);
                else if (!OtherBody.IsMatch(lower) && described.Value.Rue) hint = described.Value.Hint;
                else continue;
                if (!Asked(mod, rel)) continue;
                if (!seen.Add(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))))) continue;
                yield return new Garment(mod, rel, path, hint);
            }
        }
    }

    /// <summary>Body names other than Rue+ a path or description may carry, RueXB+ among them.</summary>
    private static readonly System.Text.RegularExpressions.Regex OtherBody = new(
        @"(?<!\p{L})(bibo|yab|tbse|the body|gen ?3|tf3|tre|lavabod|larue|neolithe|yanilla|rue ?xb)(?!\p{L})",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    private static readonly System.Text.RegularExpressions.Regex RueWord = new(
        @"(?<!\p{L})rue(?!\p{L})",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>Whether a mod's description names Rue and no other body, and the size word it names after Rue.</summary>
    private static (bool Rue, string? Hint) DescribedRue(string dir)
    {
        string meta = Path.Combine(dir, "meta.json");
        if (!File.Exists(meta)) return (false, null);
        using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(meta));
        string text = doc.RootElement.TryGetProperty("Description", out var d) && d.ValueKind == System.Text.Json.JsonValueKind.String
            ? d.GetString()! : string.Empty;
        return RueWord.IsMatch(text) && !OtherBody.IsMatch(text) ? (true, SingleRefitSweepLocalTests.SizeWord(text)) : (false, null);
    }

    internal static ModelParts Read(byte[] model) => ModelPartReader.Read(model) ?? throw new InvalidDataException("unreadable model");

    private static string Safe(string text) => string.Concat(text.Select(c => char.IsLetterOrDigit(c) ? c : '-'));
}
