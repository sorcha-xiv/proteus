using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace Proteus.Services;

/// <summary>
/// A rigid detail between skin vertices can sink into the torso without a single skin vertex crossing
/// its faces. Look in the other direction too, at the skin triangle under each point of the detail.
/// Both torsos wear these details. Leave out the cup itself, which spans an intentional hole in one.
/// </summary>
internal static class TorsoClearance
{
    internal static float Measure(ModelParts torso, IReadOnlySet<string> cup, Vector3[]? press = null)
    {
        var skin = new BodySurface(torso, BodySurface.CellFor(BodyRetarget.MeanEdgeOf(torso)));
        var cloth = BodyRetarget.Without(torso, cup).Parts
            .Where(FacePoke.IsCloth)
            .SelectMany(p => p.Triangles).Distinct();
        float deepest = 0f;
        foreach (int v in cloth)
        {
            var p = skin.PositionOf(v);
            if (!skin.Nearest(p, FacePoke.Reach, out var hit)) continue;
            float depth = Vector3.Dot(hit.Point - p, hit.Normal);
            if (depth < BodyRetarget.Clearance) continue;
            deepest = MathF.Max(deepest, depth);
            if (press == null) continue;
            // Measure depth along the shading normal, but move toward the detail. In a fold the normal
            // can point along the adjacent triangle, deepening the fold without clearing the detail.
            var move = Vector3.Normalize(p - hit.Point) * (depth + SkinPress.Margin);
            Push(hit.A);
            Push(hit.B);
            Push(hit.C);

            void Push(int i)
            {
                if (move.LengthSquared() > press[i].LengthSquared()) press[i] = move;
            }
        }
        return deepest;
    }
}
