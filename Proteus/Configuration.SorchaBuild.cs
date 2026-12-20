using System;

namespace Proteus;

/// <summary>
/// Proteus (Sorcha build) is installed for Sorcha's body refit, so it rewrites no other author's mod on its own until
/// the player turns that on: <see cref="AutoHairPort"/> and <see cref="AutoHatCompat"/> (hair mods),
/// <see cref="AutoRepointVariants"/> and <see cref="AutoOldBiboSkin"/> (worn gear) write into the mod itself, and what
/// they wrote stays after Proteus is uninstalled. Every config, new or carried over from Proteus or an earlier Sorcha
/// build, has all four switched off once; a later choice in Settings sticks. Kept apart from <see cref="Migrate"/> and
/// its version so the fork rebases on upstream's own migrations without touching them.
/// </summary>
public partial class Configuration
{
    /// <summary>Whether <see cref="ApplySorchaBuildDefaults"/> has run on this config. False when missing.</summary>
    public bool SorchaBuildDefaultsApplied { get; set; }

    /// <summary>
    /// Switches the automatic mod rewriting off, once. The release notes up to now announce it as on, so they are marked
    /// read with it.
    /// </summary>
    internal void ApplySorchaBuildDefaults()
    {
        if (SorchaBuildDefaultsApplied) return;
        AutoHairPort = false;
        AutoHatCompat = false;
        AutoRepointVariants = false;
        AutoOldBiboSkin = false;
        WhatsNewShown = Math.Max(WhatsNewShown, Plugin.CurrentWhatsNew);
        SorchaBuildDefaultsApplied = true;
    }
}
