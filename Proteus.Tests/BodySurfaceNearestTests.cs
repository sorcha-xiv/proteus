using System;
using System.Collections.Generic;
using System.Numerics;
using Proteus.Services;
using Xunit;

namespace Proteus.Tests;

/// <summary>
/// <see cref="BodySurface.Nearest"/> against measuring every triangle: the search stops at the ring of cells its best
/// landing rules the rest out from, and passes over triangles by their boxes, and neither may cost it the nearest.
/// </summary>
public class BodySurfaceNearestTests
{
    [Fact]
    public void The_nearest_landing_is_as_near_as_any_triangle_measured_one_by_one()
    {
        // A bumpy sheet of skin 0.23 m across, 24 x 24 points 10 mm apart, on cells of 10 mm.
        const int side = 24;
        const float reach = 0.03f;
        var random = new Random(20261219);
        var pos = new float[side * side * 3];
        for (int y = 0; y < side; y++)
        for (int x = 0; x < side; x++)
        {
            int v = (y * side + x) * 3;
            pos[v] = x * 0.01f;
            pos[v + 1] = y * 0.01f;
            pos[v + 2] = (float)random.NextDouble() * 0.02f;
        }
        var tris = new List<int>();
        for (int y = 0; y + 1 < side; y++)
        for (int x = 0; x + 1 < side; x++)
        {
            int a = y * side + x, b = a + 1, c = a + side, d = c + 1;
            tris.AddRange([a, b, d, a, d, c]);
        }
        var body = new BodySurface(SkinlessTargetTests.Model(pos, [(SkinlessTargetTests.Skin, tris.ToArray(), 0u)], []), 0.01f);
        Vector3 At(int v) => new(pos[v * 3], pos[v * 3 + 1], pos[v * 3 + 2]);

        int landed = 0;
        for (int q = 0; q < 4000; q++)
        {
            // In and around the sheet, out past the reach on every side.
            var p = new Vector3((float)random.NextDouble() * 0.33f - 0.05f, (float)random.NextDouble() * 0.33f - 0.05f,
                                (float)random.NextDouble() * 0.12f - 0.05f);
            float best = reach * reach;
            bool any = false;
            for (int t = 0; t < tris.Count; t += 3)
            {
                var on = BrushTransfer.ClosestOnTriangle(p, At(tris[t]), At(tris[t + 1]), At(tris[t + 2]), out _, out _, out _);
                float d2 = Vector3.DistanceSquared(p, on);
                if (!(d2 < best)) continue;
                best = d2;
                any = true;
            }
            Assert.Equal(any, body.Nearest(p, reach, out var hit));
            if (!any) continue;
            landed++;
            Assert.Equal(MathF.Sqrt(best), hit.Distance);
        }
        // Landings and misses were both tried.
        Assert.InRange(landed, 1000, 3900);
    }
}
