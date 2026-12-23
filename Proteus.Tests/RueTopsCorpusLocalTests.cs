using System.Linq;
using Proteus.Services;
using Xunit;
using Xunit.Abstractions;

namespace Proteus.Tests;

/// <summary>
/// Every Rue+ top installed under <c>PROTEUS_MODS</c> (<see cref="RefitCorpus"/>), refitted through the refit IPC onto
/// RueXB+ Small, Puffy and Puffy+Buff as Sorcha asks for it (Gen A hips, its size read off the model and settled by the
/// option's size word), and drawn as a camera sees the chest (<see cref="ChestRender.BustShowing"/>): no fit may show
/// more skin through its cloth near the nipples than the author's own model does on Rue+, past <see cref="Tolerance"/>.
/// <para/>
/// With <c>PROTEUS_RENDERS</c> set, the run leaves there <c>corpus.tsv</c> and two pictures per top, from the front and
/// from below and behind (<see cref="ChestRender.WriteBelow"/>): its author's model on Rue+ above its fit onto each
/// chest, since a count cannot tell a nipple pressed into a pit or a breast the cloth left bare.
/// <para/>
/// The tuned cases each fixed one outfit and measured it with the press's own reading, which could not see what it
/// missed: "[Adonis] Justice - Lotus Dust" onto Puffy+Buff read clean and showed the areola's rim through the cloth in
/// game. This reads every top the same way, by what shows.
/// </summary>
[Trait("Speed", "Slow")]
[Trait("Suite", "Diagnostic")]
[Collection(RefitCorpus.Collection)]
public class RueTopsCorpusLocalTests(ITestOutputHelper output)
{
    /// <summary>Skin pixels (about 1 mm² each) a fit may show near the nipples past its author's model (20).</summary>
    private const int Tolerance = ClothView.Tolerance;

    private static readonly string[] Chests = ["Small", "Puffy", "Puffy+Buff"];

    [LocalDataFact(RefitCorpus.Rue, RefitCorpus.RueXb)]
    public void Every_Rue_top_onto_RueXB_shows_no_more_bust_skin_than_its_author()
    {
        string target = LocalData.Path(RefitCorpus.RueXb), source = LocalData.Path(RefitCorpus.Rue);
        var tops = SingleRefit.Sizes(target, "_top", "0201");
        var genA = SingleRefit.Sizes(target, "_dwn", "0201").First(o => o.FullLabel.EndsWith("Gen A"));
        RefitCorpus.Run(new RefitCorpus.Gate<Made, Drawn>
        {
            Garments = () => RefitCorpus.Garments("_top"),
            Kind = "Rue+ tops",
            Where = "near the nipples",
            ResultFile = "corpus.tsv",
            SizeColumn = "chest",
            Sizes = [.. Chests.Select(chest => tops.First(o => o.FullLabel.EndsWith(" " + chest)))],
            Author = file =>
            {
                var model = RefitCorpus.Read(System.IO.File.ReadAllBytes(file.Path));
                var options = BodyRetarget.SwitchedSkin(model, "_top");
                return new Made(options, Showing(model, options));
            },
            AuthorShown = author => author.Model.Shown,
            Requests = (file, chest) => [new SingleRefit.Request(file.Path, "_top", "0201", source, null, null, target, chest.Rel, null,
                                                                 TargetLegs: genA.Rel, SourceHint: file.Hint)],
            Fit = (author, models) => Showing(RefitCorpus.Read(models[0]!), author.Options),
            Read = (author, fit) => new RefitCorpus.Reading(fit.Shown, author.Model.Shown, fit.Shown > author.Model.Shown + Tolerance),
            Sheet = (author, fits, name) =>
            {
                ModelParts?[] rows = [author.Model.Model, .. fits.Select(f => f?.Model)];
                ChestRender.Write(rows, name);
                ChestRender.WriteBelow(rows, name);
            },
        }, output);
    }

    /// <summary>A top as its author made it: its switched skins and what it shows on Rue+.</summary>
    private sealed record Made(BodyRetarget.SkinVariants? Options, Drawn Model);

    /// <summary>The skin a model shows near the nipples, and the model drawn so.</summary>
    private sealed record Drawn(int Shown, ModelParts Model);

    /// <summary>The most a model shows with either of its switched skins drawn alone, and the model drawn so: drawn
    /// together, the bare chest reads through the cups of the covered one.</summary>
    private static Drawn Showing(ModelParts model, BodyRetarget.SkinVariants? options)
    {
        if (options is null) return new Drawn(ChestRender.BustShowing(model), model);
        ModelParts one = BodyRetarget.Without(model, options.Bare), other = BodyRetarget.Without(model, options.Covered);
        int first = ChestRender.BustShowing(one), second = ChestRender.BustShowing(other);
        return first >= second ? new Drawn(first, one) : new Drawn(second, other);
    }
}
