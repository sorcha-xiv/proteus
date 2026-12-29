using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Services;
using NSubstitute;
using Proteus.Interop;
using Proteus.Services;
using Xunit;

namespace Proteus.Tests;

/// <summary>
/// The body refit IPC (docs/refit-ipc.md): its labels, what Start refuses, a job's life from queued to collected, and
/// a cancelled job's end.
/// The refit itself is a stub here; jobs run when the test says, on the test's thread.
/// </summary>
public sealed class RefitIpcProviderTests : IDisposable
{
    private static readonly string[] Labels =
        ["Proteus.Refit.ApiVersion", "Proteus.Refit.ListSizes", "Proteus.Refit.Start", "Proteus.Refit.Result", "Proteus.Refit.Cancel"];

    private readonly string root = Path.Combine(Path.GetTempPath(), "proteus-refit-ipc-" + Guid.NewGuid().ToString("N"));
    private readonly string garment, source, target;

    public RefitIpcProviderTests()
    {
        source = Directory.CreateDirectory(Path.Combine(root, "Source Body")).FullName;
        target = Directory.CreateDirectory(Path.Combine(root, "Target Body")).FullName;
        garment = Path.Combine(root, "dress.mdl");
        File.WriteAllBytes(garment, [1, 2, 3]);
    }

    public void Dispose() => Directory.Delete(root, recursive: true);

    private sealed class Gates
    {
        public readonly IDalamudPluginInterface Pi = Substitute.For<IDalamudPluginInterface>();
        public readonly ICallGateProvider<(int, int)> Version = Substitute.For<ICallGateProvider<(int, int)>>();
        public readonly ICallGateProvider<string, string, string, List<(string, string, string, string)>> Sizes =
            Substitute.For<ICallGateProvider<string, string, string, List<(string, string, string, string)>>>();
        public readonly ICallGateProvider<string, (int, string)> Start = Substitute.For<ICallGateProvider<string, (int, string)>>();
        public readonly ICallGateProvider<int, (string, string, byte[]?)> Result =
            Substitute.For<ICallGateProvider<int, (string, string, byte[]?)>>();
        public readonly ICallGateProvider<int, bool> Cancel = Substitute.For<ICallGateProvider<int, bool>>();

        public Func<(int, int)>? VersionFunc;
        public Func<string, string, string, List<(string, string, string, string)>>? SizesFunc;
        public Func<string, (int, string)>? StartFunc;
        public Func<int, (string, string, byte[]?)>? ResultFunc;
        public Func<int, bool>? CancelFunc;

        public Gates(string prefix = "Proteus.Refit.")
        {
            Pi.GetIpcProvider<(int, int)>(prefix + "ApiVersion").Returns(Version);
            Pi.GetIpcProvider<string, string, string, List<(string, string, string, string)>>(prefix + "ListSizes").Returns(Sizes);
            Pi.GetIpcProvider<string, (int, string)>(prefix + "Start").Returns(Start);
            Pi.GetIpcProvider<int, (string, string, byte[]?)>(prefix + "Result").Returns(Result);
            Pi.GetIpcProvider<int, bool>(prefix + "Cancel").Returns(Cancel);
            Version.RegisterFunc(Arg.Do<Func<(int, int)>>(f => VersionFunc = f));
            Sizes.RegisterFunc(Arg.Do<Func<string, string, string, List<(string, string, string, string)>>>(f => SizesFunc = f));
            Start.RegisterFunc(Arg.Do<Func<string, (int, string)>>(f => StartFunc = f));
            Result.RegisterFunc(Arg.Do<Func<int, (string, string, byte[]?)>>(f => ResultFunc = f));
            Cancel.RegisterFunc(Arg.Do<Func<int, bool>>(f => CancelFunc = f));
        }
    }

    /// <summary>A provider whose jobs wait in <paramref name="pending"/> until the test runs them.</summary>
    private static RefitIpcProvider Provider(Gates g, Func<SingleRefit.Request, CancellationToken, SingleRefit.Outcome> run,
                                             List<Action> pending, bool enabled = true)
        => new(g.Pi, run, pending.Add, () => enabled, Substitute.For<IPluginLog>());

    private string RequestJson(string? garmentPath = null, string slot = "_top")
        => JsonSerializer.Serialize(new
        {
            garment = garmentPath ?? garment, slot, race = "0201",
            sourceBody = source, sourceSize = (string?)null, targetBody = target, targetSize = "chest/small.mdl",
        });

    private static SingleRefit.Outcome Refitted(SingleRefit.Request _, CancellationToken __) => new([9, 9], "Refitted.");

    [Fact]
    public void Registers_its_five_labels_in_order_and_its_version()
    {
        var g = new Gates();
        _ = Provider(g, Refitted, []);

        Assert.Equal(Labels, g.Pi.ReceivedCalls().Select(c => (string)c.GetArguments()[0]!).ToArray());
        Assert.Equal((1, 47), g.VersionFunc!());
    }

    [Fact]
    public void Sorcha_Refit_serves_the_same_labels_under_its_own_prefix()
    {
        var g = new Gates("SorchaRefit.");
        _ = new RefitIpcProvider(g.Pi, Refitted, _ => { }, () => true, Substitute.For<IPluginLog>(), "SorchaRefit.");

        Assert.Equal(Labels.Select(l => l.Replace("Proteus.Refit.", "SorchaRefit.")),
                     g.Pi.ReceivedCalls().Select(c => (string)c.GetArguments()[0]!));
        Assert.Equal((1, 47), g.VersionFunc!());
    }

    [Fact]
    public void A_job_cancelled_while_queued_never_runs_and_reads_unknown()
    {
        var g = new Gates();
        var pending = new List<Action>();
        bool ran = false;
        _ = Provider(g, (r, t) => { ran = true; return Refitted(r, t); }, pending);

        var (job, _) = g.StartFunc!(RequestJson());
        Assert.True(g.CancelFunc!(job));
        pending.Single()();

        Assert.False(ran);
        Assert.Equal("unknown", g.ResultFunc!(job).Item1);
        Assert.False(g.CancelFunc!(job));
    }

    [Fact]
    public void A_running_job_cancelled_stops_at_its_token_and_the_next_job_runs()
    {
        var g = new Gates();
        var pending = new List<Action>();
        int first = 0;
        _ = Provider(g, (r, token) =>
        {
            // The caller cancels the first job while it runs; the refit sees it at its next stage.
            if (first != 0 && g.ResultFunc!(first).Item1 == "running") Assert.True(g.CancelFunc!(first));
            token.ThrowIfCancellationRequested();
            return Refitted(r, token);
        }, pending);

        (first, _) = g.StartFunc!(RequestJson());
        pending[0]();
        Assert.Equal("unknown", g.ResultFunc!(first).Item1);

        var (second, _) = g.StartFunc!(RequestJson());
        pending[1]();
        Assert.Equal("done", g.ResultFunc!(second).Item1);
    }

    [Fact]
    public void A_refit_that_ends_after_its_cancel_is_dropped_and_keeps_no_finished_slot()
    {
        var g = new Gates();
        var pending = new List<Action>();
        int dropped = 0;
        // Cancelled during the plan, where the token is not read: the refit returns a model anyway.
        _ = Provider(g, (r, t) =>
        {
            if (dropped != 0 && g.ResultFunc!(dropped).Item1 == "running") Assert.True(g.CancelFunc!(dropped));
            return Refitted(r, t);
        }, pending);

        (dropped, _) = g.StartFunc!(RequestJson());
        var kept = new List<int>();
        for (int i = 0; i < RefitIpcProvider.MaxFinished; i++)
        {
            // The dropped job finishes among the kept ones; had it taken a finished slot, the oldest kept would go.
            if (i == RefitIpcProvider.MaxFinished - 1) pending[0]();
            kept.Add(g.StartFunc!(RequestJson()).Item1);
            pending[^1]();
        }

        Assert.Equal("unknown", g.ResultFunc!(dropped).Item1);
        Assert.All(kept, id => Assert.Equal("done", g.ResultFunc!(id).Item1));
    }

    [Fact]
    public void Cancel_refuses_a_finished_or_unknown_job()
    {
        var g = new Gates();
        var pending = new List<Action>();
        _ = Provider(g, Refitted, pending);

        var (job, _) = g.StartFunc!(RequestJson());
        pending.Single()();
        Assert.False(g.CancelFunc!(job));
        Assert.Equal("done", g.ResultFunc!(job).Item1);
        Assert.False(g.CancelFunc!(12345));
    }

    [Fact]
    public void Run_throws_once_cancelled()
    {
        var request = new SingleRefit.Request(garment, "_top", "0201", source, null, null, target, "chest/small.mdl", null);
        Assert.Throws<OperationCanceledException>(() => SingleRefit.Run(request, null, cancel: new CancellationToken(true)));
    }

    [Fact]
    public void A_request_carries_a_tops_legs_and_a_1_0_request_has_none()
    {
        var g = new Gates();
        var pending = new List<Action>();
        var seen = new List<SingleRefit.Request>();
        _ = Provider(g, (r, t) => { seen.Add(r); return Refitted(r, t); }, pending);

        Assert.True(g.StartFunc!(RequestJson()).Item1 > 0);
        var withLegs = JsonSerializer.Serialize(new
        {
            garment, slot = "_top", race = "0201", sourceBody = source, targetBody = target, targetSize = "chest/small.mdl",
            targetLegs = "legs/a.mdl", outfitLegs = garment,
        });
        Assert.True(g.StartFunc!(withLegs).Item1 > 0);
        pending.ForEach(work => work());

        Assert.Null(seen[0].TargetLegs);
        Assert.Null(seen[0].OutfitLegs);
        Assert.Equal(("legs/a.mdl", garment), (seen[1].TargetLegs, seen[1].OutfitLegs));
    }

    [Fact]
    public void Start_refuses_bad_json_a_switched_off_plugin_and_a_missing_garment()
    {
        var g = new Gates();
        var pending = new List<Action>();
        _ = Provider(g, Refitted, pending);
        Assert.Equal(0, g.StartFunc!("{ not json").Item1);
        Assert.Equal(0, g.StartFunc!(RequestJson(garmentPath: Path.Combine(root, "missing.mdl"))).Item1);
        Assert.Equal(0, g.StartFunc!(RequestJson(slot: "_met")).Item1);
        Assert.Empty(pending);

        var off = new Gates();
        _ = Provider(off, Refitted, pending, enabled: false);
        Assert.Equal((0, "Proteus is switched off."), off.StartFunc!(RequestJson()));
        Assert.Empty(pending);
    }

    [Fact]
    public void A_job_is_queued_then_done_then_handed_over_once()
    {
        var g = new Gates();
        var pending = new List<Action>();
        SingleRefit.Request? seen = null;
        _ = Provider(g, (r, t) => { seen = r; return Refitted(r, t); }, pending);

        var (job, _) = g.StartFunc!(RequestJson());
        Assert.True(job > 0);
        Assert.Equal("queued", g.ResultFunc!(job).Item1);

        pending.Single()();
        Assert.Equal(garment, seen!.Garment);
        Assert.Null(seen.SourceSize);
        Assert.Equal("chest/small.mdl", seen.TargetSize);

        var (state, message, model) = g.ResultFunc!(job);
        Assert.Equal(("done", "Refitted."), (state, message));
        Assert.Equal(new byte[] { 9, 9 }, model);
        Assert.Equal("unknown", g.ResultFunc!(job).Item1);
    }

    [Fact]
    public void A_refused_or_throwing_refit_is_failed_with_its_reason()
    {
        var g = new Gates();
        var pending = new List<Action>();
        int calls = 0;
        _ = Provider(g, (_, _) => ++calls == 1 ? new SingleRefit.Outcome(null, "No such size.") : throw new InvalidOperationException("boom"),
                     pending);

        var (first, _) = g.StartFunc!(RequestJson());
        var (second, _) = g.StartFunc!(RequestJson());
        pending.ForEach(work => work());

        Assert.Equal(("failed", "No such size.", (byte[]?)null), g.ResultFunc!(first));
        var thrown = g.ResultFunc!(second);
        Assert.Equal("failed", thrown.Item1);
        Assert.Contains("boom", thrown.Item2);
    }

    [Fact]
    public void Start_refuses_past_the_unfinished_limit_until_one_finishes()
    {
        var g = new Gates();
        var pending = new List<Action>();
        _ = Provider(g, Refitted, pending);

        for (int i = 0; i < RefitIpcProvider.MaxUnfinished; i++)
            Assert.True(g.StartFunc!(RequestJson()).Item1 > 0);
        Assert.Equal(0, g.StartFunc!(RequestJson()).Item1);

        pending[0]();
        Assert.True(g.StartFunc!(RequestJson()).Item1 > 0);
    }

    [Fact]
    public void Finished_jobs_past_the_limit_drop_the_oldest()
    {
        var g = new Gates();
        var pending = new List<Action>();
        _ = Provider(g, Refitted, pending);

        var ids = new List<int>();
        for (int i = 0; i <= RefitIpcProvider.MaxFinished; i++)
        {
            ids.Add(g.StartFunc!(RequestJson()).Item1);
            pending[^1]();
        }

        Assert.Equal("unknown", g.ResultFunc!(ids[0]).Item1);
        Assert.Equal("done", g.ResultFunc!(ids[^1]).Item1);
    }

    [Fact]
    public void A_job_still_queued_at_unload_fails_without_refitting()
    {
        var g = new Gates();
        var pending = new List<Action>();
        bool ran = false;
        var provider = Provider(g, (r, t) => { ran = true; return Refitted(r, t); }, pending);

        var (job, _) = g.StartFunc!(RequestJson());
        provider.Dispose();
        pending.Single()();

        Assert.False(ran);
        Assert.Equal("failed", g.ResultFunc!(job).Item1);
        g.Start.Received(1).UnregisterFunc();
    }

    [Fact]
    public void ListSizes_is_empty_for_a_folder_that_is_not_a_mod()
    {
        var g = new Gates();
        _ = Provider(g, Refitted, []);

        Assert.Empty(g.SizesFunc!(Path.Combine(root, "nowhere"), "_top", "0201"));
        Assert.Empty(g.SizesFunc!("relative\\folder", "_top", "0201"));
    }

    [Theory]
    [InlineData("_top", "201")]
    [InlineData("_top", "02O1")]
    [InlineData("top", "0201")]
    public void Refusal_checks_slot_and_race(string slot, string race)
    {
        var request = new SingleRefit.Request(garment, slot, race, source, null, null, target, "chest/small.mdl", null);
        Assert.NotNull(SingleRefit.Refusal(request));
        Assert.Null(SingleRefit.Refusal(request with { Slot = "_top", Race = "0201" }));
    }

    [Fact]
    public void Refusal_takes_legs_for_a_top_only_and_outfit_legs_only_with_them()
    {
        var top = new SingleRefit.Request(garment, "_top", "0201", source, null, null, target, "chest/small.mdl", null);
        Assert.Null(SingleRefit.Refusal(top with { TargetLegs = "legs/a.mdl" }));
        Assert.Null(SingleRefit.Refusal(top with { TargetLegs = "legs/a.mdl", OutfitLegs = garment }));
        Assert.NotNull(SingleRefit.Refusal(top with { Slot = "_dwn", TargetLegs = "legs/a.mdl" }));
        Assert.NotNull(SingleRefit.Refusal(top with { TargetLegs = "" }));
        Assert.NotNull(SingleRefit.Refusal(top with { OutfitLegs = garment }));
        Assert.NotNull(SingleRefit.Refusal(top with { TargetLegs = "legs/a.mdl", OutfitLegs = Path.Combine(root, "missing.mdl") }));
    }

    /// <summary>1.47's legs made on another body mod than the top over them: they need the legs, and tell nothing of the
    /// body the top was made on.</summary>
    [Fact]
    public void Refusal_takes_a_body_for_the_outfits_legs_only_with_them()
    {
        var top = new SingleRefit.Request(garment, "_top", "0201", source, null, null, target, "chest/small.mdl", null, TargetLegs: "legs/a.mdl");
        var over = top with { OutfitLegs = garment, OutfitLegsBody = target };
        Assert.Null(SingleRefit.Refusal(over));
        Assert.Null(over.LegsOfBody);
        Assert.Equal(garment, (over with { OutfitLegsBody = source }).LegsOfBody);
        Assert.Equal(garment, (over with { OutfitLegsBody = null }).LegsOfBody);
        Assert.NotNull(SingleRefit.Refusal(top with { OutfitLegsBody = target }));
        Assert.NotNull(SingleRefit.Refusal(over with { OutfitLegsBody = Path.Combine(root, "missing") }));
    }

    /// <summary>1.27's boot or glove with no skin of its own: a shoe brings the outfit's legs without target legs, its own
    /// target size being one, and a glove the outfit's top.</summary>
    [Fact]
    public void Refusal_takes_a_shoe_with_the_outfits_legs_and_a_glove_with_its_top()
    {
        var shoe = new SingleRefit.Request(garment, "_sho", "0201", source, null, null, target, "legs/a.mdl", null);
        Assert.Null(SingleRefit.Refusal(shoe with { OutfitLegs = garment }));
        Assert.NotNull(SingleRefit.Refusal(shoe with { OutfitLegs = Path.Combine(root, "missing.mdl") }));
        Assert.NotNull(SingleRefit.Refusal(shoe with { OutfitTop = garment }));
        Assert.NotNull(SingleRefit.Refusal(shoe with { TargetLegs = "legs/a.mdl", OutfitLegs = garment }));
        Assert.Null(SingleRefit.Refusal(shoe with { Slot = "_glv", OutfitTop = garment }));
        Assert.NotNull(SingleRefit.Refusal(shoe with { Slot = "_glv", OutfitLegs = garment }));
    }

    /// <summary>1.43's waistband: legs name the chest it moves onto, and may bring the outfit's top to tell the one it was
    /// made on.</summary>
    [Fact]
    public void Refusal_takes_a_target_top_for_legs_only()
    {
        var legs = new SingleRefit.Request(garment, "_dwn", "0201", source, null, null, target, "legs/a.mdl", null);
        Assert.Null(SingleRefit.Refusal(legs with { TargetTop = "chest/small.mdl" }));
        Assert.Null(SingleRefit.Refusal(legs with { TargetTop = "chest/small.mdl", OutfitTop = garment }));
        Assert.NotNull(SingleRefit.Refusal(legs with { TargetTop = "" }));
        Assert.NotNull(SingleRefit.Refusal(legs with { OutfitTop = garment }));
        Assert.NotNull(SingleRefit.Refusal(legs with { Slot = "_top", TargetTop = "chest/small.mdl" }));
        Assert.NotNull(SingleRefit.Refusal(legs with { Slot = "_sho", TargetTop = "chest/small.mdl" }));
    }

    /// <summary>1.16's accessory lying on the skin reads its sizes off the outfit's own top or legs, and 1.40's piercings,
    /// which come with none, off the skin they lie in: neither names a source size. An outfit top is for no other clothes
    /// but a glove or legs.</summary>
    [Fact]
    public void Refusal_takes_an_accessory_with_the_outfit_it_is_read_by()
    {
        var ring = new SingleRefit.Request(garment, "_rir", "0201", source, null, null, target, "chest/small.mdl", null);
        Assert.Null(SingleRefit.Refusal(ring));
        Assert.Null(SingleRefit.Refusal(ring with { TargetLegs = "legs/a.mdl" }));
        Assert.NotNull(SingleRefit.Refusal(ring with { SourceSize = "chest/small.mdl" }));
        Assert.Null(SingleRefit.Refusal(ring with { OutfitTop = garment }));
        Assert.Null(SingleRefit.Refusal(ring with { TargetLegs = "legs/a.mdl", OutfitLegs = garment }));
        Assert.Null(SingleRefit.Refusal(ring with { OutfitTop = garment, TargetLegs = "legs/a.mdl", OutfitLegs = garment }));
        Assert.NotNull(SingleRefit.Refusal(ring with { OutfitLegs = garment }));
        Assert.NotNull(SingleRefit.Refusal(ring with { OutfitTop = garment, SourceSize = "chest/small.mdl" }));
        Assert.NotNull(SingleRefit.Refusal(ring with { OutfitTop = Path.Combine(root, "missing.mdl") }));
        Assert.NotNull(SingleRefit.Refusal(ring with { Slot = "_top", OutfitTop = garment }));
        Assert.NotNull(SingleRefit.Refusal(ring with { Slot = "_xyz", OutfitTop = garment }));
    }

    /// <summary>A size hint is whatever words the mod uses, and only an empty one is refused.</summary>
    [Fact]
    public void A_size_hint_is_any_words_but_none()
    {
        var top = new SingleRefit.Request(garment, "_top", "0201", source, null, null, target, "chest/small.mdl", null);
        foreach (string hint in new[] { "M", "YAB Medium_Buff", "Dress\nChest size" })
            Assert.Null(SingleRefit.Refusal(top with { SourceHint = hint, OutfitLegsHint = hint }));
        Assert.NotNull(SingleRefit.Refusal(top with { SourceHint = "" }));
        Assert.NotNull(SingleRefit.Refusal(top with { OutfitLegsHint = " " }));
    }
}
