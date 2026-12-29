using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Services;
using Proteus.Services;

namespace Proteus.Interop;

/// <summary>
/// Body refit for other plugins (<c>docs/refit-ipc.md</c>): list a body mod's sizes, start refitting one garment onto one
/// size, and collect the refitted model. Proteus writes nothing for it; the caller decides where the model goes.
/// <para/>
/// Kept apart from <see cref="IpcProvider"/>, whose labels and their order its spec pins. A refit runs for seconds to
/// minutes, so Start answers at once with a job number while the work runs off the framework thread, one job at a time,
/// and the caller polls Result. A finished job is handed over once, then forgotten. Cancel forgets a job the caller no
/// longer wants: a queued one never runs, and a running one stops at its next stage, so the next job is not held behind
/// a refit nobody will collect.
/// <para/>
/// Proteus serves the labels under <see cref="ProteusPrefix"/>; Sorcha Refit (the SorchaRefit project, this refit
/// alone under its own internal name) serves the same labels under its own prefix, so it runs beside any Proteus.
/// </summary>
public sealed class RefitIpcProvider : IDisposable
{
    internal const string ProteusPrefix = "Proteus.Refit.";

    internal const string Queued  = "queued";
    internal const string Running = "running";
    internal const string Done    = "done";
    internal const string Failed  = "failed";
    internal const string Unknown = "unknown";

    /// <summary>Jobs waiting or running at once; Start refuses beyond it.</summary>
    internal const int MaxUnfinished = 8;

    /// <summary>Finished jobs remembered for collection; past it the oldest finished job is dropped, collected or not.</summary>
    internal const int MaxFinished = 16;

    private static readonly JsonSerializerOptions RequestJson = new() { PropertyNameCaseInsensitive = true };

    private sealed class Job(int id)
    {
        public readonly int Id = id;
        // Has no timer or wait handle, so it is left to the collector rather than disposed under a racing Cancel.
        public readonly CancellationTokenSource Stop = new();
        public string State = Queued;
        public string Message = string.Empty;
        public byte[]? Model;
    }

    private readonly Func<SingleRefit.Request, CancellationToken, SingleRefit.Outcome> run;
    private readonly Action<Action> schedule;
    private readonly Func<bool> enabled;
    private readonly IPluginLog log;

    private readonly object gate = new();
    private readonly Dictionary<int, Job> jobs = new();
    private readonly Queue<int> finishedOrder = new();
    // Never disposed: a job still running at unload releases it after Dispose.
    private readonly SemaphoreSlim oneAtATime = new(1, 1);
    private int lastId;
    private volatile bool disposed;

    private readonly ICallGateProvider<(int, int)> apiVersion;
    private readonly ICallGateProvider<string, string, string, List<(string Rel, string Group, string Section, string Name)>> listSizes;
    private readonly ICallGateProvider<string, (int Job, string Message)> start;
    private readonly ICallGateProvider<int, (string State, string Message, byte[]? Model)> result;
    private readonly ICallGateProvider<int, bool> cancel;

    public RefitIpcProvider(IDalamudPluginInterface pluginInterface, UVRemapService uvRemap, Configuration config, IPluginLog log)
        : this(pluginInterface, uvRemap, () => config.PluginEnabled, log, ProteusPrefix)
    {
    }

    /// <summary>The refit on the thread pool, served under <paramref name="prefix"/>.</summary>
    internal RefitIpcProvider(IDalamudPluginInterface pluginInterface, UVRemapService uvRemap, Func<bool> enabled, IPluginLog log, string prefix)
        : this(pluginInterface, Refit(uvRemap), work => Task.Run(work), enabled, log, prefix)
    {
    }

    private static Func<SingleRefit.Request, CancellationToken, SingleRefit.Outcome> Refit(UVRemapService uvRemap)
    {
        var kept = new SingleRefit.KeptLegs(TimeProvider.System);
        return (request, stop) => kept.Piece(() => SingleRefit.Run(request, uvRemap, cancel: stop, kept: kept));
    }

    /// <summary>The provider over a plain refit and scheduler, so a test can run jobs on its own thread, in its own order.</summary>
    internal RefitIpcProvider(IDalamudPluginInterface pluginInterface, Func<SingleRefit.Request, CancellationToken, SingleRefit.Outcome> run,
                              Action<Action> schedule, Func<bool> enabled, IPluginLog log, string prefix = ProteusPrefix)
    {
        this.run      = run;
        this.schedule = schedule;
        this.enabled  = enabled;
        this.log      = log;

        apiVersion = pluginInterface.GetIpcProvider<(int, int)>(prefix + "ApiVersion");
        apiVersion.RegisterFunc(ApiVersion);

        listSizes = pluginInterface.GetIpcProvider<string, string, string, List<(string Rel, string Group, string Section, string Name)>>(prefix + "ListSizes");
        listSizes.RegisterFunc(ListSizes);

        start = pluginInterface.GetIpcProvider<string, (int Job, string Message)>(prefix + "Start");
        start.RegisterFunc(Start);

        result = pluginInterface.GetIpcProvider<int, (string State, string Message, byte[]? Model)>(prefix + "Result");
        result.RegisterFunc(Result);

        cancel = pluginInterface.GetIpcProvider<int, bool>(prefix + "Cancel");
        cancel.RegisterFunc(Cancel);
    }

    /// <summary>1.1 added a top's legs (<see cref="SingleRefit.Request.TargetLegs"/>, <see cref="SingleRefit.Request.OutfitLegs"/>);
    /// 1.2 added Cancel; 1.3 a source size hint (<see cref="SingleRefit.Request.SourceHint"/>); 1.4 changed only what a
    /// refit makes (a hem tie brings the hips, <see cref="SingleRefit.TieSpread"/>), and 1.5 too (skin pressed under
    /// the cloth it comes through, <see cref="SkinPress"/>); 1.6 refits shoes and gloves by the leg or arm they reach,
    /// their sizes the limb's; 1.7 presses skin through a face's rims too, in rounds; 1.8 presses a nipple standing past the usual depth; 1.9 presses
    /// skin just through a layer too, small faces included (<see cref="SkinPress.FineFloor"/>). From 1.10 a top's
    /// switched cut and full torsos are fitted separately. Version 1.11 also keeps paired full torsos and legs,
    /// checking skin edges and face centres as well as vertices. Version 1.12 protects fine triangles
    /// from folding during larger size changes and skin corrections. Version 1.13 presses skin around
    /// every located proud nipple, its curled areola rim included. Version 1.14 leaves the crotch of panties on the legs as
    /// far as their author rigged it (<see cref="BodyRetarget.CrotchLegKept"/>). Version 1.15 draws the new body's skin
    /// in a hole the author never made under cloth, a nipple far prouder than the one the garment was made on, laid flat
    /// (<see cref="BodyRetarget.SealedHoleRadius"/>). Version 1.16 refits a piece on an accessory slot lying on the skin,
    /// such as a tattoo shell on a ring, read off the outfit's top and legs (<see cref="SingleRefit.Request.OutfitTop"/>,
    /// <c>SingleRefit.Accessory.cs</c>). Version 1.17 presses skin standing out past a fold of coarse cloth, over no
    /// face, and skin triangles bridging a dimple the cloth makes on a nipple (<see cref="FacePoke"/>'s fold reading).
    /// Version 1.18 holds cloth pieces sewn edge to edge by placement alone together, up to 1.6 mm apart
    /// (<see cref="BodyRetarget.Sets.RimSeamWeld"/>), so their seams no longer open onto a bigger body. Version 1.19
    /// gives up no more than 3 mm of a folded corner's movement where the cloth stands clear of the skin
    /// (<see cref="BodyRetarget.UnfoldGiveUpReach"/>), so a panel spanning the cleavage no longer crumples. Version 1.20
    /// reads the new body's weights for cloth rigged as its own skin where that skin now lies, not at the cloth, so a
    /// crotch panel no longer follows one thigh and lets the skin through when seated. Version 1.21 also joins pieces laid
    /// exactly 1 mm apart whose stored positions round past it (<see cref="BodyRetarget.Sets.SeamWeldSlack"/>), so a
    /// neckline tucked inside its neckband no longer comes out of it onto a bigger body. Version 1.22 leaves a top's fine
    /// faces over the new skin to <see cref="SkinPress"/>, so a finely drawn top no longer crumples over the breasts, and
    /// keeps whichever of its two presses by the nipples shows less skin (<see cref="ClothView.NearTips"/>).
    /// Version 1.23 spans the stretch over covered tips in the cloth transfer while keeping the skin's own landings.
    /// Version 1.24 keeps a top outside the legs worn with it wherever its author had it outside, coarse cloth included
    /// (<see cref="BodyRetarget.KeepOutfitOrder"/>), and draws the new body's skin in an open hole the author never made.
    /// Version 1.25 brings an open edge laid on its own piece back to it where the refit pulled the two apart
    /// (<see cref="BodyRetarget.CloseTuckedEdges"/>), so a bodice sewn behind its trim no longer opens beside it.
    /// Version 1.26 draws the new body's skin on to its own waist, neck or wrists where the author's ran to theirs
    /// (<see cref="BodyRetarget.GrowToBodyEnd"/>), so a body parted lower no longer leaves a gap there, and lets a gusset
    /// rigged to the hips like the skin under it follow that skin (<see cref="BodyRetarget.FollowSkinBetweenLegs"/>). It
    /// also keeps the shape of a small solid ornament the new body would swallow (<see cref="BodyRetarget.LiftBuried"/>).
    /// Version 1.27 reads a shoe or glove with no body skin by the outfit's legs or top
    /// (<see cref="SingleRefit.Request.OutfitLegs"/>, <see cref="SingleRefit.Request.OutfitTop"/>), keeps a shoe outside those
    /// legs, and presses skin standing through a strap between its own corners (<see cref="SkinPress.BetweenCorners"/>).
    /// Version 1.28 leaves cloth laid on the legs, as a stocking, on them (<see cref="BodyRetarget.LegTest"/>).
    /// Version 1.29 draws the new body's skin in the holes the cut leaves (<see cref="BodyRetarget.SealedHoles"/>), keeps
    /// cloth between the legs in its author's balance, evenly along its length, and hides specks of a nipple behind fine cloth.
    /// Version 1.30 draws that skin beside a strap or a cloth's edge lying over it too, as in the crease under a breast that
    /// hangs lower than the one the garment was made on.
    /// Version 1.31 fits a garment that draws one of two whole versions of itself once for each
    /// (<see cref="SingleRefit.VersionsOf"/>), keeps skin behind stockings drawn instead of it, and draws the crease under a
    /// breast near the end of the garment's skin too.
    /// Version 1.32 brings the bands of such stockings back over the skin.
    /// Version 1.35 carries a top over a breast its author squeezed with that squeezed skin
    /// (<see cref="BodyRetarget.SqueezedSkin"/>), so a cup's edge keeps its line, and evens that edge out.
    /// Version 1.36 lays a top flat where it holds a nipple's shape, the old body's or the new one's
    /// (<see cref="ClothRelief"/>).
    /// Version 1.40 refits piercings that come with no outfit, each carried whole (<c>SingleRefit.Piercings.cs</c>).
    /// Version 1.42 has a top follow the bones at the waist as the legs worn with it do
    /// (<see cref="BodyRetarget.JoinWaist"/>).
    /// Version 1.43 reads a size its mod names in more than one word, for the outfit's legs apart, and takes it for a garment
    /// with no body skin, which its cloth is read for otherwise (<see cref="SizeNames"/>). It also carries the waistband of
    /// a legs garment onto the new chest (<see cref="SingleRefit.Request.TargetTop"/>).
    /// Version 1.44 has loose cloth follow a bust larger than its author's as the skin under it does
    /// (<see cref="BodyRetarget.FollowBust"/>).
    /// Version 1.45 has skin right under cloth go no further with the bust than that cloth
    /// (<see cref="SkinPress.FollowCloth"/>). Version 1.46 has it follow all of that cloth's bones, so a race whose spine the
    /// game draws narrower, or a stance that turns it, brings no skin through, on legs too (between them the skin keeps its
    /// own share of the thighs), reads a garment that two bodies of one mod fit alike on the one its mod names
    /// (<see cref="SizeNames.Sharing"/>), and leaves cloth deep inside the made-on body where a garment draws no skin of its
    /// own (<see cref="BodyRetarget.TargetBody.Inside"/>) and out of the order kept with the rest of the outfit.
    /// Version 1.47 clears faces drawn 100 mm across, leaves the fine cloth of bottoms smooth over the belly
    /// (<see cref="BodyRetarget.BellyTest"/>), keeps a scarf in front of the sweater under it (<see cref="BodyRetarget.KeepInFront"/>),
    /// takes the size a mod names for skin its author reshaped, and refits an outfit whose legs were made on another body mod
    /// (<see cref="SingleRefit.Request.OutfitLegsBody"/>).
    /// The minor rises with every change to the models a refit makes, so a caller can tell a model an older Proteus made
    /// and refit it.</summary>
    private static (int, int) ApiVersion() => (1, 47);

    /// <summary>A body mod's sizes for a slot and race; empty when the folder is not a readable mod. Reads the mod's
    /// manifest on the caller's thread.</summary>
    private List<(string Rel, string Group, string Section, string Name)> ListSizes(string bodyFolder, string slot, string race)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(bodyFolder) || !Path.IsPathFullyQualified(bodyFolder) || !Directory.Exists(bodyFolder))
                return [];
            return SingleRefit.Sizes(bodyFolder, slot, race).Select(o => (o.Rel, o.Group, o.Section, o.Name)).ToList();
        }
        catch (Exception ex)
        {
            log.Error(ex, "[Proteus] refit IPC: ListSizes failed");
            return [];
        }
    }

    /// <summary>Queues a refit; job 0 and the reason when it is refused.</summary>
    private (int Job, string Message) Start(string requestJson)
    {
        if (disposed) return (0, "Proteus is unloading.");
        if (!enabled()) return (0, "Proteus is switched off.");

        SingleRefit.Request? request;
        try
        {
            request = JsonSerializer.Deserialize<SingleRefit.Request>(requestJson ?? string.Empty, RequestJson);
        }
        catch (JsonException ex)
        {
            return (0, "The request is not valid JSON: " + ex.Message);
        }
        if (SingleRefit.Refusal(request) is { } refusal) return (0, refusal);

        Job job;
        lock (gate)
        {
            if (jobs.Values.Count(j => j.State is Queued or Running) >= MaxUnfinished)
                return (0, $"{MaxUnfinished} refits are already waiting; collect their results first.");
            job = new Job(++lastId);
            jobs[job.Id] = job;
        }
        schedule(() => Execute(job, request!));
        return (job.Id, "Queued.");
    }

    /// <summary>A job's state; a finished one also gives its message and model (null when it failed) and is forgotten.</summary>
    private (string State, string Message, byte[]? Model) Result(int jobId)
    {
        lock (gate)
        {
            if (!jobs.TryGetValue(jobId, out var job))
                return (Unknown, "No such refit: never started, already collected, or dropped while uncollected.", null);
            if (job.State is Done or Failed) jobs.Remove(jobId);
            return (job.State, job.Message, job.Model);
        }
    }

    /// <summary>Forgets a queued or running job: false when it already finished or is unknown. Its Result then reads
    /// unknown.</summary>
    private bool Cancel(int jobId)
    {
        Job? job;
        lock (gate)
        {
            if (!jobs.TryGetValue(jobId, out job) || job.State is not (Queued or Running)) return false;
            jobs.Remove(jobId);
        }
        job.Stop.Cancel();
        return true;
    }

    private void Execute(Job job, SingleRefit.Request request)
    {
        // A job cancelled while queued leaves without waiting for the one running.
        if (job.Stop.IsCancellationRequested) return;
        oneAtATime.Wait();
        try
        {
            if (disposed)
            {
                Finish(job, Failed, "Proteus unloaded before the refit started.", null);
                return;
            }
            lock (gate)
            {
                if (job.Stop.IsCancellationRequested) return;
                job.State = Running;
            }
            long started = Stopwatch.GetTimestamp();
            SingleRefit.Outcome outcome;
            try
            {
                outcome = run(request, job.Stop.Token);
            }
            catch (OperationCanceledException) when (job.Stop.IsCancellationRequested)
            {
                log.Information("[Proteus] refit IPC: job {0} cancelled after {1:F1} s", job.Id,
                                Stopwatch.GetElapsedTime(started).TotalSeconds);
                return;
            }
            catch (Exception ex)
            {
                log.Error(ex, "[Proteus] refit IPC: job {0} threw", job.Id);
                outcome = new SingleRefit.Outcome(null, "The refit failed: " + ex.Message);
            }
            string state = job.Stop.IsCancellationRequested ? "cancelled" : outcome.Model != null ? Done : Failed;
            Finish(job, state, outcome.Message, outcome.Model);
            log.Information("[Proteus] refit IPC: job {0} {1} in {2:F1} s", job.Id, state,
                            Stopwatch.GetElapsedTime(started).TotalSeconds);
        }
        finally
        {
            oneAtATime.Release();
        }
    }

    private void Finish(Job job, string state, string message, byte[]? model)
    {
        lock (gate)
        {
            // A cancelled job is no longer listed; remembering it would push a collectable one out early.
            if (job.Stop.IsCancellationRequested) return;
            job.State   = state;
            job.Message = message;
            job.Model   = model;
            finishedOrder.Enqueue(job.Id);
            // Collected ids are still queued here; dropping one again is a no-op.
            while (finishedOrder.Count > MaxFinished)
                jobs.Remove(finishedOrder.Dequeue());
        }
    }

    public void Dispose()
    {
        disposed = true;
        apiVersion.UnregisterFunc();
        listSizes.UnregisterFunc();
        start.UnregisterFunc();
        result.UnregisterFunc();
        cancel.UnregisterFunc();
    }
}
