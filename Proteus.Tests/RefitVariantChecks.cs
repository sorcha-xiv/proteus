using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Proteus.Services;
using Xunit;
using Xunit.Abstractions;

namespace Proteus.Tests;

// Use the outfit's own masks for both the original and fitted models. The detector under
// test cannot tell us which skin the game draws when an option is selected.
internal static class RefitVariantChecks
{
    internal static ModelParts Draw(ModelParts model, string slot, ushort mask)
        => BodyRetarget.Without(model, BodyRetarget.UndrawnVariants(model.AttributeNames, slot, mask));

    internal static void CheckFullShape(ITestOutputHelper output, string option, ModelParts drawn, ModelParts original)
    {
        static IEnumerable<int> Skin(ModelParts m) => m.Parts
            .Where(p => p.Island < 0 && SecondSkinWriter.IsBodySkinMaterial(p.Material)).SelectMany(p => p.Triangles);
        Assert.Equal(Skin(original), Skin(drawn));
        var was = FaceNormals(original).ToArray();
        var now = FaceNormals(drawn).ToArray();
        Assert.Equal(was.Length, now.Length);
        // A collapsed triangle makes a hole too. Ignore only faces already flat in the source.
        int damaged = was.Zip(now).Count(pair => pair.First.LengthSquared() > 1e-24f
            && !(pair.Second.LengthSquared() > 1e-24f && Vector3.Dot(pair.First, pair.Second) > 0f));
        Assert.True(damaged == 0, $"{option}: {damaged} folded or collapsed faces");
        CheckSurface(output, option, drawn, drawn);
    }

    internal static void CheckSurface(ITestOutputHelper output, string name, ModelParts cloth, ModelParts skin)
    {
        var points = FacePoke.SkinOf(skin, interior: true);
        float depth = FacePoke.Find(FacePoke.ClothOf(cloth), points, whole: true, small: true)
            .Select(p => p.Depth).DefaultIfEmpty().Max();
        output.WriteLine($"   {name}, including skin edges and face centres: {depth * 1000:0.000} mm");
        Assert.True(depth < SkinPress.FineFloor, $"{name}: {depth * 1000:0.000} mm through");
    }

    // Rebuilding can drop a body accessory and renumber the meshes that follow it.
    private static IEnumerable<Vector3> FaceNormals(ModelParts model)
    {
        Vector3 At(int v) => new(model.Positions[3 * v], model.Positions[3 * v + 1], model.Positions[3 * v + 2]);
        foreach (var p in model.Parts.Where(p => p.Island < 0 && (FacePoke.IsCloth(p) || SecondSkinWriter.IsBodySkinMaterial(p.Material))))
            for (int i = 0; i < p.Triangles.Length; i += 3)
            {
                var a = At(p.Triangles[i]);
                yield return Vector3.Cross(At(p.Triangles[i + 1]) - a, At(p.Triangles[i + 2]) - a);
            }
    }
}
