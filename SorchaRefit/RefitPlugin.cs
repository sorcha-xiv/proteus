using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Proteus.Interop;
using Proteus.Services;

namespace SorchaRefit;

/// <summary>
/// Sorcha Refit: Proteus's body refit IPC under the <see cref="Prefix"/> labels, and the UV maps the refit reads across
/// body families, downloaded into this plugin's own config folder like Proteus does. Nothing else of Proteus starts, so it
/// runs beside any Proteus, which keeps its own labels, maps and settings.
/// </summary>
public sealed class RefitPlugin : IDalamudPlugin
{
    /// <summary>The labels Sorcha calls (Sorcha's ProteusRefit).</summary>
    private const string Prefix = "SorchaRefit.";

    private readonly UVMapDownloadService mapDownloads;
    private readonly UvMapsCoordinator maps;
    private readonly RefitIpcProvider refit;

    public RefitPlugin(IDalamudPluginInterface pluginInterface, IPluginLog log)
    {
        var dataDir = pluginInterface.ConfigDirectory.FullName;
        var uvRemap = new UVRemapService(log, dataDir);
        // Built before any map is read, as in Proteus's Plugin: it swaps a staged map into place on construction.
        mapDownloads = new UVMapDownloadService(log, dataDir);
        // Starts the men's maps when a refit first needs them; there is no composite to redraw when they arrive.
        maps = new UvMapsCoordinator(uvRemap, mapDownloads, () => false, () => { });
        mapDownloads.EnsureMapsAsync();
        refit = new RefitIpcProvider(pluginInterface, uvRemap, () => true, log, Prefix);
    }

    public void Dispose()
    {
        refit.Dispose();
        maps.Dispose();
        mapDownloads.Dispose();
    }
}
