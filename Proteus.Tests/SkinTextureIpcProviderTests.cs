using System;
using System.IO;
using System.Linq;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Services;
using NSubstitute;
using Proteus.Interop;
using Proteus.Services;
using Xunit;

namespace Proteus.Tests;

/// <summary>
/// The skin texture IPC (docs/refit-ipc.md, "Skin textures"): its label under either prefix, what a conversion refuses,
/// and a conversion within one layout, which needs no transfer map.
/// </summary>
public sealed class SkinTextureIpcProviderTests : IDisposable
{
    // No uvmaps folder here, so any conversion that needs a map finds none.
    private readonly string root = Path.Combine(Path.GetTempPath(), "proteus-skin-ipc-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
    }

    private SkinTextureIpcProvider Provider(IDalamudPluginInterface? pi = null, string prefix = "Proteus.Refit.")
    {
        pi ??= Substitute.For<IDalamudPluginInterface>();
        var log = Substitute.For<IPluginLog>();
        return new SkinTextureIpcProvider(pi, new UVRemapService(log, root), log, prefix);
    }

    [Theory]
    [InlineData("Proteus.Refit.")]
    [InlineData("SorchaRefit.")]
    public void Registers_its_label_under_the_prefix(string prefix)
    {
        var pi = Substitute.For<IDalamudPluginInterface>();
        _ = Provider(pi, prefix);

        Assert.Equal([prefix + "ConvertSkinTexture"], pi.ReceivedCalls().Select(c => (string)c.GetArguments()[0]!).ToArray());
    }

    [Fact]
    public void Refuses_pixels_that_do_not_match_their_size()
    {
        var (rgba, _, _, message) = Provider().Convert(new byte[15], 2, 2, "bibo", "gen3");

        Assert.Null(rgba);
        Assert.Contains("size", message);
    }

    [Fact]
    public void Answers_null_with_why_when_no_map_joins_the_layouts()
    {
        var (rgba, _, _, message) = Provider().Convert(new byte[4 * 4 * 4], 4, 4, "bibo", "gen3");

        Assert.Null(rgba);
        Assert.Contains("bibo", message);
    }

    [Fact]
    public void Within_one_layout_brings_the_texture_to_the_sheet_unchanged_in_colour()
    {
        var red = Enumerable.Range(0, 2 * 2).SelectMany(_ => new byte[] { 200, 10, 20, 255 }).ToArray();

        var (rgba, width, height, _) = Provider().Convert(red, 2, 2, "bibo", "bibo");

        Assert.NotNull(rgba);
        Assert.Equal((SkinTextureIpcProvider.Sheet, SkinTextureIpcProvider.Sheet), (width, height));
        Assert.Equal(new byte[] { 200, 10, 20, 255 }, rgba![^4..]);
    }
}
