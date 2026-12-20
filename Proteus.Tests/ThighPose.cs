using System;
using System.Numerics;
using Proteus.Services;

namespace Proteus.Tests;

/// <summary>
/// A standing model with its thighs turned, to see what a fit does once the legs move: cloth and skin rigged unlike lie
/// together standing and come apart in a pose. An estimate, not the game's skeleton: the legs turn stiff about hip
/// joints guessed from the crotch (9 cm out and 8 cm up, by the body's scale), each vertex by its share of the leg
/// bones on that side, blended linearly. Two models posed alike compare; a depth read off one alone is not the game's.
/// </summary>
internal static class ThighPose
{
    /// <summary>Each thigh spread outward by <c>Out</c> degrees, then bent forward by <c>Forward</c> (negative: back),
    /// so a seated pose opens the knees.</summary>
    internal readonly record struct Pose(string Name, float ForwardLeft, float OutLeft, float ForwardRight, float OutRight)
    {
        internal bool Stands => ForwardLeft == 0f && OutLeft == 0f && ForwardRight == 0f && OutRight == 0f;
    }

    /// <summary>The model with its thighs turned about hips placed from <paramref name="crotch"/>; the model itself
    /// when the pose stands. <paramref name="skin"/> is the same file's bone weights.</summary>
    internal static ModelParts Turn(ModelParts model, XivLiveMesh.SkinnedMesh skin, BodyRetarget.CrotchAnchor crotch, Pose pose)
    {
        if (pose.Stands) return model;
        Matrix4x4 Hip(int side, float forward, float spread)
        {
            var pivot = new Vector3(crotch.MidX + side * 0.09f * crotch.Scale, crotch.Y + 0.08f * crotch.Scale, crotch.At.Z);
            var turn = Matrix4x4.CreateRotationZ(side * spread * MathF.PI / 180f) * Matrix4x4.CreateRotationX(-forward * MathF.PI / 180f);
            return Matrix4x4.CreateTranslation(-pivot) * turn * Matrix4x4.CreateTranslation(pivot);
        }
        var left = Hip(1, pose.ForwardLeft, pose.OutLeft);
        var right = Hip(-1, pose.ForwardRight, pose.OutRight);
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
                string bone = skin.BoneNames[skin.BoneIndices[v * K + j]];
                int side = BodyRetarget.IsLegBone(bone) ? BodyRetarget.BoneSide(bone) : 0;
                q += w * (side > 0 ? Vector3.Transform(p, left) : side < 0 ? Vector3.Transform(p, right) : p);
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
