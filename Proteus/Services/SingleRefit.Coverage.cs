namespace Proteus.Services;

internal static partial class SingleRefit
{
    // A deep intersection may be hidden by another layer. Only redo a top that visibly exceeds its author's
    // coverage after pressing, and judge both finished models with the same cameras as the corpus.
    private static (ModelParts Model, int Seen, int Limit)? ExcessShowing(ModelParts author, Outcome fit)
    {
        if (fit.Model == null || ModelPartReader.Read(fit.Model) is not { } model) return null;
        int seen = ClothView.BustShowing(model);
        if (seen <= ClothView.Tolerance) return null;
        int limit = ClothView.BustShowing(author) + ClothView.Tolerance;
        return seen > limit ? (model, seen, limit) : null;
    }

    // Try the local correction first. Only spread it over the surrounding panel if the local fit still fails.
    private static readonly float[] CoverageRadii = [0.025f, 0.05f];

    private static bool ClearsClipping(Outcome corrected, ModelParts original, int limit)
    {
        if (corrected.Model == null || ModelPartReader.Read(corrected.Model) is not { } model
            || ClothView.Tips(model) is not { Length: 2 } tips || ClothView.NearTips(model, tips) > limit)
            return false;
        var before = ClothView.Tips(original);
        return before.Length == 2 && ClothView.Exposed(model, before) <= ClothView.Exposed(original, before);
    }

    private static BodyRetarget.SlotPair ProjectSlivers(BodyRetarget.SlotPair pair, UVRemapService? maps, bool male)
    {
        if (pair.Correspondence is UvAtlasCorrespondence && pair.SourceModel != null && pair.TargetModel != null
            && BodyCorrespondence.TryBuild(pair.Correspondence.Source, BodyRetarget.Uv(pair.SourceModel), pair.Target,
                                           BodyRetarget.Uv(pair.TargetModel), pair.Slot, out var projected, out _, out _,
                                           maps, male, projectSlivers: true))
            pair = pair with { Correspondence = projected! };
        return pair;
    }
}
