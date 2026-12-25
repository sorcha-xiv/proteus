using System.Linq;
using System.Numerics;
using Proteus.Services;
using Xunit;

namespace Proteus.Tests;

/// <summary>Cloth the push-out carried further off the new body than it had to stand (see <c>BodyRetarget.EaseBack</c>).</summary>
public partial class BodyRetargetTests
{
    private const float Never = float.PositiveInfinity;

    /// <summary>How far each point of <see cref="HalfLaidOn"/> ends off a face whose centre stands 8 mm out, eased back once
    /// <paramref name="over"/> too far, with the push and its settling the only other passes that part a fit from another.</summary>
    private static float[] StandsOff(float over, bool pressesSkin = true)
    {
        var garment = HalfLaidOn();
        var (made, target) = (Cube(0.20f, SkinMaterial), Bumped(0.008f));
        Assert.True(IdentityCorrespondence.TryBuild(made, target, "chest", out var built, out string refusal), refusal);
        var solved = BodyRetarget.WithTuning(new BodyRetarget.Tuning(EaseOver: over),
            () => BodyRetarget.Solve(garment, [new BodyRetarget.SlotPair("_top", built!, target)], pressesSkin: pressesSkin));
        var body = new BodySurface(target, BodySurface.CellFor(0.1f));
        return [.. Enumerable.Range(0, garment.Positions.Length / 3).Select(v =>
        {
            var p = new Vector3(garment.Positions[v * 3], garment.Positions[v * 3 + 1], garment.Positions[v * 3 + 2]) + Delta(solved, v);
            Assert.True(body.Nearest(p, 0.1f, out var hit));
            return Vector3.Dot(p - hit.Point, hit.Normal);
        })];
    }

    [Fact]
    public void Cloth_carried_too_far_out_by_the_push_is_eased_back_and_stays_clear()
    {
        float[] eased = StandsOff(0.0005f), left = StandsOff(Never);
        Assert.True(eased.Sum() < left.Sum() - 0.001f, $"off the body {eased.Sum() * 1000:0.00} mm in all, {left.Sum() * 1000:0.00} uneased");
        // No point ends further in than the push left it, or than the half millimetre in its author laid it.
        Assert.All(eased.Zip(left), p => Assert.True(p.First >= System.MathF.Min(p.Second, -0.0005f) - 1e-4f, $"{p.First * 1000:0.00} mm, {p.Second * 1000:0.00} uneased"));
    }

    [Fact]
    public void Cloth_carried_out_by_less_than_a_viewer_sees_past_stays()
        => Assert.Equal(StandsOff(Never), StandsOff(BodyRetarget.EaseOverDefault));

    [Fact]
    public void Every_other_refit_leaves_cloth_where_the_push_put_it()
        => Assert.Equal(StandsOff(Never, pressesSkin: false), StandsOff(0.0005f, pressesSkin: false));
}
