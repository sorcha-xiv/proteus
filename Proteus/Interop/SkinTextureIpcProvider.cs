using System;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Services;
using Proteus.Services;

namespace Proteus.Interop;

/// <summary>
/// Skin textures across body layouts for other plugins (<c>docs/refit-ipc.md</c>, "Skin textures"): a texture made for
/// one UV layout carried into another through the UV transfer maps (<see cref="UVRemapService.ConvertSheet"/>). Proteus
/// writes nothing for it; the caller decides where the texture goes.
/// <para/>
/// Served beside <see cref="RefitIpcProvider"/> under the same prefix, Proteus's or Sorcha Refit's. A caller tells
/// whether a build offers the label by whether it is registered, so the refit API's version, which rises only when
/// refitted models change, stays as it is.
/// </summary>
public sealed class SkinTextureIpcProvider : IDisposable
{
    /// <summary>The side of the square sheet the transfer maps work at.</summary>
    internal const int Sheet = 4096;

    private readonly UVRemapService uvRemap;
    private readonly IPluginLog log;
    private readonly ICallGateProvider<byte[], int, int, string, string, (byte[]? Rgba, int Width, int Height, string Message)> convert;

    public SkinTextureIpcProvider(IDalamudPluginInterface pluginInterface, UVRemapService uvRemap, IPluginLog log, string prefix = RefitIpcProvider.ProteusPrefix)
    {
        this.uvRemap = uvRemap;
        this.log = log;
        convert = pluginInterface.GetIpcProvider<byte[], int, int, string, string, (byte[]? Rgba, int Width, int Height, string Message)>(prefix + "ConvertSkinTexture");
        convert.RegisterFunc(Convert);
    }

    /// <summary>
    /// <paramref name="rgba"/> (red, green, blue, alpha, <paramref name="width"/> pixels a row), drawn for layout
    /// <paramref name="from"/>, carried into layout <paramref name="to"/> ("bibo", "gen3" or "gen2", as
    /// <see cref="UVRemapService.InferBodyType"/> names a body material's): a 4096 square sheet, or 2048 × 4096 for the
    /// mirrored vanilla layout. Pixels no map reaches are transparent black. Null with the reason when the pixels do not
    /// match the size given or no shipped map joins the two layouts (or it has not downloaded yet). Every channel moves
    /// as it is, alpha included, so a mask kept in a texture's alpha moves with it. Runs on the caller's thread and takes
    /// seconds, the first call for a pair longer while its map loads: call it off the framework thread.
    /// </summary>
    internal (byte[]? Rgba, int Width, int Height, string Message) Convert(byte[] rgba, int width, int height, string from, string to)
    {
        if (rgba is null || width <= 0 || height <= 0 || width > Sheet * 2 || height > Sheet * 2 || rgba.Length != (long)width * height * 4)
            return (null, 0, 0, "The pixels do not match the size given.");
        if (string.IsNullOrEmpty(from) || string.IsNullOrEmpty(to))
            return (null, 0, 0, "Both layouts must be named.");
        try
        {
            // ConvertSheet expands a mirrored source to the sheet itself; any other source must already be the maps' size.
            var (source, w, h) = UVRemapService.DoubledSpaceOf(from) is null && (width != Sheet || height != Sheet)
                ? (UVRemapService.ResizeBilinear(rgba, width, height, Sheet, Sheet), Sheet, Sheet)
                : (rgba, width, height);
            return uvRemap.ConvertSheet(source, w, h, from, to, Sheet) is { } converted
                ? (converted.Rgba, converted.W, converted.H, "Converted.")
                : (null, 0, 0, $"No transfer map joins the {from} and {to} layouts here yet.");
        }
        catch (Exception ex)
        {
            log.Error(ex, "[Proteus] skin texture IPC: conversion failed");
            return (null, 0, 0, "The conversion failed: " + ex.Message);
        }
    }

    public void Dispose()
    {
        convert.UnregisterFunc();
    }
}
