using System.Linq;
using Proteus.Services;
using Xunit;
using Confidence = Proteus.Services.BodySizeMatch.Confidence;

namespace Proteus.Tests;

/// <summary>A garment's size by how its mod names it (<see cref="SizeNames"/>), and which reading wins over which
/// (<see cref="SingleRefit.Settle"/>), on sizes named as the body mods name theirs.</summary>
public class SizeNamesTests
{
    private static readonly BodyOption[] YabChests = Sizes("_top", "None", "Small", "Buff Small", "Medium", "Buff Medium",
        "Large", "Buff Large", "YAB Small", "YAB Buff Small", "YAB Medium", "YAB Buff Medium", "YAB Large", "YAB Buff Large");
    private static readonly BodyOption[] YabLegs = Sizes("_dwn", "None", "Watermelon Crushers", "Watermelon Crushers - Small Butt",
        "Skullcrushers", "Skullcrushers - Small Butt", "YAB Watermelon Crushers", "YAB Watermelon Crushers - Small Butt",
        "YAB Skullcrushers", "YAB Skullcrushers - Small Butt");
    private static readonly BodyOption[] BiboChests = Sizes("_top", "", "SFW Bra - Small", "SFW Bra - X-Large", "Nude - Small", "Nude - X-Large");
    private static readonly BodyOption[] BiboLegs = Sizes("_dwn", "", "SFW Undies - Medium", "SFW Undies - Large", "Type A - Medium", "Type A - Large");
    private static readonly BodyOption[] RueLegs = Sizes("_dwn", "None", "Watermelon Crushers - A", "Skull Crushers - A", "Small - Skull Crushers - A");

    private static BodyOption[] Sizes(string slot, string section, params string[] names)
        => [.. names.Select(name => new BodyOption("Body", section, name, name + ".mdl", "", slot))];

    private static string? First(BodyOption[] sizes, string? name) => SizeNames.Named(name, sizes).FirstOrDefault()?.Name;

    [Theory]
    [InlineData("YAB Medium_Buff", "YAB Buff Medium")]
    [InlineData("YAB Large", "YAB Large")]
    [InlineData("YAB Small_Medium Buff", "YAB Buff Small")]
    [InlineData("YAB Dress\nYAB L · SC · Corset Squish", "YAB Large")]
    [InlineData("M", "Medium")]
    [InlineData("YAB S-M-L", null)]
    [InlineData("YAB Red", null)]
    [InlineData("YAB Women's dress", null)]
    [InlineData(null, null)]
    public void A_chest_is_told_by_its_size_and_build(string? name, string? size) => Assert.Equal(size, First(YabChests, name));

    [Theory]
    [InlineData("YAB sc", "YAB Skullcrushers")]
    [InlineData("YAB wc small", "YAB Watermelon Crushers - Small Butt")]
    [InlineData("YAB Leg Options / Skullcrushers", "YAB Skullcrushers")]
    [InlineData("YAB small butt", "YAB Watermelon Crushers - Small Butt")]
    [InlineData("YAB S", null)]
    [InlineData("YAB Large", null)]
    public void Legs_are_told_by_their_shape_and_butt(string name, string? size) => Assert.Equal(size, First(YabLegs, name));

    [Fact]
    public void Each_body_mods_own_words_are_read()
    {
        Assert.Equal("SFW Undies - Large", First(BiboLegs, "Bibo+ Large"));
        Assert.Equal("Type A - Large", First(BiboLegs, "Bibo+ Type A - Large"));
        Assert.Equal("SFW Bra - X-Large", First(BiboChests, "X-Large - Small/Medium Butt"));
        Assert.Equal("Skull Crushers - A", First(RueLegs, "Rue+ SC"));
        Assert.Equal("Small - Skull Crushers - A", First(RueLegs, "Rue+ SC small"));
    }

    private static (string? Size, string Reading) Settled(Confidence confidence, bool fromCloth, string? hint, params (int Size, float Rms)[] scores)
    {
        var (option, reading) = SingleRefit.Settle(new BodySizeMatch.Ranking(confidence,
            [.. scores.Select(s => new BodySizeMatch.Score(YabChests[s.Size], 0f, s.Rms))], fromCloth), YabChests, hint);
        return (option?.Name, reading);
    }

    [Fact]
    public void A_clear_reading_of_the_skin_wins_over_the_name()
        => Assert.Equal("Small", Settled(Confidence.Likely, false, "Large", (0, 0.001f), (4, 0.004f)).Size);

    /// <summary>Skin its author reshaped lies close to no size (2.3 mm), so a size near it that the mod names is the one.</summary>
    [Fact]
    public void Of_skin_its_author_reshaped_the_named_size_is_taken_when_it_is_near()
    {
        Assert.Equal("Medium", Settled(Confidence.Likely, false, "Medium", (4, 0.0023f), (2, 0.0028f)).Size);
        Assert.Equal("Large", Settled(Confidence.Likely, false, "Small", (4, 0.0023f), (2, 0.0028f)).Size);
        Assert.Equal("Large", Settled(Confidence.Likely, false, "Medium", (4, 0.0012f), (2, 0.0014f)).Size);
        Assert.Equal("Large", Settled(Confidence.Likely, false, null, (4, 0.0023f), (2, 0.0028f)).Size);
    }

    [Fact]
    public void Of_sizes_the_skin_cannot_tell_apart_the_named_one_is_taken_and_else_only_a_close_tie()
    {
        Assert.Equal("Medium", Settled(Confidence.Ambiguous, false, "Medium", (4, 0.0100f), (2, 0.0104f)).Size);
        Assert.Null(Settled(Confidence.Ambiguous, false, null, (4, 0.0100f), (2, 0.0104f)).Size);
        // Further off than the sizes it cannot tell apart, yet near enough for the mod's word; not the line that says less.
        Assert.Equal("Large", Settled(Confidence.Ambiguous, false, "Large\nMedium", (0, 0.0022f), (2, 0.0023f), (4, 0.0031f)).Size);
        // Named, but not one the skin allows: as unnamed.
        Assert.Equal("Small", Settled(Confidence.Ambiguous, false, "Large", (0, 0.0022f), (2, 0.0023f), (4, 0.0040f)).Size);
        Assert.Null(Settled(Confidence.Ambiguous, false, "Small", (4, 0.0100f), (2, 0.0104f)).Size);
        Assert.Equal("Large", Settled(Confidence.Ambiguous, false, "Small", (4, 0.0020f), (2, 0.0021f)).Size);
    }

    [Theory]
    [InlineData("YAB", "YAB Small")]
    [InlineData("YAB Dress", "YAB Small")]
    [InlineData("Rue+", "Small")]
    [InlineData(null, "Small")]
    public void Of_two_bodies_sizes_scoring_alike_the_one_on_the_named_body_is_taken(string? name, string size)
        => Assert.Equal(size, Settled(Confidence.Ambiguous, true, name, (0, 0.0020f), (6, 0.0021f)).Size);

    [Fact]
    public void With_no_skin_the_name_is_taken_and_else_a_clear_reading_of_the_cloth()
    {
        Assert.Equal("Large", Settled(Confidence.NoBodyMesh, false, "Large").Size);
        Assert.Null(Settled(Confidence.NoBodyMesh, false, null).Size);
        Assert.Equal("Large", Settled(Confidence.Likely, true, "Large", (0, 0.002f), (4, 0.004f)).Size);
        Assert.Equal("Small", Settled(Confidence.Likely, true, null, (0, 0.002f), (4, 0.004f)).Size);
        Assert.Null(Settled(Confidence.TooLittle, false, null, (0, 0.002f)).Size);
    }
}
