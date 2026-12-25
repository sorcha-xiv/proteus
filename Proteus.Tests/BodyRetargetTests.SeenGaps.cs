using System;
using System.Linq;
using Proteus.Services;
using Xunit;
using static Proteus.Tests.SkinTuckSheet;

namespace Proteus.Tests;

/// <summary>
/// Skin its author cut under the cloth, which the fit no longer covers (see <c>BodyRetarget.SeenGaps</c>): a bust 40 mm
/// further out carried a bodice off the back it hid, and the inside of the far side showed there.
/// </summary>
public partial class BodyRetargetTests
{
    /// <summary>Rebuilds <see cref="BraOverFlatSkin"/>, its skin deleted over rows 7-10, for a fit whose <paramref name="rows"/>
    /// rows of cloth begin at <paramref name="laid"/> where the author's began at <paramref name="made"/>: from row 4 they
    /// cover the hole, from row 11 they end above it. The body is flat, or <paramref name="body"/>, or goes from the first to
    /// <paramref name="grown"/>.</summary>
    private static (byte[] Model, BodyRetarget.SwapReport Report) SwapUnderCloth(int made, int laid, bool gaps = true,
                                                                                 bool drawUncut = true, byte[]? body = null,
                                                                                 int rows = 10, byte[]? grown = null, bool lined = false)
    {
        BodyRetarget.SwapReport report = default;
        var author = ModelPartReader.Read(BraOverFlatSkin(hole: true, clothFrom: made, clothTo: made + rows - 1, back: true, lined: lined));
        var model = BodyRetarget.WithTuning(new BodyRetarget.Tuning(NoSeenGaps: !gaps), () => BodyRetarget.Rebuild(
            BraOverFlatSkin(hole: true, clothFrom: laid, clothTo: laid + rows - 1, back: true, lined: lined),
            [grown != null ? Grown(Body(), grown) : SkinTuckSheet.Resized(body ?? Body())],
            swapSkin: true, weights: null, out report, cutHidden: true, made: author, drawUncut: drawUncut));
        return (model!, report);
    }

    [Fact]
    public void Skin_cut_under_cloth_the_fit_no_longer_covers_is_drawn()
    {
        var now = SwapUnderCloth(made: 4, laid: 11);
        var before = SwapUnderCloth(made: 4, laid: 11, gaps: false);
        Assert.True(before.Report.Cut > 0, "nothing was cut: the test checks nothing");
        Assert.True(now.Report.Added > before.Report.Added, "the hole is still open");
        // The rows under the author's own skin were bare before too, and stay the legs' to draw.
        Assert.Equal(DrawnRows(before.Model).Keys.Min(), DrawnRows(now.Model).Keys.Min());
    }

    [Theory]
    [InlineData(4, 4)]     // cloth over the hole still
    [InlineData(11, 11)]   // the author's own opening
    public void A_hole_covered_still_or_open_as_made_stays_cut(int made, int laid)
        => Assert.Equal(SwapUnderCloth(made, laid, gaps: false).Model, SwapUnderCloth(made, laid).Model);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]   // the lining's reverse lies nearest, right before the cloth's outside
    public void The_body_standing_through_cloth_that_shows_its_outside_stays_cut(bool lined)
    {
        // Up to 46 mm out over the hole, sloping all round: the cloth lies far enough behind it to be a gap, but faces the viewer.
        var body = Body(z: (r, c) => 0.0115f * Math.Max(0, Math.Min(Math.Min(r - 4, Rows - 1 - r), Math.Min(c, Columns - 1 - c))));
        Assert.Equal(SwapUnderCloth(0, 0, gaps: false, rows: Rows, grown: body, lined: lined).Model,
                     SwapUnderCloth(0, 0, rows: Rows, grown: body, lined: lined).Model);
    }

    [Fact]
    public void Every_other_refit_keeps_the_cut_a_viewer_sees()
        => Assert.Equal(SwapUnderCloth(4, 11, gaps: false, drawUncut: false).Model, SwapUnderCloth(4, 11, drawUncut: false).Model);

    [Fact]
    public void Skin_of_the_authors_own_shape_stays_and_the_gap_in_it_is_drawn_beside_it()
    {
        // The body stands 20 mm out under the skin's lowest corners: too far off for the garment's skin to be the body's.
        var body = Body(z: (r, _) => r <= 5 ? 0.02f : 0f);
        Assert.Null(SwapUnderCloth(4, 11, gaps: false, body: body).Model);
        var now = SwapUnderCloth(4, 11, body: body);
        Assert.Equal(0, now.Report.Removed);
        Assert.True(now.Report.Added > 0, "the hole is still open");
        Assert.Contains(8, DrawnRows(now.Model).Keys);
    }
}
