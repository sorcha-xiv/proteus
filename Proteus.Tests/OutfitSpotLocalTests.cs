using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using Proteus.Services;
using Xunit;
using Xunit.Abstractions;

namespace Proteus.Tests;

/// <summary>
/// What lies at one spot of an outfit's fit, to tell why a fault the outfits gate lists is there: <c>PROTEUS_OUTFIT_SPOT</c>
/// is the spot as that list gives it (mm: "48 1141 100"; faults lie on the fit and creases on the garment as made, so cloth is read
/// that lies there on either), <c>PROTEUS_CORPUS_MODS</c> names the garment and
/// <c>PROTEUS_OUTFIT_ONTO</c> the body, as for the gate. It prints how far the cloth ending there stood over its own skin as
/// authored, after each stage of the solve and in the finished model, what the refit said of its presses, the bones the cloth
/// and the skin under it follow, the skin each piece draws against the bare bodies' and against the other piece's cloth, and
/// the spot as made and as fitted, seen from <c>PROTEUS_OUTFIT_SPOT_YAW</c> degrees off the front.
/// </summary>
[Trait("Speed", "Slow")]
[Trait("Suite", "Diagnostic")]
[Collection(RefitCorpus.Collection)]
public class OutfitSpotLocalTests(ITestOutputHelper output)
{
    /// <summary>How far round the spot is read (20 mm) unless the spot's fourth number says.</summary>
    private const float NearSpot = 0.02f;

    [LocalDataFact(RefitCorpus.RueXb, LocalData.UvMaps)]
    public void Cloth_over_skin_at_a_spot_by_stage()
    {
        if (Environment.GetEnvironmentVariable("PROTEUS_OUTFIT_SPOT") is not { Length: > 0 } asked) return;
        float[] mm = [.. asked.Split(' ').Select(n => float.Parse(n, CultureInfo.InvariantCulture))];
        var spot = new Vector3(mm[0], mm[1], mm[2]) / 1000f;
        float reach = mm.Length > 3 ? mm[3] / 1000f : NearSpot;

        string mods = LocalData.Path(LocalData.Mods);
        var (body, chests, legs) = OutfitsCorpusLocalTests.Onto;
        string target = Path.Combine(mods, body);
        string Size(string slot, string name) => SingleRefit.Sizes(target, slot, "0201").First(o => OutfitsCorpusLocalTests.Named(o, name)).Rel;
        var file = ModOutfits.All(mods, rue: true).First();
        var maps = new UVRemapService(NSubstitute.Substitute.For<Dalamud.Plugin.Services.IPluginLog>(), LocalData.Path(LocalData.UvMaps));

        var pieces = new List<(string Slot, ModelParts Made, ModelParts Fit)>();
        foreach (var request in OutfitsCorpusLocalTests.Requests(file, mods, target, Size("_top", chests[0]), Size("_dwn", legs)))
        {
            output.WriteLine($"== {file.Mod} {request.Slot}");
            var runs = new List<List<(string Stage, SecondSkinWriter.Vec3[] Delta)>>();
            var settled = new Dictionary<(int, int, int), List<string>>();
            BodyRetarget.Sets? keptSets = null;
            BodyRetarget.SolvedTrace.Value = (solvedOn, _) => keptSets = solvedOn;
            BodyRetarget.FaceTrace.Value = (face, what) =>
            {
                if (!settled.TryGetValue(face, out var said)) settled[face] = said = [];
                if (!said.Contains(what)) said.Add(what);
            };
            var outcome = SingleRefit.Run(request, maps, line => output.WriteLine($"  log {line}"), trace: (stage, delta) =>
            {
                if (stage == "transfer") runs.Add([]);
                runs[^1].Add((stage, delta));
            });
            BodyRetarget.FaceTrace.Value = null;
            BodyRetarget.SolvedTrace.Value = null;
            output.WriteLine(outcome.Message);
            var made0 = RefitCorpus.Read(File.ReadAllBytes(request.Garment));
            var ranking = BodySizeMatch.Rank(made0, SingleRefit.Sizes(request.SourceBody, request.Slot, "0201"), o => Path.Combine(request.SourceBody, o.Rel));
            output.WriteLine($"made on, hint \"{request.SourceHint}\", {ranking.Confidence}: "
                + string.Join(", ", ranking.Scores.Take(6).Select(s => $"{s.Option.FullLabel} {s.Rms * 1000f:0.00} mm {s.HitRate:0.00}")));
            if (outcome.Model is not { } bytes) continue;

            var made = RefitCorpus.Read(File.ReadAllBytes(request.Garment));
            var fit = RefitCorpus.Read(bytes);
            pieces.Add((request.Slot, made, fit));
            foreach (var part in fit.Parts.Where(p => p.Island < 0))
            {
                var near = part.Triangles.Chunk(3).Where(t => Vector3.Distance(Centre(fit, t), spot) < reach).ToList();
                if (near.Count == 0) continue;
                float edge = near.Average(t => Vector3.Distance(ClothView.At(fit, t[0]), ClothView.At(fit, t[1]))) * 1000f;
                output.WriteLine($"part {part.Label} {part.Material} skin {SecondSkinWriter.IsBodySkinMaterial(part.Material)}: {near.Count} faces, "
                                 + $"edges {edge:0.0} mm, attributes {part.AttributeMask:X}{(FacePoke.IsCloth(part) ? $", over skin {Heights(fit, near.SelectMany(t => t))}" : "")}");
            }

            float yaw = Environment.GetEnvironmentVariable("PROTEUS_OUTFIT_SPOT_YAW") is { Length: > 0 } turned
                ? float.Parse(turned, CultureInfo.InvariantCulture) : 0f;
            if (fit.Parts.Any(p => p.Island < 0 && p.Triangles.Any(v => Vector3.Distance(ClothView.At(fit, v), spot) < reach)))
                foreach (var (name, model) in new[] { ("made", made), ("fit", fit) }) Map(name, model, new ClothView.Camera(spot, MapHalf, yaw));

            Rig("made", File.ReadAllBytes(request.Garment), made, spot, reach);
            Rig("fit", bytes, fit, spot, reach);

            var solved = runs.ElementAtOrDefault(outcome.PlanIndex);
            if (solved is null) continue;
            var sets = keptSets is { } solvedSets && solvedSets.NodeCount == solved[^1].Delta.Length ? solvedSets : BodyRetarget.Sets.From(made);
            if (solved[^1].Delta.Length != sets.NodeCount || sets.NodeOf.Length != made.Positions.Length / 3)
            {
                output.WriteLine($"stages not read: the refit solved {solved[^1].Delta.Length} points, the garment has {sets.NodeCount}");
                continue;
            }
            var cloth = sets.ClothNodes.ToHashSet();
            var ends = Moved(made, sets, solved[^1].Delta);
            int[] there = [.. Enumerable.Range(0, sets.NodeOf.Length).Where(v => cloth.Contains(sets.NodeOf[v]) && (Vector3.Distance(ClothView.At(ends, v), spot) < reach || Vector3.Distance(ClothView.At(made, v), spot) < reach))];
            // How much of each piece of the garment a viewer sees at each stage: one that sank under another shows less.
            static IEnumerable<ModelPart> Cloths(ModelParts of) => of.Parts.Where(p => p.Island < 0 && FacePoke.IsCloth(p));
            void Seen(string stage, ModelParts model) => output.WriteLine($"seen {stage,-12} " + string.Join("; ", new[] { 0f, 50f, -50f, 180f }.Select(turn =>
            {
                var view = ClothView.Draw(model, new ClothView.Camera(new Vector3(0f, spot.Y, 0f), ClothView.ChestHalf, turn), frontOnly: true);
                var count = view.Id.Where(id => id >= 0).GroupBy(id => view.Parts[view.Ids[id].Part].Label).ToDictionary(g => g.Key, g => g.Count());
                // Beside each, what shows of it drawn alone.
                int Alone(ModelPart p) => ClothView.Draw(Only(model, p), new ClothView.Camera(new Vector3(0f, spot.Y, 0f), ClothView.ChestHalf, turn), frontOnly: true).Id.Count(id => id >= 0);
                return $"{turn:0}: " + string.Join(" ", Cloths(model).Where(p => count.ContainsKey(p.Label)).Select(p => $"{p.Label}={count[p.Label]}/{Alone(p)}"));
            })));
            Seen("as made", made);
            // How much of each breast is under cloth, level, from below and from far below.
            foreach (var (name, model) in new[] { ("made", made), ("fit", fit) })
                foreach (var tip in ClothView.Tips(model))
                    output.WriteLine($"covers {name} at {tip.X * 1000f:0} {tip.Y * 1000f:0} {tip.Z * 1000f:0}: " + string.Join(", ", new[] { 0f, -30f, -60f }.Select(pitch =>
                    {
                        var view = ClothView.Draw(model, new ClothView.Camera(tip, BreastHalf, 0f, pitch), frontOnly: true);
                        int[] drawn = [.. view.Id.Where(id => id >= 0)];
                        return $"{pitch:0} deg {drawn.Count(id => view.Cloth[view.Ids[id].Part]) * 100 / Math.Max(1, drawn.Length)}%";
                    })));
            foreach (var (stage, delta) in solved) Seen(stage, Moved(made, sets, delta));
            string[] pair = (Environment.GetEnvironmentVariable("PROTEUS_OUTFIT_BEHIND") ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
            void Stands(string name, ModelParts model)
            {
                if (pair.Length < 2) return;
                string[] labels = ReferenceEquals(model.Parts, fit.Parts) && pair.Length == 4 ? pair[2..] : pair[..2];
                if (Cloths(model).FirstOrDefault(p => p.Label == labels[0]) is { } over && Cloths(model).FirstOrDefault(p => p.Label == labels[1]) is { } under)
                    Stand(name, model, over, under);
                else output.WriteLine($"stands {name}: no {labels[0]} and {labels[1]} among " + string.Join(", ", Cloths(model).Select(p => $"{p.Label} {p.Material} {p.Triangles.Length / 3}")));
            }
            if (pair.Length >= 2)
                Behind(made, Moved(made, sets, solved[^1].Delta), Cloths(made).First(p => p.Label == pair[0]), Cloths(made).First(p => p.Label == pair[1]));
            Stands("made", made);
            Stands("fit", fit);
            // Worn, the bust bones carry the pieces that follow them past those that do not.
            foreach (var (name, data, model) in new[] { ("made worn", File.ReadAllBytes(request.Garment), made), ("fit worn", bytes, fit) })
            {
                if (ModelSkinReader.Read(data, null, null) is not { } worn) continue;
                Seen(name, BonePose.Worn(model, worn));
                Stands(name, BonePose.Worn(model, worn));
                foreach (var part in Cloths(model))
                    output.WriteLine($"bones {name} {part.Label}: " + Bones(worn, part.Triangles.Distinct().Where(v => Vector3.Distance(ClothView.At(model, v), spot) < reach)));
            }
            var what = new Dictionary<string, int>();
            foreach (var t in made.Parts.Where(FacePoke.IsCloth).SelectMany(p => p.Triangles.Chunk(3)).Where(t => Vector3.Distance(Centre(ends, t), spot) < reach || Vector3.Distance(Centre(made, t), spot) < reach))
            {
                int[] corners = [.. t.Select(v => sets.NodeOf[v]).Order()];
                string said = settled.TryGetValue((corners[0], corners[1], corners[2]), out var list) ? string.Join(", ", list) : "not read";
                what[said] = what.GetValueOrDefault(said) + 1;
            }
            foreach (var (said, count) in what.OrderByDescending(w => w.Value)) output.WriteLine($"faces {count}: {said}");
            output.WriteLine($"as made        {Heights(made, there)}");
            foreach (var (stage, delta) in solved)
            {
                var creases = Creases.Find(sets, delta) ?? [];
                output.WriteLine($"{stage,-14} {Heights(Moved(made, sets, delta), there)}, creases {creases.Count(c => Vector3.Distance(c, spot) < reach)} of {creases.Count}");
            }
        }

        // Each piece's skin against the bare bodies', whose chest and legs both draw the waist.
        foreach (var (name, at) in new[] { ("chest", Size("_top", chests[0])), ("legs", Size("_dwn", legs)) })
        {
            var bare = RefitCorpus.Read(File.ReadAllBytes(Path.Combine(target, at)));
            foreach (var piece in pieces)
            {
                output.WriteLine($"mm, {piece.Slot} fit's skin over the bare {name}: {Heights(piece.Fit, SkinNear(piece.Fit), bare)}");
                // Cloth that ends over a piece the garment does not draw has only the bare body under it.
                output.WriteLine($"mm, {piece.Slot} fit's cloth over the bare {name}: {Faces(piece.Fit, spot, reach, bare)}");
            }
            Skins($"bare {name}", bare);
            if (name == "legs")
                output.WriteLine($"mm, bare legs over the bare chest: {Heights(bare, SkinNear(bare), RefitCorpus.Read(File.ReadAllBytes(Path.Combine(target, Size("_top", chests[0])))))}");
        }
        foreach (var piece in pieces)
        {
            Skins($"{piece.Slot} made", piece.Made);
            Skins($"{piece.Slot} fit", piece.Fit);
        }
        void Skins(string name, ModelParts model)
        {
            foreach (var part in model.Parts.Where(p => p.Island < 0 && !FacePoke.IsCloth(p)))
            {
                float[] up = [.. part.Triangles.Select(v => model.Positions[v * 3 + 1] * 1000f)];
                output.WriteLine($"skin {name}: part {part.Label} {part.Material}, {up.Length / 3} faces, {up.Min():0} to {up.Max():0} mm up, attributes {part.AttributeMask:X}");
            }
        }
        IEnumerable<int> SkinNear(ModelParts model) => model.Parts.Where(p => p.Island < 0 && SecondSkinWriter.IsBodySkinMaterial(p.Material))
            .SelectMany(p => p.Triangles).Where(v => Vector3.Distance(ClothView.At(model, v), spot) < reach);

        // One piece's cloth over the skin another one draws, which the refit fits apart.
        foreach (var over in pieces)
            foreach (var under in pieces.Where(p => p.Slot != over.Slot))
                foreach (var (name, cloth, skin) in new[] { ("made", over.Made, under.Made), ("fit", over.Fit, under.Fit) })
                    output.WriteLine($"mm, {over.Slot} cloth over {under.Slot} skin, {name}: "
                        + Heights(cloth, cloth.Parts.Where(FacePoke.IsCloth).SelectMany(p => p.Triangles).Where(v => Vector3.Distance(ClothView.At(cloth, v), spot) < reach), skin));
    }

    /// <summary>Prints how alike the cloth and the skin under it follow the bones: each cloth point's weights beside those of
    /// the skin nearest it, the mean of each bone, and how much of a point's weight is on other bones than its skin's. Cloth
    /// and skin that lie right standing come through each other in a pose where this is large.</summary>
    private void Rig(string name, byte[] bytes, ModelParts model, Vector3 spot, float reach)
    {
        if (ModelSkinReader.Read(bytes, null, null) is not { } rig) return;
        const int K = XivLiveMesh.SkinnedMesh.MaxInfluences;
        void Add(Dictionary<string, float> to, int v, float share)
        {
            for (int j = 0; j < K; j++)
                if (rig.BoneWeights[v * K + j] is > 0f and var w)
                    to[rig.BoneNames[rig.BoneIndices[v * K + j]]] = to.GetValueOrDefault(rig.BoneNames[rig.BoneIndices[v * K + j]]) + w * share;
        }
        var skin = new BodySurface(model, BodySurface.CellFor(0.004f));
        Dictionary<string, float> clothSum = [], skinSum = [];
        var apart = new List<(float Apart, Vector3 At)>();
        foreach (int v in model.Parts.Where(FacePoke.IsCloth).SelectMany(p => p.Triangles).Distinct())
        {
            var at = ClothView.At(model, v);
            if (Vector3.Distance(at, spot) > reach || skin.IsEmpty || !skin.Nearest(at, 0.03f, out var hit)) continue;
            Dictionary<string, float> own = [], under = [];
            Add(own, v, 1f);
            Add(under, hit.A, hit.U);
            Add(under, hit.B, hit.V);
            Add(under, hit.C, hit.W);
            foreach (var (bone, w) in own) clothSum[bone] = clothSum.GetValueOrDefault(bone) + w;
            foreach (var (bone, w) in under) skinSum[bone] = skinSum.GetValueOrDefault(bone) + w;
            apart.Add((own.Keys.Union(under.Keys).Sum(b => MathF.Abs(own.GetValueOrDefault(b) - under.GetValueOrDefault(b))) / 2f, at));
        }
        if (apart.Count == 0) return;
        var order = apart.OrderBy(a => a.Apart).ToList();
        output.WriteLine($"rig {name}: {apart.Count} cloth points, weight apart median {order[apart.Count / 2].Apart:0.00}, p95 {order[apart.Count * 95 / 100].Apart:0.00}, "
                         + $"most {order[^1].Apart:0.00} at {order[^1].At.X * 1000f:0} {order[^1].At.Y * 1000f:0} {order[^1].At.Z * 1000f:0}");
        foreach (var bone in clothSum.Keys.Union(skinSum.Keys).OrderByDescending(b => clothSum.GetValueOrDefault(b) + skinSum.GetValueOrDefault(b)).Take(14))
            output.WriteLine($"rig   {bone,-20} cloth {clothSum.GetValueOrDefault(bone) / apart.Count:0.000}  skin {skinSum.GetValueOrDefault(bone) / apart.Count:0.000}");
    }

    /// <summary>How far each edge of the view of a breast lies from its tip (80 mm).</summary>
    private const float BreastHalf = 0.08f;

    /// <summary>The bones the points follow, the mean weight of each, most first.</summary>
    private static string Bones(XivLiveMesh.SkinnedMesh rig, IEnumerable<int> vertices)
    {
        const int K = XivLiveMesh.SkinnedMesh.MaxInfluences;
        int[] all = [.. vertices];
        return $"{all.Length} points, " + string.Join(", ", all.SelectMany(v => Enumerable.Range(v * K, K)).Where(k => rig.BoneWeights[k] > 0f)
            .GroupBy(k => rig.BoneNames[rig.BoneIndices[k]]).Select(g => (Bone: g.Key, Share: g.Sum(k => rig.BoneWeights[k]) / all.Length))
            .OrderByDescending(b => b.Share).Take(8).Select(b => $"{b.Bone} {b.Share:0.00}"));
    }

    /// <summary>How far each edge of the map lies from the spot (35 mm).</summary>
    private const float MapHalf = 0.035f;

    /// <summary>Prints the spot as a viewer sees it, faces from their front only, a letter for about every millimetre: the
    /// cloth '.', skin '#', skin where cloth turned away from the viewer lies before it 'o', and nothing ' '.</summary>
    private void Map(string name, ModelParts model, ClothView.Camera camera)
    {
        const int Step = 6;
        var shown = ClothView.Draw(model, camera, frontOnly: true);
        var all = ClothView.Draw(model, camera);
        output.WriteLine($"map {name}, from {camera.Yaw:0} degrees");
        for (int y = Step / 2; y < ClothView.Size; y += Step)
            output.WriteLine("map |" + string.Concat(Enumerable.Range(0, ClothView.Size / Step * 2).Select(k =>
            {
                int i = y * ClothView.Size + k * Step / 2;
                if (shown.Id[i] < 0) return all.Id[i] < 0 ? ' ' : 'x';
                if (shown.Cloth[shown.Ids[shown.Id[i]].Part]) return '.';
                if (!shown.Skin[shown.Ids[shown.Id[i]].Part]) return '+';
                return all.Cloth[all.Ids[all.Id[i]].Part] ? 'o' : '#';
            })) + "|");
    }

    /// <summary>How far points stand over a model's own skin, or another's, negative under it: how many read, the lowest, the middle, the highest, and
    /// how many lie under it by over a tenth of a millimetre and by over one.</summary>
    private static string Heights(ModelParts model, IEnumerable<int> vertices, ModelParts? other = null)
    {
        var skin = new BodySurface(other ?? model, BodySurface.CellFor(0.004f));
        if (skin.IsEmpty) return "no skin";
        float[] over = [.. vertices.Distinct().Select(v => ClothView.At(model, v))
            .Select(p => skin.Nearest(p, 0.03f, out var hit) ? Vector3.Dot(p - hit.Point, hit.Normal) * 1000f : float.NaN).Where(float.IsFinite).Order()];
        return over.Length == 0 ? "nothing near"
            : $"{over.Length} points {over[0]:0.00} / {over[over.Length / 2]:0.00} / {over[^1]:0.00} mm, under {over.Count(h => h < -0.1f)}, over 1 mm under {over.Count(h => h < -1f)}";
    }

    /// <summary>How far the cloth faces near the spot stand over a body at their corners, and at their lowest between them: a
    /// face wider than the body is round can sink into it with every corner outside.</summary>
    private static string Faces(ModelParts model, Vector3 spot, float reach, ModelParts body)
    {
        const int Steps = 8;
        var skin = new BodySurface(body, BodySurface.CellFor(0.004f));
        float Over(Vector3 p) => skin.Nearest(p, 0.05f, out var hit) ? Vector3.Dot(p - hit.Point, hit.Normal) * 1000f : float.NaN;
        var lines = new List<string>();
        foreach (var t in model.Parts.Where(FacePoke.IsCloth).SelectMany(p => p.Triangles.Chunk(3)).Where(t => Vector3.Distance(Centre(model, t), spot) < reach).Take(12))
        {
            var (a, b, c) = (ClothView.At(model, t[0]), ClothView.At(model, t[1]), ClothView.At(model, t[2]));
            float lowest = (from i in Enumerable.Range(0, Steps + 1) from j in Enumerable.Range(0, Steps + 1 - i)
                            select Over((a * i + b * j + c * (Steps - i - j)) / Steps)).Where(float.IsFinite).DefaultIfEmpty(float.NaN).Min();
            lines.Add($"[{Over(a):0.0} {Over(b):0.0} {Over(c):0.0}, between {lowest:0.0}, at {a.X * 1000f:0} {a.Y * 1000f:0} {a.Z * 1000f:0} / "
                + $"{b.X * 1000f:0} {b.Y * 1000f:0} {b.Z * 1000f:0} / {c.X * 1000f:0} {c.Y * 1000f:0} {c.Z * 1000f:0}]");
        }
        return lines.Count == 0 ? "nothing near" : string.Join(" ", lines);
    }

    private static ModelParts Moved(ModelParts made, BodyRetarget.Sets sets, SecondSkinWriter.Vec3[] delta)
    {
        var at = (float[])made.Positions.Clone();
        for (int v = 0; v < sets.NodeOf.Length; v++)
            if (sets.NodeOf[v] is >= 0 and var n)
                (at[v * 3], at[v * 3 + 1], at[v * 3 + 2]) = (at[v * 3] + delta[n].X, at[v * 3 + 1] + delta[n].Y, at[v * 3 + 2] + delta[n].Z);
        return new ModelParts
        {
            Positions = at, Normals = made.Normals, MeshSpans = made.MeshSpans, Parts = made.Parts, AttributeNames = made.AttributeNames,
            Min = made.Min, Max = made.Max, ShatteredSubmeshes = made.ShatteredSubmeshes,
        };
    }

    /// <summary>How far a point lies before a piece seen from the front, in mm, negative behind it; not a number where the piece does not reach.</summary>
    private static float Before(ModelParts m, ModelPart piece, Vector3 p)
    {
        float z = float.NaN;
        foreach (var t in piece.Triangles.Chunk(3))
        {
            var (a, b, c) = (ClothView.At(m, t[0]), ClothView.At(m, t[1]), ClothView.At(m, t[2]));
            float area = (b.X - a.X) * (c.Y - a.Y) - (c.X - a.X) * (b.Y - a.Y);
            if (MathF.Abs(area) < 1e-12f) continue;
            float u = ((b.X - p.X) * (c.Y - p.Y) - (c.X - p.X) * (b.Y - p.Y)) / area, v = ((c.X - p.X) * (a.Y - p.Y) - (a.X - p.X) * (c.Y - p.Y)) / area;
            if (u < 0f || v < 0f || u + v > 1f) continue;
            float at = u * a.Z + v * b.Z + (1f - u - v) * c.Z;
            if (!(z >= at)) z = at;
        }
        return (p.Z - z) * 1000f;
    }

    /// <summary>Prints how far one piece stands before another over the front of the body, by height in bands of 40 mm: too far
    /// shows from the side as a gap, below zero as the piece sunk into the other. The finished model numbers its pieces anew,
    /// so <c>PROTEUS_OUTFIT_BEHIND</c> takes its two labels after the garment's: "3.1 1.1 2.1 1.1".</summary>
    private void Stand(string name, ModelParts model, ModelPart front, ModelPart back)
    {
        var points = front.Triangles.Distinct().Select(v => ClothView.At(model, v)).Where(p => p.Z > 0f)
            .Select(p => (At: p, Before: Before(model, back, p))).Where(p => float.IsFinite(p.Before)).ToList();
        foreach (var band in points.GroupBy(p => (int)MathF.Floor(p.At.Y / 0.04f)).OrderByDescending(b => b.Key))
        {
            var order = band.OrderBy(p => p.Before).ToList();
            string At((Vector3 At, float Before) p) => $"{p.Before:0.0} at {p.At.X * 1000f:0} {p.At.Y * 1000f:0} {p.At.Z * 1000f:0}";
            output.WriteLine($"stands {name,-10} {band.Key * 40} mm up: {order.Count} points, behind {order.Count(p => p.Before < 0f)}, least {At(order[0])}, "
                + $"middle {order[order.Count / 2].Before:0.0}, p90 {order[order.Count * 9 / 10].Before:0.0}, most {At(order[^1])}");
        }
    }

    /// <summary>Prints the points of one piece that ended behind another seen from the front (<c>PROTEUS_OUTFIT_BEHIND</c>, "3.1 1.1"),
    /// deepest first: how far behind, how far before it they were made, and how far off it by its nearest face, as made and now.</summary>
    private void Behind(ModelParts made, ModelParts now, ModelPart front, ModelPart back)
    {
        static string Near(BodySurface surface, Vector3 p) => surface.Nearest(p, 0.2f, out var hit)
            ? $"{Vector3.Dot(p - hit.Point, hit.Normal) * 1000f:0.0} of {hit.Distance * 1000f:0.0}" : "none";
        var (was, its) = (BodySurface.OfCloth(Only(made, back), 0.02f), BodySurface.OfCloth(Only(now, back), 0.02f));
        var points = front.Triangles.Distinct().Where(v => ClothView.At(made, v).Z > 0f)
            .Select(v => (V: v, Now: Before(now, back, ClothView.At(now, v)), Was: Before(made, back, ClothView.At(made, v)))).ToList();
        var hidden = points.Where(p => p.Now < 0f && p.Was > 0f).OrderBy(p => p.Now).ToList();
        output.WriteLine($"behind: {hidden.Count} of {points.Count} points of {front.Label} ended behind {back.Label}");
        foreach (var p in hidden.Where((_, i) => i % Math.Max(1, hidden.Count / 25) == 0))
        {
            var (a, b) = (ClothView.At(made, p.V), ClothView.At(now, p.V));
            output.WriteLine($"behind {a.X * 1000f:0} {a.Y * 1000f:0} {a.Z * 1000f:0} -> {b.X * 1000f:0} {b.Y * 1000f:0} {b.Z * 1000f:0}: {p.Was:0.0} before to {p.Now:0.0}, nearest {Near(was, a)} to {Near(its, b)}");
        }
    }

    private static ModelParts Only(ModelParts of, ModelPart part) => new()
    {
        Positions = of.Positions, Normals = of.Normals, MeshSpans = of.MeshSpans, Parts = [part], AttributeNames = of.AttributeNames,
        Min = of.Min, Max = of.Max, ShatteredSubmeshes = of.ShatteredSubmeshes,
    };

    private static Vector3 Centre(ModelParts m, int[] t) => (ClothView.At(m, t[0]) + ClothView.At(m, t[1]) + ClothView.At(m, t[2])) / 3f;
}
