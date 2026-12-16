using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace Proteus.Services;

internal static partial class FacePoke
{
    /// <summary>Up to three vertices contribute to a sample. The press moves all contributing
    /// corners together so a correction at a midpoint moves the midpoint by the requested amount.</summary>
    internal readonly record struct SkinPoint(Vector3 At, Vector3 Normal, int Vertex = -1, int B = -1, int C = -1);

    /// <summary>Skin vertices with their unit normals. A narrow band can cross a triangle between
    /// all three corners. For these meshes also sample the centre of every edge and face.</summary>
    internal static List<SkinPoint> SkinOf(ModelParts model, bool interior = false)
    {
        var skin = model.Parts.Where(p => p.Island < 0 && SecondSkinWriter.IsBodySkinMaterial(p.Material));
        var points = new List<SkinPoint>();
        Vector3 P(int v) => At(model.Positions, v);
        Vector3 N(int v) => At(model.Normals, v);
        void Add(Vector3 point, Vector3 normal, int a, int b = -1, int c = -1)
        {
            if (normal.LengthSquared() > 1e-12f)
                points.Add(new(point, Vector3.Normalize(normal), a, b, c));
        }
        foreach (int v in skin.SelectMany(p => p.Triangles).Distinct()) Add(P(v), N(v), v);
        if (!interior) return points;

        var seen = new HashSet<(int, int)>();
        void Edge(int a, int b)
        {
            if (a != b && seen.Add(a < b ? (a, b) : (b, a))) Add((P(a) + P(b)) / 2, N(a) + N(b), a, b);
        }
        foreach (var part in skin)
            for (int t = 0; t + 2 < part.Triangles.Length; t += 3)
            {
                int a = part.Triangles[t], b = part.Triangles[t + 1], c = part.Triangles[t + 2];
                Edge(a, b);
                Edge(b, c);
                Edge(c, a);
                Add((P(a) + P(b) + P(c)) / 3, N(a) + N(b) + N(c), a, b, c);
            }
        return points;
    }
}
