using Newtonsoft.Json;
using Proteus;
using Xunit;

namespace Proteus.Tests;

/// <summary>
/// Proteus (Sorcha build) switches its automatic mod rewriting off once for every config, and a later choice sticks.
/// </summary>
public class SorchaBuildDefaultsTests
{
    [Fact]
    public void A_new_config_starts_with_mod_rewriting_off()
    {
        var config = new Configuration();
        config.Migrate();
        config.ApplySorchaBuildDefaults();

        Assert.False(config.AutoHairPort);
        Assert.False(config.AutoHatCompat);
        Assert.False(config.AutoRepointVariants);
        Assert.False(config.AutoOldBiboSkin);
        Assert.True(config.SorchaBuildDefaultsApplied);
        Assert.False(config.WantsWhatsNew(Plugin.CurrentWhatsNew));
    }

    [Fact]
    public void An_existing_config_has_mod_rewriting_switched_off_once()
    {
        var config = JsonConvert.DeserializeObject<Configuration>(
            $$"""{"Version":{{Configuration.CurrentVersion}},"AutoHairPort":true,"AutoHatCompat":true,"AutoRepointVariants":true,"AutoOldBiboSkin":true,"WhatsNewShown":2}""")!;
        config.Migrate();
        config.ApplySorchaBuildDefaults();

        Assert.False(config.AutoHairPort);
        Assert.False(config.AutoHatCompat);
        Assert.False(config.AutoRepointVariants);
        Assert.False(config.AutoOldBiboSkin);
        Assert.Equal(Plugin.CurrentWhatsNew, config.WhatsNewShown);

        // The player turns them back on; the next load keeps them.
        config.AutoHairPort = true;
        config.AutoHatCompat = true;
        config.AutoRepointVariants = true;
        config.AutoOldBiboSkin = true;
        var back = JsonConvert.DeserializeObject<Configuration>(JsonConvert.SerializeObject(config))!;
        back.Migrate();
        back.ApplySorchaBuildDefaults();

        Assert.True(back.AutoHairPort);
        Assert.True(back.AutoHatCompat);
        Assert.True(back.AutoRepointVariants);
        Assert.True(back.AutoOldBiboSkin);
    }

    [Fact]
    public void An_old_config_ends_off_after_upstream_turns_hats_on()
    {
        var config = new Configuration { Version = 7, AutoHatCompat = false };
        config.Migrate();
        Assert.True(config.AutoHatCompat);   // upstream's v8 step

        config.ApplySorchaBuildDefaults();
        Assert.False(config.AutoHatCompat);
    }
}
