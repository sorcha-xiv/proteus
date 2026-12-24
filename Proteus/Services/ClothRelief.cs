using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace Proteus.Services;

using static Proteus.Services.SecondSkinWriter;

/// <summary>
/// Cloth over a nipple laid back on the breast's own curve, as worn cloth spans it. A fit can hold a nipple's shape in
/// three places: over the new body's nipple; where the refit carried the shape its author had drawn over the old body's,
/// which a garment that lifts the breast leaves elsewhere; and where the old and new nipples pull the cloth between them
/// into a lump its author never had. "Bnuuy Suit" shows all three onto RueXB+ Puffy+Buff, up to 9.5 mm proud. So the shapes
/// are read off the finished cloth itself.
/// <para/>
/// All the cloth at a place moves by the same amount, so layers keep their order, and the skin behind it as far as it has
/// to stay behind.
/// </summary>
internal sealed class ClothRelief
{
    /// <summary>How far each edge of a breast's view lies from its middle (100 mm): a ring round the furthest spot fits.</summary>
    private const float Half = 0.1f;
    private const float Pixel = 2f * Half / ClothView.Size;

    /// <summary>How far from the new body's tip a shape is looked for (60 mm), and how finely (3 mm).</summary>
    private const float SearchReach = 0.06f, SearchStep = 0.003f;

    /// <summary>A shape this near a tip is that nipple's (35 mm: RueXB+ Puffy's areola and the slope round it), and this near
    /// where the author's went, theirs (12 mm).</summary>
    private const float TipReach = 0.035f, CarriedReach = 0.012f;

    /// <summary>How far down the author's nipple is looked at from (35 degrees): a garment that lifts the breast leaves it
    /// on the slope above the new one, 63 mm up onto RueXB+ Puffy+Buff, too steep to read from the front.</summary>
    private const float Slope = 35f;

    /// <summary>The ring the breast's curve is read from: outside RueXB+ Puffy's areola, whose rise ends 22 mm out. Cloth is
    /// laid on the curve in full inside it, less and less across it, and not at all past it.</summary>
    private const float RingInner = 0.022f, RingOuter = 0.036f;

    /// <summary>The disc whose mean height above the curve is the relief (4 mm), which cloth must cover whole.</summary>
    private const float Spot = 0.004f;

    /// <summary>The share of the ring cloth must cover (30%): a low neckline can run close by a nipple, but a strap across a
    /// bare breast, 17% of the ring at 15 mm wide, stands out of it by its own thickness.</summary>
    private const float RingCover = 0.3f;

    /// <summary>The least relief worth laying flat (0.75 mm), and the least a lump must stand past its author's (1.5 mm).</summary>
    private const float Floor = 7.5e-4f, LumpFloor = 1.5e-3f;

    /// <summary>How well the curve must fit its ring (2.5 mm): past it the ring holds a fold or a trim, not the breast.</summary>
    private const float RingFit = 0.0025f;

    /// <summary>The same for the author's garment (4 mm), which is only compared with: on a smaller breast the ring runs over
    /// more of its edges.</summary>
    private const float MadeRingFit = 0.004f;

    /// <summary>The steepest a spot may lie to the view (50 degrees): past it, moving along the view shears the cloth.</summary>
    private const float Steepest = 1.2f;

    /// <summary>How far behind the tip cloth or skin still belongs to the front of the breast (80 mm).</summary>
    private const float Behind = 0.08f;

    /// <summary>The blur on the height moved (1.5 mm), which keeps a seam's or a stitch's own relief.</summary>
    private const float Blur = 0.0015f;

    /// <summary>How far behind the cloth skin has to stay (0.5 mm), as the press leaves it.</summary>
    private const float Margin = SkinPress.Margin;

    /// <summary>How far past the cloth's edge the bare skin still goes in with it (12 mm), less the further off.</summary>
    private const float EdgeReach = 0.012f;

    /// <summary>Shapes laid flat per view at most (12).</summary>
    private const int Rounds = 12;

    /// <summary>How near a spot cloth points are the cloth of that spot (6 mm).</summary>
    private const float Same = 0.006f;

    /// <summary>Corners at one place whose stored normals lie within 60 degrees are shaded as one surface.</summary>
    private const float Smooth = 0.5f;

    private readonly ModelParts made;
    private readonly ModelParts fit;
    private readonly (int Made, int Fit)[] cloth;
    private readonly bool[] skin;
    private readonly float[] share;
    private readonly List<Found> laid = [];
    private readonly Action<string>? log;

    private ClothRelief(ModelParts made, ModelParts fit, Action<string>? log)
    {
        (this.made, this.fit, this.log) = (made, fit, log);
        skin = new bool[fit.Positions.Length / 3];
        share = new float[skin.Length];
        foreach (int v in fit.Parts.Where(p => p.Island < 0 && IsBodySkinMaterial(p.Material)).SelectMany(p => p.Triangles)) skin[v] = true;
        // The refit keeps every piece of cloth, its order and its triangles, though the new body's skin shifts their numbers.
        cloth = [.. made.Parts.Where(FacePoke.IsCloth).Zip(fit.Parts.Where(FacePoke.IsCloth))
            .Where(p => p.First.Triangles.Length == p.Second.Triangles.Length)
            .SelectMany(p => p.First.Triangles.Zip(p.Second.Triangles)).Distinct()];
    }

    /// <summary>A shape found in cloth: where in the view, where on the body, its mean height above the breast's curve, and
    /// the curve.</summary>
    private readonly record struct Found(float U, float V, Vector3 At, float Height, double[] Curve);

    /// <summary>The model with the nipple shapes in its cloth laid flat, and where they were; null when it holds none, or
    /// cannot be written.</summary>
    /// <param name="made">The garment as its author made it, on the old body.</param>
    /// <param name="oldTips">The old body's nipple tips.</param>
    /// <param name="tips">The new body's.</param>
    /// <param name="bare">Tags of parts drawn only with the cloth off, which keep their shape; null for none.</param>
    internal static (byte[] Model, IReadOnlyList<Vector3> Spots)? Flatten(byte[] model, ModelParts made, IReadOnlyList<Vector3> oldTips,
        IReadOnlyList<Vector3> tips, IReadOnlySet<string>? bare = null, Action<string>? log = null)
    {
        if (ModelPartReader.Read(model) is not { } read) return null;
        var before = BodyRetarget.Without(read, bare);
        var relief = new ClothRelief(BodyRetarget.Without(made, bare), Copy(before), log);
        foreach (var tip in tips)
        {
            var old = oldTips.Where(t => t.X * tip.X > 0f).ToList();
            foreach (var carried in old.Select(relief.Carried).OfType<Vector3>().ToList())
                relief.Flatten(carried, Slope, CarriedReach, _ => "the old body's nipple");
            relief.Flatten(tip, 0f, SearchReach, found => relief.Whose(found, old));
        }
        if (relief.share.All(s => s == 0f)) return null;

        var delta = new Vec3[relief.share.Length];
        for (int v = 0; v < delta.Length; v++)
        {
            var d = ClothView.At(relief.fit, v) - ClothView.At(before, v);
            delta[v] = new Vec3(d.X, d.Y, d.Z);
        }
        try
        {
            return (MeshVolumeService.Inflate(model, new RetargetEdit(before.MeshSpans, delta, relief.Normals())).Model,
                    [.. relief.laid.Select(l => l.At)]);
        }
        catch (ModelAttributeWriter.ModelEditException ex)
        {
            log?.Invoke($"cloth relief: left as it was: {ex.Message}");
            return null;
        }
    }

    private static ModelParts Copy(ModelParts parts) => new()
    {
        Positions = (float[])parts.Positions.Clone(),
        Normals = parts.Normals,
        MeshSpans = parts.MeshSpans,
        Parts = parts.Parts,
        AttributeNames = parts.AttributeNames,
        Min = parts.Min,
        Max = parts.Max,
        ShatteredSubmeshes = parts.ShatteredSubmeshes,
    };

    /// <summary>Lays flat every shape within reach of a place that is a nipple's, proudest first.</summary>
    /// <param name="whose">What a shape is; null for one that stays.</param>
    private void Flatten(Vector3 middle, float pitch, float reach, Func<Found, string?> whose)
    {
        for (int round = 0; round < Rounds; round++)
        {
            var sheets = new Sheets(fit, middle, pitch);
            if (sheets.Proudest(reach, f => !Held(f) && whose(f) != null) is not { } found) return;
            log?.Invoke($"cloth relief: {found.Height * 1000:0.0} mm over the breast's curve at {found.At * 1000:0}, {whose(found)}");
            Lay(sheets, found);
            laid.Add(found);
        }

        // Cloth too coarse to follow the curve stands as high after a round as before it.
        bool Held(Found f) => laid.Any(l => Vector3.Distance(l.At, f.At) < Same && f.Height >= l.Height);
    }

    private void Move(int v, Vector3 by)
    {
        fit.Positions[v * 3] += by.X;
        fit.Positions[v * 3 + 1] += by.Y;
        fit.Positions[v * 3 + 2] += by.Z;
    }

    /// <summary>A vertex's place, the same for those a seam splits.</summary>
    private (int, int, int) Key(int v)
    {
        var p = ClothView.At(fit, v) * 1e5f;
        return ((int)MathF.Round(p.X), (int)MathF.Round(p.Y), (int)MathF.Round(p.Z));
    }

    /// <summary>Where the fit has the shape the author drew over an old body's nipple; null when they drew none.</summary>
    private Vector3? Carried(Vector3 oldTip)
        => new Sheets(made, oldTip).Proudest(TipReach, _ => true) is { } drawn
            ? Across(cloth.Select(c => (ClothView.At(made, c.Made), ClothView.At(fit, c.Fit))), drawn.At) : null;

    /// <summary>What a shape in the new breast's view is: over its nipple, in cloth the author had by the old one, or prouder
    /// than anything they had there. Null for theirs, and where theirs cannot be read.</summary>
    private string? Whose(Found found, IReadOnlyList<Vector3> oldTips)
    {
        if (MathF.Sqrt(found.U * found.U + found.V * found.V) < TipReach) return "the new body's nipple";
        if (Across(cloth.Select(c => (ClothView.At(fit, c.Fit), ClothView.At(made, c.Made))), found.At) is not { } there) return null;
        var sheets = new Sheets(made, there);
        // Seen from the front: a garment that squeezes the breast has that cloth well behind the bare tip.
        if (oldTips.Any(t => new Vector2(Vector3.Dot(t - there, sheets.Camera.Right), Vector3.Dot(t - there, sheets.Camera.Up)).Length() < TipReach))
            return "by the old body's nipple";
        if (sheets.Read(0f, 0f, MadeRingFit) is null) return null;
        float authored = sheets.Proudest(CarriedReach, _ => true, MadeRingFit)?.Height ?? 0f;
        return found.Height - authored > LumpFloor ? "not its author's" : null;
    }

    /// <summary>Where one model has the cloth the other has at a place: the middle of its points there, or coarse cloth's
    /// nearest one; null without cloth in both.</summary>
    private static Vector3? Across(IEnumerable<(Vector3 From, Vector3 To)> cloth, Vector3 at)
    {
        Vector3 sum = Vector3.Zero, nearest = Vector3.Zero;
        int count = 0;
        float least = float.MaxValue;
        foreach (var (from, to) in cloth)
        {
            float off = Vector3.Distance(from, at);
            if (off < least) (least, nearest) = (off, to);
            if (off < Same) (sum, count) = (sum + to, count + 1);
        }
        return count > 0 ? sum / count : least < float.MaxValue ? nearest : null;
    }

    /// <summary>Moves the cloth round a found spot by what it stands off the curve there, and the skin it would sink
    /// into.</summary>
    private void Lay(Sheets sheets, Found found)
    {
        var camera = sheets.Camera;
        var off = sheets.Blurred(found);
        foreach (int v in fit.Parts.Where(p => p.Island < 0).SelectMany(p => p.Triangles).Distinct())
        {
            var at = ClothView.At(fit, v) - camera.Centre;
            float u = Vector3.Dot(at, camera.Right), w = Vector3.Dot(at, camera.Up), depth = Vector3.Dot(at, camera.ToCamera);
            float r = MathF.Sqrt((u - found.U) * (u - found.U) + (w - found.V) * (w - found.V));
            int x = (int)((u + Half) / Pixel), y = (int)((Half - w) / Pixel);
            if (r >= RingOuter || depth < -Behind || x < 0 || y < 0 || x >= ClothView.Size || y >= ClothView.Size) continue;
            float fade = r <= RingInner ? 1f : 1f - MeshMath.Smoothstep((r - RingInner) / (RingOuter - RingInner));
            float by = off[y * ClothView.Size + x] * fade;
            if (skin[v])
            {
                // Bare skin by a cup's edge goes in with the cup, or it would stand over the edge.
                if (sheets.NearestCloth(x, y) is not var (over, i, away)) continue;
                by = Math.Clamp(off[i] * fade - MathF.Max(0f, over - depth - Margin), 0f, MathF.Max(0f, off[i] * fade)) * (1f - away / EdgeReach);
            }
            if (by == 0f) continue;
            Move(v, camera.ToCamera * -by);
            share[v] = MathF.Max(share[v], fade);
        }
    }

    /// <summary>The normals of what was laid flat, read off its faces: the author's still shade the nipple. Zero, which
    /// leaves the stored one, wherever nothing moved.</summary>
    private Vec3[] Normals()
    {
        var faces = new Dictionary<(int, int, int), List<(int Vertex, Vector3 Face)>>();
        foreach (var part in fit.Parts.Where(p => p.Island < 0))
            for (int t = 0; t + 2 < part.Triangles.Length; t += 3)
            {
                if (share[part.Triangles[t]] == 0f && share[part.Triangles[t + 1]] == 0f && share[part.Triangles[t + 2]] == 0f) continue;
                var face = ClothView.Normal(fit, part, t / 3);
                for (int k = 0; k < 3; k++)
                {
                    var key = Key(part.Triangles[t + k]);
                    if (!faces.TryGetValue(key, out var list)) faces[key] = list = [];
                    list.Add((part.Triangles[t + k], face));
                }
            }
        var normals = new Vec3[share.Length];
        for (int v = 0; v < share.Length; v++)
        {
            if (share[v] == 0f || !faces.TryGetValue(Key(v), out var near)) continue;
            var stored = Stored(v);
            var sum = Vector3.Zero;
            foreach (var (other, face) in near)
                if (other == v || Vector3.Dot(stored, Stored(other)) > Smooth) sum += face;
            if (stored == Vector3.Zero || sum.LengthSquared() < 1e-20f) continue;
            var turned = Vector3.Lerp(stored, Vector3.Normalize(sum), share[v]);
            if (turned.LengthSquared() < 1e-6f) continue;
            turned = Vector3.Normalize(turned);
            normals[v] = new Vec3(turned.X, turned.Y, turned.Z);
        }
        return normals;

        Vector3 Stored(int v)
        {
            var n = new Vector3(fit.Normals[v * 3], fit.Normals[v * 3 + 1], fit.Normals[v * 3 + 2]);
            return n.LengthSquared() < 1e-12f ? Vector3.Zero : Vector3.Normalize(n);
        }
    }

    /// <summary>The front of a breast as heights towards the viewer, measured from its tip: the sheet of cloth furthest out,
    /// the one nearest the body, and the skin. Both sheets rise over a nipple; only the outer one over a bow or a button,
    /// and only the inner one under a loose jacket.</summary>
    private sealed class Sheets
    {
        private const int Size = ClothView.Size;
        private readonly float[] outer = new float[Size * Size];
        private readonly float[] inner = new float[Size * Size];
        private readonly float[] skin = new float[Size * Size];

        /// <summary>Looks at a breast along the way it points: a little to its own side, from above by the pitch.</summary>
        internal ClothView.Camera Camera { get; }

        internal Sheets(ModelParts model, Vector3 tip, float pitch = 0f)
        {
            Camera = new ClothView.Camera(tip, Half, MathF.Sign(tip.X) * 20f, pitch);
            Vector3 to = Camera.ToCamera, right = Camera.Right, up = Camera.Up;
            var ids = new int[Size * Size];
            Array.Fill(outer, float.NegativeInfinity);
            Array.Fill(inner, float.NegativeInfinity);
            Array.Fill(skin, float.NegativeInfinity);
            var s = new Vector3[3];
            foreach (var part in model.Parts.Where(p => p.Island < 0))
            {
                bool isCloth = FacePoke.IsCloth(part);
                if (!isCloth && !IsBodySkinMaterial(part.Material)) continue;
                for (int t = 0; t + 2 < part.Triangles.Length; t += 3)
                {
                    float back = float.MaxValue;
                    for (int k = 0; k < 3; k++)
                    {
                        var at = ClothView.At(model, part.Triangles[t + k]) - tip;
                        s[k] = new Vector3((Vector3.Dot(at, right) + Half) / Pixel, (Half - Vector3.Dot(at, up)) / Pixel, Vector3.Dot(at, to));
                        back = MathF.Min(back, s[k].Z);
                    }
                    if (back < -Behind || Vector3.Dot(ClothView.Normal(model, part, t / 3), to) <= 0f) continue;
                    ClothView.Fill(s, isCloth ? outer : skin, ids, 0);
                    if (!isCloth) continue;
                    // Fill keeps the highest: turned over, that is the sheet nearest the body.
                    for (int k = 0; k < 3; k++) s[k].Z = -s[k].Z;
                    ClothView.Fill(s, inner, ids, 0);
                }
            }
            for (int i = 0; i < inner.Length; i++)
                if (float.IsFinite(inner[i])) inner[i] = -inner[i];
        }

        /// <summary>The cloth over a pixel, or beside it within <see cref="EdgeReach"/>: how high its sheet nearest the body
        /// lies, at which pixel, and how far off that is; null where there is none.</summary>
        internal (float Height, int Pixel, float Away)? NearestCloth(int cx, int cy)
        {
            if (float.IsFinite(inner[cy * Size + cx])) return (inner[cy * Size + cx], cy * Size + cx, 0f);
            int reach = (int)(EdgeReach / Pixel), nearest = -1;
            float least = EdgeReach;
            for (int y = Math.Max(0, cy - reach); y <= Math.Min(Size - 1, cy + reach); y++)
            for (int x = Math.Max(0, cx - reach); x <= Math.Min(Size - 1, cx + reach); x++)
            {
                float away = MathF.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy)) * Pixel;
                if (away < least && float.IsFinite(inner[y * Size + x])) (least, nearest) = (away, y * Size + x);
            }
            return nearest >= 0 ? (inner[nearest], nearest, least) : null;
        }

        /// <summary>The spot within reach of the tip where all the cloth stands proudest of the curve round it, past
        /// <see cref="Floor"/>, among those <paramref name="wanted"/>.</summary>
        internal Found? Proudest(float reach, Func<Found, bool> wanted, float ringFit = RingFit)
        {
            List<Found> spots = [], refused = [];
            for (float v = -reach; v <= reach; v += SearchStep)
            for (float u = -reach; u <= reach; u += SearchStep)
                if (u * u + v * v <= reach * reach && Read(u, v, ringFit) is { } found && found.Height > Floor) spots.Add(found);
            foreach (var spot in spots.OrderByDescending(s => s.Height))
            {
                // The flank of a shape already refused is that shape.
                if (refused.Any(r => Vector3.Distance(r.At, spot.At) < RingInner)) continue;
                if (wanted(spot)) return spot;
                refused.Add(spot);
            }
            return null;
        }

        /// <summary>The curve round a spot and how far the cloth stands off it there; null where cloth does not cover the
        /// spot, or no curve fits.</summary>
        internal Found? Read(float u, float v, float ringFit)
        {
            const int step = 4;
            int reach = (int)(RingOuter / Pixel), cx = (int)((u + Half) / Pixel), cy = (int)((Half - v) / Pixel), spot = (int)(Spot / Pixel);
            if (cx - reach < 0 || cy - reach < 0 || cx + reach >= Size || cy + reach >= Size) return null;
            for (int y = cy - spot; y <= cy + spot; y++)
            for (int x = cx - spot; x <= cx + spot; x++)
                if (!float.IsFinite(inner[y * Size + x])) return null;
            List<(double U, double V, double H)> ring = [];
            int asked = 0, covered = 0;
            for (int y = cy - reach; y <= cy + reach; y += step)
            for (int x = cx - reach; x <= cx + reach; x += step)
            {
                float du = (x - cx) * Pixel, dv = (cy - y) * Pixel, r = MathF.Sqrt(du * du + dv * dv);
                int i = y * Size + x;
                bool over = float.IsFinite(inner[i]);
                if (r < RingInner || r > RingOuter) continue;
                asked++;
                if (over) covered++;
                // Past a neckline or a small cup's edge the breast itself carries the curve on.
                float h = over ? inner[i] : skin[i];
                if (float.IsFinite(h)) ring.Add((du, dv, h));
            }
            if (covered < asked * RingCover || ring.Count < asked * 0.9f || MeshMath.FitQuadric(ring) is not { } curve) return null;
            if (Math.Sqrt(curve[1] * curve[1] + curve[2] * curve[2]) > Steepest) return null;
            double error = Math.Sqrt(ring.Average(p => Math.Pow(p.H - Height(curve, (float)p.U, (float)p.V), 2)));
            if (error > ringFit) return null;

            var at = Camera.Centre + Camera.Right * u + Camera.Up * v + Camera.ToCamera * inner[cy * Size + cx];
            var found = new Found(u, v, at, 0f, curve);
            float sum = 0f;
            int pixels = 0;
            for (int y = cy - spot; y <= cy + spot; y++)
            for (int x = cx - spot; x <= cx + spot; x++)
            {
                if ((x - cx) * (x - cx) + (y - cy) * (y - cy) > spot * spot) continue;
                sum += Off(found, x, y);
                pixels++;
            }
            return found with { Height = sum / pixels };
        }

        /// <summary>How far all the cloth at a pixel stands off the curve, the same way: the sheet that stands off least.</summary>
        private float Off(Found found, int x, int y)
        {
            int i = y * Size + x;
            float curve = Height(found.Curve, x * Pixel - Half - found.U, Half - y * Pixel - found.V);
            float near = inner[i] - curve, far = outer[i] - curve;
            return near * far <= 0f ? 0f : MathF.Abs(near) < MathF.Abs(far) ? near : far;
        }

        /// <summary><see cref="Off"/> round the found spot, blurred by <see cref="Blur"/> over the pixels cloth covers, so a rim
        /// moves with the cloth beside it.</summary>
        internal float[] Blurred(Found found)
        {
            float[] off = new float[Size * Size], weight = new float[Size * Size];
            for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
                if (float.IsFinite(inner[y * Size + x]) && MathF.Abs(x * Pixel - Half - found.U) < RingOuter + 4f * Blur
                    && MathF.Abs(Half - y * Pixel - found.V) < RingOuter + 4f * Blur)
                    (off[y * Size + x], weight[y * Size + x]) = (Off(found, x, y), 1f);
            foreach (int stride in new[] { 1, Size })
                (off, weight) = (Passed(off, stride), Passed(weight, stride));
            for (int i = 0; i < off.Length; i++) off[i] = weight[i] > 1e-3f ? off[i] / weight[i] : 0f;
            return off;
        }

        /// <summary>One direction of the blur, not brought back to a weight of one.</summary>
        private static float[] Passed(float[] from, int stride)
        {
            int reach = (int)MathF.Ceiling(3f * Blur / Pixel);
            float[] weights = [.. Enumerable.Range(-reach, 2 * reach + 1).Select(k => MathF.Exp(-0.5f * k * k * Pixel * Pixel / (Blur * Blur)))];
            var to = new float[from.Length];
            for (int i = 0; i < from.Length; i++)
                for (int k = -reach; k <= reach; k++)
                    if (i + k * stride is var j && j >= 0 && j < from.Length) to[i] += from[j] * weights[k + reach];
            return to;
        }

        private static float Height(double[] q, float u, float v)
            => (float)(q[0] + q[1] * u + q[2] * v + q[3] * u * u + q[4] * u * v + q[5] * v * v);
    }
}
