namespace Proteus.Services;

internal static partial class SingleRefit
{
    // A deep intersection may be hidden by another layer. Only redo a top that visibly exceeds its author's
    // coverage after pressing, and judge both finished models with the same cameras as the corpus.
    private static int? ExcessShowing(ModelParts author, Outcome fit)
    {
        if (fit.Model == null || ModelPartReader.Read(fit.Model) is not { } model) return null;
        int seen = ClothView.BustShowing(model);
        return seen > ClothView.Tolerance && seen > ClothView.BustShowing(author) + ClothView.Tolerance ? seen : null;
    }

    // Missing skin must never win by reporting zero pixels.
    private static bool ShowsLess(Outcome corrected, int seen)
        => corrected.Model != null && ModelPartReader.Read(corrected.Model) is { } model
            && ClothView.Tips(model) is { Length: 2 } tips && ClothView.NearTips(model, tips) < seen;

    private static BodyRetarget.SlotPair SpanCovered(BodyRetarget.SlotPair pair, UVRemapService? maps, bool male)
    {
        if (pair.Correspondence is UvAtlasCorrespondence && pair.SourceModel != null && pair.TargetModel != null
            && BodyCorrespondence.TryBuild(pair.Correspondence.Source, BodyRetarget.Uv(pair.SourceModel), pair.Target,
                                           BodyRetarget.Uv(pair.TargetModel), pair.Slot, out var projected, out _, out _,
                                           maps, male, projectSlivers: true))
            pair = pair with { Correspondence = projected! };
        return pair with { SpanCovered = true };
    }
}
