using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using Proteus.Services;
using Xunit;
using Xunit.Abstractions;

namespace Proteus.Tests;

// Scratch: PROTEUS_FIT_DWN (a bottom under PROTEUS_MODS, made on Rue+ or on the body mod PROTEUS_CRUMPLE_SOURCE names,
// with PROTEUS_CRUMPLE_UVMAPS for another texture layout) refitted onto RueXB+ PROTEUS_FIT_LEGS (default Gen B) as the
// bottoms gate asks for it, its log printed, the model written to PROTEUS_RENDERS/fit-dwn.mdl and drawn under its
// author's as fit-dwn.png; then, posed as the gate's PROTEUS_FIT_POSE (default sit), the cloth near the crotch the skin
// rises over, with both sides' leg shares.
[Trait("Suite", "Diagnostic")]
[Trait("Speed", "Slow")]
public class CrotchFitScratchLocalTests(ITestOutputHelper output)
{
    [Fact]
    public void One_bottom()
    {
        if (Environment.GetEnvironmentVariable("PROTEUS_FIT_DWN") is not { Length: > 0 } dwn) return;
        string mods = Environment.GetEnvironmentVariable("PROTEUS_MODS")!;
        string target = Path.Combine(mods, "RUEXB+"), source = CrumpleStagesLocalTests.Source();
        string legs = Environment.GetEnvironmentVariable("PROTEUS_FIT_LEGS") ?? "Gen B";
        var onto = SingleRefit.Sizes(target, "_dwn", "0201").First(o => o.FullLabel.EndsWith(legs));
        string rel = Path.GetRelativePath(mods, dwn).Replace('\\', '/');
        rel = rel[(rel.IndexOf('/') + 1)..];
        var request = new SingleRefit.Request(dwn, "_dwn", "0201", source, null, null, target, onto.Rel, null,
                                              SourceHint: SingleRefitSweepLocalTests.Hint(rel));
        var tuning = new BodyRetarget.Tuning();
        foreach (var name in (Environment.GetEnvironmentVariable("PROTEUS_FIT_TUNING") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries))
            typeof(BodyRetarget.Tuning).GetProperty(name.Trim())!.SetValue(tuning, true);
        var outcome = BodyRetarget.WithTuning(tuning, () => SingleRefit.Run(request, CrumpleStagesLocalTests.Maps(), output.WriteLine));
        output.WriteLine(outcome.Message);
        Assert.NotNull(outcome.Model);
        string folder = Environment.GetEnvironmentVariable("PROTEUS_RENDERS") ?? Path.GetTempPath();
        File.WriteAllBytes(Path.Combine(folder, "fit-dwn.mdl"), outcome.Model!);

        string poseName = Environment.GetEnvironmentVariable("PROTEUS_FIT_POSE") ?? "sit";
        var pose = CrotchRender.Poses.First(p => p.Name == poseName);
        byte[] authorBytes = File.ReadAllBytes(dwn);
        bool draw = ClothRender.Folder is not null;
        var switched = BodyRetarget.SwitchedSkin(RefitCorpus.Read(authorBytes), "_dwn");
        var authorLook = RueBottomsCorpusLocalTests.Showing(authorBytes, switched, draw);
        var look = RueBottomsCorpusLocalTests.Showing(outcome.Model!, switched, draw);
        output.WriteLine($"shown {string.Join(", ", CrotchRender.Poses.Select((p, i) => $"{p.Name} {look.Shown[i]} ({look.Over[i]} over), author {authorLook.Shown[i]}"))}");
        CrotchRender.Write([authorLook.Strip, look.Strip], "fit-dwn");
        foreach (var p in CrotchRender.Poses)
        {
            output.WriteLine($"STRETCH {p.Name}: fit {Stretch(outcome.Model!, p)}, author {Stretch(authorBytes, p)}");
            output.WriteLine($"FOLDS {p.Name}: fit {Folds(outcome.Model!, p)}; author {Folds(authorBytes, p)}");
        }
        foreach (var (name, bytes) in new[] { ("author", authorBytes), ("fit", outcome.Model!) })
            foreach (var p in RefitCorpus.Read(bytes).Parts)
                output.WriteLine($"PART {name} {p.Label} island {p.Island} {p.Material}: {p.Triangles.Length / 3} faces, cloth {FacePoke.IsCloth(p)}, skin {SecondSkinWriter.IsBodySkinMaterial(p.Material)}");
        Pieces(authorBytes, outcome.Model!, front: true);
        Pieces(authorBytes, outcome.Model!, front: false);
        foreach (var p in CrotchRender.Poses.Where(p => p.Name is "stand" or "sit"))
        {
            foreach (var (yaw, side) in new[] { (0f, "front"), (180f, "back") })
            {
                Hidden(authorBytes, p, yaw, $"author {side}");
                Hidden(outcome.Model!, p, yaw, $"fit {side}");
            }
        }
        Worst(authorBytes, outcome.Model!, pose);
        Seams(authorBytes, outcome.Model!, pose);
        Pinholes(outcome.Model!, pose, "fit");
        Pinholes(authorBytes, pose, "author");
        Shown(outcome.Model!, pose, "fit");
        Shown(authorBytes, pose, "author");
        Report(outcome.Model!, pose, authorBytes);
        if (Environment.GetEnvironmentVariable("PROTEUS_TRACE_AT") is { Length: > 0 } ta)
            Surfaces(Path.Combine(target, onto.Rel), outcome.Model!, ta.Split(',').Select(s => float.Parse(s, System.Globalization.CultureInfo.InvariantCulture)).ToArray());
    }

    /// <summary>By centimetre of height in the front or back view of a pose, within 5 cm of the middle: how many pixels show cloth,
    /// how many have cloth hidden behind skin, and how deep and on what skin.</summary>
    private void Hidden(byte[] bytes, ThighPose.Pose pose, float yaw, string name)
    {
        var model = RefitCorpus.Read(bytes);
        if (BodyRetarget.SwitchedSkin(model, "_dwn") is { } switched) model = BodyRetarget.Without(model, switched.Bare);
        var skin = ModelSkinReader.Read(bytes, null, null)!;
        if (BodyRetarget.FindCrotch([(model, skin)]) is not { } a) return;
        var view = ClothView.Draw(ThighPose.Turn(model, skin, a, pose), new ClothView.Camera(a.At, 0.17f, yaw, -20f), clothBeneath: true);
        foreach (var row in Enumerable.Range(0, view.Id.Length).GroupBy(i => (int)MathF.Round((ClothView.Size / 2 - i / ClothView.Size) * 34f / ClothView.Size)).OrderByDescending(g => g.Key).Where(g => g.Key is > -9 and < 13))
        {
            var middle = row.Where(i => MathF.Abs(i % ClothView.Size - ClothView.Size / 2) * 0.34f / ClothView.Size < 0.05f).ToArray();
            int shows = middle.Count(i => view.Id[i] >= 0 && view.Cloth[view.Ids[view.Id[i]].Part]);
            var hid = middle.Where(i => view.Id[i] >= 0 && view.Skin[view.Ids[view.Id[i]].Part] && view.ClothId![i] >= 0).Select(i => (view.Depth[i] - view.ClothDepth![i]) * 1000).Order().ToArray();
            int bare = middle.Count(i => view.Id[i] >= 0 && view.Skin[view.Ids[view.Id[i]].Part]) - hid.Length;
            if (shows + hid.Length > 0) output.WriteLine($"HIDDEN {name} {pose.Name} {row.Key,3} cm: shows {shows,4}, bare skin {bare,4}, behind skin {hid.Length,4}{(hid.Length == 0 ? "" : $" by {hid[hid.Length / 10]:0.0}..{hid[hid.Length / 2]:0.0}..{hid[hid.Length * 9 / 10]:0.0} mm")}");
        }
    }

    /// <summary>Each connected piece of cloth before or behind the crotch, as made and as fitted: how wide it is by
    /// height as made, and how far it stands off the crotch.</summary>
    private void Pieces(byte[] author, byte[] fit, bool front)
    {
        ModelParts[] both = [RefitCorpus.Read(author), RefitCorpus.Read(fit)];
        var parts = both.Select(m => m.Parts.Where(p => p.Island < 0 && FacePoke.IsCloth(p)).ToArray()).ToArray();
        if (!parts[0].Select(p => p.Triangles.Length).SequenceEqual(parts[1].Select(p => p.Triangles.Length))) { output.WriteLine("PIECES do not pair"); return; }
        var a = BodyRetarget.FindCrotch([(both[0], ModelSkinReader.Read(author, null, null)!)])!.Value;
        var b = BodyRetarget.FindCrotch([(both[1], ModelSkinReader.Read(fit, null, null)!)])!.Value;
        for (int p = 0; p < parts[0].Length; p++)
        {
            var pair = new Dictionary<int, int>();
            var (ta, tb) = (parts[0][p].Triangles, parts[1][p].Triangles);
            for (int i = 0; i < ta.Length; i++) pair[ta[i]] = tb[i];
            var parent = pair.Keys.ToDictionary(v => v);
            int Root(int v) { while (parent[v] != v) v = parent[v] = parent[parent[v]]; return v; }
            foreach (var g in pair.Keys.GroupBy(v => ClothView.At(both[0], v))) foreach (int v in g) parent[Root(v)] = Root(g.First());
            for (int t = 0; t + 2 < ta.Length; t += 3) { parent[Root(ta[t + 1])] = Root(ta[t]); parent[Root(ta[t + 2])] = Root(ta[t]); }
            foreach (var piece in pair.Keys.GroupBy(Root).Where(g => g.Count() > 20))
            {
                var near = piece.Where(v => ClothView.At(both[0], v) is var q && q.Z > a.At.Z == front && MathF.Abs(q.X - a.MidX) < 0.09f && q.Y - a.Y is > -0.1f and < 0.25f).ToArray();
                if (near.Length < 10) continue;
                output.WriteLine($"PIECE {parts[0][p].Material} {piece.Count()} pts, {near.Length} {(front ? "in front" : "behind")}");
                foreach (var row in near.GroupBy(v => (int)MathF.Round((ClothView.At(both[0], v).Y - a.Y) * 100f)).OrderByDescending(g => g.Key))
                {
                    string Of(ModelParts m, float midX, Vector3 at, Func<int, int> of)
                    {
                        var q = row.Select(v => ClothView.At(m, of(v))).ToArray();
                        return $"x {(q.Min(v => v.X) - midX) * 1000,4:0}..{(q.Max(v => v.X) - midX) * 1000,3:0}, y {(q.Average(v => v.Y) - at.Y) * 1000,4:0}, z {(q.Min(v => v.Z) - at.Z) * 1000,3:0}..{(q.Max(v => v.Z) - at.Z) * 1000,3:0}";
                    }
                    output.WriteLine($"  PIECE dy {row.Key * 10,4}: author {Of(both[0], a.MidX, a.At, v => v)} | fit {Of(both[1], b.MidX, b.At, v => pair[v])} ({row.Count()} pts)");
                }
            }
        }
    }

    /// <summary>The small patches of skin a pose's views show inside the garment, each with its own first face and those round it: their
    /// material, side, and place at rest and posed.</summary>
    private void Pinholes(byte[] bytes, ThighPose.Pose pose, string name)
    {
        var model = RefitCorpus.Read(bytes);
        if (BodyRetarget.SwitchedSkin(model, "_dwn") is { } switched) model = BodyRetarget.Without(model, switched.Bare);
        var skin = ModelSkinReader.Read(bytes, null, null)!;
        if (BodyRetarget.FindCrotch([(model, skin)]) is not { } a) return;
        var posed = ThighPose.Turn(model, skin, a, pose);
        int size = ClothView.Size;
        static bool Bare(ClothView.View view, int i) => view.Id[i] >= 0 && view.Skin[view.Ids[view.Id[i]].Part];
        foreach (var (yaw, pitch, label) in new[] { (0f, -20f, "front"), (0f, -75f, "under"), (180f, -20f, "back") })
        {
            var view = ClothView.Draw(posed, new ClothView.Camera(a.At, 0.17f, yaw, pitch), clothBeneath: true);
            var done = new bool[view.Id.Length];
            for (int start = 0; start < view.Id.Length; start++)
            {
                if (done[start] || !Bare(view, start)) continue;
                var (patch, queue, round) = (new List<int>(), new Queue<int>([start]), new HashSet<int>());
                bool open = false;
                done[start] = true;
                while (queue.TryDequeue(out int i))
                {
                    patch.Add(i);
                    foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                    {
                        int x = i % size + dx, y = i / size + dy;
                        if (x < 0 || y < 0 || x >= size || y >= size) { open = true; continue; }
                        int j = y * size + x;
                        if (!Bare(view, j)) { if (view.Id[j] >= 0) round.Add(view.Id[j]); else open = true; }
                        else if (!done[j]) { done[j] = true; queue.Enqueue(j); }
                    }
                }
                if (open || patch.Count > 400) continue;
                round = [view.Id[patch[0]], .. round];
                output.WriteLine($"PINHOLE {name} {pose.Name} {label} at {patch[0] % size},{patch[0] / size}: {patch.Count} px, {round.Count} faces round it");
                foreach (int id in round.Take(10))
                {
                    var (part, tri) = view.Ids[id];
                    var t = view.Parts[part].Triangles[(tri * 3)..(tri * 3 + 3)];
                    string At(ModelParts m, int v) { var c = (ClothView.At(m, v) - a.At) * 1000f; return $"<{c.X:0.0},{c.Y:0.0},{c.Z:0.0}>"; }
                    output.WriteLine($"  ROUND {view.Parts[part].Material} {string.Join(" ", t.Select(v => $"{v} {At(model, v)} to {At(posed, v)}"))}");
                }
            }
        }
    }

    /// <summary>Where the skin the gate counts in a pose lies: per view and centimetre at rest, its pixels, side, and how
    /// far off the nearest cloth point is, on the same leg and on the other.</summary>
    private void Shown(byte[] bytes, ThighPose.Pose pose, string name)
    {
        var model = RefitCorpus.Read(bytes);
        if (BodyRetarget.SwitchedSkin(model, "_dwn") is { } switched) model = BodyRetarget.Without(model, switched.Bare);
        var skin = ModelSkinReader.Read(bytes, null, null)!;
        if (BodyRetarget.FindCrotch([(model, skin)]) is not { } a) return;
        var posed = ThighPose.Turn(model, skin, a, pose);
        int Side(int v) => BodyRetarget.SideOf(BodyRetarget.Influences(skin, v), 0.5f, 0.25f);
        var cloth = model.Parts.Where(p => p.Island < 0 && FacePoke.IsCloth(p)).SelectMany(p => p.Triangles.Select(v => (V: v, p.Material))).Distinct()
            .Select(c => (At: ClothView.At(posed, c.V), Side: Side(c.V), c.Material)).ToArray();
        foreach (var (yaw, pitch, label) in new[] { (0f, -20f, "front"), (0f, -75f, "under"), (180f, -20f, "back") })
        {
            var view = ClothView.Draw(posed, new ClothView.Camera(a.At, 0.17f, yaw, pitch), clothBeneath: true);
            var seen = ClothView.Through(view).Concat(ClothRender.Over(view)).Distinct().Select(i =>
            {
                var (part, tri) = view.Ids[view.Id[i]];
                var t = view.Parts[part].Triangles;
                Vector3 Mid(ModelParts m) => (ClothView.At(m, t[tri * 3]) + ClothView.At(m, t[tri * 3 + 1]) + ClothView.At(m, t[tri * 3 + 2])) / 3f;
                return (Made: Mid(model), Now: Mid(posed), Side: Side(t[tri * 3]));
            }).Where(s => Vector3.Distance(s.Made, a.At) < 0.10f).ToList();
            output.WriteLine($"SHOWN {name} {pose.Name} {label}: {seen.Count} px");
            foreach (var g in seen.GroupBy(s => (X: MathF.Round((s.Made.X - a.MidX) * 100f) * 10, Y: MathF.Round((s.Made.Y - a.Y) * 100f) * 10, Z: MathF.Round((s.Made.Z - a.At.Z) * 100f) * 10, s.Side))
                                  .OrderByDescending(g => g.Count()).Take(10))
            {
                var p = g.First().Now;
                var near = cloth.MinBy(c => Vector3.DistanceSquared(c.At, p));
                float other = cloth.Where(c => c.Side == -g.Key.Side).Select(c => Vector3.Distance(c.At, p)).DefaultIfEmpty(float.NaN).Min();
                output.WriteLine($"  SHOWN x {g.Key.X:0} dy {g.Key.Y:0} dz {g.Key.Z:0} side {g.Key.Side}: {g.Count()} px, cloth {Vector3.Distance(near.At, p) * 1000:0.0} mm (side {near.Side}, {near.Material}), other leg's {other * 1000:0.0} mm");
            }
        }
    }

    /// <summary>Each model PROTEUS_FIT_LIST names (paths, split at '|') as it is: what it shows in each pose, how much its
    /// cloth stretches, and the leg share of its cloth within 3 cm of the crotch beside that of the skin nearest it.</summary>
    [Fact]
    public void As_made()
    {
        foreach (string path in (Environment.GetEnvironmentVariable("PROTEUS_FIT_LIST") ?? "").Split('|', StringSplitOptions.RemoveEmptyEntries))
        {
            byte[] bytes = File.ReadAllBytes(path);
            var m = RefitCorpus.Read(bytes);
            var skin = ModelSkinReader.Read(bytes, null, null)!;
            output.WriteLine($"MODEL {path}");
            if (BodyRetarget.FindCrotch([(m, skin)]) is not { } a) { output.WriteLine("  no crotch"); continue; }
            var look = RueBottomsCorpusLocalTests.Showing(bytes, BodyRetarget.SwitchedSkin(m, "_dwn"), false);
            foreach (var (pose, i) in CrotchRender.Poses.Select((p, i) => (p, i)))
                output.WriteLine($"  {pose.Name}: shown {look.Shown[i]} ({look.Over[i]} over), stretch {Stretch(bytes, pose)}, skin {Stretch(bytes, pose, ofSkin: true)}");
            Vector3 P(int v) => new(m.Positions[v * 3], m.Positions[v * 3 + 1], m.Positions[v * 3 + 2]);
            float Leg(int v) => BodyRetarget.Influences(skin, v) is { Count: > 0 } w ? w.Where(x => BodyRetarget.IsLegBone(x.Bone)).Sum(x => x.W) / w.Sum(x => x.W) : 0f;
            int[] Near(Func<ModelPart, bool> which) => [.. m.Parts.Where(p => p.Island < 0 && which(p)).SelectMany(p => p.Triangles).Distinct().Where(v => Vector3.Distance(P(v), a.At) < 0.04f)];
            var skinVs = Near(p => SecondSkinWriter.IsBodySkinMaterial(p.Material));
            foreach (var g in skinVs.Where(v => P(v).Y < a.Y + 0.01f).GroupBy(v => (int)MathF.Round((P(v).X - a.MidX) * 250f)).OrderBy(g => g.Key))
                output.WriteLine($"  skin x {g.Key * 4} mm: {g.Count()} pts, left {g.Average(v => BodyRetarget.Influences(skin, v).Where(x => BodyRetarget.IsLegBone(x.Bone) && BodyRetarget.BoneSide(x.Bone) > 0).Sum(x => x.W)):0.00} right {g.Average(v => BodyRetarget.Influences(skin, v).Where(x => BodyRetarget.IsLegBone(x.Bone) && BodyRetarget.BoneSide(x.Bone) < 0).Sum(x => x.W)):0.00}");
            var cloth = Near(FacePoke.IsCloth).Where(v => Vector3.Distance(P(v), a.At) < 0.03f).ToArray();
            if (skinVs.Length == 0 || cloth.Length == 0) { output.WriteLine($"  {cloth.Length} cloth, {skinVs.Length} skin points"); continue; }
            var shares = cloth.Select(v => (Cloth: Leg(v), Skin: Leg(skinVs.MinBy(u => Vector3.DistanceSquared(P(u), P(v)))))).ToList();
            output.WriteLine($"  {shares.Count} cloth pts: legs cloth {shares.Average(s => s.Cloth):0.00}, skin under it {shares.Average(s => s.Skin):0.00}, apart {shares.Average(s => MathF.Abs(s.Cloth - s.Skin)):0.00}");
        }
    }

    /// <summary>How long the cloth edges within 5 cm of the crotch get once posed, over their length at rest: the 95th
    /// percentile and the most, of those over 1 mm.</summary>
    private static string Stretch(byte[] bytes, ThighPose.Pose pose, bool ofSkin = false)
    {
        var m = RefitCorpus.Read(bytes);
        var skin = ModelSkinReader.Read(bytes, null, null)!;
        if (BodyRetarget.FindCrotch([(m, skin)]) is not { } a) return "no crotch";
        var posed = ThighPose.Turn(m, skin, a, pose);
        Vector3 P(float[] s, int v) => new(s[v * 3], s[v * 3 + 1], s[v * 3 + 2]);
        var ratio = new List<float>();
        foreach (var part in m.Parts.Where(p => p.Island < 0 && (ofSkin ? SecondSkinWriter.IsBodySkinMaterial(p.Material) : FacePoke.IsCloth(p))))
            for (int t = 0; t + 2 < part.Triangles.Length; t += 3)
                for (int e = 0; e < 3; e++)
                {
                    int i = part.Triangles[t + e], j = part.Triangles[t + (e + 1) % 3];
                    float rest = Vector3.Distance(P(m.Positions, i), P(m.Positions, j));
                    if (rest < 0.001f || Vector3.Distance(P(m.Positions, i), a.At) > 0.05f) continue;
                    ratio.Add(Vector3.Distance(P(posed.Positions, i), P(posed.Positions, j)) / rest);
                }
        if (ratio.Count == 0) return "no cloth";
        ratio.Sort();
        return $"p95 {ratio[(int)(ratio.Count * 0.95f)]:0.00} most {ratio[^1]:0.00}, squeezed p05 {ratio[(int)(ratio.Count * 0.05f)]:0.00} least {ratio[0]:0.00}";
    }

    /// <summary>The fit's cloth edges near the crotch a pose stretches most: where, how much, and what each end is rigged to
    /// as fitted and as made, beside the skin nearest it.</summary>
    private void Worst(byte[] author, byte[] fit, ThighPose.Pose pose)
    {
        var (made, m) = (RefitCorpus.Read(author), RefitCorpus.Read(fit));
        var (was, now) = (ModelSkinReader.Read(author, null, null)!, ModelSkinReader.Read(fit, null, null)!);
        if (BodyRetarget.FindCrotch([(m, now)]) is not { } a) return;
        var posed = ThighPose.Turn(m, now, a, pose);
        var skin = m.Parts.Where(p => p.Island < 0 && SecondSkinWriter.IsBodySkinMaterial(p.Material)).SelectMany(p => p.Triangles).Distinct()
                    .Where(v => Vector3.Distance(ClothView.At(m, v), a.At) < 0.1f).ToArray();
        var parts = made.Parts.Where(p => p.Island < 0 && FacePoke.IsCloth(p)).Zip(m.Parts.Where(p => p.Island < 0 && FacePoke.IsCloth(p)));
        string Legs(XivLiveMesh.SkinnedMesh s, int v)
        {
            var w = BodyRetarget.Influences(s, v);
            float Side(int side) => w.Where(x => BodyRetarget.IsLegBone(x.Bone) && BodyRetarget.BoneSide(x.Bone) == side).Sum(x => x.W);
            return $"L {Side(1):0.00} R {Side(-1):0.00}";
        }
        var edges = new Dictionary<(Vector3, Vector3), (float Ratio, string Line)>();
        foreach (var (x, y) in parts)
            for (int t = 0; t + 2 < y.Triangles.Length; t += 3)
                for (int e = 0; e < 3; e++)
                {
                    int i = y.Triangles[t + e], j = y.Triangles[t + (e + 1) % 3], oi = x.Triangles[t + e], oj = x.Triangles[t + (e + 1) % 3];
                    var (p, q) = (ClothView.At(m, i), ClothView.At(m, j));
                    float rest = Vector3.Distance(p, q);
                    if (rest < 0.001f || Vector3.Distance(p, a.At) > 0.06f || p.X > q.X) continue;
                    float ratio = Vector3.Distance(ClothView.At(posed, i), ClothView.At(posed, j)) / rest;
                    string End(int v, int o)
                    {
                        var c = (ClothView.At(m, v) - a.At) * 1000f;
                        int near = skin.MinBy(s => Vector3.DistanceSquared(ClothView.At(m, s), ClothView.At(m, v)));
                        return $"<{c.X:0},{c.Y:0},{c.Z:0}> now {Legs(now, v)}, made {Legs(was, o)}, skin {Legs(now, near)}";
                    }
                    edges[(p, q)] = (ratio, $"WORST x{ratio:0.0} over {rest * 1000f:0.0} mm: {End(i, oi)} | {End(j, oj)}");
                }
        foreach (var (_, line) in edges.Values.OrderByDescending(e => e.Ratio).Take(16)) output.WriteLine(line);
    }

    /// <summary>Where cloth its author sewed point to point comes apart in the fit, at rest and in a pose: the widest
    /// gaps with their place from the crotch and what each point is rigged to.</summary>
    private void Seams(byte[] author, byte[] fit, ThighPose.Pose pose)
    {
        var (made, m) = (RefitCorpus.Read(author), RefitCorpus.Read(fit));
        var (was, now) = (ModelSkinReader.Read(author, null, null)!, ModelSkinReader.Read(fit, null, null)!);
        if (BodyRetarget.FindCrotch([(m, now)]) is not { } a || BodyRetarget.FindCrotch([(made, was)]) is not { } b) return;
        var (posed, posedMade) = (ThighPose.Turn(m, now, a, pose), ThighPose.Turn(made, was, b, pose));
        var points = made.Parts.Where(p => p.Island < 0 && FacePoke.IsCloth(p)).Zip(m.Parts.Where(p => p.Island < 0 && FacePoke.IsCloth(p)))
                         .Where(p => p.First.Triangles.Length == p.Second.Triangles.Length)
                         .SelectMany(p => p.First.Triangles.Zip(p.Second.Triangles)).Distinct();
        var gaps = new List<(float Still, float Posed, float Made, int U, int V)>();
        foreach (var seam in points.GroupBy(p => Vector3.Round(ClothView.At(made, p.First) * 1e5f)))
        {
            var (u, own) = (seam.First().Second, seam.First().First);
            foreach (var (o, v) in seam.Skip(1))
                gaps.Add((Vector3.Distance(ClothView.At(m, u), ClothView.At(m, v)) * 1000f,
                          Vector3.Distance(ClothView.At(posed, u), ClothView.At(posed, v)) * 1000f,
                          Vector3.Distance(ClothView.At(posedMade, own), ClothView.At(posedMade, o)) * 1000f, u, v));
        }
        output.WriteLine($"SEAMS {pose.Name}: {gaps.Count} sewn pairs; over 0.1 mm at rest {gaps.Count(g => g.Still > 0.1f)}, posed {gaps.Count(g => g.Posed > 0.1f)}, author posed {gaps.Count(g => g.Made > 0.1f)}");
        string Bones(int v) => string.Join(" ", BodyRetarget.Influences(now, v).OrderByDescending(i => i.W).Select(i => $"{i.Bone} {i.W:0.00}"));
        foreach (var g in gaps.OrderByDescending(g => MathF.Max(g.Still, g.Posed)).Take(12))
        {
            var c = (ClothView.At(m, g.U) - a.At) * 1000f;
            output.WriteLine($"  SEAM <{c.X:0},{c.Y:0},{c.Z:0}> rest {g.Still:0.00} posed {g.Posed:0.00} author posed {g.Made:0.00}: {Bones(g.U)} | {Bones(g.V)}");
        }
    }

    /// <summary>The cloth edges within 6 cm of the crotch a pose folds by over 45 degrees more than they are at rest, and
    /// the sum of what every edge there turns: a pinched strip packs many. Faces under 1 mm² are left out.</summary>
    private static string Folds(byte[] bytes, ThighPose.Pose pose)
    {
        var m = RefitCorpus.Read(bytes);
        var skin = ModelSkinReader.Read(bytes, null, null)!;
        if (BodyRetarget.FindCrotch([(m, skin)]) is not { } a) return "no crotch";
        var posed = ThighPose.Turn(m, skin, a, pose);
        var faces = new Dictionary<(Vector3, Vector3), List<(Vector3 Made, Vector3 Now)>>();
        foreach (var part in m.Parts.Where(p => p.Island < 0 && FacePoke.IsCloth(p)))
            for (int t = 0; t + 2 < part.Triangles.Length; t += 3)
            {
                int[] v = part.Triangles[t..(t + 3)];
                Vector3 Cross(ModelParts of) => Vector3.Cross(ClothView.At(of, v[1]) - ClothView.At(of, v[0]), ClothView.At(of, v[2]) - ClothView.At(of, v[0]));
                var rest = Cross(m);
                if (rest.Length() < 2e-6f || Vector3.Distance(ClothView.At(m, v[0]), a.At) > 0.06f) continue;
                for (int e = 0; e < 3; e++)
                {
                    var (p, q) = (ClothView.At(m, v[e]), ClothView.At(m, v[(e + 1) % 3]));
                    var key = p.GetHashCode() < q.GetHashCode() ? (p, q) : (q, p);
                    if (!faces.TryGetValue(key, out var list)) faces[key] = list = [];
                    list.Add((Vector3.Normalize(rest), Vector3.Normalize(Cross(posed))));
                }
            }
        static float Angle(Vector3 u, Vector3 w) => MathF.Acos(Math.Clamp(Vector3.Dot(u, w), -1f, 1f)) * 180f / MathF.PI;
        var turns = faces.Values.Where(f => f.Count == 2).Select(f => Angle(f[0].Now, f[1].Now) - Angle(f[0].Made, f[1].Made)).ToList();
        return $"{turns.Count(t => t > 45f)} folds over 45 deg, {turns.Count(t => t > 90f)} over 90, turn {turns.Sum(t => MathF.Max(0f, t)):0} deg over {turns.Count} edges";
    }

    /// <summary>The new body's skin as the weight pass reads it, and the fit's own skin, near a point: the nearest
    /// landing on each and its part, and every skin part of each within 2 cm.</summary>
    private void Surfaces(string bodyPath, byte[] fit, float[] at)
    {
        var p = new Vector3(at[0], at[1], at[2]);
        foreach (var (name, bytes) in new[] { ("body", File.ReadAllBytes(bodyPath)), ("fit", fit) })
        {
            var m = RefitCorpus.Read(bytes);
            var skin = ModelSkinReader.Read(bytes, null, null)!;
            var surface = new BodySurface(m, BodySurface.CellFor(0.01f));
            string landing = surface.Nearest(p, 0.04f, out var hit)
                ? $"{hit.Distance * 1000:0.0} mm, [{string.Join(", ", BodyRetarget.Influences(skin, hit.A).Select(i => $"{i.Bone} {i.W:0.00}"))}] part {m.Parts.First(q => q.Island < 0 && q.Triangles.Contains(hit.A)).Material}"
                : "none";
            output.WriteLine($"{name} ({bodyPath.Length}): nearest skin {landing}");
            foreach (var part in m.Parts.Where(q => q.Island < 0))
            {
                var near = part.Triangles.Distinct().Where(v => Vector3.Distance(new Vector3(m.Positions[v * 3], m.Positions[v * 3 + 1], m.Positions[v * 3 + 2]), p) < 0.02f).ToList();
                if (near.Count == 0) continue;
                float d = near.Min(v => Vector3.Distance(new Vector3(m.Positions[v * 3], m.Positions[v * 3 + 1], m.Positions[v * 3 + 2]), p)) * 1000f;
                output.WriteLine($"  {part.Material} skin={SecondSkinWriter.IsBodySkinMaterial(part.Material)} mask {part.AttributeMask:x} {part.Label}: {near.Count} pts within 2 cm, nearest {d:0.0} mm");
            }
        }
    }

    /// <summary>Cloth within 8 cm of the crotch with the nearest skin (at rest) risen over it once posed: how deep, where
    /// at rest, and each side's leg share of the cloth and of that skin.</summary>
    private void Report(byte[] bytes, ThighPose.Pose pose, byte[] authorBytes)
    {
        var m = RefitCorpus.Read(bytes);
        var skin = ModelSkinReader.Read(bytes, null, null)!;
        var authorSkin = ModelSkinReader.Read(authorBytes, null, null)!;
        bool sameOrder = authorSkin.VertexCount == skin.VertexCount;
        output.WriteLine($"author vertices {authorSkin.VertexCount}, fit {skin.VertexCount}");
        string Authored(int v) => !sameOrder ? "?" : string.Join(", ", BodyRetarget.Influences(authorSkin, v).Select(i => $"{i.Bone} {i.W:0.00}"));
        var skinSides = BodyRetarget.BodySides(skin);
        var a = BodyRetarget.FindCrotch([(m, skin)])!.Value;
        var posed = ThighPose.Turn(m, skin, a, pose);
        int n = m.Positions.Length / 3, K = XivLiveMesh.SkinnedMesh.MaxInfluences;
        Vector3 P(float[] s, int v) => new(s[v * 3], s[v * 3 + 1], s[v * 3 + 2]);
        (float L, float R, string Bones) Legs(int v)
        {
            float l = 0f, r = 0f, total = 0f;
            var bones = new List<string>();
            for (int k = 0; k < K; k++)
            {
                float w = skin.BoneWeights[v * K + k];
                if (w <= 0f) continue;
                string bone = skin.BoneNames[skin.BoneIndices[v * K + k]];
                total += w;
                bones.Add($"{bone} {w:0.00}");
                if (!BodyRetarget.IsLegBone(bone)) continue;
                if (BodyRetarget.BoneSide(bone) > 0) l += w; else r += w;
            }
            return total <= 0f ? (0f, 0f, "") : (l / total, r / total, string.Join(", ", bones));
        }
        var normal = new Vector3[n];
        var isSkin = new bool[n];
        var isCloth = new bool[n];
        foreach (var part in m.Parts.Where(p => p.Island < 0))
        {
            bool sk = SecondSkinWriter.IsBodySkinMaterial(part.Material), cl = FacePoke.IsCloth(part);
            for (int t = 0; t + 2 < part.Triangles.Length; t += 3)
            {
                int i0 = part.Triangles[t], i1 = part.Triangles[t + 1], i2 = part.Triangles[t + 2];
                var fn = Vector3.Cross(P(posed.Positions, i1) - P(posed.Positions, i0), P(posed.Positions, i2) - P(posed.Positions, i0));
                foreach (int i in new[] { i0, i1, i2 })
                {
                    if (sk) { isSkin[i] = true; normal[i] += fn; }
                    if (cl) isCloth[i] = true;
                }
            }
        }
        var skinVs = Enumerable.Range(0, n).Where(v => isSkin[v] && Vector3.Distance(P(m.Positions, v), a.At) < 0.14f).ToArray();
        var sunk = new List<(int Cloth, int Skin, float Depth, float RestGap)>();
        int near = 0;
        for (int v = 0; v < n; v++)
        {
            if (!isCloth[v] || Vector3.Distance(P(m.Positions, v), a.At) > 0.08f) continue;
            near++;
            int s = skinVs.MinBy(u => Vector3.DistanceSquared(P(m.Positions, u), P(m.Positions, v)));
            float d = Vector3.Dot(P(posed.Positions, v) - P(posed.Positions, s), Vector3.Normalize(normal[s]));
            if (d < -0.001f) sunk.Add((v, s, -d, Vector3.Distance(P(m.Positions, v), P(m.Positions, s))));
        }
        output.WriteLine($"pose {pose.Name}: crotch y {a.Y:0.000} z {a.At.Z:0.000}; {near} cloth pts within 8 cm, {sunk.Count} under the skin >1 mm, "
                         + $"{sunk.Count(s => s.Depth > 0.003f)} >3 mm, deepest {(sunk.Count > 0 ? sunk.Max(s => s.Depth) * 1000 : 0):0.0} mm");
        foreach (var g in sunk.GroupBy(s => (Y: MathF.Round((P(m.Positions, s.Cloth).Y - a.Y) * 50f) * 20, Z: MathF.Round((P(m.Positions, s.Cloth).Z - a.At.Z) * 50f) * 20))
                              .OrderBy(g => g.Key.Y).ThenBy(g => g.Key.Z))
        {
            var cl = g.Select(s => Legs(s.Cloth)).ToList();
            var sk = g.Select(s => Legs(s.Skin)).ToList();
            output.WriteLine($"  rest dy {g.Key.Y:0} dz {g.Key.Z:0} mm: {g.Count()} pts, deepest {g.Max(s => s.Depth) * 1000:0.0} mm, rest gap {g.Average(s => s.RestGap) * 1000:0.0} mm, "
                             + $"x {g.Min(s => (P(m.Positions, s.Cloth).X - a.MidX) * 1000):0}..{g.Max(s => (P(m.Positions, s.Cloth).X - a.MidX) * 1000):0}; "
                             + $"legs cloth L {cl.Average(c => c.L):0.00} R {cl.Average(c => c.R):0.00}, skin L {sk.Average(c => c.L):0.00} R {sk.Average(c => c.R):0.00}");
        }
        foreach (var s in sunk.OrderByDescending(s => s.Depth).DistinctBy(s => s.Cloth).Take(8))
        {
            var c = P(m.Positions, s.Cloth);
            float anySide = skinVs.Min(u => Vector3.Distance(P(m.Positions, u), c)) * 1000f;
            int clothSide = BodyRetarget.SideOf(BodyRetarget.Influences(sameOrder ? authorSkin : skin, s.Cloth), 0.7f, 0.25f);
            var own = skinVs.Where(u => clothSide == 0 || skinSides[u] != -clothSide).ToArray();
            float ownSide = own.Length == 0 ? float.NaN : own.Min(u => Vector3.Distance(P(m.Positions, u), c)) * 1000f;
            output.WriteLine($"  deepest {s.Depth * 1000:0.0} mm at rest {(c - a.At) * 1000}: cloth [{Legs(s.Cloth).Bones}] author [{Authored(s.Cloth)}] "
                             + $"skin [{Legs(s.Skin).Bones}] side {skinSides[s.Skin]}; cloth side {clothSide}, nearest skin pt {anySide:0.0} mm, on its side {ownSide:0.0} mm");
        }
        int[] sideCount = new int[3];
        foreach (int u in skinVs.Where(u => Vector3.Distance(P(m.Positions, u), a.At) < 0.02f)) sideCount[skinSides[u] + 1]++;
        output.WriteLine($"  skin within 2 cm of the crotch by side: right {sideCount[0]}, none {sideCount[1]}, left {sideCount[2]}");
    }
}
