using System;
using System.Numerics;
using Proteus.Services;

namespace Proteus.Tests;

/// <summary>
/// A standing model with its thighs turned (see <see cref="BonePose"/> for how near the game that comes): the legs turn
/// stiff about hip joints guessed from the crotch (9 cm out and 8 cm up, by the body's scale).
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
            => BonePose.About(new Vector3(crotch.MidX + side * 0.09f * crotch.Scale, crotch.Y + 0.08f * crotch.Scale, crotch.At.Z),
                Matrix4x4.CreateRotationZ(side * spread * MathF.PI / 180f) * Matrix4x4.CreateRotationX(-forward * MathF.PI / 180f));
        var left = Hip(1, pose.ForwardLeft, pose.OutLeft);
        var right = Hip(-1, pose.ForwardRight, pose.OutRight);
        return BonePose.Move(model, skin, bone => !BodyRetarget.IsLegBone(bone) ? null
            : BodyRetarget.BoneSide(bone) switch { > 0 => left, < 0 => right, _ => null });
    }
}
