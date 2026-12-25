using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace Proteus.Services;

/// <summary>
/// The new body's skin the author's cut leaves out where a viewer looks right at it. An author deletes the skin nobody sees:
/// under a corset's back, behind a cup. A bigger bust lifts the cloth off that place or stands past its edge, and the game
/// then draws the far side of the body, or nothing, there. How the skin lies tells no such gap from the author's own
/// opening (<see cref="SealedHoles"/> reads only patches closed all round), but looking at both outfits does: the gap is
/// seen on the new body and was not on the old.
/// </summary>
internal static partial class BodyRetarget
{
    /// <summary>Where a fit is looked at for gaps: chest, waist, hips and thighs from all round, and the chest and hips from
    /// below, as a camera under a wearer sees them.</summary>
    private static readonly ClothView.Camera[] GapViews =
    [
        .. from at in new (float Height, float Pitch)[] { (1.22f, 0f), (1.02f, 0f), (0.86f, 0f), (0.62f, 0f), (1.16f, -40f), (0.86f, -40f) }
           from yaw in new[] { 0f, 45f, 90f, 135f, 180f, -135f, -90f, -45f }
           select new ClothView.Camera(new Vector3(0f, at.Height, 0f), ClothView.ChestHalf, yaw, at.Pitch),
    ];

    /// <summary>How far behind missing skin whatever shows in its place must lie for it to be a gap (30 mm): nearer, it is
    /// cloth the body stands through, where the skin was cut on purpose.</summary>
    private const float GapDepth = 0.03f;

    /// <summary>The same on the author's own body (60 mm): cloth made on another size of it lies further behind its skin, and
    /// is no opening.</summary>
    private const float AuthorDepth = 0.06f;

    /// <summary>How far before the cloth's outside its reverse must lie for a viewer to look into the garment (5 mm): nearer,
    /// the reverse is the lining of cloth that shows its outside.</summary>
    private const float GapLining = 0.005f;

    /// <summary>The fewest pixels of one view a patch of missing skin must fill to be drawn (12, about 11 mm²): a speck beside
    /// a hem is hardly seen, and skin drawn for it may come through that hem.</summary>
    private const int GapPixels = 12;

    /// <summary>The fewest pixels a patch must fill over all views to be drawn (200), and for each of its triangles (2). Less is
    /// the body, a breast's fine tip mostly, standing past an edge of cloth its skin is pressed back under later.</summary>
    private const int GapFills = 200, GapFillsEach = 2;

    /// <summary>How near an opening of the author's own, carried onto the new body, missing skin is left out (20 mm).</summary>
    private const float GapAuthorReach = 0.02f;

    /// <summary>The triangles of the new body's skin to draw though the cut leaves them out (see the class remarks), per
    /// mesh as <see cref="ContentGeometry.DrawAlso"/> reads them.</summary>
    /// <param name="garment">The garment laid onto the new body, its own skin included.</param>
    /// <param name="stays">Which of its parts the refit keeps: the old body's skin gives way to the new one's.</param>
    /// <param name="made">The same garment as its author made it.</param>
    /// <param name="pair">The bodies: the one it was made on, and where that body's skin goes.</param>
    /// <param name="model">The new body as it is drawn, its skin pulled back to the author's edge.</param>
    /// <param name="cut">The vertices the cut draws, as <see cref="ContentGeometry.DrawOnly"/> reads them.</param>
    private static Dictionary<int, HashSet<(ushort, ushort, ushort)>> SeenGaps(ModelParts garment, Func<ModelPart, bool> stays,
        ModelParts made, SlotPair pair, byte[] model, Dictionary<int, HashSet<ushort>> cut)
    {
        var body = Without(ModelPartReader.Read(model)!, pair.TargetHidden);
        var baseOf = body.MeshSpans.ToDictionary(s => s.Mesh, s => s.BaseVertex);
        List<(int A, int B, int C)> kept = [], missing = [];
        var meshOf = new List<int>();
        foreach (var part in body.Parts.Where(p => p.Island < 0 && SecondSkinWriter.IsBodySkinMaterial(p.Material)))
        {
            var drawn = cut.GetValueOrDefault(part.Mesh);
            foreach (var t in part.Triangles.Chunk(3).Where(t => t.Length == 3))
            {
                bool draws = drawn == null || t.Any(v => drawn.Contains((ushort)(v - baseOf[part.Mesh])));
                (draws ? kept : missing).Add((t[0], t[1], t[2]));
                if (!draws) meshOf.Add(part.Mesh);
            }
        }
        var gaps = new Dictionary<int, HashSet<(ushort, ushort, ushort)>>();
        var seen = SeenMissing(garment, stays, body, kept, missing, GapDepth);
        if (seen.Count == 0) return gaps;

        // What the author left open on their own body: its skin that shows and that theirs does not cover.
        var skin = new BodySurface(made, BodySurface.CellFor(MeanEdgeOf(made)));
        var edges = SkinEdges.Of(made);
        var (old, field) = (pair.Correspondence.Source, pair.Correspondence.Field);
        var covered = new Dictionary<int, bool>();
        bool Has(int v) => covered.TryGetValue(v, out bool has) ? has : covered[v] = !skin.IsEmpty && Covers(skin, At(old, v), edges);
        var left = SkinTris(old).Where(t => !Has(t.A) && !Has(t.B) && !Has(t.C)).ToList();
        var open = SeenMissing(made, _ => true, old, [], left, AuthorDepth).Keys
            .SelectMany(i => new[] { left[i].A, left[i].B, left[i].C }).Distinct()
            .Where(v => field[v] is not null).Select(v => At(old, v) + field[v]!.Value).ToList();
        bool AuthorOpen((int A, int B, int C) t)
        {
            var middle = (At(body, t.A) + At(body, t.B) + At(body, t.C)) / 3f;
            return open.Any(p => Vector3.DistanceSquared(p, middle) < GapAuthorReach * GapAuthorReach);
        }

        foreach (var patch in Patches(body, missing, seen.Keys))
        {
            var asMade = patch.Where(i => AuthorOpen(missing[i])).ToHashSet();
            int fills = patch.Sum(i => seen[i].Fills), covers = patch.Sum(i => seen[i].Covers);
            if (fills < Math.Max(GapFills, patch.Count * GapFillsEach) || asMade.Sum(i => seen[i].Fills) * 2 > fills) continue;
            // One that would come through the cloth round it over more than it fills is left to the author's cut, whole:
            // half a patch shows its loose edge.
            if (fills * 2 <= covers) continue;
            foreach (int i in patch.Where(i => !asMade.Contains(i)))
            {
                int mesh = meshOf[i], first = baseOf[mesh];
                if (!gaps.TryGetValue(mesh, out var set)) gaps[mesh] = set = [];
                set.Add(((ushort)(missing[i].A - first), (ushort)(missing[i].B - first), (ushort)(missing[i].C - first)));
            }
        }
        return gaps;
    }

    /// <summary>A cut of a body that draws none of its skin: every skin mesh with no vertex, since a mesh left out of a cut
    /// draws whole.</summary>
    private static Dictionary<int, HashSet<ushort>> NoSkinOf(ModelParts body)
        => body.Parts.Where(p => p.Island < 0 && SecondSkinWriter.IsBodySkinMaterial(p.Material)).Select(p => p.Mesh).Distinct()
                     .ToDictionary(m => m, _ => new HashSet<ushort>());

    private static IEnumerable<(int A, int B, int C)> SkinTris(ModelParts body)
        => body.Parts.Where(p => p.Island < 0 && SecondSkinWriter.IsBodySkinMaterial(p.Material))
                     .SelectMany(p => p.Triangles.Chunk(3)).Where(t => t.Length == 3).Select(t => (t[0], t[1], t[2]));

    /// <summary>Which of a body's <paramref name="missing"/> triangles a viewer sees past what the garment draws and the skin
    /// <paramref name="drawn"/>, in patches of <see cref="GapPixels"/> and more, and how many pixels each fills that
    /// show the garment's inside <paramref name="deep"/> behind it, and covers of cloth nearer than that, over all views.</summary>
    private static Dictionary<int, (int Fills, int Covers)> SeenMissing(ModelParts garment, Func<ModelPart, bool> stays,
        ModelParts body, IReadOnlyList<(int A, int B, int C)> drawn, IReadOnlyList<(int A, int B, int C)> missing, float deep)
    {
        if (missing.Count == 0) return [];
        const string bare = "/mt_c0201b0001_a.mtrl";
        var worn = Joined(garment, garment.Parts.Where(p => p.Island < 0 && stays(p)), body, bare, drawn);
        var gone = Joined(body, [], body, bare, missing);
        var whole = Joined(body, [], body, bare, SkinTris(body));
        float low = missing.Min(t => At(body, t.A).Y), high = missing.Max(t => At(body, t.A).Y);
        var seen = new HashSet<int>();
        var fills = new int[missing.Count];
        var covers = new int[missing.Count];
        foreach (var camera in GapViews.Where(c => c.Centre.Y + c.Half * 1.5f > low && c.Centre.Y - c.Half * 1.5f < high))
        {
            var skin = ClothView.Draw(gone, camera, frontOnly: true);
            if (skin.Id.All(id => id < 0)) continue;
            var shown = ClothView.Draw(worn, camera, frontOnly: true);
            var bareBody = ClothView.Draw(whole, camera);
            var open = new HashSet<int>();
            for (int i = 0; i < skin.Id.Length; i++)
            {
                // Behind another part of the body, or seen up through its open end, which the body's other half closes.
                if (skin.Id[i] < 0 || bareBody.Depth[i] > skin.Depth[i]) continue;
                float before = skin.Depth[i] - shown.Depth[i];
                if (before > deep) open.Add(i);
                else if (before > 0f && shown.Cloth[shown.Ids[shown.Id[i]].Part]) covers[skin.Ids[skin.Id[i]].Tri]++;
            }
            // The body standing through cloth that shows its outside is no gap (the skin is pressed back under it later), nor is
            // its outline standing past the garment's: only where the garment's inside is nearest does a viewer look into it.
            if (open.Count >= GapPixels)
            {
                var both = ClothView.Draw(worn, camera);
                open.RemoveWhere(i => both.Id[i] < 0 || both.Depth[i] - shown.Depth[i] <= GapLining);
                foreach (int i in open) fills[skin.Ids[skin.Id[i]].Tri]++;
            }
            while (open.Count >= GapPixels)
            {
                List<int> patch = [open.First()];
                open.Remove(patch[0]);
                for (int k = 0; k < patch.Count; k++)
                    foreach (int next in new[] { patch[k] - 1, patch[k] + 1, patch[k] - ClothView.Size, patch[k] + ClothView.Size })
                        if (open.Remove(next)) patch.Add(next);
                if (patch.Count >= GapPixels) seen.UnionWith(patch.Select(i => skin.Ids[skin.Id[i]].Tri));
            }
        }
        return seen.ToDictionary(t => t, t => (fills[t], covers[t]));
    }

    /// <summary>Triangles in patches that touch, corner to corner, by where the corners stand: skin is split along its
    /// texture seams.</summary>
    private static IEnumerable<List<int>> Patches(ModelParts body, IReadOnlyList<(int A, int B, int C)> tris, IEnumerable<int> of)
    {
        var at = new Dictionary<Vector3, List<int>>();
        var left = new HashSet<int>(of);
        Vector3[] Corners(int t) => [At(body, tris[t].A), At(body, tris[t].B), At(body, tris[t].C)];
        foreach (int t in left)
            foreach (var p in Corners(t))
                (at.TryGetValue(p, out var here) ? here : at[p] = []).Add(t);
        while (left.Count > 0)
        {
            List<int> patch = [left.First()];
            left.Remove(patch[0]);
            for (int k = 0; k < patch.Count; k++)
                foreach (int next in Corners(patch[k]).SelectMany(p => at[p]))
                    if (left.Remove(next)) patch.Add(next);
            yield return patch;
        }
    }

    /// <summary>Some parts of a model, and triangles of a body beside them as one part of a material.</summary>
    private static ModelParts Joined(ModelParts model, IEnumerable<ModelPart> parts, ModelParts body, string material,
                                     IEnumerable<(int A, int B, int C)> skin)
    {
        int offset = model.Positions.Length / 3;
        return new ModelParts
        {
            Positions = [.. model.Positions, .. body.Positions],
            Normals = [.. model.Normals, .. body.Normals],
            MeshSpans = [],
            Parts = [.. parts, new ModelPart
            {
                Mesh = -1, Submesh = 0, Island = -1, Label = "", Material = material, Ordinals = [], AttributeMask = 0,
                Triangles = [.. skin.SelectMany(t => new[] { t.A + offset, t.B + offset, t.C + offset })],
                Min = body.Min, Max = body.Max, Toggleable = false,
            }],
            AttributeNames = [],
            Min = Vector3.Min(model.Min, body.Min),
            Max = Vector3.Max(model.Max, body.Max),
            ShatteredSubmeshes = new Dictionary<string, int>(),
        };
    }
}
