using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace Proteus.Services;

/// <summary>
/// A band or rigid detail between skin vertices can sink without a skin vertex crossing its faces.
/// Check the skin triangle under each cloth point too. Where a cup spans a cutout the nearest
/// triangle may be on the opposite rim, so only the forward check applies to that cup.
/// </summary>
internal static class VariantClearance
{
    private static Vector3 Point(ModelParts m, int v)
        => new(m.Positions[3 * v], m.Positions[3 * v + 1], m.Positions[3 * v + 2]);

    // A deep correction on one corner can turn over the short edge next to it. Let the
    // shallower corner follow, using the same slope limit as the cloth push-out.
    internal static Vector3 Follow(ModelParts model, int v, int neighbour, Vector3 move, Vector3 other)
    {
        if (other.LengthSquared() <= move.LengthSquared()) return move;
        float limit = Vector3.Distance(Point(model, v), Point(model, neighbour)) * BodyRetarget.PushSlope;
        float gap = Vector3.Distance(move, other);
        if (gap <= limit) return move;
        var eased = Vector3.Lerp(other, move, limit / gap);
        return eased.LengthSquared() > move.LengthSquared() ? eased : move;
    }

    // Keep a tenth of each skin face's signed area in the author's plane. The gradients
    // share the smallest correction across its free corners, tangent to that plane.
    internal static bool KeepFacing(ModelParts source, ModelParts current, Vector3[] press, HashSet<int> fixedVertices)
    {
        Vector3 After(int v) => Point(current, v) + press[v];
        static bool Skin(ModelPart p) => p.Island < 0 && SecondSkinWriter.IsBodySkinMaterial(p.Material);

        bool needsAnotherPass = false;
        // A rebuild can drop a body accessory, shifting the vertex numbers of later meshes.
        foreach (var (was, part) in source.Parts.Where(Skin).Zip(current.Parts.Where(Skin)))
        {
            if (was.Triangles.Length != part.Triangles.Length) continue;
            for (int t = 0; t + 2 < part.Triangles.Length; t += 3)
            {
                int a = part.Triangles[t], b = part.Triangles[t + 1], c = part.Triangles[t + 2];
                if (press[a] == press[b] && press[b] == press[c]) continue;
                var p = Point(source, was.Triangles[t]);
                var n = Vector3.Cross(Point(source, was.Triangles[t + 1]) - p, Point(source, was.Triangles[t + 2]) - p);
                var ab = After(b) - After(a);
                var ac = After(c) - After(a);
                float area = Vector3.Dot(n, Vector3.Cross(ab, ac));
                float target = 0.1f * n.LengthSquared();
                float need = target - area;
                if (need <= 0f) continue;

                var db = Vector3.Cross(ac, n);
                var dc = Vector3.Cross(n, ab);
                var da = -(db + dc);
                if (fixedVertices.Contains(a)) da = default;
                if (fixedVertices.Contains(b)) db = default;
                if (fixedVertices.Contains(c)) dc = default;
                float total = da.LengthSquared() + db.LengthSquared() + dc.LengthSquared();
                // A nearly collapsed triangle can have almost no gradient. Bound the correction
                // by the largest move that caused the fold, including deep presses over the chest.
                if (total <= 0f) continue;
                float most = MathF.Max(press[a].LengthSquared(), MathF.Max(press[b].LengthSquared(), press[c].LengthSquared()));
                float step = MathF.Min(need / total, MathF.Sqrt(most / total));
                if (!float.IsFinite(step)) continue;
                // A later face can move a corner already checked. Leave a positive margin
                // so the last such move cannot tip an almost edge-on sliver backwards.
                needsAnotherPass |= area < target / 2;
                press[a] += step * da;
                press[b] += step * db;
                press[c] += step * dc;
            }
        }
        return needsAnotherPass;
    }

    internal static float Measure(ModelParts model, BodyRetarget.SkinVariants variants, Vector3[]? press = null)
    {
        var skin = new BodySurface(model, BodySurface.CellFor(BodyRetarget.MeanEdgeOf(model)));
        var cloth = BodyRetarget.Without(model, variants.Cutout ? variants.Covered : null).Parts
            .Where(FacePoke.IsCloth)
            .SelectMany(p => p.Triangles).Distinct();
        float threshold = variants.Cutout ? BodyRetarget.Clearance : SkinPress.FineFloor;
        float deepest = 0f;
        foreach (int v in cloth)
        {
            var p = skin.PositionOf(v);
            if (!skin.Nearest(p, FacePoke.Reach, out var hit)) continue;
            float depth = Vector3.Dot(hit.Point - p, hit.Normal);
            if (depth < threshold) continue;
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
