using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using Proteus.Services;
using Xunit;
using Xunit.Abstractions;

namespace Proteus.Tests;

/// <summary>
/// Every outfit installed under <c>PROTEUS_MODS</c> that was made on Eve, Gen3, Tre, Bibo+ or YAB (<see cref="ModOutfits"/>), its top,
/// legs and shoes refitted together onto RueXB+ Small and Puffy+Buff, Gen A, as Sorcha asks for them, and read as the game
/// draws them, faces from their front only, from chest to thigh all round and from below, and chest to hips again as worn
/// (<see cref="BonePose.Worn"/>), where cloth rigged unlike the skin under it opens. Each view counts three
/// <see cref="Faults"/>, and a fit fails when one view shows more of one than the author's outfit does in the same view,
/// past <see cref="Tolerance"/>. A top with two skins to switch between is read with each. It also
/// fails when its top and legs, which meet at the waist, follow the bones less alike there than the author's
/// (<see cref="WaistJoinLocalTests"/>).
/// Where an outfit has no piece for the chest or the legs, the bare body is drawn there.
/// <para/>
/// With <c>PROTEUS_RENDERS</c> set, the run leaves there <c>outfits.tsv</c>, whose last column lists a fit's faults by view
/// with where the largest spot lies on the model as made, not posed (mm: x to the wearer's left, y up from the floor, z
/// forward; for a hole, the inside of the body seen through it, then where it opens), and five sheets per outfit (chest and waist, hips and
/// thighs, from below, the chest worn, waist and hips worn): the author's above each fit, holes in magenta, other
/// faults yellow to red. <c>PROTEUS_OUTFIT_INSPECT</c>, set, also takes outfits made on Rue+ and leaves every fitted model
/// beside the sheets, to look into one mod. <c>PROTEUS_OUTFIT_ONTO</c> fits them onto another body or size.
/// </summary>
[Trait("Speed", "Slow")]
[Trait("Suite", "Diagnostic")]
[Collection(RefitCorpus.Collection)]
public class OutfitsCorpusLocalTests(ITestOutputHelper output)
{
    /// <summary>Pixels (about 1 mm² each) of one fault a view may show past the author's: this many, and this share of
    /// the author's, since an opening or a hem reads differently on another body.</summary>
    private const int Tolerance = ClothView.Tolerance;
    private const float ToleranceShare = 0.25f;

    /// <summary>How far behind a face turned away the next one must lie to be the far side of the body (30 mm), and not the
    /// outside of the same cloth's lining.</summary>
    private const float Deep = 0.03f;

    private static readonly bool Inspect = Environment.GetEnvironmentVariable("PROTEUS_OUTFIT_INSPECT") is { Length: > 0 };

    /// <summary>The body mod the outfits are fitted onto, its chest sizes and its legs, by the names its options give them:
    /// <c>PROTEUS_OUTFIT_ONTO</c> ("Rue+|Yiggle - Large|Skull Crushers - A"), else the corpus's own.</summary>
    internal static readonly (string Body, string[] Chests, string Legs) Onto =
        Environment.GetEnvironmentVariable("PROTEUS_OUTFIT_ONTO") is { Length: > 0 } asked
            ? asked.Split('|') is [var body, .. var chests, var legs] && chests.Length > 0 ? (body, chests, legs)
                : throw new InvalidOperationException("PROTEUS_OUTFIT_ONTO takes body|chest|legs")
            : ("RUEXB+", ["Small", "Puffy+Buff"], "Gen A");

    internal static bool Named(BodyOption size, string name) => size.FullLabel.Split('·').Last().Trim() == name;

    /// <summary>All round, with how far down a view from below looks from there: a hole in the crease under a breast shows
    /// only from behind each side, and only from a little below.</summary>
    private static readonly (string Name, float Yaw, float Below)[] Around =
        [("front", 0f, -40f), ("left", 50f, -40f), ("left behind", 130f, -20f), ("back", 180f, -40f), ("right behind", -130f, -20f), ("right", -50f, -40f)];

    /// <summary>The chest as worn from its sides too, where the cloth beside a breast is seen straight on: from nearer the
    /// front the breast hides skin that comes through there.</summary>
    private static readonly (string Name, float Yaw, float Below)[] Sides = [("left side", 75f, 0f), ("right side", -75f, 0f)];

    /// <summary>One view: a place on the body, from where, and whether the outfit is posed as worn
    /// (<see cref="BonePose.Worn"/>).</summary>
    private readonly record struct Shot(string Name, ClothView.Camera Camera, bool Worn = false);

    /// <summary>The sheets, each a list of views: a place on the body from all round, level or from below.</summary>
    private static readonly (string Name, Shot[] Views)[] Sheets =
    [
        ("", [.. Ring("chest", 1.22f, 0.17f), .. Ring("waist", 1.02f, 0.17f)]),
        ("-low", [.. Ring("hips", 0.86f, 0.17f), .. Ring("thighs", 0.62f, 0.17f)]),
        ("-below", [.. Ring("chest from below", 1.16f, 0.18f, below: true), .. Ring("hips from below", 0.86f, 0.18f, below: true)]),
        ("-worn", [.. Ring("worn chest", 1.22f, 0.17f, worn: true), .. Ring("worn chest", 1.22f, 0.17f, worn: true, around: Sides),
            .. Ring("worn chest from below", 1.16f, 0.18f, below: true, worn: true)]),
        ("-worn-low", [.. Ring("worn waist", 1.02f, 0.17f, worn: true), .. Ring("worn hips", 0.86f, 0.17f, worn: true)]),
    ];

    private static readonly Shot[] Views = [.. Sheets.SelectMany(s => s.Views)];

    /// <summary>How far behind skin the cloth it came through may lie (30 mm): a pushed-out bust carries it no deeper.</summary>
    private const float CloseBehind = 0.03f;

    /// <summary>How far to each side, in pixels, the cloth of an opened seam lies (3, about 3 mm).</summary>
    private const int SeamHalf = 3;

    /// <summary>How far out on the arm the body's open wrists start (410 mm), which the game closes with hands no outfit here
    /// has. Seen from the side as worn, they would count as holes.</summary>
    private const float Wrists = 0.41f;

    private static readonly string[] Faults = ["hole", "skin through cloth", "cloth under skin"];

    [LocalDataFact(RefitCorpus.RueXb, LocalData.UvMaps)]
    public void Every_outfit_onto_RueXB_shows_no_more_faults_than_its_author()
    {
        string mods = LocalData.Path(LocalData.Mods);
        var (body, chestNames, legsName) = Onto;
        string target = Path.Combine(mods, body);
        var allChests = SingleRefit.Sizes(target, "_top", "0201");
        BodyOption[] chests = [.. chestNames.Select(chest => allChests.First(o => Named(o, chest)))];
        string targetLegs = SingleRefit.Sizes(target, "_dwn", "0201").First(o => Named(o, legsName)).Rel;
        var bare = new Dictionary<string, byte[]>
        {
            ["_top"] = File.ReadAllBytes(BodySizeCatalog.ResolveCaseInsensitive(target, chests[0].Rel)),
            ["_dwn"] = File.ReadAllBytes(BodySizeCatalog.ResolveCaseInsensitive(target, targetLegs)),
        };
        RefitCorpus.Run(new RefitCorpus.Gate<Made, Fitted>
        {
            Garments = () => ModOutfits.All(mods, rue: Inspect),
            Kind = "outfits",
            Where = "past the author's",
            ResultFile = "outfits.tsv",
            SizeColumn = "chest",
            MoreColumns = "faults",
            Sizes = chests,
            Maps = new UVRemapService(NSubstitute.Substitute.For<Dalamud.Plugin.Services.IPluginLog>(), LocalData.Path(LocalData.UvMaps)),
            Author = file =>
            {
                byte[][] models = [.. Pieces(file).Select(piece => File.ReadAllBytes(piece.File))];
                string body = Path.Combine(mods, file.Outfit!.Body);
                string? half = BareHalf(file, models[0]);
                if (half is not null)
                    models = [.. models, File.ReadAllBytes(SingleRefit.Sizes(body, half, "0201").Select(o => BodySizeCatalog.ResolveCaseInsensitive(body, o.Rel)).First(File.Exists))];
                HashSet<Face> shown = [];
                return new Made(file, models, half, Drawn(models, file, null, shown.UnionWith), shown);
            },
            AuthorShown = author => author.Drawn.Sum(state => state.Sum(v => v.Sum(spot => spot.Pixels))),
            Requests = (file, chest) => Requests(file, mods, target, chest.Rel, targetLegs),
            Fit = (author, models) =>
            {
                // A piece the refit refused is worn as made.
                var worn = models.Select((model, piece) => model ?? author.Models[piece]).ToList();
                if (author.Half is { } half) worn.Add(bare[half]);
                return new Fitted(worn, Drawn(worn, author.File, author.Shown));
            },
            Read = Read,
            Sheet = Draw,
        }, output);
    }

    /// <summary>An outfit as made: its models, the bare half of the body last where <paramref name="Half"/> names its slot,
    /// what each state and view of it shows, and the faces of its cloth any of them shows.</summary>
    private sealed record Made(RefitCorpus.Garment File, byte[][] Models, string? Half, Spot[][][] Drawn, HashSet<Face> Shown);

    /// <summary>One face of a garment, told by its place on the texture, which a refit leaves.</summary>
    private readonly record struct Face(string Material, Vector2 A, Vector2 B, Vector2 C);

    /// <summary>The slot the game draws bare beside this outfit: the chest over legs alone, or the legs under a top that has
    /// none with it and no skin of its own below the hips (850 mm up).</summary>
    private static string? BareHalf(RefitCorpus.Garment file, byte[] garment)
    {
        if (file.Outfit!.Slot == "_dwn") return "_top";
        if (file.Outfit.Legs is not null) return null;
        var read = RefitCorpus.Read(garment);
        return read.Parts.Where(p => p.Island < 0 && SecondSkinWriter.IsBodySkinMaterial(p.Material)).SelectMany(p => p.Triangles)
            .Any(v => read.Positions[v * 3 + 1] < 0.85f) ? null : "_dwn";
    }

    /// <summary>One fit of it.</summary>
    private sealed record Fitted(IReadOnlyList<byte[]> Models, Spot[][][] Drawn);

    /// <summary>One fault in one view: its pixels, and the size and place of its largest spot.</summary>
    /// <param name="Edge">The middle of what the viewer sees right round it, nearest first: for a hole, where it opens.</param>
    private readonly record struct Spot(int Pixels, int Largest, Vector3 At, Vector3 Edge);

    /// <summary>The refits that fit an outfit onto one chest size and the legs, as Sorcha asks for them, one per piece.</summary>
    internal static IReadOnlyList<SingleRefit.Request> Requests(RefitCorpus.Garment file, string mods, string target, string chest, string legs)
        => [.. Pieces(file).Select(piece =>
        {
            string Folder(string? body) => Path.Combine(mods, body ?? file.Outfit!.Body);
            string own = Folder(BodyOf(file, piece.Slot)), legsBody = Folder(BodyOf(file, "_dwn"));
            string? outfitLegs = piece.Slot == "_dwn" ? null : LegsOf(file);
            return new SingleRefit.Request(piece.File, piece.Slot, "0201", own, null, null, target, piece.Slot == "_top" ? chest : legs, null,
                TargetLegs: piece.Slot == "_top" ? legs : null, OutfitLegs: outfitLegs,
                SourceHint: piece.Hint, OutfitLegsHint: piece.Slot == "_dwn" ? null : LegsHintOf(file),
                OutfitTop: piece.Slot == "_dwn" && file.Outfit!.Slot == "_top" && own == Folder(BodyOf(file, "_top")) ? file.Path : null,
                TargetTop: piece.Slot == "_dwn" ? chest : null, OutfitLegsBody: outfitLegs is null || legsBody == own ? null : legsBody);
        })];

    /// <summary>The body mod's folder a piece of the outfit was made on.</summary>
    private static string? BodyOf(RefitCorpus.Garment file, string slot)
        => slot == file.Outfit!.Slot ? file.Outfit.Body : slot == "_dwn" ? file.Outfit.LegsBody : slot == "_sho" ? file.Outfit.ShoesBody : file.Outfit.Body;

    /// <summary>The outfit's legs, the garment itself where it is them.</summary>
    private static string? LegsOf(RefitCorpus.Garment file) => file.Outfit!.Slot == "_dwn" ? file.Path : file.Outfit.Legs;

    private static string? LegsHintOf(RefitCorpus.Garment file) => file.Outfit!.Slot == "_dwn" ? file.Hint : file.Outfit.LegsHint;

    /// <summary>The models of an outfit, the garment's own first.</summary>
    private static IEnumerable<(string Slot, string File, string? Hint)> Pieces(RefitCorpus.Garment file)
    {
        yield return (file.Outfit!.Slot, file.Path, file.Hint);
        if (file.Outfit.Legs is { } legs) yield return ("_dwn", legs, file.Outfit.LegsHint);
        if (file.Outfit.Shoes is { } shoes) yield return ("_sho", shoes, file.Outfit.ShoesHint);
    }

    private static IEnumerable<Shot> Ring(string name, float height, float half, bool below = false, bool worn = false,
                                          (string Name, float Yaw, float Below)[]? around = null)
        => (around ?? Around).Select(a => new Shot($"{name}, {a.Name}", new ClothView.Camera(new Vector3(0f, height, 0f), half, a.Yaw, below ? a.Below : 0f), worn));

    /// <summary>An outfit in one state, as made and as worn, with its points' places on the texture.</summary>
    private sealed record State(ModelParts Standing, ModelParts Worn, float[] Uv)
    {
        internal ModelParts For(Shot shot) => shot.Worn ? Worn : Standing;

        /// <summary>The face a view numbers <paramref name="id"/>.</summary>
        internal Face FaceOf(ClothView.View view, int id)
        {
            var (p, t) = view.Ids[id];
            var part = view.Parts[p];
            Vector2 At(int k) => part.Triangles[t * 3 + k] is var v && v * 2 + 1 < Uv.Length ? new(Uv[v * 2], Uv[v * 2 + 1]) : default;
            return new(part.Material, At(0), At(1), At(2));
        }
    }

    /// <summary>The outfit's states: as the mod's default options draw it, and when its garment has two skins to switch
    /// between, with each of them.</summary>
    private static List<State> States(IReadOnlyList<byte[]> models, RefitCorpus.Garment file)
    {
        var parts = models.Select(RefitCorpus.Read).ToList();
        var posed = parts.Select((p, i) => BonePose.Worn(p, ModelSkinReader.Read(models[i], null, null)!)).ToList();
        // Read off the author's garment: a refit may leave out what it was switched by.
        float[] uv = [.. models.SelectMany(BodyRetarget.Uv)];
        var skins = BodyRetarget.SwitchedSkin(RefitCorpus.Read(File.ReadAllBytes(file.Path)), file.Outfit!.Slot);
        State Without(IEnumerable<string> hidden)
        {
            var off = hidden.ToHashSet();
            ModelParts Worn(List<ModelParts> pieces) => pieces.Select(p => BodyRetarget.Without(p, off)).Aggregate(CrumpleStagesLocalTests.Merge);
            return new State(Worn(parts), Worn(posed), uv);
        }
        return skins is null ? [Without(file.Outfit.Hidden)]
            : [Without(file.Outfit.Hidden.Except(skins.Covered).Union(skins.Bare)), Without(file.Outfit.Hidden.Except(skins.Bare).Union(skins.Covered))];
    }

    /// <param name="shown">The author's faces to hold a fit to, null for the author's own outfit.</param>
    private static Spot[][][] Drawn(IReadOnlyList<byte[]> models, RefitCorpus.Garment file, HashSet<Face>? shown, Action<IEnumerable<Face>>? seen = null)
        => [.. States(models, file).Select(state => Views.Select(v =>
        {
            var (view, faults) = Look(state, v, shown);
            seen?.Invoke(view.Id.Where(id => id >= 0).Distinct().Where(id => view.Cloth[view.Ids[id].Part]).Select(id => state.FaceOf(view, id)));
            return faults.Select(fault => Largest(fault.Marked, fault.View, state.Standing)).ToArray();
        }).ToArray())];

    /// <summary>One view as the game draws it, and the pixels of each of <see cref="Faults"/>. A hole is where a face turned
    /// away lies nearest and nothing, or the far side of the body, shows instead. Cloth under skin counts only by faces the
    /// author's outfit <paramref name="shown"/>: the lid that closes a waistband inside the body is seen on neither.</summary>
    private static (ClothView.View Shown, (HashSet<int> Marked, ClothView.View View)[] Faults) Look(State state, Shot shot, HashSet<Face>? shown)
    {
        var (outfit, camera) = (state.For(shot), shot.Camera);
        var all = ClothView.Draw(outfit, camera);
        var drawn = ClothView.Draw(OutfitHolesLocalTests.Facing(outfit, camera.ToCamera), camera, clothBeneath: true);
        var holes = Enumerable.Range(0, all.Id.Length)
            .Where(i => all.Id[i] >= 0 && (drawn.Id[i] < 0 || all.Depth[i] - drawn.Depth[i] > Deep)
                        && MathF.Abs(all.CentreAt(i, state.Standing).X) < Wrists).ToHashSet();
        var over = ClothRender.Over(drawn).Where(i => shown?.Contains(state.FaceOf(drawn, drawn.ClothId![i])) != false).ToHashSet();
        return (drawn, [(holes, all), (ClothView.Through(drawn).Where(i => ThroughCloth(drawn, i)).ToHashSet(), drawn), (over, drawn)]);
    }

    /// <summary>Whether skin <see cref="ClothView.Through"/> found between cloth comes through it: cloth lies close behind,
    /// or right beside it on two sides, as along a seam that opened. Bare skin a neckline frames has neither, and a bigger
    /// bust fills more of the opening with it.</summary>
    internal static bool ThroughCloth(ClothView.View view, int i)
    {
        bool Cloth(int from, int step) => Enumerable.Range(1, SeamHalf).Select(k => from + step * k)
            .Any(j => j >= 0 && j < view.Id.Length && view.Id[j] >= 0 && view.Cloth[view.Ids[view.Id[j]].Part]);
        return view.Depth[i] - view.ClothDepth![i] < CloseBehind
               || Cloth(i, 1) && Cloth(i, -1) || Cloth(i, ClothView.Size) && Cloth(i, -ClothView.Size);
    }

    /// <summary>The largest of the spots the marked pixels make, touching side by side, placed on the outfit as
    /// made.</summary>
    private static Spot Largest(HashSet<int> marked, ClothView.View view, ModelParts standing)
    {
        var left = new HashSet<int>(marked);
        List<int> largest = [];
        while (left.Count > largest.Count)
        {
            List<int> spot = [left.First()];
            left.Remove(spot[0]);
            for (int k = 0; k < spot.Count; k++)
            {
                int x = spot[k] % ClothView.Size;
                foreach (int next in new[] { spot[k] - ClothView.Size, spot[k] + ClothView.Size, x > 0 ? spot[k] - 1 : -1, x < ClothView.Size - 1 ? spot[k] + 1 : -1 })
                    if (left.Remove(next)) spot.Add(next);
            }
            if (spot.Count > largest.Count) largest = spot;
        }
        if (largest.Count == 0) return default;
        Vector3 Middle(IReadOnlyCollection<int> of) => of.Aggregate(Vector3.Zero, (sum, i) => sum + view.CentreAt(i, standing)) / Math.Max(1, of.Count);
        int[] round = [.. largest.SelectMany(i => new[] { i - ClothView.Size, i + ClothView.Size, i - 1, i + 1 }).Distinct()
            .Where(i => i >= 0 && i < view.Id.Length && view.Id[i] >= 0 && !marked.Contains(i)).OrderByDescending(i => view.Depth[i])];
        return new Spot(marked.Count, largest.Count, Middle(largest), Middle(round[..(round.Length / 2)]));
    }

    private static string Mm(Vector3 at) => $"{at.X * 1000f:F0} {at.Y * 1000f:F0} {at.Z * 1000f:F0}";

    /// <summary>How much more of a fault a fit's view shows than its author's, zero within the tolerance.</summary>
    private static int Past(Spot fit, Spot author)
        => fit.Pixels - author.Pixels is var more && more > Tolerance + ToleranceShare * author.Pixels ? more : 0;

    private static RefitCorpus.Reading Read(Made author, Fitted fit)
    {
        var faults = (from state in Enumerable.Range(0, fit.Drawn.Length)
                      from view in Enumerable.Range(0, Views.Length)
                      from kind in Enumerable.Range(0, Faults.Length)
                      let now = fit.Drawn[state][view][kind]
                      let was = author.Drawn[state][view][kind]
                      let more = Past(now, was)
                      where more > 0
                      orderby more descending
                      select (More: more, Text: $"{Faults[kind]} {now.Pixels}/{was.Pixels} px, {Views[view].Name}{(state > 0 ? ", other skin" : "")}, "
                          + $"largest {now.Largest} px at {Mm(now.At)}{(kind == 0 ? $", opening at {Mm(now.Edge)}" : "")}")).ToList();
        if (author.File.Outfit is { Slot: "_top", Legs: not null })
        {
            // The views draw the models standing as made, where a waist that opens in motion is closed.
            var (now, was) = (WaistJoinLocalTests.Apart(fit.Models[0], fit.Models[1]), WaistJoinLocalTests.Apart(author.Models[0], author.Models[1]));
            if (now.Count > was.Count)
                faults.Add((now.Count - was.Count, $"waist parts in motion at {now.Count}/{was.Count} places, most {now[0].Differs:F3} of the weight at "
                    + $"{now[0].At.X * 1000f:F0} {now[0].At.Y * 1000f:F0} {now[0].At.Z * 1000f:F0}"));
        }
        return new RefitCorpus.Reading(faults.Sum(f => f.More), author.Drawn.Sum(state => state.Sum(v => v.Sum(spot => spot.Pixels))),
            faults.Count > 0, string.Join("; ", faults.Select(f => f.Text)));
    }

    private static void Draw(Made author, IReadOnlyList<Fitted?> fits, string name)
    {
        if (ClothRender.Folder is not { } folder) return;
        if (Inspect)
            for (int size = 0; size < fits.Count; size++)
                foreach (var ((slot, _, _), model) in Pieces(author.File).Zip(fits[size]?.Models ?? (IReadOnlyList<byte[]>)[]))
                    File.WriteAllBytes(Path.Combine(folder, $"{name}-{size + 1}{slot}.mdl"), model);
        // Every state is counted; the one drawn is the one with the most past the author's, over all sizes.
        int state = Enumerable.Range(0, author.Drawn.Length).MaxBy(s => fits.OfType<Fitted>().Sum(fit => Enumerable.Range(0, Views.Length)
            .Sum(v => Faults.Select((_, kind) => Past(fit.Drawn[s][v][kind], author.Drawn[s][v][kind])).Sum())));
        State?[] rows = [.. fits.Select(f => f?.Models).Prepend((IReadOnlyList<byte[]>)author.Models).Select(models => models is null ? null : States(models, author.File)[state])];
        foreach (var (sheet, views) in Sheets)
        {
            int width = ClothView.Size * views.Length;
            var rgb = ClothRender.Blank(width, ClothView.Size * rows.Length);
            for (int row = 0; row < rows.Length; row++)
                for (int c = 0; rows[row] is { } outfit && c < views.Length; c++)
                {
                    int left = c * ClothView.Size, above = row * ClothView.Size;
                    var (shown, faults) = Look(outfit, views[c], row > 0 ? author.Shown : null);
                    ClothRender.Paint(shown, faults[1].Marked.Union(faults[2].Marked).ToHashSet(), rgb, width, left, above);
                    foreach (int i in faults[0].Marked)
                    {
                        int o = ((above + i / ClothView.Size) * width + left + i % ClothView.Size) * 3;
                        (rgb[o], rgb[o + 1], rgb[o + 2]) = (200, 0, 200);
                    }
                }
            ClothRender.WritePng(rgb, width, ClothView.Size * rows.Length, name + sheet);
        }
    }
}
