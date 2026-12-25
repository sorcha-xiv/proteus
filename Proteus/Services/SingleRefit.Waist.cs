using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Proteus.Services;

/// <summary>
/// The chest under a legs garment's waistband. The legs body ends at the hips' top, so cloth above it was carried by that
/// edge alone and pushed out of nothing: high-waisted trousers onto RueXB+ sank up to 829 px a view into the waist they
/// had clear of as made. The chest pair carries them there, as a top's hem follows its hips.
/// </summary>
internal static partial class SingleRefit
{
    /// <summary>How far over the made-on legs body cloth must rise for the chest to carry it (20 mm). Lower cloth lies on the
    /// legs body or just past its edge, where the two bodies' shapes for the same skin differ by enough to unsettle a panty.</summary>
    private const float WaistRise = 0.02f;

    /// <summary>Adds the chest pair for a legs garment's waistband to <paramref name="pairs"/> and says what it did, as the
    /// outcome's message ends. A waistband hardly tells one chest from another, so the outfit's top tells it, then the
    /// mod's words, which name the body where one folder holds two: YAB's waist lies up to 19 mm inside Rue+'s.</summary>
    private static string Waist(Request request, BodySizeCatalog src, BodySizeCatalog dst, ModelParts garment, byte[] garmentBytes,
                                BodyOption chestTo, bool male, ushort? race, UVRemapService? uvRemap, List<BodyRetarget.SlotPair> pairs)
    {
        if (Top(garment, FacePoke.IsCloth) - Top(pairs[0].Correspondence.Source, _ => true) < WaistRise) return "";
        var options = src.For("_top", request.Race);
        if (options.Count == 0) return " The waist follows the legs alone (the source body has no chest sizes).";
        BodyOption? chestFrom = null;
        string how = "";
        if (request.OutfitTop is { } outfitTop && File.ReadAllBytes(outfitTop) is var topBytes && ModelPartReader.Read(topBytes) is { } top)
        {
            (chestFrom, how) = MadeOn(top, topBytes, options, src, request.SourceHint);
            how = $"outfit top, {how}";
        }
        if (chestFrom == null) (chestFrom, how) = MadeOn(garment, garmentBytes, options, src, request.SourceHint);
        if (chestFrom == null) return $" The waist follows the legs alone ({how}).";

        string fromPath = src.PathOf(chestFrom), toPath = dst.PathOf(chestTo);
        if (string.Equals(Path.GetFullPath(fromPath), Path.GetFullPath(toPath), StringComparison.OrdinalIgnoreCase)) return "";
        if (BodyRetarget.BuildPair("_top", fromPath, toPath, "_dwn", male,
                                   RefitCore.MaskOf(src.ModRoot, src, "_top", request.SourceSelected, race),
                                   RefitCore.MaskOf(dst.ModRoot, dst, "_top", request.TargetSelected, race)?.Onto(chestTo),
                                   uvRemap, out var chest) is { } refusal)
            return $" The waist follows the legs alone: {refusal}";
        // Its skin is the top's to draw, or the bare chest's.
        pairs.Add(chest with { ShapeOnly = true });
        return $" Waist from {chestFrom.FullLabel} ({how}) onto {chestTo.FullLabel}.";
    }

    /// <summary>How high the drawn faces of a model's <paramref name="counted"/> parts reach, in metres.</summary>
    private static float Top(ModelParts model, Func<ModelPart, bool> counted)
        => model.Parts.Where(counted).SelectMany(p => p.Triangles).Select(v => model.Positions[v * 3 + 1]).DefaultIfEmpty(float.MinValue).Max();
}
