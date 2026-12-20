using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using Proteus.Services;
using Xunit;
using Xunit.Abstractions;

namespace Proteus.Tests;

// Scratch: draws the models PROTEUS_AROUND names (rows split at ';', models drawn together split at '|') from eight
// angles over the torso, skin pink, cloth blue, skin enclosed by cloth red, into PROTEUS_RENDERS/around.png; and
// measures cloth sinking under the skin at the crotch with the thighs turned (Crotch_sink).
[Trait("Suite", "Diagnostic")]
[Trait("Speed", "Slow")]
public class FitAroundScratchLocalTests(ITestOutputHelper output)
{
    private const int Size = 420;
    private static readonly Dictionary<ModelParts, float[]> Rest = new(ReferenceEqualityComparer.Instance);
    private static float Half = 0.30f;
    private static float CentreY = 1.12f;
    private static readonly float[] Angles = [0f, 45f, 90f, 135f, 180f, 225f, 270f, 315f];

    [Fact]
    public void Draw_around()
    {
        if (Environment.GetEnvironmentVariable("PROTEUS_AROUND") is not { Length: > 0 } spec) return;
        if (Environment.GetEnvironmentVariable("PROTEUS_AROUND_FRAME") is { Length: > 0 } frame)
        {
            var f = frame.Split(',');
            CentreY = float.Parse(f[0], System.Globalization.CultureInfo.InvariantCulture);
            Half = float.Parse(f[1], System.Globalization.CultureInfo.InvariantCulture);
        }
        // PROTEUS_AROUND_POSE: "fwdL,outL,fwdR,outR" degrees per pose, poses split at '|'; every row drawn in each.
        var poses = Environment.GetEnvironmentVariable("PROTEUS_AROUND_POSE") is { Length: > 0 } ps
            ? ps.Split('|').Select(p => p.Split(',').Select(x => float.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray()).ToList()
            : [null];
        var rows = new List<List<ModelParts>>();
        foreach (var pose in poses)
        foreach (var row in spec.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var bytes = row.Split('|').Select(p => File.ReadAllBytes(p.Trim())).ToList();
            var models = bytes.Select(b => ModelPartReader.Read(b)!).ToList();
            foreach (var m in models) Rest[m] = (float[])m.Positions.Clone();
            if (pose != null) output.WriteLine($"row {rows.Count}: pose {string.Join(",", pose)}; {PoseThighs(bytes, models, pose)}");
            foreach (var m in models)
            {
                output.WriteLine($"model ({m.Positions.Length / 3} vertices), attributes {string.Join(",", m.AttributeNames)}");
                foreach (var p in m.Parts.Where(p => p.Island < 0))
                    output.WriteLine($"  part {p.Label} {p.Material} tris {p.TriangleCount} mask {p.AttributeMask:X} min {p.Min} max {p.Max} cloth {FacePoke.IsCloth(p)}");
            }
            // A top with switched skins draws one of them at a time.
            var variants = models.Select(m => BodyRetarget.SwitchedSkin(m, "_top")).ToList();
            if (variants.Any(v => v is not null))
            {
                rows.Add(models.Select((m, i) => variants[i] is { } v ? BodyRetarget.Without(m, v.Covered) : m).ToList());
                rows.Add(models.Select((m, i) => variants[i] is { } v ? BodyRetarget.Without(m, v.Bare) : m).ToList());
            }
            else rows.Add(models);
        }
        int width = Size * Angles.Length;
        var rgb = Enumerable.Repeat((byte)255, width * Size * rows.Count * 3).ToArray();
        for (int r = 0; r < rows.Count; r++)
        for (int v = 0; v < Angles.Length; v++)
        {
            var (depth, ids, list) = Draw(rows[r], Angles[v]);
            var (clothDepth, clothIds, clothList) = Draw(rows[r], Angles[v], p => FacePoke.IsCloth(p));
            var buriedVerts = new HashSet<(ModelParts, int)>();
            int buried = 0;
            float a = Angles[v] * MathF.PI / 180f;
            var toCamera = new Vector3(MathF.Sin(a), 0f, MathF.Cos(a));
            bool Skin(int i) => ids[i] >= 0 && SecondSkinWriter.IsBodySkinMaterial(list[ids[i]].Part.Material);
            bool Cloth(int i) => ids[i] >= 0 && FacePoke.IsCloth(list[ids[i]].Part);
            int enclosed = 0;
            for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
            {
                int i = y * Size + x;
                if (ids[i] < 0) continue;
                var (m, part, t) = list[ids[i]];
                Vector3 At(int k) => new(m.Positions[k * 3], m.Positions[k * 3 + 1], m.Positions[k * 3 + 2]);
                var p0 = At(part.Triangles[t * 3]);
                var n = Vector3.Cross(At(part.Triangles[t * 3 + 1]) - p0, At(part.Triangles[t * 3 + 2]) - p0);
                float shade = 0.3f + 0.7f * MathF.Abs(Vector3.Dot(Vector3.Normalize(n), toCamera));
                bool skin = Skin(i);
                bool Side(int dx, int dy)
                {
                    for (int k = 1; k <= 10; k++)
                    {
                        int xx = x + dx * k, yy = y + dy * k;
                        if (xx < 0 || yy < 0 || xx >= Size || yy >= Size) return false;
                        int j = yy * Size + xx;
                        if (Cloth(j)) return true;
                        if (ids[j] < 0) return false;
                    }
                    return false;
                }
                bool through = skin && Side(1, 0) && Side(-1, 0) && Side(0, 1) && Side(0, -1);
                if (through)
                {
                    enclosed++;
                    // The cloth around it, for where it sits at rest.
                    if (clothIds[i] >= 0) { var (em, ep, et) = clothList[clothIds[i]]; for (int c = 0; c < 3; c++) buriedVerts.Add((em, ep.Triangles[et * 3 + c])); }
                }
                // Cloth hidden just under the skin (within 15 mm): what flickers through it in game.
                bool under = skin && !through && depth[i] - clothDepth[i] is > 0f and < 0.015f;
                if (under)
                {
                    buried++;
                    var (cm, cp, ct) = clothList[clothIds[i]];
                    for (int c = 0; c < 3; c++) buriedVerts.Add((cm, cp.Triangles[ct * 3 + c]));
                }
                var (cr, cg, cb) = through ? (230, 20, 20) : under ? (240, 200, 0) : skin ? (235, 175, 160) : (70, 105, 215);
                if (under) { through = true; }
                int o = (((r * Size) + y) * width + v * Size + x) * 3;
                (rgb[o], rgb[o + 1], rgb[o + 2]) = ((byte)(through ? cr : cr * shade), (byte)(through ? cg : cg * shade), (byte)(through ? cb : cb * shade));
            }
            output.WriteLine($"row {r} angle {Angles[v]}: {enclosed} enclosed skin px, {buried} px of cloth under the skin");
            if (buriedVerts.Count > 0 && v is 0 or 4)
            {
                var at = buriedVerts.Select(b => new Vector3(Rest[b.Item1][b.Item2 * 3], Rest[b.Item1][b.Item2 * 3 + 1], Rest[b.Item1][b.Item2 * 3 + 2])).ToList();
                output.WriteLine($"  buried cloth at rest: {at.Count} vertices, x {at.Min(p => p.X):0.000}..{at.Max(p => p.X):0.000}, "
                                 + $"y {at.Min(p => p.Y):0.000}..{at.Max(p => p.Y):0.000}, z {at.Min(p => p.Z):0.000}..{at.Max(p => p.Z):0.000}");
            }
        }
        string folder = Environment.GetEnvironmentVariable("PROTEUS_RENDERS") ?? Path.GetTempPath();
        Directory.CreateDirectory(folder);
        using var file = File.Create(Path.Combine(folder, "around.png"));
        new StbImageWriteSharp.ImageWriter().WritePng(rgb, width, Size * rows.Count, StbImageWriteSharp.ColorComponents.RedGreenBlue, file);
    }

    // For each cloth vertex of each PROTEUS_WEIGHTS model (split at '|'), the nearest skin vertex of the same model: how
    // far their bone weights differ (half the L1 distance, 0 same .. 1 disjoint), and which bones make the difference.
    [Fact]
    public void Compare_weights()
    {
        if (Environment.GetEnvironmentVariable("PROTEUS_WEIGHTS") is not { Length: > 0 } spec) return;
        foreach (var path in spec.Split('|'))
        {
            var mesh = ModelSkinReader.Read(File.ReadAllBytes(path.Trim()), null, null)!;
            int n = mesh.VertexCount, K = XivLiveMesh.SkinnedMesh.MaxInfluences;
            var isSkin = new bool[n];
            var isCloth = new bool[n];
            for (int t = 0; t < mesh.Triangles.Length / 3; t++)
            {
                string mat = mesh.MaterialNames[mesh.TriangleMaterials[t]];
                bool skin = SecondSkinWriter.IsBodySkinMaterial(mat), cloth = mat.Contains("_dwn") || mat.Contains("_top");
                for (int k = 0; k < 3; k++)
                {
                    int v = mesh.Triangles[t * 3 + k];
                    if (skin) isSkin[v] = true;
                    if (cloth) isCloth[v] = true;
                }
            }
            Dictionary<string, float> W(int v)
            {
                var d = new Dictionary<string, float>();
                for (int k = 0; k < K; k++)
                {
                    float w = mesh.BoneWeights[v * K + k];
                    if (w <= 0f) continue;
                    string b = mesh.BoneNames[mesh.BoneIndices[v * K + k]];
                    d[b] = d.GetValueOrDefault(b) + w;
                }
                return d;
            }
            var skinVs = Enumerable.Range(0, n).Where(v => isSkin[v]).ToArray();
            var diffs = new List<(int V, float D, float Dist)>();
            var byBone = new Dictionary<string, (float Sum, int Count)>();
            foreach (int v in Enumerable.Range(0, n).Where(v => isCloth[v]))
            {
                var p = mesh.Positions[v];
                int best = skinVs.MinBy(s => Vector3.DistanceSquared(mesh.Positions[s], p));
                var a = W(v);
                var b = W(best);
                float d = 0f;
                foreach (var bone in a.Keys.Union(b.Keys))
                {
                    float delta = a.GetValueOrDefault(bone) - b.GetValueOrDefault(bone);
                    d += MathF.Abs(delta);
                    var (sum, count) = byBone.GetValueOrDefault(bone);
                    byBone[bone] = (sum + delta, count + (MathF.Abs(delta) > 0.1f ? 1 : 0));
                }
                diffs.Add((v, d / 2f, Vector3.Distance(mesh.Positions[best], p)));
            }
            output.WriteLine($"{path}: {diffs.Count} cloth vertices, skin bones {string.Join(",", LostBonesNames(mesh, skinVs))}");
            output.WriteLine($"  cloth bones {string.Join(",", LostBonesNames(mesh, diffs.Select(d => d.V)))}");
            output.WriteLine($"  weight gap: mean {diffs.Average(d => d.D):0.000}, over 0.2: {diffs.Count(d => d.D > 0.2f)}, over 0.5: {diffs.Count(d => d.D > 0.5f)}; nearest skin mean {diffs.Average(d => d.Dist) * 1000:0.0} mm");
            foreach (var (bone, (sum, count)) in byBone.OrderByDescending(b => b.Value.Count).Take(12))
                output.WriteLine($"  {bone}: cloth minus skin total {sum:0.0}, vertices differing over 0.1: {count}");
            foreach (var band in diffs.Where(d => d.D > 0.2f).GroupBy(d => MathF.Round(mesh.Positions[d.V].Y * 20f) / 20f).OrderBy(g => g.Key))
                output.WriteLine($"  y {band.Key:0.00}: {band.Count()} vertices over 0.2, x {band.Min(d => mesh.Positions[d.V].X):0.00}..{band.Max(d => mesh.Positions[d.V].X):0.00}, z {band.Min(d => mesh.Positions[d.V].Z):0.00}..{band.Max(d => mesh.Positions[d.V].Z):0.00}");
        }
    }

    // For each PROTEUS_SINK model (split at '|') in each PROTEUS_AROUND_POSE: cloth vertices within 8 cm of the crotch that
    // sink under the nearest skin vertex (along its normal) by over 1 mm and 3 mm, the deepest, and where those sit at rest.
    [Fact]
    public void Crotch_sink()
    {
        if (Environment.GetEnvironmentVariable("PROTEUS_SINK") is not { Length: > 0 } spec) return;
        var poses = (Environment.GetEnvironmentVariable("PROTEUS_AROUND_POSE") ?? "0,0,0,0").Split('|')
            .Select(p => p.Split(',').Select(x => float.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray()).ToList();
        foreach (var pose in poses)
        foreach (var path in spec.Split('|'))
        {
            var bytes = File.ReadAllBytes(path.Trim());
            var m = ModelPartReader.Read(bytes)!;
            var rest = (float[])m.Positions.Clone();
            var a = BodyRetarget.FindCrotch([(m, ModelSkinReader.Read(bytes, null, null)!)])!.Value;
            PoseThighs([bytes], [m], pose);
            int n = m.Positions.Length / 3;
            Vector3 P(float[] s, int v) => new(s[v * 3], s[v * 3 + 1], s[v * 3 + 2]);
            var normal = new Vector3[n];
            var restNormal = new Vector3[n];
            var isSkin = new bool[n];
            var isCloth = new bool[n];
            foreach (var part in m.Parts.Where(p => p.Island < 0))
            {
                bool skin = SecondSkinWriter.IsBodySkinMaterial(part.Material), cloth = FacePoke.IsCloth(part);
                for (int t = 0; t + 2 < part.Triangles.Length; t += 3)
                {
                    int i0 = part.Triangles[t], i1 = part.Triangles[t + 1], i2 = part.Triangles[t + 2];
                    var fn = Vector3.Cross(P(m.Positions, i1) - P(m.Positions, i0), P(m.Positions, i2) - P(m.Positions, i0));
                    var rn = Vector3.Cross(P(rest, i1) - P(rest, i0), P(rest, i2) - P(rest, i0));
                    foreach (int i in new[] { i0, i1, i2 })
                    {
                        restNormal[i] += rn;
                        if (skin) { isSkin[i] = true; normal[i] += fn; }
                        if (cloth) isCloth[i] = true;
                    }
                }
            }
            var skinVs = Enumerable.Range(0, n).Where(v => isSkin[v] && Vector3.Distance(P(rest, v), a.At) < 0.14f).ToArray();
            var sunk = new List<(float Depth, Vector3 At, Vector3 N)>();
            int cloths = 0;
            for (int v = 0; v < n; v++)
            {
                if (!isCloth[v] || Vector3.Distance(P(rest, v), a.At) > 0.08f) continue;
                cloths++;
                var c = P(m.Positions, v);
                int s = skinVs.MinBy(u => Vector3.DistanceSquared(P(m.Positions, u), c));
                float d = Vector3.Dot(c - P(m.Positions, s), Vector3.Normalize(normal[s]));
                if (d < -0.001f) sunk.Add((-d, P(rest, v) - a.At, Vector3.Normalize(restNormal[v])));
            }
            string where = sunk.Count == 0 ? "" : $"; rest offsets from the crotch x {sunk.Min(s => s.At.X) * 1000:0}..{sunk.Max(s => s.At.X) * 1000:0}, "
                + $"y {sunk.Min(s => s.At.Y) * 1000:0}..{sunk.Max(s => s.At.Y) * 1000:0}, z {sunk.Min(s => s.At.Z) * 1000:0}..{sunk.Max(s => s.At.Z) * 1000:0} mm; "
                + $"normals forward {string.Join(" ", sunk.OrderBy(s => s.N.Z).Select(s => $"{s.N.Z:0.0}/{s.N.Y:0.0}"))}";
            // Edge stretch near the crotch, cloth and skin: the worst and the 95th percentile, posed over rest.
            string Stretch(bool cloth)
            {
                var r = new List<float>();
                foreach (var part in m.Parts.Where(p => p.Island < 0 && (cloth ? FacePoke.IsCloth(p) : SecondSkinWriter.IsBodySkinMaterial(p.Material))))
                    for (int t = 0; t + 2 < part.Triangles.Length; t += 3)
                        for (int e = 0; e < 3; e++)
                        {
                            int u = part.Triangles[t + e], w = part.Triangles[t + (e + 1) % 3];
                            if (Vector3.Distance(P(rest, u), a.At) > 0.05f) continue;
                            float l0 = Vector3.Distance(P(rest, u), P(rest, w));
                            if (l0 > 1e-5f) r.Add(Vector3.Distance(P(m.Positions, u), P(m.Positions, w)) / l0);
                        }
                r.Sort();
                return r.Count == 0 ? "-" : $"{r[(int)(r.Count * 0.95f)]:0.00}/{r[^1]:0.00}";
            }
            output.WriteLine($"  stretch p95/max within 5 cm: cloth {Stretch(true)}, skin {Stretch(false)}");
            output.WriteLine($"pose {string.Join(",", pose)} {Path.GetFileName(Path.GetDirectoryName(path))}: {cloths} cloth pts, "
                             + $"{sunk.Count} sunk >1 mm, {sunk.Count(s => s.Depth > 0.003f)} >3 mm, deepest {(sunk.Count > 0 ? sunk.Max(s => s.Depth) * 1000 : 0):0.0} mm{where}");
        }
    }

    /// <summary>Thighs turned at hip joints guessed from the crotch (9 cm out, 8 cm up, scaled), rigid legs, linear
    /// skinning: forward flexion and outward spread per side, in degrees. Positions are replaced in place.</summary>
    private static string PoseThighs(List<byte[]> bytes, List<ModelParts> models, float[] pose)
    {
        var skins = bytes.Select(b => ModelSkinReader.Read(b, null, null)!).ToList();
        var a = BodyRetarget.FindCrotch([.. models.Select((m, i) => (m, skins[i]))]) ?? throw new InvalidOperationException("no crotch");
        float k = a.Scale;
        Matrix4x4 Turn(int side, float fwd, float spread)
        {
            var pivot = new Vector3(a.MidX + side * 0.09f * k, a.Y + 0.08f * k, a.At.Z);
            var r = Matrix4x4.CreateRotationX(-fwd * MathF.PI / 180f) * Matrix4x4.CreateRotationZ(side * spread * MathF.PI / 180f);
            return Matrix4x4.CreateTranslation(-pivot) * r * Matrix4x4.CreateTranslation(pivot);
        }
        var left = Turn(1, pose[0], pose[1]);
        var right = Turn(-1, pose[2], pose[3]);
        for (int i = 0; i < models.Count; i++)
        {
            var (m, s) = (models[i], skins[i]);
            int K = XivLiveMesh.SkinnedMesh.MaxInfluences;
            for (int v = 0; v < Math.Min(s.VertexCount, m.Positions.Length / 3); v++)
            {
                var p = new Vector3(m.Positions[v * 3], m.Positions[v * 3 + 1], m.Positions[v * 3 + 2]);
                var q = Vector3.Zero;
                float total = 0f;
                for (int j = 0; j < K; j++)
                {
                    float w = s.BoneWeights[v * K + j];
                    if (w <= 0f) continue;
                    string bone = s.BoneNames[s.BoneIndices[v * K + j]];
                    int side = BodyRetarget.IsLegBone(bone) ? BodyRetarget.BoneSide(bone) : 0;
                    q += w * (side > 0 ? Vector3.Transform(p, left) : side < 0 ? Vector3.Transform(p, right) : p);
                    total += w;
                }
                if (total <= 0f) continue;
                q /= total;
                (m.Positions[v * 3], m.Positions[v * 3 + 1], m.Positions[v * 3 + 2]) = (q.X, q.Y, q.Z);
            }
        }
        return $"crotch at y {a.Y:0.000}, x {a.MidX:0.000}, z {a.At.Z:0.000}";
    }

    private static IEnumerable<string> LostBonesNames(XivLiveMesh.SkinnedMesh mesh, IEnumerable<int> vs)
        => BodyRetarget.WeightedBones(mesh, vs).OrderBy(b => b, StringComparer.Ordinal);

    private static (float[] Depth, int[] Id, List<(ModelParts Model, ModelPart Part, int Tri)> Ids) Draw(List<ModelParts> models, float angle,
        Func<ModelPart, bool>? only = null)
    {
        float a = angle * MathF.PI / 180f;
        var toCamera = new Vector3(MathF.Sin(a), 0f, MathF.Cos(a));
        var right = new Vector3(MathF.Cos(a), 0f, -MathF.Sin(a));
        var depth = new float[Size * Size];
        var id = new int[Size * Size];
        Array.Fill(depth, float.NegativeInfinity);
        Array.Fill(id, -1);
        var list = new List<(ModelParts, ModelPart, int)>();
        var s = new Vector3[3];
        foreach (var m in models)
        foreach (var part in m.Parts.Where(p => p.Island < 0 && (only is null || only(p))))
        for (int t = 0; t + 2 < part.Triangles.Length; t += 3)
        {
            for (int k = 0; k < 3; k++)
            {
                int vi = part.Triangles[t + k];
                var q = new Vector3(m.Positions[vi * 3], m.Positions[vi * 3 + 1], m.Positions[vi * 3 + 2]);
                s[k] = new Vector3((Vector3.Dot(q, right) / Half + 1f) * 0.5f * Size,
                                   (1f - ((q.Y - CentreY) / Half + 1f) * 0.5f) * Size, Vector3.Dot(q, toCamera));
            }
            list.Add((m, part, t / 3));
            int idx = list.Count - 1;
            int minX = Math.Max(0, (int)MathF.Floor(MathF.Min(s[0].X, MathF.Min(s[1].X, s[2].X))));
            int maxX = Math.Min(Size - 1, (int)MathF.Ceiling(MathF.Max(s[0].X, MathF.Max(s[1].X, s[2].X))));
            int minY = Math.Max(0, (int)MathF.Floor(MathF.Min(s[0].Y, MathF.Min(s[1].Y, s[2].Y))));
            int maxY = Math.Min(Size - 1, (int)MathF.Ceiling(MathF.Max(s[0].Y, MathF.Max(s[1].Y, s[2].Y))));
            float area = (s[1].X - s[0].X) * (s[2].Y - s[0].Y) - (s[2].X - s[0].X) * (s[1].Y - s[0].Y);
            if (MathF.Abs(area) < 1e-9f) continue;
            for (int y = minY; y <= maxY; y++)
            for (int x = minX; x <= maxX; x++)
            {
                float px = x + 0.5f, py = y + 0.5f;
                float w0 = ((s[1].X - px) * (s[2].Y - py) - (s[2].X - px) * (s[1].Y - py)) / area;
                float w1 = ((s[2].X - px) * (s[0].Y - py) - (s[0].X - px) * (s[2].Y - py)) / area;
                float w2 = 1f - w0 - w1;
                if (w0 < 0f || w1 < 0f || w2 < 0f) continue;
                float z = w0 * s[0].Z + w1 * s[1].Z + w2 * s[2].Z;
                int i = y * Size + x;
                if (z <= depth[i]) continue;
                depth[i] = z;
                id[i] = idx;
            }
        }
        return (depth, id, list);
    }
}
