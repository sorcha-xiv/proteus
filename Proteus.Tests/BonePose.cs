using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using Proteus.Services;

namespace Proteus.Tests;

/// <summary>
/// A standing model with some of its bones moved, to see what a fit does once they move: cloth and skin rigged unlike lie
/// together standing and come apart in motion. Each vertex follows its bones by weight, blended linearly.
/// </summary>
internal static class BonePose
{
    /// <summary>How each bone moves a Midlander woman's model when a Viera wears it: bent onto her race as the game's
    /// deformer does (her lower spine a tenth narrower, her bust larger), standing idle as in the first frame of her race's
    /// idle, her bust the largest the character creator gives. A bone a row, its matrix's first three columns, metres;
    /// a skeleton mod's bones go as the game's bone they hang from.</summary>
    private static readonly Lazy<Dictionary<string, Matrix4x4>> Viera = new(() =>
        File.ReadLines(Path.Combine(AppContext.BaseDirectory, "Fixtures", "worn-viera.tsv")).Select(line => line.Split('\t')).ToDictionary(row => row[0], row =>
        {
            float[] f = [.. row.Skip(1).Select(n => float.Parse(n, CultureInfo.InvariantCulture))];
            return new Matrix4x4(f[0], f[1], f[2], 0f, f[3], f[4], f[5], 0f, f[6], f[7], f[8], 0f, f[9], f[10], f[11], 1f);
        }));

    /// <summary>The model as a player sees it worn, and not as modelled: on a Viera, standing idle, with the largest bust.
    /// The race and the stance move the spine's bones apart, which cloth and the skin right under it may follow unlike.
    /// <paramref name="skin"/> is the same file's bone weights.</summary>
    internal static ModelParts Worn(ModelParts model, XivLiveMesh.SkinnedMesh skin)
        // A garment's own bones hang from its slot's part of the body.
        => Move(model, skin, bone => Viera.Value.TryGetValue(bone, out var moved) ? moved
            : Viera.Value[bone.Contains("_top_", StringComparison.Ordinal) ? "j_sebo_b" : "j_kosi"]);

    /// <summary><paramref name="turn"/> about <paramref name="pivot"/> instead of the floor.</summary>
    internal static Matrix4x4 About(Vector3 pivot, Matrix4x4 turn)
        => Matrix4x4.CreateTranslation(-pivot) * turn * Matrix4x4.CreateTranslation(pivot);

    /// <summary>The model with every bone <paramref name="moved"/> gives a matrix for moved by it, the others still.</summary>
    internal static ModelParts Move(ModelParts model, XivLiveMesh.SkinnedMesh skin, Func<string, Matrix4x4?> moved)
    {
        Matrix4x4?[] bones = [.. skin.BoneNames.Select(moved)];
        var posed = (float[])model.Positions.Clone();
        const int K = XivLiveMesh.SkinnedMesh.MaxInfluences;
        for (int v = 0; v < Math.Min(skin.VertexCount, posed.Length / 3); v++)
        {
            var p = new Vector3(posed[v * 3], posed[v * 3 + 1], posed[v * 3 + 2]);
            var q = Vector3.Zero;
            float total = 0f;
            for (int j = 0; j < K; j++)
            {
                float w = skin.BoneWeights[v * K + j];
                if (w <= 0f) continue;
                q += w * (bones[skin.BoneIndices[v * K + j]] is { } matrix ? Vector3.Transform(p, matrix) : p);
                total += w;
            }
            if (total <= 0f) continue;
            q /= total;
            (posed[v * 3], posed[v * 3 + 1], posed[v * 3 + 2]) = (q.X, q.Y, q.Z);
        }
        return new ModelParts
        {
            Positions = posed,
            Normals = model.Normals,
            MeshSpans = model.MeshSpans,
            Parts = model.Parts,
            AttributeNames = model.AttributeNames,
            Min = model.Min,
            Max = model.Max,
            ShatteredSubmeshes = model.ShatteredSubmeshes,
        };
    }
}
