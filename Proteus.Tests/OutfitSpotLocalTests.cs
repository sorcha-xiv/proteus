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
/// is the spot as that list gives it (mm: "48 1141 100"), <c>PROTEUS_CORPUS_MODS</c> names the garment and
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
            var outcome = SingleRefit.Run(request, maps, line => output.WriteLine($"  log {line}"), trace: (stage, delta) =>
            {
                if (stage == "transfer") runs.Add([]);
                runs[^1].Add((stage, delta));
            });
            output.WriteLine(outcome.Message);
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
            var sets = BodyRetarget.Sets.From(made);
            if (solved[^1].Delta.Length != sets.NodeCount) continue;
            var cloth = sets.ClothNodes.ToHashSet();
            var ends = Moved(made, sets, solved[^1].Delta);
            int[] there = [.. Enumerable.Range(0, sets.NodeOf.Length).Where(v => cloth.Contains(sets.NodeOf[v]) && Vector3.Distance(ClothView.At(ends, v), spot) < reach)];
            output.WriteLine($"as made        {Heights(made, there)}");
            foreach (var (stage, delta) in solved)
                output.WriteLine($"{stage,-14} {Heights(Moved(made, sets, delta), there)}");
        }

        // Each piece's skin against the bare bodies', whose chest and legs both draw the waist.
        foreach (var (name, at) in new[] { ("chest", Size("_top", chests[0])), ("legs", Size("_dwn", legs)) })
        {
            var bare = RefitCorpus.Read(File.ReadAllBytes(Path.Combine(target, at)));
            foreach (var piece in pieces)
                output.WriteLine($"mm, {piece.Slot} fit's skin over the bare {name}: {Heights(piece.Fit, SkinNear(piece.Fit), bare)}");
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

    private static Vector3 Centre(ModelParts m, int[] t) => (ClothView.At(m, t[0]) + ClothView.At(m, t[1]) + ClothView.At(m, t[2])) / 3f;
}
