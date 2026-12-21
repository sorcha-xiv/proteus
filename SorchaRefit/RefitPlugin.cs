using Dalamud.Interface;
using Dalamud.Interface.ImGuiNotification;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Ipc.Exceptions;
using Dalamud.Plugin.Services;
using Proteus.Interop;
using Proteus.Services;

namespace SorchaRefit;

/// <summary>
/// Sorcha Refit: Proteus's body refit IPC and its skin texture conversion under the <see cref="Prefix"/> labels, and the
/// UV maps both read across body families, downloaded into this plugin's own config folder like Proteus does. Nothing else of Proteus starts, so it
/// runs beside any Proteus, which keeps its own labels, maps and settings. Its Open and Settings buttons in the plugin
/// installer open Sorcha's studio, since it has no window of its own.
/// </summary>
public sealed class RefitPlugin : IDalamudPlugin
{
    /// <summary>The labels Sorcha calls (Sorcha's ProteusRefit).</summary>
    private const string Prefix = "SorchaRefit.";

    /// <summary>Sorcha's label that opens its studio (Sorcha's Plugin).</summary>
    private const string OpenSorchaLabel = "Sorcha.Open";

    private readonly IUiBuilder ui;
    private readonly ICallGateSubscriber<object> sorchaOpen;
    private readonly INotificationManager notifications;
    private readonly UVMapDownloadService mapDownloads;
    private readonly UvMapsCoordinator maps;
    private readonly RefitIpcProvider refit;
    private readonly SkinTextureIpcProvider skinTextures;

    public RefitPlugin(IDalamudPluginInterface pluginInterface, IPluginLog log, INotificationManager notifications)
    {
        this.notifications = notifications;
        ui = pluginInterface.UiBuilder;
        sorchaOpen = pluginInterface.GetIpcSubscriber<object>(OpenSorchaLabel);
        ui.OpenMainUi += OpenSorcha;
        ui.OpenConfigUi += OpenSorcha;

        var dataDir = pluginInterface.ConfigDirectory.FullName;
        var uvRemap = new UVRemapService(log, dataDir);
        // Built before any map is read, as in Proteus's Plugin: it swaps a staged map into place on construction.
        mapDownloads = new UVMapDownloadService(log, dataDir);
        // Starts the men's maps when a refit first needs them; there is no composite to redraw when they arrive.
        maps = new UvMapsCoordinator(uvRemap, mapDownloads, () => false, () => { });
        mapDownloads.EnsureMapsAsync();
        refit = new RefitIpcProvider(pluginInterface, uvRemap, () => true, log, Prefix);
        skinTextures = new SkinTextureIpcProvider(pluginInterface, uvRemap, log, Prefix);
    }

    private void OpenSorcha()
    {
        try
        {
            sorchaOpen.InvokeAction();
        }
        catch (IpcNotReadyError)
        {
            notifications.AddNotification(new Notification
            {
                Content = "Sorcha Refit works through Sorcha. Install or enable Sorcha to open it.",
                Type = NotificationType.Warning,
            });
        }
    }

    public void Dispose()
    {
        ui.OpenMainUi -= OpenSorcha;
        ui.OpenConfigUi -= OpenSorcha;
        refit.Dispose();
        skinTextures.Dispose();
        maps.Dispose();
        mapDownloads.Dispose();
    }
}
