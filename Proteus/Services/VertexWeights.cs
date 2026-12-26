using System;
using System.Collections.Generic;

namespace Proteus.Services;

/// <summary>Bone weights written into a model in place: nothing else of it moves, and a mesh keeps its own bone table.</summary>
internal static class VertexWeights
{
    /// <summary>
    /// Gives each vertex the weights <paramref name="given"/> returns for it, null leaving it as it is. A vertex given a bone
    /// its mesh's table lacks is left too. How many were written.
    /// </summary>
    internal static int Rewrite(byte[] model, Func<int, Dictionary<string, float>?> given)
    {
        if (ModelPartReader.Read(model) is not { } parts) return 0;
        var src = SecondSkinWriter.Parse(model);
        int changed = 0;
        foreach (var span in parts.MeshSpans)
        {
            int mo = src.MeshStart + span.Mesh * 36;
            var decl = span.Mesh < src.Decls.Length ? src.Decls[span.Mesh] : [];
            SecondSkinWriter.VElem? we = null, ie = null;
            foreach (var el in decl)
            {
                if (el.Usage == SecondSkinWriter.UseBlendWeight) we ??= el;
                else if (el.Usage == SecondSkinWriter.UseBlendIndices) ie ??= el;
            }
            if (we == null || ie == null) continue;
            uint[] vbo = [BitConverter.ToUInt32(model, mo + 20), BitConverter.ToUInt32(model, mo + 24), BitConverter.ToUInt32(model, mo + 28)];
            byte[] stride = [model[mo + 32], model[mo + 33], model[mo + 34]];
            int Addr(SecondSkinWriter.VElem el, int local) => (int)(src.Vb + vbo[el.Stream]) + local * stride[el.Stream] + el.Offset;
            ushort tbl = BitConverter.ToUInt16(model, mo + 14);
            var table = tbl < src.BoneTables.Length ? src.BoneTables[tbl] : [];
            int Local(string name)
            {
                for (int i = 0; i < table.Length; i++)
                    if (table[i] < src.BoneNames.Length && src.BoneNames[table[i]] == name) return i;
                return -1;
            }
            for (int k = 0; k < span.Count; k++)
                if (given(span.BaseVertex + k) is { } w
                    && Bulge.BulgeSwap.WriteWeights(model, Addr(we.Value, k), we.Value.Type, Addr(ie.Value, k), ie.Value.Type, w, Local, out _))
                    changed++;
        }
        return changed;
    }
}
