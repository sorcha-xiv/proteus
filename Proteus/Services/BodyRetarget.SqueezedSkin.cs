using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace Proteus.Services;

internal static partial class BodyRetarget
{
    /// <summary>
    /// A garment's own skin where its author squeezed it out of the old body's shape, and where each of its points lands on
    /// the new body: the point with the same texture coordinate, which a point keeps however far it was squeezed.
    /// <para/>
    /// Cloth otherwise follows the old body's nearest skin. The bra of "Cowkini" squeezes the breast by up to 17 mm, so its
    /// cups' edges lie well inside the old body, where the nearest skin flips from one side of the nipple to the other, and a
    /// sheet of it copied from that body follows the nipple's own change of shape. Edge points 3 mm apart landed 13 to 20 mm
    /// apart on RueXB+'s Puffy+Buff, a tooth in the outline. Carried with the skin its author drew under it, the cloth covers the
    /// same part of the new breast, and the edge runs as made.
    /// <para/>
    /// Only for skin known to be squeezed (see <see cref="SingleRefit.Run"/>). A garment made on another size, or another
    /// body, than the one read has its skin as far off, and following that stretches the pieces between the cups and dents
    /// the cups: the tops of "Rising Star" and "Creme Set".
    /// </summary>
    internal sealed class SqueezedSkin
    {
        /// <summary>Skin this near its place on the old body (2 mm) is not squeezed: the nearest skin is the same skin. It
        /// counts in full from <see cref="SqueezedFull"/>, so cloth across the border gets no step.</summary>
        internal const float SqueezedFrom = 0.002f;

        /// <inheritdoc cref="SqueezedFrom"/>
        internal const float SqueezedFull = 0.006f;

        /// <summary>A garment counts as squeezed once some of its skin lies this far from its place on the old body (8 mm).
        /// With less the nearest skin is still about the same skin, and cloth follows it with fewer creases.</summary>
        internal const float SqueezedGarment = 0.008f;

        private readonly BodySurface surface;
        private readonly IReadOnlyList<Vector3?> moves;
        private readonly float[] squeezed;
        private readonly Vector3[] made, landed;

        private SqueezedSkin(BodySurface surface, IReadOnlyList<Vector3?> moves, float[] squeezed, Vector3[] made, Vector3[] landed)
            => (this.surface, this.moves, this.squeezed, this.made, this.landed) = (surface, moves, squeezed, made, landed);

        /// <summary>From each vertex of the garment's skin back to its place on the old body; null when none is squeezed, or
        /// when the garment's skin is not in the old body's texture layout.</summary>
        /// <param name="garmentUv">The garment's UVs, in the order of its positions (<see cref="Uv"/>).</param>
        /// <param name="bodyUv">The same of the old body, <paramref name="body"/>.</param>
        public static IReadOnlyList<Vector3?>? Back(ModelParts garment, float[] garmentUv, ModelParts body, float[] bodyUv)
            => UvAtlasCorrespondence.TryBuild(garment, garmentUv, body, bodyUv, "garment", out var onBody, out _, out _, projectSlivers: true)
               && onBody!.Field.Any(back => back is { } d && d.Length() > SqueezedGarment) ? onBody.Field : null;

        /// <param name="back">What <see cref="Back"/> read.</param>
        /// <param name="source">The old bodies with their moves onto the new ones.</param>
        public static SqueezedSkin Of(ModelParts garment, IReadOnlyList<Vector3?> back, SourceBody source)
        {
            var moves = new Vector3?[garment.Positions.Length / 3];
            var squeezed = new float[moves.Length];
            for (int v = 0; v < moves.Length; v++)
            {
                if (back[v] is not { } home) continue;
                var at = new Vector3(garment.Positions[v * 3], garment.Positions[v * 3 + 1], garment.Positions[v * 3 + 2]);
                if (!source.TryNearest(at + home, SqueezedFrom, out var move, out _)) continue;
                moves[v] = home + move;
                squeezed[v] = MeshMath.Smoothstep((home.Length() - SqueezedFrom) / (SqueezedFull - SqueezedFrom));
            }
            var eased = SourceBody.Eased(garment, SourceBody.Whole(garment, moves));
            return new SqueezedSkin(new BodySurface(garment, BodySurface.CellFor(MeanEdgeOf(garment))), eased, squeezed,
                                    Normals(garment, null), Normals(garment, eased));
        }

        /// <summary>The garment's skin's own normals, as made or where <paramref name="moves"/> lands it: read off its faces
        /// both times, so the two differ by how the skin turns and not by the author's shading.</summary>
        private static Vector3[] Normals(ModelParts garment, IReadOnlyList<Vector3?>? moves)
        {
            var normals = new Vector3[garment.Positions.Length / 3];
            var welded = new Dictionary<(int, int, int), Vector3>();
            Vector3 Made(int v) => new(garment.Positions[v * 3], garment.Positions[v * 3 + 1], garment.Positions[v * 3 + 2]);
            Vector3 At(int v) => Made(v) + (moves?[v] ?? Vector3.Zero);
            (int, int, int) Key(int v) => MeshMath.PositionKey(ToVec(Made(v)), SnapPerMetre);
            foreach (var part in garment.Parts)
            {
                if (part.Island >= 0 || !SecondSkinWriter.IsBodySkinMaterial(part.Material)) continue;
                for (int t = 0; t + 2 < part.Triangles.Length; t += 3)
                {
                    int a = part.Triangles[t], b = part.Triangles[t + 1], c = part.Triangles[t + 2];
                    var face = Vector3.Cross(At(b) - At(a), At(c) - At(a));
                    foreach (int v in (int[])[a, b, c]) welded[Key(v)] = welded.GetValueOrDefault(Key(v)) + face;
                }
            }
            for (int v = 0; v < normals.Length; v++)
                if (welded.TryGetValue(Key(v), out var sum) && sum.LengthSquared() > 0f) normals[v] = Vector3.Normalize(sum);
            return normals;
        }

        /// <summary>The move of a point <paramref name="p"/> carried with the garment's skin nearest it, turning as that skin
        /// turns, and how much of it to take: less where that skin is hardly squeezed, and further off it, as in
        /// <see cref="FollowLaidSkin"/>. False for none.</summary>
        public bool TryMove(Vector3 p, out Vector3 move, out float share)
        {
            (move, share) = (default, 0f);
            if (!surface.Nearest(p, FollowReach, out var hit)
                || moves[hit.A] is not { } a || moves[hit.B] is not { } b || moves[hit.C] is not { } c) return false;
            var off = p - hit.Point;
            Vector3 Across(Vector3[] n) => n[hit.A] * hit.U + n[hit.B] * hit.V + n[hit.C] * hit.W;
            move = a * hit.U + b * hit.V + c * hit.W + Turned(off, Across(made), Across(landed)) - off;
            share = (squeezed[hit.A] * hit.U + squeezed[hit.B] * hit.V + squeezed[hit.C] * hit.W)
                    * (1f - MeshMath.Smoothstep((hit.Distance - FollowFull) / (FollowReach - FollowFull)));
            return share > 0f;
        }

        /// <summary><paramref name="off"/> turned as far as it takes <paramref name="from"/> onto <paramref name="to"/>, the
        /// short way; as it was where either has no direction or they oppose.</summary>
        private static Vector3 Turned(Vector3 off, Vector3 from, Vector3 to)
        {
            float size = MathF.Sqrt(from.LengthSquared() * to.LengthSquared());
            float dot = Vector3.Dot(from, to) + size;
            if (!(dot > size * 1e-3f)) return off;
            return Vector3.Transform(off, Quaternion.Normalize(new Quaternion(Vector3.Cross(from, to), dot)));
        }
    }
}
