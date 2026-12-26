using System;
using System.Linq;
using System.Numerics;
using Proteus.Services;

namespace Proteus.Tests;

/// <summary>
/// A standing model with some of its bones moved, to see what a fit does once they move: cloth and skin rigged unlike lie
/// together standing and come apart in motion. An estimate, not the game's skeleton: joints are guessed, and each vertex
/// follows its bones by weight, blended linearly. Two models posed alike compare; a depth read off one alone is not the
/// game's.
/// </summary>
internal static class BonePose
{
    /// <summary>The largest bust the character creator gives, as the scale of the bust bones: the game's own range is 0.8 to
    /// 1.2 up, and as near sideways.</summary>
    private const float LargestBust = 1.2f;

    /// <summary>The model as worn on a character with the largest bust: every breast bone (the game's <c>j_mune</c>, a body
    /// mod's <c>iv_c_mune</c>) scaled about the root of its breast. <paramref name="skin"/> is the same file's bone
    /// weights.</summary>
    internal static ModelParts WithLargestBust(ModelParts model, XivLiveMesh.SkinnedMesh skin)
    {
        Matrix4x4 Breast(int side) => About(new Vector3(side * 0.06f, 1.27f, 0.04f), Matrix4x4.CreateScale(LargestBust));
        Matrix4x4 left = Breast(1), right = Breast(-1);
        return Move(model, skin, bone => !bone.Contains("mune", StringComparison.Ordinal) ? null
            : BodyRetarget.BoneSide(bone) switch { > 0 => left, < 0 => right, _ => null });
    }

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
