using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace Proteus.Services;

/// <summary>
/// Skin through the MIDDLE of big cloth faces: a face whose corners all stand clear can still have the skin come up
/// between them, which no per-vertex measure sees. <c>Proteus.Refit --measure --face-poke</c> prints it, and the refit IPC
/// reads it over the nipples (see <see cref="SingleRefit"/>) and presses the skin it finds under the cloth (see
/// <see cref="SkinPress"/>).
/// <para/>
/// A face's outer side is read off the skin around it: the side its nearby skin's normals point to, each weighted by
/// how near it is. Only skin facing that way counts as through. Taking the outer side as the side away from the single
/// nearest skin point, as the first measure did, flipped wherever that point was a wall of a cleft or the far side of a
/// trim: on ten Rue+ mods refitted onto RueXB+ it read the cleavage, crotch and buttocks as 7-10 mm through (TASTE's
/// top 2 faces, Mentally Unstable's legs at L 43), where this reads none on TASTE and one face in Mentally Unstable's
/// crotch.
/// <para/>
/// A face whose corners all lie more than <see cref="Buried"/> under the skin is cloth the skin is drawn over, a lining
/// or a hem turned up into the thigh as its author tucked it, and is left out: Rising Star's trouser hems sit 5-6.5 mm
/// inside the thigh as made and read 6-7 mm through when counted.
/// <para/>
/// It does not see layers: skin through a lining under a shell counts, though the shell hides it in game.
/// </summary>
internal static partial class FacePoke
{
    /// <summary>Faces with no edge longer than this (15 mm) are left out: skin cannot rise far between corners so near.
    /// Read as <c>small</c> (<see cref="Through"/>), they count only up to <see cref="SmallReach"/>.</summary>
    internal const float MinEdge = 0.015f;

    /// <summary>The deepest a skin point is read through a face with no edge over <see cref="MinEdge"/> (2 mm). Skin barely
    /// through a fine mesh is real: a stocking drawn 0.4 mm over the skin shows any skin risen past it. Deeper than its own
    /// size it is another surface: a 7 mm sliver at a glove's wrist read the arm's open rim 9.8 mm through, and 5 mm faces
    /// of "Cultist - Confession"'s crotch cover read a skin point 7.4 mm off, as made and refitted alike.</summary>
    internal const float SmallReach = 0.002f;

    /// <summary>The deepest a skin point is read through a face (10 mm); past it, it is taken for another surface.</summary>
    internal const float Reach = 0.01f;

    /// <summary>The deepest a skin point is read through a face near a located nipple (25 mm, see <see cref="Through"/>):
    /// RueXB+ Puffy's nipples stand 18 mm proud, and onto a top made for Rue+ they stood 15-19 mm through its cloth.
    /// </summary>
    internal const float NippleDepth = 0.025f;

    /// <summary>How closely a skin point's normal must agree with the face's way out to count (cos ~73°): a cleft's walls
    /// face sideways, the far side of a body faces away.</summary>
    internal const float Facing = 0.3f;

    /// <summary>How closely a skin point's normal must agree with the face's way out near a located nipple (-1: not at
    /// all). RueXB+ Puffy's areola is a separate piece whose rim curls under the breast, its normals sideways and back;
    /// once the breast was pressed in, that rim stood 2-7 mm through the cloth as thin arcs that no skin point facing
    /// out showed ("[Adonis] Justice - Lotus Dust", made for Rue+, onto Puffy+Buff). No cleft lies that near a tip.</summary>
    internal const float NippleFacing = -1f;

    /// <summary>How far under the skin all three corners of a face must lie for the face to be taken as under it (1 mm):
    /// cloth laid on the skin, a hair through it, still counts.</summary>
    internal const float Buried = 0.001f;

    /// <summary>Within this barycentric share of an edge a skin point is at the face's rim, not its middle.</summary>
    private const float Inset = 0.05f;

    private const float Cell = 0.01f;

    internal readonly record struct Face(string Part, Vector3 A, Vector3 B, Vector3 C);

    /// <summary>A face the skin comes through: its part's label, its centre, and the furthest skin point's depth through
    /// it (metres).</summary>
    internal readonly record struct Poke(string Part, Vector3 Centre, float Depth);

    /// <summary>A face the skin comes through, with its way out (unit) and every skin point through it: its index in the
    /// skin list and how far through it stands (metres).</summary>
    internal sealed record FaceThrough(Face Face, Vector3 Out, IReadOnlyList<(int Skin, float Depth)> Points);

    /// <summary>Each drawn cloth submesh once, excluding skin, piercings and the body's own extras.</summary>
    internal static bool IsCloth(ModelPart part)
        => part.Island < 0 && !SecondSkinWriter.IsBodySkinMaterial(part.Material)
           && !BodyRetarget.IsBodyAdornmentMaterial(part.Material) && !BodyRetarget.IsBodyExtraMaterial(part.Material);

    internal static IEnumerable<Face> ClothOf(ModelParts model)
    {
        foreach (var part in model.Parts.Where(IsCloth))
            for (int t = 0; t + 2 < part.Triangles.Length; t += 3)
                yield return new Face(part.Label, At(model.Positions, part.Triangles[t]),
                                      At(model.Positions, part.Triangles[t + 1]), At(model.Positions, part.Triangles[t + 2]));
    }

    /// <summary>A model's own skin through its own cloth: what it draws. <paramref name="whole"/> reads each face up to its
    /// rims and <paramref name="small"/> small faces too, as <see cref="SkinPress"/> does.</summary>
    internal static List<Poke> Find(ModelParts model, bool whole = false, IReadOnlyList<Vector3>? nipples = null,
                                    bool small = false)
        => Find(ClothOf(model), SkinOf(model), whole, nipples, small);

    /// <summary>Every face of <paramref name="faces"/> with an edge over <see cref="MinEdge"/> that a skin point facing its
    /// way out comes through, between its rims, by up to <see cref="Reach"/>. <paramref name="whole"/> reads up to the
    /// rims; <paramref name="small"/> reads smaller faces too, up to <see cref="SmallReach"/>.</summary>
    internal static List<Poke> Find(IEnumerable<Face> faces, IReadOnlyList<SkinPoint> skin, bool whole = false,
                                    IReadOnlyList<Vector3>? nipples = null, bool small = false)
        => Through(faces, skin, whole, nipples, small)
           .Select(f => new Poke(f.Face.Part, (f.Face.A + f.Face.B + f.Face.C) / 3f, f.Points.Max(p => p.Depth)))
           .ToList();

    /// <summary>The faces <see cref="Find"/> reads as poked, each with every skin point through it.</summary>
    /// <param name="whole">Read each face up to its rims: what is pressed must be every place the skin shows. The middles
    /// alone miss skin rising by the rims of a band's narrow faces, or of a bra's over a nipple: on "[HS] Cultist - Not Safe
    /// For Work" onto RueXB+ the thigh stood 5.6-6.6 mm through the stocking bands and the nipples 2.6 mm through the bra,
    /// in no face's middle. Small faces stay out: a 7 mm sliver at a glove's wrist read the arm's open rim 9.8 mm through.
    /// Skin out past a fold between faces, over none of them, is read too (<see cref="RimReading"/>), each point as its
    /// own face whose way out is from the fold to it.
    /// </param>
    /// <param name="nipples">Nipple tips the refit located: a face within <see cref="SingleRefit.NippleReach"/> of one reads
    /// skin up to <see cref="NippleDepth"/> through, not <see cref="Reach"/>. Only there: elsewhere a surface that deep
    /// is another one.</param>
    /// <param name="small">Read faces with no edge over <see cref="MinEdge"/> too, up to <see cref="SmallReach"/>: what is
    /// pressed must include skin just risen through a finely meshed layer.</param>
    internal static IEnumerable<FaceThrough> Through(IEnumerable<Face> faces, IReadOnlyList<SkinPoint> skin, bool whole = false,
                                                     IReadOnlyList<Vector3>? nipples = null, bool small = false)
    {
        float inset = whole ? 0f : Inset;
        var grid = new Dictionary<(int, int, int), List<int>>();
        for (int i = 0; i < skin.Count; i++)
        {
            var key = Key(skin[i].At);
            if (!grid.TryGetValue(key, out var bucket)) grid[key] = bucket = [];
            bucket.Add(i);
        }

        var near = new List<int>();
        var rims = whole ? new RimReading(skin.Count) : null;
        foreach (var face in faces)
        {
            var (_, a, b, c) = face;
            float longest = MathF.Max(Vector3.Distance(a, b), MathF.Max(Vector3.Distance(b, c), Vector3.Distance(c, a)));
            var n = Vector3.Cross(b - a, c - a);
            if (n.LengthSquared() < 1e-14f) continue;
            rims?.Share(face);
            if (longest <= MinEdge && !small)
            {
                rims?.Block(face);
                continue;
            }
            n = Vector3.Normalize(n);
            var centre = (a + b + c) / 3f;
            // By the face's nearest side, roughly: a coarse face over a large bust reaches a tip from 25-50 mm away.
            bool nearTip = nipples != null && nipples.Any(t => Vector3.Distance(t, centre) <= SingleRefit.NippleReach + longest / 2f);
            float reach = longest <= MinEdge ? SmallReach : nearTip ? NippleDepth : Reach;
            float facing = nearTip ? NippleFacing : Facing;
            // A face that reads less far than a fold is read still covers one behind it.
            if (reach < Reach) rims?.Block(face);

            near.Clear();
            var (x0, y0, z0) = Key(Vector3.Min(a, Vector3.Min(b, c)) - new Vector3(reach));
            var (x1, y1, z1) = Key(Vector3.Max(a, Vector3.Max(b, c)) + new Vector3(reach));
            for (int x = x0; x <= x1; x++)
            for (int y = y0; y <= y1; y++)
            for (int z = z0; z <= z1; z++)
                if (grid.TryGetValue((x, y, z), out var bucket)) near.AddRange(bucket);
            if (near.Count == 0) continue;

            // The way out: where the skin around the face points, the nearest counting most.
            var around = Vector3.Zero;
            foreach (int i in near)
                around += skin[i].Normal / (Vector3.DistanceSquared(skin[i].At, centre) + 1e-6f);
            float side = Vector3.Dot(around, n);
            if (side < 0f) n = -n;
            if (MathF.Abs(side) < 1e-9f || Under(a, near, skin) && Under(b, near, skin) && Under(c, near, skin))
            {
                rims?.Block(face);
                continue;
            }
            rims?.Add(face, n, near, skin, reach, facing);

            List<(int, float)>? through = null;
            foreach (int i in near)
            {
                var s = skin[i].At;
                if (Vector3.Dot(skin[i].Normal, n) < facing) continue;
                float h = Vector3.Dot(s - a, n);
                if (h <= 0f || h > reach) continue;
                if (!Inside(a, b, c, s - n * h, inset)) continue;
                (through ??= []).Add((i, h));
            }
            if (through != null) yield return new FaceThrough(face, n, through);
        }
        if (rims is null) yield break;
        foreach (var through in rims.Through(skin)) yield return through;
    }

    /// <summary>Whether <paramref name="p"/> lies more than <see cref="Buried"/> under the nearest of the skin points
    /// <paramref name="near"/>, along its normal.</summary>
    private static bool Under(Vector3 p, List<int> near, IReadOnlyList<SkinPoint> skin)
    {
        int best = -1;
        float bestSq = float.MaxValue;
        foreach (int i in near)
        {
            float d = Vector3.DistanceSquared(skin[i].At, p);
            if (d < bestSq) (bestSq, best) = (d, i);
        }
        return best >= 0 && Vector3.Dot(p - skin[best].At, skin[best].Normal) < -Buried;
    }

    /// <summary>Whether <paramref name="q"/>, in the face's plane, lies inside it, <paramref name="inset"/> clear of its
    /// rims.</summary>
    private static bool Inside(Vector3 a, Vector3 b, Vector3 c, Vector3 q, float inset)
    {
        Vector3 v0 = b - a, v1 = c - a, v2 = q - a;
        float d00 = Vector3.Dot(v0, v0), d01 = Vector3.Dot(v0, v1), d11 = Vector3.Dot(v1, v1);
        float d20 = Vector3.Dot(v2, v0), d21 = Vector3.Dot(v2, v1);
        float den = d00 * d11 - d01 * d01;
        if (MathF.Abs(den) < 1e-20f) return false;
        float bv = (d11 * d20 - d01 * d21) / den, bw = (d00 * d21 - d01 * d20) / den;
        return bv >= inset && bw >= inset && bv + bw <= 1f - inset;
    }

    private static (int, int, int) Key(Vector3 p)
        => ((int)MathF.Floor(p.X / Cell), (int)MathF.Floor(p.Y / Cell), (int)MathF.Floor(p.Z / Cell));

    private static Vector3 At(float[] xyz, int v) => new(xyz[v * 3], xyz[v * 3 + 1], xyz[v * 3 + 2]);
}
