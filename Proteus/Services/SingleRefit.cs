using System;
using System.Collections.Generic;
using System.IO;

namespace Proteus.Services;

/// <summary>
/// One garment refitted onto one body size, read from files and handed back as model bytes: the Body size refit without
/// the mod it would be saved into. Another plugin asks for it through <see cref="Interop.RefitIpcProvider"/> and decides
/// where the model goes, so nothing here writes a file or reads Penumbra's state; the caller names every file.
/// <para/>
/// It follows the headless CLI's single-size path (<c>Proteus.Refit</c>'s <c>Run</c>) and starts from the "keep shape"
/// pieces the Studio and the automatic refit start with (<see cref="RefitCore.DefaultKeepShape"/>). Not taken along yet:
/// the legs and hands pairs, a legs garment's chest, and the racial bake (<c>RefitCore.Finish</c>), so the garment and the
/// target body must be for the same race.
/// </summary>
internal static class SingleRefit
{
    /// <summary>What to refit. Paths are absolute; sizes are <see cref="BodyOption.Rel"/> as <see cref="Sizes"/> lists them.</summary>
    /// <param name="Garment">The model file to refit, as the game draws it (Penumbra's resolved path for the player).</param>
    /// <param name="Slot">The garment's slot: <c>_top</c>, <c>_dwn</c>, <c>_glv</c> or <c>_sho</c>.</param>
    /// <param name="Race">The wearer's model race code, <c>0201</c> for a Midlander woman.</param>
    /// <param name="SourceBody">The folder of the body mod the garment was made on.</param>
    /// <param name="SourceSize">The size it was made on; null reads it off the garment's own body mesh, as the Studio does.</param>
    /// <param name="SourceSelected">The source body mod's ticked options, as Penumbra reports them; null reads its defaults.</param>
    /// <param name="TargetBody">The folder of the body mod to refit onto (the same folder refits between its sizes).</param>
    /// <param name="TargetSize">The size to refit onto.</param>
    /// <param name="TargetSelected">The target body mod's ticked options; null reads its defaults.</param>
    internal sealed record Request(string Garment, string Slot, string Race, string SourceBody, string? SourceSize,
                                   Dictionary<string, List<string>>? SourceSelected, string TargetBody, string TargetSize,
                                   Dictionary<string, List<string>>? TargetSelected);

    /// <summary>The refitted model, or null and why not. A refit's message names the sizes it went from and onto.</summary>
    internal sealed record Outcome(byte[]? Model, string Message);

    internal static readonly string[] Slots = ["_top", "_dwn", "_glv", "_sho"];

    /// <summary>Null when the request can be tried, else why not. Cheap enough for the caller's thread: it checks the
    /// fields and that the named files and folders exist, and reads nothing.</summary>
    internal static string? Refusal(Request? r)
    {
        if (r == null) return "The request is empty.";
        if (Array.IndexOf(Slots, r.Slot) < 0) return $"Slot must be one of {string.Join(", ", Slots)}.";
        if (r.Race is not { Length: 4 } || RefitCore.RaceNumber(r.Race) == null) return "Race must be a model race code such as 0201.";
        if (string.IsNullOrWhiteSpace(r.TargetSize)) return "A target size is required.";
        if (r.SourceSize is { Length: 0 }) return "A source size, when given, must not be empty.";
        if (!IsFullPath(r.Garment) || !r.Garment.EndsWith(".mdl", StringComparison.OrdinalIgnoreCase) || !File.Exists(r.Garment))
            return "The garment must be the full path of an existing .mdl file.";
        if (!IsFullPath(r.SourceBody) || !Directory.Exists(r.SourceBody)) return "The source body must be the full path of a mod folder.";
        if (!IsFullPath(r.TargetBody) || !Directory.Exists(r.TargetBody)) return "The target body must be the full path of a mod folder.";
        return null;
    }

    /// <summary>A body mod's sizes for a slot and race, as a request names them. Reads the mod's manifest.</summary>
    internal static IReadOnlyList<BodyOption> Sizes(string bodyFolder, string slot, string race)
        => BodySizeCatalog.Read(bodyFolder).For(slot, race);

    /// <summary>The refit. Seconds to minutes of work: never on the framework thread.</summary>
    internal static Outcome Run(Request request, UVRemapService? uvRemap, Action<string>? log = null)
    {
        if (Refusal(request) is { } refusal) return new Outcome(null, refusal);

        string slot = request.Slot;
        bool male = BodySizeCatalog.IsMaleRace(request.Race);
        ushort? race = RefitCore.RaceNumber(request.Race);
        bool acrossBodies = !SameFolder(request.SourceBody, request.TargetBody);
        var dst = BodySizeCatalog.Read(request.TargetBody);
        var src = acrossBodies ? BodySizeCatalog.Read(request.SourceBody) : dst;

        var garmentBytes = File.ReadAllBytes(request.Garment);
        if (ModelPartReader.Read(garmentBytes) is not { } garment)
            return new Outcome(null, "The garment could not be read as a model.");

        if (Find(dst, slot, request.TargetSize, request.TargetSelected) is not { } to)
            return new Outcome(null, $"The target body has no {slot} size \"{request.TargetSize}\".");

        BodyOption from;
        string how;
        if (request.SourceSize is { } given)
        {
            if (Find(src, slot, given, request.SourceSelected) is not { } named)
                return new Outcome(null, $"The source body has no {slot} size \"{given}\".");
            (from, how) = (named, "given");
        }
        else
        {
            var bones = new HashSet<string>(SecondSkinWriter.Parse(garmentBytes).BoneNames, StringComparer.Ordinal);
            var ranking = BodySizeMatch.Rank(garment, src.For(slot, request.Race), src.PathOf, bones);
            // A guess is the least the CLI accepts: refitting from the wrong size moves every point by the difference
            // between two bodies the garment never sat on.
            if (ranking.Best is not { } best
                || ranking.Confidence is BodySizeMatch.Confidence.NoBodyMesh or BodySizeMatch.Confidence.TooLittle
                                      or BodySizeMatch.Confidence.Ambiguous)
                return new Outcome(null, $"Could not tell which {slot} size of the source body the garment was made on " +
                                         $"({ranking.Confidence}); name it.");
            (from, how) = (best.Option, ranking.Confidence.ToString());
        }

        var sourceMask = RefitCore.MaskOf(src.ModRoot, src, slot, request.SourceSelected, race);
        var targetMask = RefitCore.MaskOf(dst.ModRoot, dst, slot, request.TargetSelected, race);
        if (BodyRetarget.BuildPair(slot, src.PathOf(from), dst.PathOf(to), slot, male, sourceMask,
                                   targetMask?.Onto(to), uvRemap, out var pair) is { } pairRefusal)
            return new Outcome(null, pairRefusal);

        var keepShape = RefitCore.ShapePieces(garment, RefitCore.DefaultKeepShape(garment));
        var planned = BodyRetarget.Plan(garment, garmentBytes, [pair], slot, pushOut: true, replaceSkin: true,
                                        acrossBodies: acrossBodies, cutHidden: true, keepShape: keepShape, log: log);
        // A model that draws the new body's underwear needs that material published beside it by a mod; a lone model
        // would draw it with a material the game cannot find.
        if (planned.Materials is { Count: > 0 })
            return new Outcome(null, "This refit brings in the new body's underwear, whose material has to be saved into " +
                                     "the mod beside the model; refit it in the Studio.");

        return new Outcome(planned.Model, $"Refitted from {from.FullLabel} ({how}) onto {to.FullLabel}.");
    }

    private static BodyOption? Find(BodySizeCatalog catalog, string slot, string rel,
                                    IReadOnlyDictionary<string, List<string>>? selected)
        => BodySizeCatalog.ByFile(catalog.For(slot), catalog.Canonical(rel), selected);

    private static bool IsFullPath(string? path) => !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path);

    private static bool SameFolder(string a, string b)
        => string.Equals(Path.GetFullPath(a).TrimEnd('\\', '/'), Path.GetFullPath(b).TrimEnd('\\', '/'),
                         StringComparison.OrdinalIgnoreCase);
}
