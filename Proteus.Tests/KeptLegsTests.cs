using System;
using System.Collections.Generic;
using Proteus.Services;
using Xunit;

namespace Proteus.Tests;

/// <summary>The legs one outfit's pieces share (<see cref="SingleRefit.KeptLegs"/>): when a fit is used again and when not.</summary>
public class KeptLegsTests
{
    private sealed class Clock : TimeProvider
    {
        public TimeSpan Now = TimeSpan.FromHours(1);
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => Now.Ticks;
    }

    private readonly Clock clock = new();
    private readonly SingleRefit.KeptLegs kept;
    private int fits;

    public KeptLegsTests() => kept = new(clock);

    private static SingleRefit.Request Legs(string size = "a.mdl", string ticked = "Gen A")
        => new("legs.mdl", "_dwn", "0201", "source", null, null, "target", size, new Dictionary<string, List<string>> { ["Legs"] = [ticked] });

    private SingleRefit.Outcome Ask(SingleRefit.Request legs)
        => kept.Piece(() => kept.Legs(legs, () => new([(byte)++fits], "Refitted.")));

    [Fact]
    public void Equal_requests_back_to_back_share_one_fit()
    {
        var first = Ask(Legs());
        clock.Now += SingleRefit.KeptLegs.Gap;
        Assert.Same(first, Ask(Legs()));
        Assert.Equal(1, fits);
    }

    [Fact]
    public void Another_size_or_option_is_fitted_anew()
    {
        Ask(Legs());
        Ask(Legs(size: "b.mdl"));
        Ask(Legs(size: "b.mdl", ticked: "Gen B"));
        Assert.Equal(3, fits);
    }

    [Fact]
    public void A_shoe_shares_the_legs_fitted_for_a_top_but_another_chest_does_not()
    {
        var worn = Legs() with { TargetTop = "small.mdl", OutfitTop = "top.mdl" };
        var first = Ask(worn);
        Assert.Same(first, Ask(Legs()));
        Assert.Equal(1, fits);
        Ask(worn with { TargetTop = "large.mdl" });
        Assert.Equal(2, fits);
    }

    [Fact]
    public void A_later_outfit_is_fitted_anew()
    {
        Ask(Legs());
        clock.Now += SingleRefit.KeptLegs.Gap + TimeSpan.FromSeconds(1);
        Ask(Legs());
        Assert.Equal(2, fits);
    }

    [Fact]
    public void A_long_piece_between_does_not_end_the_outfit()
    {
        Ask(Legs());
        kept.Piece(() => { clock.Now += TimeSpan.FromMinutes(2); return new(null, "A slow top."); });
        Ask(Legs());
        Assert.Equal(1, fits);
    }

    [Fact]
    public void A_cancelled_fit_is_not_kept()
    {
        Assert.Throws<OperationCanceledException>(() => kept.Piece(() => kept.Legs(Legs(), () => throw new OperationCanceledException())));
        Ask(Legs());
        Assert.Equal(1, fits);
    }
}
