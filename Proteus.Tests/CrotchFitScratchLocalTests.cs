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
        var authorLook = CrotchRender.Of(authorBytes, RefitCorpus.Read(authorBytes), draw);
        var look = CrotchRender.Of(outcome.Model!, RefitCorpus.Read(outcome.Model!), draw)!;
        output.WriteLine($"shown {string.Join(", ", CrotchRender.Poses.Select((p, i) => $"{p.Name} {look.Shown[i]} ({look.Over[i]} over), author {authorLook?.Shown[i]}"))}");
        CrotchRender.Write([authorLook?.Strip, look.Strip], "fit-dwn");
        Report(outcome.Model!, pose, authorBytes);
        if (Environment.GetEnvironmentVariable("PROTEUS_TRACE_AT") is { Length: > 0 } ta)
            Surfaces(Path.Combine(target, onto.Rel), outcome.Model!, ta.Split(',').Select(s => float.Parse(s, System.Globalization.CultureInfo.InvariantCulture)).ToArray());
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
