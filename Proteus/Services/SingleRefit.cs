using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace Proteus.Services;

/// <summary>
/// One garment refitted onto one body size, read from files and handed back as model bytes: the Body size refit without
/// the mod it would be saved into. Another plugin asks for it through <see cref="Interop.RefitIpcProvider"/> and decides
/// where the model goes, so nothing here writes a file or reads Penumbra's state; the caller names every file.
/// <para/>
/// It follows the headless CLI's single-size path (<c>Proteus.Refit</c>'s <c>Run</c>) and starts from the "keep shape"
/// pieces the Studio and the automatic refit start with (<see cref="RefitCore.DefaultKeepShape"/>). A top asked for its
/// legs takes the hips along as the CLI's <c>--legs-to</c> does: a dress's skirt, belts and straps hang over the hips, and
/// a chest pair alone leaves them where the old hips were, inside wider ones. A shoe or glove keeps its foot or hand and
/// is refitted by the leg or arm it reaches (<c>SingleRefit.Ends.cs</c>). Not taken along yet: the hands pair, a legs
/// garment's chest, and the racial bake (<c>RefitCore.Finish</c>), so the garment and the target body must be for the
/// same race. Last, the garment's own skin is pressed under any cloth it still comes through (<see cref="SkinPress"/>).
/// </summary>
internal static partial class SingleRefit
{
    /// <summary>What to refit. Paths are absolute; sizes are <see cref="BodyOption.Rel"/> as <see cref="Sizes"/> lists them.</summary>
    /// <param name="Garment">The model file to refit, as the game draws it (Penumbra's resolved path for the player).</param>
    /// <param name="Slot">The garment's slot: <c>_top</c>, <c>_dwn</c>, <c>_glv</c> or <c>_sho</c>, or an accessory slot
    /// (<see cref="AutoRefitDecisions.AccessorySlots"/>) for a piece lying on the skin (<c>SingleRefit.Accessory.cs</c>) or,
    /// with no outfit, piercings (<c>SingleRefit.Piercings.cs</c>),
    /// whose <paramref name="TargetSize"/> is a <c>_top</c> size and <paramref name="TargetLegs"/> a <c>_dwn</c> one.</param>
    /// <param name="Race">The wearer's model race code, <c>0201</c> for a Midlander woman.</param>
    /// <param name="SourceBody">The folder of the body mod the garment was made on.</param>
    /// <param name="SourceSize">The size it was made on; null reads it off the garment's own body mesh, as the Studio does.
    /// A shoe's and a glove's sizes, this one and <paramref name="TargetSize"/>, are its leg's or arm's: a <c>_dwn</c> size
    /// for a shoe, a <c>_top</c> size for a glove.</param>
    /// <param name="SourceSelected">The source body mod's ticked options, as Penumbra reports them; null reads its defaults.</param>
    /// <param name="TargetBody">The folder of the body mod to refit onto (the same folder refits between its sizes).</param>
    /// <param name="TargetSize">The size to refit onto.</param>
    /// <param name="TargetSelected">The target body mod's ticked options; null reads its defaults.</param>
    /// <param name="TargetLegs">A top or an accessory: the legs size of the target body its hem, or the piece, moves onto;
    /// null leaves the hips out.</param>
    /// <param name="OutfitLegs">With <paramref name="TargetLegs"/>: the legs model worn with the top (the same outfit's
    /// <c>_dwn</c>, as the game draws it). The hips the top was made on are read off that model's own body mesh, which
    /// tells them far better than the top's hem; null reads the hem. The top is also kept outside that model's own refit
    /// where its author had it outside (<see cref="LegsBeneath"/>). A shoe brings it without <paramref name="TargetLegs"/>:
    /// a shoe with no body skin is read by it (<see cref="FromOutfit"/>), and any shoe is kept outside it the same way.</param>
    /// <param name="SourceHint">With no <paramref name="SourceSize"/>: how the garment's mod names its size, in its own
    /// words ("YAB Medium_Buff", "M"), read by the caller off its options, name or description, the most telling line
    /// first (<see cref="SizeNames.Named"/>). Used when the body mesh cannot tell its best size from another, to pick
    /// among the sizes near it, and for a garment that draws no body skin; a clear reading wins over it, and a
    /// hint naming none of the sizes changes nothing.</param>
    /// <param name="OutfitTop">An accessory, a glove with no body skin, or a legs garment with a <paramref name="TargetTop"/>:
    /// the chest model worn with it, whose own body mesh tells the chest size it was made on, as
    /// <paramref name="OutfitLegs"/> tells the legs.</param>
    /// <param name="OutfitLegsHint">The <paramref name="SourceHint"/> of <paramref name="OutfitLegs"/>, as their own request
    /// gives it: a small chest's word is no small butt's.</param>
    /// <param name="TargetTop">A legs garment: the chest size of the target body its waistband moves onto (<see cref="Waist"/>);
    /// null leaves it to the legs body's edge.</param>
    /// <param name="OutfitLegsBody">The body mod folder <paramref name="OutfitLegs"/> were made on, null when it is
    /// <paramref name="SourceBody"/>. A pack can put a top made on one body over legs made on another ("Frilly Bikini": TF3
    /// over Tre); such legs are refitted from their own, and say nothing of the hips the top was made on.</param>
    internal sealed record Request(string Garment, string Slot, string Race, string SourceBody, string? SourceSize,
                                   Dictionary<string, List<string>>? SourceSelected, string TargetBody, string TargetSize,
                                   Dictionary<string, List<string>>? TargetSelected, string? TargetLegs = null,
                                   string? OutfitLegs = null, string? SourceHint = null, string? OutfitTop = null,
                                   string? OutfitLegsHint = null, string? TargetTop = null, string? OutfitLegsBody = null)
    {
        /// <summary><see cref="OutfitLegs"/> when they were made on the garment's own body, for what they tell of it.</summary>
        internal string? LegsOfBody => OutfitLegsBody is null || SameFolder(OutfitLegsBody, SourceBody) ? OutfitLegs : null;
    }

    /// <summary>The refitted model, or null and why not. A refit's message names the sizes it went from and onto.</summary>
    internal sealed record Outcome(byte[]? Model, string Message)
    {
        /// <summary>Which solve the diagnostic traces should read, in order of execution.</summary>
        internal int PlanIndex { get; init; }

        /// <summary>The same for the second version of a garment that draws one of two (<see cref="VersionsOf"/>), null for
        /// any other.</summary>
        internal int? OtherPlanIndex { get; init; }

        /// <summary>How many solves the refit made, kept or not.</summary>
        internal int Plans { get; init; }
    }

    internal static readonly string[] Slots = ["_top", "_dwn", "_glv", "_sho"];

    /// <summary>Null when the request can be tried, else why not. Cheap enough for the caller's thread: it checks the
    /// fields and that the named files and folders exist, and reads nothing.</summary>
    internal static string? Refusal(Request? r)
    {
        if (r == null) return "The request is empty.";
        bool accessory = AutoRefitDecisions.IsAccessory(r.Slot);
        if (Array.IndexOf(Slots, r.Slot) < 0 && !accessory)
            return $"Slot must be one of {string.Join(", ", Slots.Concat(AutoRefitDecisions.AccessorySlots))}.";
        if (r.Race is not { Length: 4 } || RefitCore.RaceNumber(r.Race) == null) return "Race must be a model race code such as 0201.";
        if (string.IsNullOrWhiteSpace(r.TargetSize)) return "A target size is required.";
        if (r.SourceSize is { Length: 0 }) return "A source size, when given, must not be empty.";
        if (string.IsNullOrWhiteSpace(r.SourceHint ?? "-") || string.IsNullOrWhiteSpace(r.OutfitLegsHint ?? "-"))
            return "A size hint, when given, must not be empty.";
        if (!IsFullPath(r.Garment) || !r.Garment.EndsWith(".mdl", StringComparison.OrdinalIgnoreCase) || !File.Exists(r.Garment))
            return "The garment must be the full path of an existing .mdl file.";
        if (!IsFullPath(r.SourceBody) || !Directory.Exists(r.SourceBody)) return "The source body must be the full path of a mod folder.";
        if (!IsFullPath(r.TargetBody) || !Directory.Exists(r.TargetBody)) return "The target body must be the full path of a mod folder.";
        if (r.TargetLegs != null && r.Slot != "_top" && !accessory) return "Target legs are for a _top garment or an accessory only.";
        if (r.TargetTop != null && r.Slot != "_dwn") return "A target top is for a _dwn garment only.";
        if (r.TargetTop is { Length: 0 } || (r.TargetTop is null && r.OutfitTop != null && r.Slot == "_dwn"))
            return "An outfit top needs a target top beside legs, and a target top, when given, must not be empty.";
        if (r.OutfitTop != null && !accessory && r.Slot is not ("_glv" or "_dwn")) return "An outfit top is for a glove, a _dwn garment or an accessory only.";
        if (accessory && r.SourceSize != null) return "An accessory's sizes are read off the outfit's models or its own place; name no source size.";
        if (r.OutfitTop != null && (!IsFullPath(r.OutfitTop) || !r.OutfitTop.EndsWith(".mdl", StringComparison.OrdinalIgnoreCase)
                                    || !File.Exists(r.OutfitTop)))
            return "The outfit top must be the full path of an existing .mdl file.";
        // A shoe's target size is its legs' already.
        if (r.TargetLegs is { Length: 0 } || (r.TargetLegs is null && r.OutfitLegs != null && r.Slot != "_sho"))
            return "Outfit legs need target legs, and target legs, when given, must not be empty.";
        if (r.OutfitLegs != null && (!IsFullPath(r.OutfitLegs) || !r.OutfitLegs.EndsWith(".mdl", StringComparison.OrdinalIgnoreCase)
                                     || !File.Exists(r.OutfitLegs)))
            return "The outfit legs must be the full path of an existing .mdl file.";
        if (r.OutfitLegsBody != null && (r.OutfitLegs == null || !IsFullPath(r.OutfitLegsBody) || !Directory.Exists(r.OutfitLegsBody)))
            return "The outfit legs' body needs outfit legs, and must be the full path of a mod folder.";
        return null;
    }

    /// <summary>Why a model with a mesh drawing vertices past its own count is not refitted, null for a sound one. The format
    /// holds that count in 16 bits, so a mesh exported with more keeps the remainder: 79,108 reads as 13,572. Read off the
    /// file, since <see cref="ModelPartReader"/> leaves such triangles out.</summary>
    internal static string? OverfullMesh(ModelParts model, byte[] bytes)
    {
        var file = SecondSkinWriter.Parse(bytes);
        foreach (var span in model.MeshSpans)
        {
            int mesh = file.MeshStart + span.Mesh * 36;
            int first = BitConverter.ToUInt16(bytes, mesh + 10), count = BitConverter.ToUInt16(bytes, mesh + 12);
            for (int s = 0; s < count && file.SubmeshStart + (first + s + 1) * 16 is var end && end <= bytes.Length; s++)
            {
                long from = file.Ib + BitConverter.ToUInt32(bytes, end - 16) * 2L, corners = BitConverter.ToUInt32(bytes, end - 12);
                for (long at = from; at < Math.Min(from + corners * 2, bytes.Length - 1); at += 2)
                    if (BitConverter.ToUInt16(bytes, (int)at) >= span.Count)
                        return $"The garment's mesh {span.Mesh} draws vertices past the {span.Count} it declares: a mesh holds 65,535 at most.";
            }
        }
        return null;
    }

    /// <summary>A body mod's sizes for a slot and race, as a request names them. Reads the mod's manifest.</summary>
    internal static IReadOnlyList<BodyOption> Sizes(string bodyFolder, string slot, string race)
        => BodySizeCatalog.Read(bodyFolder).For(slot, race);

    /// <summary>The refit. Seconds to minutes of work: never on the framework thread. <paramref name="cancel"/> is read
    /// between its stages (source size, body pairs, hips, plan), as the automatic refit reads its token, and throws
    /// <see cref="OperationCanceledException"/>; a plan already under way runs to its end.</summary>
    /// <param name="trace">Each solve stage's moves, as <see cref="BodyRetarget.Solve"/> gives them, for every plan the
    /// refit makes; null skips the copies.</param>
    /// <param name="kept">The outfit's legs, fitted once for its pieces; null fits them for each piece that needs them.</param>
    internal static Outcome Run(Request request, UVRemapService? uvRemap, Action<string>? log = null,
                                CancellationToken cancel = default, Action<string, SecondSkinWriter.Vec3[]>? trace = null,
                                KeptLegs? kept = null)
    {
        if (Refusal(request) is { } refusal) return new Outcome(null, refusal);
        cancel.ThrowIfCancellationRequested();
        if (kept != null && request.Slot == "_dwn")
            return kept.Legs(request, () => Run(request, uvRemap, log, cancel, trace));

        string slot = request.Slot;
        bool male = BodySizeCatalog.IsMaleRace(request.Race);
        ushort? race = RefitCore.RaceNumber(request.Race);
        bool acrossBodies = !SameFolder(request.SourceBody, request.TargetBody);
        var times = new StageTimes();
        var dst = BodySizeCatalog.Read(request.TargetBody);
        var src = acrossBodies ? BodySizeCatalog.Read(request.SourceBody) : dst;

        var garmentBytes = File.ReadAllBytes(request.Garment);
        if (ModelPartReader.Read(garmentBytes) is not { } garment)
            return new Outcome(null, "The garment could not be read as a model.");
        if (OverfullMesh(garment, garmentBytes) is { } overfull) return new Outcome(null, overfull);
        if (AutoRefitDecisions.IsAccessory(slot) && request.OutfitTop == null && request.OutfitLegs == null)
            return RunPiercings(request, src, dst, garment, garmentBytes, male, race, uvRemap, log, cancel);
        if (AutoRefitDecisions.IsAccessory(slot))
            return RunAccessory(request, src, dst, garment, garmentBytes, male, race, acrossBodies, uvRemap, log, cancel);
        if (AutoRefitDecisions.LimbOf(slot) is { } limb)
            return RunEnds(request, limb, src, dst, garment, garmentBytes, male, race, acrossBodies, uvRemap, log, cancel, kept);

        if (Find(dst, slot, request.TargetSize, request.TargetSelected) is not { } to)
            return new Outcome(null, $"The target body has no {slot} size \"{request.TargetSize}\".");
        times.Lap("read");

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
            var (best, reading) = MadeOn(garment, garmentBytes, src.For(slot, request.Race), src, request.SourceHint);
            if (best == null)
                return new Outcome(null, $"Could not tell which {slot} size of the source body the garment was made on " +
                                         $"({reading}); name it.");
            (from, how) = (best, reading);
        }
        times.Lap("made on");
        cancel.ThrowIfCancellationRequested();

        var sourceMask = RefitCore.MaskOf(src.ModRoot, src, slot, request.SourceSelected, race);
        var targetMask = RefitCore.MaskOf(dst.ModRoot, dst, slot, request.TargetSelected, race);
        if (BodyRetarget.BuildPair(slot, src.PathOf(from), dst.PathOf(to), slot, male, sourceMask,
                                   targetMask?.Onto(to), uvRemap, out var pair) is { } pairRefusal)
            return new Outcome(null, pairRefusal);
        List<BodyRetarget.SlotPair> pairs = [pair];
        times.Lap("pair");
        cancel.ThrowIfCancellationRequested();

        string hips = string.Empty;
        if (request.TargetLegs is { } legsRel)
        {
            if (Find(dst, "_dwn", legsRel, request.TargetSelected) is not { } legsTo)
                return new Outcome(null, $"The target body has no _dwn size \"{legsRel}\".");
            pairs[0] = pair = BodyRetarget.JoinWaist(pair, File.ReadAllBytes(dst.PathOf(legsTo)), log);
            hips = Hips(request, src, dst, garment, garmentBytes, legsTo, male, race, uvRemap, pairs);
            times.Lap("hips");
            cancel.ThrowIfCancellationRequested();
        }
        if (request.TargetTop is { } topRel)
        {
            if (Find(dst, "_top", topRel, request.TargetSelected) is not { } topTo)
                return new Outcome(null, $"The target body has no _top size \"{topRel}\".");
            hips = Waist(request, src, dst, garment, garmentBytes, topTo, male, race, uvRemap, pairs);
            times.Lap("waist");
            cancel.ThrowIfCancellationRequested();
        }
        var outfit = pairs.Count > 1 && request.TargetLegs is { } legsBeneath ? LegsBeneath(request, legsBeneath, uvRemap, cancel, kept) : null;
        if (outfit != null) times.Lap("outfit legs");
        if (BodyRetarget.SkinApart(garment, garmentBytes, pairs, slot, log) is { } apart)
            (garment, garmentBytes) = (apart.Parts, apart.Model);

        string description = $"Refitted from {from.FullLabel} ({how}) onto {to.FullLabel}.{hips}";
        // The sizes above are read off the whole garment: one version alone may draw a chest squeezed out of its size. The
        // other version, drawing the same skin where the old body has it, tells that from a chest of another size.
        var versions = VersionsOf(garment, BodyRetarget.Uv(garmentBytes));
        bool squeezes = versions != null && slot == "_top" && acrossBodies && !BodyRetarget.Tuned.NoSqueezedSkin
            && ((string[])[versions.First, versions.Second]).Any(tag => SqueezedBack(BodyRetarget.Without(garment, new HashSet<string> { tag }), garmentBytes, pair) == null);
        Outcome Fitted(ModelParts drawn, byte[] drawnBytes)
            => Fit(drawn, drawnBytes, slot, male, acrossBodies, squeezes, [.. pairs], outfit, description, uvRemap, times, log, cancel, trace);
        var delivered = versions != null ? FitVersions(garment, garmentBytes, versions, description, Fitted, log) : null;
        delivered ??= Fitted(garment, garmentBytes);
        log?.Invoke($"refit timing (s): {times}");
        return delivered;
    }

    /// <summary>What <see cref="BodyRetarget.SqueezedSkin.Back"/> reads of a garment on a pair's old body.</summary>
    private static IReadOnlyList<System.Numerics.Vector3?>? SqueezedBack(ModelParts garment, byte[] garmentBytes, BodyRetarget.SlotPair pair)
        => pair.SourceModel is { } made
            ? BodyRetarget.SqueezedSkin.Back(garment, BodyRetarget.Uv(garmentBytes), pair.Correspondence.Source, BodyRetarget.Uv(made)) : null;

    /// <summary>One garment fitted by the body pairs, sizes and outfit <see cref="Run"/> read for it.</summary>
    /// <param name="squeezes">Whether skin off its place on the old body is that body's, squeezed.</param>
    /// <param name="pairs">This fit's own list: the coverage correction replaces the chest's pair in it.</param>
    /// <param name="description">What the outcome's message starts with.</param>
    private static Outcome Fit(ModelParts garment, byte[] garmentBytes, string slot, bool male, bool acrossBodies, bool squeezes,
                               List<BodyRetarget.SlotPair> pairs, BodyRetarget.Outfit? outfit, string description,
                               UVRemapService? uvRemap, StageTimes times, Action<string>? log, CancellationToken cancel,
                               Action<string, SecondSkinWriter.Vec3[]>? trace)
    {
        var pair = pairs[0];
        var keepShape = RefitCore.ShapePieces(garment, RefitCore.DefaultKeepShape(garment));
        // A skin swap discards the author's separate shapes with and without the covering cloth.
        var variants = BodyRetarget.SwitchedSkin(garment, slot);
        // Squeezed skin names places all over the breast, so its pair reads the thin triangles there by their edges too: every
        // place near one would otherwise land on its first corner. Any other top keeps that corner (see UvAtlasCorrespondence).
        var squeezedBack = squeezes && variants == null ? SqueezedBack(garment, garmentBytes, pair) : null;
        if (squeezedBack != null) pairs[0] = pair = ProjectSlivers(pair, uvRemap, male);
        // Preserve the authored compression of a full chest. At a cutout or the lower edge of
        // stockings, the cloth also has to clear skin which the chosen option need not carry.
        BodyRetarget.Planned PlanAt(float nippleMargin)
            => BodyRetarget.Plan(garment, garmentBytes, pairs, slot, pushOut: true, replaceSkin: variants is null,
                                 acrossBodies: acrossBodies, clearBody: variants != null && (variants.Cutout || slot == "_dwn"),
                                 cutHidden: true, keepShape: keepShape, log: log, nippleMargin: nippleMargin, variants: variants,
                                 trace: trace, pressesSkin: !BodyRetarget.Tuned.NoSkinPress, outfit: outfit, squeezedBack: squeezedBack);
        var planned = PlanAt(BodyRetarget.RefitIpcNippleMargin);
        times.Lap("plan");

        // Coarse cloth can still show a nipple the margin flattened: once, flatten it by what still shows and a little more.
        // A tip the smoothing could not move at all is left to the skin press; a wider margin moves it no more. Nor does
        // it once every smoothed side has lost its whole nipple: the second plan would be the first over again.
        int lastPlan = 0, keptPlan = 0;
        string nipples = string.Empty;
        float through = planned.Report.Smoothed > 0 ? NippleThrough(planned, variants) : 0f;
        times.Lap("nipple check");
        if (through > NippleRetryFloor)
        {
            nipples = $" Skin showed {through * 1000:0.0} mm through the cloth over the nipples.";
            if (planned.Report.NippleMarginSpent)
                log?.Invoke($"refit nipple retry: left out at {through * 1000:0.0} mm through, each smoothed nipple is " +
                            "already taken off whole");
            else
            {
                cancel.ThrowIfCancellationRequested();
                var again = PlanAt(BodyRetarget.RefitIpcNippleMargin + through + NippleRetryExtra);
                lastPlan++;
                float after = NippleThrough(again, variants);
                times.Lap("retry");
                log?.Invoke($"refit nipple retry: {through * 1000:0.0} mm through -> {after * 1000:0.0} mm");
                if (after < through)
                {
                    keptPlan = lastPlan;
                    planned = again;
                    nipples = after > NippleRetryFloor
                        ? $" The nipples were flattened further: skin showed {through * 1000:0.0} mm through the cloth over " +
                          $"them, then {after * 1000:0.0} mm."
                        : $" The nipples were flattened further: skin showed {through * 1000:0.0} mm through the cloth over them.";
                }
            }
        }
        var delivered = Delivered(planned, garment, description + nipples, log, variants) with { PlanIndex = keptPlan };
        times.Lap("press");

        if (slot == "_top" && acrossBodies && variants == null && !BodyRetarget.Tuned.NoSkinPress
            && planned.Report.Smoothed > 0 && ExcessShowing(garment, delivered) is { } excess)
        {
            cancel.ThrowIfCancellationRequested();
            log?.Invoke($"refit coverage: {excess.Seen} px before correction");
            var projected = ProjectSlivers(pair, uvRemap, male);
            foreach (float reach in CoverageRadii)
            {
                cancel.ThrowIfCancellationRequested();
                pairs[0] = projected with { SpanReach = reach };
                var corrected = Delivered(PlanAt(BodyRetarget.RefitIpcNippleMargin), garment, description, log);
                lastPlan++;
                if (!ClearsClipping(corrected, excess.Model, excess.Limit)) continue;
                delivered = corrected with { PlanIndex = lastPlan };
                break;
            }
            times.Lap("coverage");
        }

        // On the model the checks above kept, whose choice it must not sway, and pressed again: the skin has to clear the cloth
        // as it will be worn. Pressed only once, after, a change here can cost skin at the hips its fine pass.
        var tips = planned.Report.NippleTips;
        if (slot == "_top" && acrossBodies && !male && delivered.Model is { } worn && !BodyRetarget.Tuned.NoClothRelief
            && (tips ?? ClothView.Tips(pair.Target)) is var breasts
            && ClothRelief.Flatten(worn, garment, ClothView.Tips(pair.Correspondence.Source), breasts, variants?.Bare, log) is { } flat)
        {
            cancel.ThrowIfCancellationRequested();
            delivered = delivered with { Model = Delivered(planned with { Model = flat.Model }, garment, string.Empty, log, variants).Model };
            // Coarse skin can come through there that the bulge hid: the last press looks there too.
            tips = [.. breasts, .. flat.Spots];
            times.Lap("relief");
        }

        // Last, on whichever plan is kept: pressed before, it would hide from the correction above what to correct.
        if (acrossBodies && variants == null && !BodyRetarget.Tuned.NoSkinPress && !BodyRetarget.Tuned.NoPressSeen
            && delivered.Model is { } model && tips != null && SkinPress.PressSeen(model, tips, log) is { } seen)
        {
            delivered = delivered with { Model = seen };
            times.Lap("seen");
        }
        // After every press: where the skin lies says which cloth it goes with.
        if (slot is "_top" or "_dwn" && acrossBodies && !male && variants == null && !BodyRetarget.Tuned.NoSkinPress && !BodyRetarget.Tuned.NoSkinFollow
            && delivered.Model is { } pressed && SkinPress.FollowCloth(pressed, pair.Target, log) is { } follows)
        {
            delivered = delivered with { Model = follows };
            times.Lap("skin follow");
        }
        if (delivered.Model is { } finished)
        {
            delivered = delivered with { Message = delivered.Message + Showing(garment, finished, variants) };
            times.Lap("showing");
        }
        return delivered with { Plans = lastPlan + 1 };
    }

    /// <summary>A planned refit handed over: refused when it brings in the new body's underwear, else its skin pressed
    /// under any cloth it still comes through (<see cref="SkinPress"/>), or that <paramref name="authored"/> had over it, and
    /// <paramref name="refitted"/> said with how far.</summary>
    private static Outcome Delivered(BodyRetarget.Planned planned, ModelParts authored, string refitted, Action<string>? log,
                                     BodyRetarget.SkinVariants? variants = null)
    {
        // A model that draws the new body's underwear needs that material published beside it by a mod; a lone model
        // would draw it with a material the game cannot find.
        if (planned.Materials is { Count: > 0 })
            return new Outcome(null, "This refit brings in the new body's underwear, whose material has to be saved into " +
                                     "the mod beside the model; refit it in the Studio.");

        var model = planned.Model;
        string pressed = string.Empty;
        if (!BodyRetarget.Tuned.NoSkinPress && SkinPress.Press(model, log, planned.Report.NippleTips, variants) is { } press)
        {
            model = press.Model;
            pressed = $" Skin pressed under the cloth it came through, up to {press.Deepest * 1000:0.0} mm" +
                      (press.Left > SkinPress.Floor ? $"; {press.Left * 1000:0.0} mm still shows." : ".");
        }
        if (!BodyRetarget.Tuned.NoSkinPress && !BodyRetarget.Tuned.NoPressBetweenCorners && variants is null
            && SkinPress.BetweenCorners(model, authored, planned.Report.NippleTips, log) is { } between)
            model = between;
        return new Outcome(model, refitted + pressed);
    }

    /// <summary>How far a nipple may still show through the cloth before the refit flattens it again (0.5 mm, the
    /// smoothing's own <see cref="BodyRetarget.ExcessFloor"/>).</summary>
    internal const float NippleRetryFloor = BodyRetarget.ExcessFloor;

    /// <summary>Taken off past what showed, on the second try (1 mm): the cloth over the tip lands a little lower too.</summary>
    internal const float NippleRetryExtra = 0.001f;

    /// <summary>How near a smoothed tip a poke counts as its nipple (30 mm): the faces over it are up to that wide.</summary>
    internal const float NippleReach = 0.03f;

    /// <summary>The deepest the refitted model's own skin comes through its cloth (<see cref="FacePoke"/>) near a
    /// nipple the refit located; 0 when none was located or nothing shows.</summary>
    private static float NippleThrough(BodyRetarget.Planned planned, BodyRetarget.SkinVariants? variants)
    {
        if (planned.Report.NippleTips is not { Count: > 0 } tips || ModelPartReader.Read(planned.Model) is not { } model)
            return 0f;
        float deepest = 0f;
        foreach (var poke in FacePoke.Find(BodyRetarget.Without(model, variants?.Bare)))
            if (poke.Depth > deepest && tips.Any(t => System.Numerics.Vector3.Distance(t, poke.Centre) <= NippleReach))
                deepest = poke.Depth;
        return deepest;
    }

    /// <summary>Adds the legs pair for a top's hem to <paramref name="pairs"/> and says what it did, as the outcome's
    /// message ends. A hem whose hips cannot be read takes the size it clears best when it would sink into the new hips
    /// (<see cref="BodySizeMatch.ClearsBest"/>), and else is refitted with the chest alone, as the CLI does.</summary>
    private static string Hips(Request request, BodySizeCatalog src, BodySizeCatalog dst, ModelParts garment, byte[] garmentBytes,
                               BodyOption legsTo, bool male, ushort? race, UVRemapService? uvRemap,
                               List<BodyRetarget.SlotPair> pairs)
    {
        var options = src.For("_dwn", request.Race);
        BodyOption? legsFrom = null;
        string how = "the source body has no legs sizes";
        if (options.Count > 0 && request.LegsOfBody is { } outfitLegs
            && File.ReadAllBytes(outfitLegs) is var legsBytes && ModelPartReader.Read(legsBytes) is { } legs)
        {
            (legsFrom, how) = MadeOn(legs, legsBytes, options, src, request.OutfitLegsHint);
            how = $"outfit legs, {how}";
        }
        if (legsFrom == null && options.Count > 0)
        {
            (legsFrom, how) = MadeOn(garment, garmentBytes, options, src, hem: RefitCore.HemReading(request.Slot, "_dwn"));
            how = $"hem, {how}";
            if (legsFrom == null && BodySizeMatch.ClearsBest(garment, options, src.PathOf, dst.PathOf(legsTo)) is { } clears)
                (legsFrom, how) = (clears, $"{how}, the size it clears best");
        }
        if (legsFrom == null) return $" The hips stayed as they were ({how}).";

        string fromPath = src.PathOf(legsFrom), toPath = dst.PathOf(legsTo);
        if (string.Equals(Path.GetFullPath(fromPath), Path.GetFullPath(toPath), StringComparison.OrdinalIgnoreCase))
            return $" The hem already sits on {legsTo.FullLabel}.";
        if (BodyRetarget.BuildPair("_dwn", fromPath, toPath, "_dwn", male,
                                   RefitCore.MaskOf(src.ModRoot, src, "_dwn", request.SourceSelected, race),
                                   RefitCore.MaskOf(dst.ModRoot, dst, "_dwn", request.TargetSelected, race)?.Onto(legsTo),
                                   uvRemap, out var legsPair) is { } refusal)
            return $" The hips stayed as they were: {refusal}";
        pairs.Add(legsPair);
        return $" Hips from {legsFrom.FullLabel} ({how}) onto {legsTo.FullLabel}.";
    }

    /// <summary>
    /// The legs worn with a top or shoe, as made and as this refit makes them, for it to stay outside them wherever its author
    /// had it outside (<see cref="BodyRetarget.KeepOutfitOrder"/>). Each piece is fitted against the body alone, so a corset's
    /// hem and the waistband under it end up at one height: "TightAndFirm-Lingerie-3-2-1" onto RueXB+ showed its panties'
    /// lace through the corset all round the waist. The legs are refitted here as their own request asks for them, which
    /// gives the model the caller gets for it. Null without legs, or when they are refused.
    /// </summary>
    private static BodyRetarget.Outfit? LegsBeneath(Request over, string size, UVRemapService? uvRemap, CancellationToken cancel,
                                                    KeptLegs? kept)
    {
        if (over.OutfitLegs is not { } legs || BodyRetarget.Tuned.NoOutfitOrder) return null;
        bool own = over.LegsOfBody != null;
        var fit = Run(new Request(legs, "_dwn", over.Race, own ? over.SourceBody : over.OutfitLegsBody!, null, own ? over.SourceSelected : null,
                                  over.TargetBody, size, over.TargetSelected, SourceHint: over.OutfitLegsHint,
                                  OutfitTop: over.Slot == "_top" && own ? over.Garment : null,
                                  TargetTop: over.Slot == "_top" ? over.TargetSize : null), uvRemap, cancel: cancel, kept: kept);
        return fit.Model is { } model && ModelPartReader.Read(File.ReadAllBytes(legs)) is { } authored
               && ModelPartReader.Read(model) is { } refitted ? new(authored, refitted) : null;
    }

    /// <summary>The size a model was made on, read off its own body mesh as the Studio does, with the reading's
    /// confidence, or off how its cloth sits on the sizes when it draws no body skin. Null when neither tells, nor its mod
    /// (<see cref="Settle"/>): refitting from the wrong size moves every point by the difference between two bodies the
    /// garment never sat on.</summary>
    private static (BodyOption? Option, string Reading) MadeOn(ModelParts model, byte[] bytes, IReadOnlyList<BodyOption> options,
                                                               BodySizeCatalog catalog, string? hint = null, bool hem = false)
    {
        var bones = new HashSet<string>(SecondSkinWriter.Parse(bytes).BoneNames, StringComparer.Ordinal);
        var ranking = BodySizeMatch.Rank(model, options, catalog.PathOf, bones, hem: hem);
        if (ranking.Confidence == BodySizeMatch.Confidence.NoBodyMesh)
            ranking = BodySizeMatch.RankByCloth(model, options, catalog.PathOf, hem) ?? ranking;
        return Settle(ranking, options, hint);
    }

    /// <summary>
    /// The size a ranking of <paramref name="options"/> gives, and how it was read; null when nothing tells it. In order:
    /// with no skin to read, the size its mod names (<paramref name="hint"/>, see <see cref="Request.SourceHint"/>); a clear
    /// reading; where it cannot tell sizes apart, the closest its mod names ("[Pocky] Laced in Leather", made for Rue+ M,
    /// sits 3.13 mm off Rue+ Medium and 3.26 mm off Large), else the closest when all score within <see cref="TieSpread"/>
    /// of it.
    /// </summary>
    internal static (BodyOption? Option, string Reading) Settle(BodySizeMatch.Ranking? ranking, IReadOnlyList<BodyOption> options, string? hint)
    {
        if (ranking == null) return (null, "nothing to read");
        bool noSkin = ranking.Confidence is BodySizeMatch.Confidence.NoBodyMesh or BodySizeMatch.Confidence.TooLittle;
        string reading = ranking.FromCloth ? $"by its cloth, {ranking.Confidence}" : ranking.Confidence.ToString();
        if ((noSkin || ranking.FromCloth) && SizeNames.Named(hint, options) is [var named, ..]) return (named, $"{reading}, named by its mod");
        if (noSkin || ranking.Best is not { } best) return (null, reading);
        var near = ranking.Scores.Where(s => s.Rms <= best.Rms * NamedReach).ToList();
        if (ranking.Confidence != BodySizeMatch.Confidence.Ambiguous)
        {
            // Skin the author reshaped lies on no size where the sizes part, and the rest of it lies on them all alike.
            var alike = ranking.Confidence == BodySizeMatch.Confidence.Likely && !ranking.FromCloth && best.Rms >= ReshapedRms
                ? near.Where(s => s.HitRate >= best.HitRate).ToList() : [];
            var called = SizeNames.Named(hint, alike.Select(s => s.Option));
            return called.Count == 0 || called.Contains(best.Option) ? (best.Option, reading)
                : (alike.First(s => called.Contains(s.Option)).Option, $"{reading}, named by its mod");
        }

        var meant = SizeNames.Named(hint, near.Select(s => s.Option));
        if (near.FirstOrDefault(s => meant.Contains(s.Option)) is { Option: { } hinted }) return (hinted, $"{reading}, named by its mod");
        var tied = BodySizeMatch.Tied(ranking).ToList();
        // Two bodies in one folder can score alike: "Valentione Emmisary Culottes YAB-fix", an even 3.3 mm off YAB's legs at the
        // waist and 2 to 10 mm off Rue+'s, scored a hair better on Rue+.
        if (SizeNames.Sharing(hint, [.. tied.Select(s => s.Option)]) is { Count: > 0 } own)
        {
            tied.RemoveAll(s => !own.Contains(s.Option));
            best = tied[0];
            reading += ", on the body its mod names";
        }
        // One name per answer: twins, one mesh rigged two ways, score alike.
        string between = string.Join(" or ", tied.GroupBy(s => MathF.Round(s.Rms * 1e5f)).Select(g => g.First().Option.Label).Take(3));
        return tied.All(s => s.Rms - best.Rms <= TieSpread)
            ? (best.Option, $"{reading}, the closest of {between}") : (null, $"{reading}: {between}");
    }

    /// <summary>How much further off than the closest size (1.5 times) one its mod names may score where the reading cannot
    /// tell: a coat's "Large" drawing little but the neck scored 3.09 mm against Small's 2.16.</summary>
    private const float NamedReach = 1.5f;

    /// <summary>How far off its closest size (1.5 mm) skin lies that its author reshaped: "The Basics"' Rue+ Medium bra, its
    /// breasts pressed, lies 2.84 mm off Medium and 2.32 mm off Large, the rest of its skin on both. Skin left as the body
    /// mod made it lies within a few tenths.</summary>
    internal const float ReshapedRms = 0.0015f;

    /// <summary>
    /// How far apart (0.25 mm) the sizes a garment cannot tell apart may score for the closest to be taken: shapes of one
    /// size, which move it alike, or sizes that differ where it does not reach, as a shoe's legs part only above the knee
    /// and a glove's arms not at all. "[Pocky] Laced in Leather"'s hem tucks 5.67 mm into Rue+'s Watermelon Crushers A and
    /// B and 5.70 mm into C, legs that differ only at the crotch: left out, the dress went up to 9.5 mm into RueXB+'s hips,
    /// and from B or C alike, 0.4 mm. Two sizes of hips sit millimetres apart at a hem.
    /// </summary>
    internal const float TieSpread = 0.00025f;

    private static BodyOption? Find(BodySizeCatalog catalog, string slot, string rel,
                                    IReadOnlyDictionary<string, List<string>>? selected)
        => BodySizeCatalog.ByFile(catalog.For(slot), catalog.Canonical(rel), selected);

    private static bool IsFullPath(string? path) => !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path);

    private static bool SameFolder(string a, string b)
        => string.Equals(Path.GetFullPath(a).TrimEnd('\\', '/'), Path.GetFullPath(b).TrimEnd('\\', '/'),
                         StringComparison.OrdinalIgnoreCase);
}
