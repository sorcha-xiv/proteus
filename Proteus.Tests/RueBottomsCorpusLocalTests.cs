using System.Linq;
using Proteus.Services;
using Xunit;
using Xunit.Abstractions;

namespace Proteus.Tests;

/// <summary>
/// Every Rue+ bottom installed under <c>PROTEUS_MODS</c> (<see cref="RefitCorpus"/>), refitted through the refit IPC
/// onto RueXB+ Gen A, Gen B and Gen C as Sorcha asks for it (its size read off the model and settled by the option's
/// size word), and drawn as a camera sees the crotch, standing and with the thighs turned (<see cref="CrotchRender"/>):
/// in no pose may a fit show more skin through its cloth near the crotch than the author's own model does on Rue+ in
/// that pose, past <see cref="Tolerance"/>.
/// <para/>
/// With <c>PROTEUS_RENDERS</c> set, the run leaves there <c>bottoms.tsv</c> (the pose a fit shows the most skin past its
/// author's in, and every pose's count beside the author's, with how much of it rose over the cloth) and one picture
/// per bottom: its author's model on Rue+
/// above its fit onto each size, pose after pose, the counted skin in red.
/// <para/>
/// A fit read standing tells nothing of the legs: panties whose gusset the refit rigged to the hips, over skin that
/// follows the thighs, lie clean until the legs move and then show the skin through their front.
/// </summary>
[Trait("Speed", "Slow")]
[Trait("Suite", "Diagnostic")]
[Collection(RefitCorpus.Collection)]
public class RueBottomsCorpusLocalTests(ITestOutputHelper output)
{
    /// <summary>Skin pixels (about 1 mm² each) a fit may show near the crotch, in one pose, past its author's model
    /// in that pose (20).</summary>
    private const int Tolerance = 20;

    private static readonly string[] Legs = ["Gen A", "Gen B", "Gen C"];

    [LocalDataFact(RefitCorpus.Rue, RefitCorpus.RueXb)]
    public void Every_Rue_bottom_onto_RueXB_shows_no_more_crotch_skin_than_its_author_in_any_pose()
    {
        string target = LocalData.Path(RefitCorpus.RueXb), source = LocalData.Path(RefitCorpus.Rue);
        var legs = SingleRefit.Sizes(target, "_dwn", "0201");
        bool draw = ClothRender.Folder is not null;
        byte[] bare = System.IO.File.ReadAllBytes(BodySizeCatalog.ResolveCaseInsensitive(target, legs.First(o => o.FullLabel.EndsWith(Legs[0])).Rel));
        var crotch = BodyRetarget.FindCrotch([(RefitCorpus.Read(bare), ModelSkinReader.Read(bare, null, null)!)]);
        RefitCorpus.Run(new RefitCorpus.Gate<Made, CrotchRender.Look>
        {
            Garments = () => RefitCorpus.Garments("_dwn"),
            Kind = "Rue+ bottoms",
            Where = "near the crotch",
            ResultFile = "bottoms.tsv",
            SizeColumn = "legs",
            MoreColumns = "pose\tposes",
            Sizes = [.. Legs.Select(gen => legs.First(o => o.FullLabel.EndsWith(gen)))],
            Author = file =>
            {
                byte[] bytes = System.IO.File.ReadAllBytes(file.Path);
                var options = BodyRetarget.SwitchedSkin(RefitCorpus.Read(bytes), "_dwn");
                return new Made(options, Showing(bytes, options, draw));
            },
            AuthorShown = author => author.Look.Shown.Max(),
            Requests = (file, size) => [new SingleRefit.Request(file.Path, "_dwn", "0201", source, null, null, target, size.Rel, null,
                                                                SourceHint: file.Hint)],
            Fit = (author, models) => Showing(models[0]!, author.Options, draw, crotch),
            Read = (author, fit) =>
            {
                // The pose that shows the most past the author's model stands for the fit.
                int worst = Enumerable.Range(0, CrotchRender.Poses.Length).MaxBy(p => fit.Shown[p] - author.Look.Shown[p]);
                return new RefitCorpus.Reading(fit.Shown[worst], author.Look.Shown[worst],
                    fit.Shown[worst] > author.Look.Shown[worst] + Tolerance,
                    CrotchRender.Poses[worst].Name + "\t" + string.Join(", ", CrotchRender.Poses.Select((pose, p) =>
                        $"{pose.Name} {fit.Shown[p]}/{author.Look.Shown[p]}" + (fit.Over[p] > 0 ? $" ({fit.Over[p]} over the cloth)" : ""))));
            },
            Sheet = (author, fits, name) => CrotchRender.Write([author.Look.Strip, .. fits.Select(f => f?.Strip)], name),
        }, output);
    }

    /// <summary>A bottom as its author made it: its switched skins and what it shows on Rue+.</summary>
    private sealed record Made(BodyRetarget.SkinVariants? Options, CrotchRender.Look Look);

    /// <summary>What a model shows, the most of its two switched skins drawn alone when it has them; nothing in any
    /// pose for a model without skin at the crotch.</summary>
    internal static CrotchRender.Look Showing(byte[] bytes, BodyRetarget.SkinVariants? options, bool draw, BodyRetarget.CrotchAnchor? at = null)
    {
        var model = RefitCorpus.Read(bytes);
        if (options is null) return CrotchRender.Of(bytes, model, draw, at) ?? CrotchRender.Look.Nothing;
        var one = CrotchRender.Of(bytes, BodyRetarget.Without(model, options.Bare), draw, at) ?? CrotchRender.Look.Nothing;
        var other = CrotchRender.Of(bytes, BodyRetarget.Without(model, options.Covered), draw, at) ?? CrotchRender.Look.Nothing;
        return one.Total >= other.Total ? one : other;
    }
}
