using System;
using System.Collections.Generic;
using System.Linq;

namespace Proteus.Services;

internal static partial class BodyRetarget
{
    /// <summary>A garment whose skin was parted by <see cref="SkinApart"/>: the model file, and its parts as read back.</summary>
    internal sealed record PartedGarment(byte[] Model, ModelParts Parts);

    /// <summary>How much of a submesh may lie on the bodies for it to be another part of the body (20%): a foot takes the
    /// ankle's ring along, which the legs' skin ends on too.</summary>
    internal const float ApartOnBody = 0.2f;

    /// <summary>
    /// The garment with skin of another part of the body moved out of the mesh it shares with skin the swap replaces: legs
    /// that end in bare feet, drawn as one mesh. A swap is all or nothing per mesh (<see cref="SwappedSkinMeshes"/>), and a
    /// legs body has no feet, so the old body's whole legs stayed, only moved: at the waist, past the edge of the new legs,
    /// they stood up to 7 mm over the new belly and came through the top worn over them.
    /// <para/>
    /// Read by submesh, as authors draw a foot beside its leg: one at most <see cref="ApartOnBody"/> on the bodies is moved,
    /// and only where what is left of its mesh is then swapped. A foot welded into the leg's own submesh keeps the
    /// mesh whole, as does every shoe (<see cref="FeetRule"/>).
    /// </summary>
    /// <returns>Null when no mesh is parted.</returns>
    internal static PartedGarment? SkinApart(ModelParts garment, byte[] garmentBytes, IReadOnlyList<SlotPair> pairs,
                                             string slot, Action<string>? log = null)
    {
        if (FeetRule(slot, pairs)) return null;
        var bodies = pairs.Where(p => p.Swaps)
                          .Select(p => new BodySurface(p.Correspondence.Source, BodySurface.CellFor(MeanEdgeOf(p.Correspondence.Source))))
                          .Where(s => !s.IsEmpty).ToList();
        if (bodies.Count == 0) return null;

        bool Off(ModelPart part)
        {
            var verts = part.Triangles.Distinct().ToList();
            return verts.Count > 0
                   && verts.Count(v => bodies.Any(b => OnBody(b, At(garment, v)))) <= verts.Count * ApartOnBody;
        }

        // Only a mesh with something to leave behind: one submesh, or none off the bodies, is for the swap's own rule.
        var off = garment.Parts.Where(p => p.Island < 0 && SecondSkinWriter.IsBodySkinMaterial(p.Material))
                               .GroupBy(p => p.Mesh).Where(g => g.Count() > 1)
                               .ToDictionary(g => g.Key, g => g.Where(Off).ToList());
        var moved = off.Values.SelectMany(p => p).Select(p => (p.Mesh, p.Submesh)).ToHashSet();
        if (moved.Count == 0) return null;
        var left = WithParts(garment, garment.Parts.Where(p => !moved.Contains((p.Mesh, p.Submesh))).ToList());
        var already = SwappedSkinMeshes(garment, pairs, feetRule: false);
        var swapped = SwappedSkinMeshes(left, pairs, feetRule: false);
        var bases = garment.MeshSpans.ToDictionary(s => s.Mesh, s => s.BaseVertex);

        // Per mesh parted, the vertices of each half. The writer keeps a triangle by any of its corners, so halves that
        // share one would both draw the triangles around it.
        var stays = new Dictionary<int, HashSet<ushort>>();
        var goes = new Dictionary<int, HashSet<ushort>>();
        var materials = new Dictionary<int, string>();
        foreach (var (mesh, parts) in off)
        {
            if (parts.Count == 0 || already.Contains(mesh) || !swapped.Contains(mesh)) continue;
            HashSet<ushort> Corners(IEnumerable<ModelPart> of)
                => of.SelectMany(p => p.Triangles).Select(v => (ushort)(v - bases[mesh])).ToHashSet();
            var kept = Corners(left.Parts.Where(p => p.Island < 0 && p.Mesh == mesh));
            var gone = Corners(parts);
            if (kept.Overlaps(gone)) continue;
            (stays[mesh], goes[mesh], materials[mesh]) = (kept, gone, parts[0].Material);
        }
        if (stays.Count == 0) return null;

        // Each half is a layer's geometry, copied as the host's own meshes are. A cut belongs to a model rather than to a
        // geometry, so each half reads a copy of its own; a mesh drawn with the same material that is not parted draws
        // nothing there and stays in the host.
        var layers = new List<SecondSkinLayer>();
        foreach (var material in materials.Values.Distinct(StringComparer.Ordinal))
        {
            ContentGeometry Half(Dictionary<int, HashSet<ushort>> drawn)
                => new((byte[])garmentBytes.Clone(), m => string.Equals(m, material, StringComparison.Ordinal),
                       DrawOnly: garment.MeshSpans.ToDictionary(s => s.Mesh, s => drawn.GetValueOrDefault(s.Mesh) ?? []));
            layers.Add(new SecondSkinLayer { MaterialName = material, Geometry = [Half(stays), Half(goes)] });
        }
        var model = SecondSkinWriter.Build(Array.Empty<SecondSkinWriter.SourceSpec>(), layers, garmentBytes, out _,
                                           dropHostMesh: stays.ContainsKey, dropHostMaterial: materials.ContainsValue);
        if (ModelPartReader.Read(model) is not { } read) return null;
        log?.Invoke($"skin apart: {goes.Values.Sum(g => g.Count)} skin points off the bodies parted from {stays.Count} mesh(es) "
                    + "that hold the bodies' skin, so the rest can be swapped");
        return new PartedGarment(model, read);
    }
}
