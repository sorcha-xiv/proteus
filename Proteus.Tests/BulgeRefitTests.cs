using System;
using System.Security.Cryptography;
using Proteus.Services;
using Xunit;

namespace Proteus.Tests;

/// <summary>
/// The featureless bulge through <see cref="BodyRetarget.Plan"/>: a garment covering the crotch of a body with a penis is
/// fitted over a smooth bulge instead, and every other refit comes out exactly as it did before the bulge existed.
/// </summary>
public partial class BulgeRefitTests
{
    /// <summary>
    /// The refits the bulge must never touch, hashed as they came out before it was built: a women's pair, a men's pair
    /// whose pouch is its own material, and the same garment kept and swapped. Captured on the code before the bulge
    /// (2026-11-18, build 1482); the two across body mods re-recorded when the crotch ease stopped taking cloth below its
    /// author's leg share, and when it stopped leaving a strip leaning on one leg more than its author did. Any other change here is the bulge reaching a refit it must leave alone.
    /// </summary>
    [Theory]
    [Trait("Plan", "AC-featureless-bulge-7")]
    [InlineData("women", false, false, "601EA4F93F43CE3F1531E99FC4D20EAD1280265C3A706D89906BEAB4F3FA94C6")]
    [InlineData("women", true, true, "41E0EF770A89011E1A745316916C8C46B17A9FC77256955E803CCC9A3C309C05")]
    [InlineData("pouch", false, false, "601EA4F93F43CE3F1531E99FC4D20EAD1280265C3A706D89906BEAB4F3FA94C6")]
    [InlineData("pouch", true, true, "B0BFF99CFBA4342D6813220A0C7B7D37EFCA35C3C2ADD030A50D76410BEF74C7")]
    public void Plan_without_a_bulge_is_bit_identical(string bodies, bool replaceSkin, bool acrossBodies, string expected)
    {
        bool pouch = bodies == "pouch";
        var source = SyntheticCrotch.Body(pouch: pouch);
        var target = SyntheticCrotch.Body(pouch: pouch, scale: 1.05f);
        var garment = SyntheticCrotch.Garment(SyntheticCrotch.Briefs, stitch: _ => true,
                                              skin: (part, p) => part == SyntheticCrotch.Part.Hips && p.Y > SyntheticCrotch.Crotch + 0.07f);
        var parts = ModelPartReader.Read(garment)!;
        var pairs = new[] { SyntheticCrotch.Pair(source, target) };

        var planned = BodyRetarget.Plan(parts, (byte[])garment.Clone(), pairs, garmentSlot: "_dwn",
                                        replaceSkin: replaceSkin, acrossBodies: acrossBodies);

        string actual = Convert.ToHexString(SHA256.HashData(planned.Model));
        Assert.True(expected == actual, $"hash {bodies}/{replaceSkin}/{acrossBodies} = {actual}");
    }
}
