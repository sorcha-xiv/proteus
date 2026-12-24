using System;
using System.Linq;
using System.Numerics;

namespace Proteus.Services;

internal static partial class SingleRefit
{
    /// <summary>How a done job's message says that the finished fit shows more skin through its cloth than the garment did as
    /// made. Callers look for these words to warn the wearer (docs/refit-ipc.md), so they stay as they are.</summary>
    internal const string MoreSkin = "More skin shows through than as made";

    /// <summary>Where the finished fit is looked at: chest, waist, hips and thighs, from all round.</summary>
    private static readonly ClothView.Camera[] ShowingViews = [.. from height in new[] { 1.22f, 1.02f, 0.86f, 0.62f }
                                                                  from yaw in new[] { 0f, 50f, 130f, 180f, -130f, -50f }
                                                                  select new ClothView.Camera(new Vector3(0f, height, 0f), ClothView.ChestHalf, yaw)];

    /// <summary><see cref="MoreSkin"/> with the <see cref="Solid"/> pixels (about 1 mm² each) of the view that gained most, or nothing. Read off
    /// the model handed over: how deep the press left skin says nothing of whether anything shows, and other passes follow it.</summary>
    private static string Showing(ModelParts author, byte[] fitted, BodyRetarget.SkinVariants? variants)
    {
        if (ModelPartReader.Read(fitted) is not { } model) return string.Empty;
        ModelParts made = BodyRetarget.Without(author, variants?.Bare), worn = BodyRetarget.Without(model, variants?.Bare);
        var (shown, was) = ShowingViews.Select(view => (Shown: Solid(worn, view), Was: Solid(made, view))).MaxBy(v => v.Shown - v.Was);
        return shown - was > ShowingTolerance ? $" {MoreSkin}: {shown} px against {was}." : string.Empty;
    }

    /// <summary>The pixels of a view in the middle of a patch of skin at least 3 px wide: a thinner sliver, as along a trim
    /// that stands a hair off, is hardly seen.</summary>
    private static int Solid(ModelParts model, ClothView.Camera view)
    {
        var through = ClothView.Through(ClothView.Draw(model, view, frontOnly: true)).ToHashSet();
        return through.Count(i => through.Contains(i - 1) && through.Contains(i + 1)
                                  && through.Contains(i - ClothView.Size) && through.Contains(i + ClothView.Size));
    }

    /// <summary>The pixels one view may gain unsaid (100). Skin plainly through the cloth gained 103 ("Edin", a ruffle under the
    /// cups) to 352 ("Sadist", its strap joins); pinpricks and slivers by a trim, 93 and less.</summary>
    private const int ShowingTolerance = 100;
}
