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
/// and the caller polls Result. A finished job is handed over once, then forgotten.
/// </summary>
public sealed class RefitIpcProvider : IDisposable
{
    private const string Prefix = "Proteus.Refit.";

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
        public string State = Queued;
        public string Message = string.Empty;
        public byte[]? Model;
    }

    private readonly Func<SingleRefit.Request, SingleRefit.Outcome> run;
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

    public RefitIpcProvider(IDalamudPluginInterface pluginInterface, UVRemapService uvRemap, Configuration config, IPluginLog log)
        : this(pluginInterface, request => SingleRefit.Run(request, uvRemap), work => Task.Run(work),
               () => config.PluginEnabled, log)
    {
    }

    /// <summary>The provider over a plain refit and scheduler, so a test can run jobs on its own thread, in its own order.</summary>
    internal RefitIpcProvider(IDalamudPluginInterface pluginInterface, Func<SingleRefit.Request, SingleRefit.Outcome> run,
                              Action<Action> schedule, Func<bool> enabled, IPluginLog log)
    {
        this.run      = run;
        this.schedule = schedule;
        this.enabled  = enabled;
        this.log      = log;

        apiVersion = pluginInterface.GetIpcProvider<(int, int)>(Prefix + "ApiVersion");
        apiVersion.RegisterFunc(ApiVersion);

        listSizes = pluginInterface.GetIpcProvider<string, string, string, List<(string Rel, string Group, string Section, string Name)>>(Prefix + "ListSizes");
        listSizes.RegisterFunc(ListSizes);

        start = pluginInterface.GetIpcProvider<string, (int Job, string Message)>(Prefix + "Start");
        start.RegisterFunc(Start);

        result = pluginInterface.GetIpcProvider<int, (string State, string Message, byte[]? Model)>(Prefix + "Result");
        result.RegisterFunc(Result);
    }

    /// <summary>1.1 added a top's legs (<see cref="SingleRefit.Request.TargetLegs"/>, <see cref="SingleRefit.Request.OutfitLegs"/>).</summary>
    private static (int, int) ApiVersion() => (1, 1);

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

    private void Execute(Job job, SingleRefit.Request request)
    {
        oneAtATime.Wait();
        try
        {
            if (disposed)
            {
                Finish(job, Failed, "Proteus unloaded before the refit started.", null);
                return;
            }
            lock (gate) job.State = Running;
            long started = Stopwatch.GetTimestamp();
            SingleRefit.Outcome outcome;
            try
            {
                outcome = run(request);
            }
            catch (Exception ex)
            {
                log.Error(ex, "[Proteus] refit IPC: job {0} threw", job.Id);
                outcome = new SingleRefit.Outcome(null, "The refit failed: " + ex.Message);
            }
            Finish(job, outcome.Model != null ? Done : Failed, outcome.Message, outcome.Model);
            log.Information("[Proteus] refit IPC: job {0} {1} in {2:F1} s", job.Id, job.State,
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
    }
}
