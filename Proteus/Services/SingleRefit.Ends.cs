using System;
using System.Collections.Generic;
using System.Threading;
using Route = Proteus.Services.KeepEnds.Route;

namespace Proteus.Services;

/// <summary>
/// A shoe or glove through the refit IPC: the foot or hand stays exactly as its author made it, and only the leg or arm
/// it reaches is refitted, as the Studio's Body size tool does it (<see cref="KeepEnds.StudioLimb"/>,
/// <see cref="KeepEnds.StudioPlan"/>) against the one source body the caller names. A shoe is sized by the legs and a
/// glove by the arms, so its request's sizes are the limb's: <c>_dwn</c> sizes for a shoe, <c>_top</c> sizes for a glove.
/// A piece that reaches no leg or arm keeps its own shape and is refused, with nothing to refit. One with no body skin at
/// all, such as a leather boot up to the thigh, is read by the legs or top worn with it (<see cref="FromOutfit"/>). A shoe
/// is kept outside those legs' stockings where its author had it outside (<see cref="LegsBeneath"/>).
/// </summary>
internal static partial class SingleRefit
{
    private static Outcome RunEnds(Request request, string limb, BodySizeCatalog src, BodySizeCatalog dst,
                                   ModelParts garment, byte[] bytes, bool male, ushort? race, bool acrossBodies,
                                   UVRemapService? uvRemap, Action<string>? log, CancellationToken cancel, KeptLegs? kept)
    {
        string slot = request.Slot;
        string end = slot == "_sho" ? "feet" : "hands", reach = limb == "_dwn" ? "legs" : "arms";
        var pieces = RefitCore.ShapePieces(garment, RefitCore.DefaultKeepShape(garment), out var names);
        if (KeepEnds.Read(slot, garment, bytes, pieces, names) is not { } reading)
            return new Outcome(null, $"Its rig could not be read, so its {end} cannot be told from the rest.");
        if (Find(dst, limb, request.TargetSize, request.TargetSelected) is not { } to)
            return new Outcome(null, $"The target body has no {limb} size \"{request.TargetSize}\"; a {slot} garment " +
                                     $"is refitted by its {reach}.");

        BodyOption from;
        string how;
        bool fromCloth = false;
        if (request.SourceSize is { } given)
        {
            if (Find(src, limb, given, request.SourceSelected) is not { } named)
                return new Outcome(null, $"The source body has no {limb} size \"{given}\".");
            (from, how) = (named, "given");
        }
        else
        {
            var bones = new HashSet<string>(SecondSkinWriter.Parse(bytes).BoneNames, StringComparer.Ordinal);
            var read = KeepEnds.StudioLimb(reading, garment, bones, request.Race, request.SourceBody, src);
            if (read.Route == Route.SkinOnly)
                return new Outcome(null, $"It reaches no {reach}, so it keeps its own shape: nothing to refit.");
            string? outfit = slot == "_sho" ? request.OutfitLegs : request.OutfitTop;
            if (read.Route == Route.NoSkin && outfit == null)
                return new Outcome(null, $"It carries no body skin to read the {reach} it was made on from; name the size.");
            // The legs of one body's sizes often part only above the knee, and its arms not at all, so the limb takes
            // the closest of a tie as a top's hem does.
            var (best, said) = read.Route == Route.NoSkin ? FromOutfit(outfit!, limb, request, src)
                                                          : Settle(read.Shown, request.SourceHint, takeTie: true);
            if (best == null)
                return new Outcome(null, $"Could not tell which {limb} size of the source body the {reach} were made on " +
                                         $"({said}); name it.");
            if (read.Route == Route.NoSkin && (BodySizeMatch.ClothAgainst(reading.LimbView, src.PathOf(best)) is not { } on
                                               || on.Near < BodySizeMatch.MinEvidence))
                return new Outcome(null, $"It reaches no {reach}, so it keeps its own shape: nothing to refit.");
            string by = read.Route switch { Route.NoSkin => "outfit's skin", Route.Cloth => "cloth", _ => "skin" };
            (from, how) = (best, $"{by} of the {reach}, {said}");
            fromCloth = read.Route == Route.NoSkin || read.Shown?.FromCloth == true;
        }
        cancel.ThrowIfCancellationRequested();

        // The piece's own skin is moved, not swapped for the new body's (the automatic refit swaps it across body mods):
        // the swapped skin ends where the body's arm or leg ends, and a glove's wrist skin just past it went 10.8 mm
        // with it, stretching the seam to the kept hand by 10.6 mm ("[HS] Cultist - Rising Star"'s gloves from Rue+ onto
        // RueXB+, whose arms lie within 0.9 mm of each other). Moved, it stays within 0.8 mm and the seam holds; a shoe's
        // stocking keeps the author's press under its band. The skin is still drawn like the new body's.
        var input = new KeepEnds.StudioPlanInput(
            garment, bytes, slot, pieces, src, dst, request.Race, male, from, [to],
            SameBodyMod: !acrossBodies, FromCloth: fromCloth, ReplaceSkin: false, Across: acrossBodies, ClearBody: false,
            Held: null, Shared: null,
            s => (RefitCore.MaskOf(src.ModRoot, src, s, request.SourceSelected, race),
                  s == limb ? RefitCore.MaskOf(dst.ModRoot, dst, s, request.TargetSelected, race)?.Onto(to)
                            : RefitCore.MaskOf(dst.ModRoot, dst, s, request.TargetSelected, race)),
            s => s, System.IO.Path.GetFileName(request.Garment), names,
            Outfit: () => LegsBeneath(request, request.TargetSize, uvRemap, cancel, kept));
        var planned = KeepEnds.StudioPlan(input, (plan, _) => plan, uvRemap, ActionPluginLog.To(log));
        if (planned.Planned is not [var (_, plan)])
            return new Outcome(null, planned.Error.Length > 0 ? planned.Error
                                   : planned.Notice.Length > 0 ? planned.Notice : "Nothing was refitted.");
        return Delivered(plan, garment, $"Refitted by its {reach} from {from.FullLabel} ({how}) onto {to.FullLabel}, its {end} " +
                               "kept as made.", log);
    }

    /// <summary>The size a shoe or glove with no body skin was made on, read off the body mesh of the outfit's legs or top
    /// (<paramref name="outfit"/>): an author makes a set's pieces over one body.</summary>
    private static (BodyOption? Option, string Reading) FromOutfit(string outfit, string limb, Request request, BodySizeCatalog src)
    {
        byte[] bytes = System.IO.File.ReadAllBytes(outfit);
        return ModelPartReader.Read(bytes) is { } model
            ? MadeOn(model, bytes, src.For(limb, request.Race), src, hem: false, request.SourceHint, takeTie: true)
            : (null, "the outfit's model could not be read");
    }
}
