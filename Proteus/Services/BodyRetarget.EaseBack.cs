using System;
using System.Collections.Generic;
using System.Numerics;
using Vec3 = Proteus.Services.SecondSkinWriter.Vec3;

namespace Proteus.Services;

/// <summary>
/// Cloth the push-out carried further off the new body than its author had it. The push clears the cloth inside the skin,
/// and its settling moves the clear cloth around that along with it, round after round: an armhole made 3 mm off the
/// body, and 6 mm off the new one, ended up 20 mm off, and a viewer looked in through it.
/// </summary>
internal static partial class BodyRetarget
{
    /// <summary>How far cloth may end over the distance it is eased back to before it goes back (10 mm): nearer, no viewer
    /// looks in past it, and moving it only trades one small fault for another.</summary>
    internal const float EaseOverDefault = 0.01f;

    /// <summary>
    /// Takes back, along the way it came, the part of each point's push that left it further off the drawn skin than both
    /// its author and the refit before the push had it, by <see cref="EaseOverDefault"/> or more. A point inside the skin before stays at the clearance or further,
    /// and no point keeps less of its push than its neighbours' allows at the push's own slope (<see cref="PushSlope"/>).
    /// </summary>
    /// <param name="cloth">The points the push may have moved.</param>
    /// <param name="start">Where the push found every point.</param>
    /// <returns>How many points moved back.</returns>
    private static int EaseBack(Sets sets, IReadOnlyList<int> cloth, TargetBody before, TargetBody after, Vec3[] start, Vec3[] nodeDelta)
    {
        Vector3 Way(int n) => ToVector(nodeDelta[n]) - ToVector(start[n]);
        float Off(int n, Vector3 way)
        {
            var p = Placed(sets, start, n) + way;
            return after.Deepest(p, AuthoredProbeRange, out var hit) ? Vector3.Dot(p - hit.Point, hit.Normal) : float.NaN;
        }

        var ways = new Dictionary<int, Vector3>();
        var least = new Dictionary<int, float>();   // how far off the skin each stays
        var keeps = new Dictionary<int, float>();   // how much of its way, in metres
        foreach (int n in cloth)
        {
            var way = Way(n);
            float length = way.Length();
            if (length < 1e-6f) continue;
            ways[n] = way;
            keeps[n] = length;
            var made = ToVector(sets.NodeAt[n]);
            if (!before.Nearest(made, AuthoredProbeRange, out var on, out _, out _)) continue;
            float was = Off(n, default), now = Off(n, way);
            if (float.IsNaN(was) || float.IsNaN(now)) continue;
            least[n] = MathF.Max(MathF.Max(was, Clearance), Vector3.Dot(made - on.Point, on.Normal));
            if (now < least[n] + Tuned.EaseOver) continue;
            // The shortest part of the way, to a sixteenth, that ends as far off as it should.
            for (int part = 0; part < 16; part++)
                if (Off(n, way * (part / 16f)) >= least[n]) { keeps[n] = length * part / 16f; break; }
        }

        float step = MathF.Max(sets.MeanEdge, 1e-6f) * PushSlope;
        for (bool changed = true; changed;)
        {
            changed = false;
            foreach (var (n, way) in ways)
            {
                float keep = keeps[n];
                foreach (int m in sets.Adj[n]) keep = MathF.Max(keep, keeps.GetValueOrDefault(m) - step);
                keep = MathF.Min(keep, way.Length());
                if (keep <= keeps[n] + 1e-6f) continue;
                keeps[n] = keep;
                changed = true;
            }
        }

        int eased = 0;
        foreach (var (n, way) in ways)
        {
            float length = way.Length();
            if (keeps[n] >= length - 1e-6f) continue;
            nodeDelta[n] = ToVec(ToVector(start[n]) + way * (keeps[n] / length));
            eased++;
        }
        return eased;
    }
}
