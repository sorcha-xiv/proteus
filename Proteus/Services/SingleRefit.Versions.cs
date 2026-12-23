using System;
using System.Collections.Generic;
using System.Linq;

namespace Proteus.Services;

internal static partial class SingleRefit
{
    /// <summary>
    /// The two custom attributes (<c>atrx_</c>) a garment draws one of two whole versions of itself by: each tags its own
    /// copy of the same skin, and the cloth that goes with it.
    /// <para/>
    /// "Cowkini" draws the chest squeezed into a worn bra or bare over one pulled down. Read as one garment, the new body's
    /// chest was put in once, under both bras, and pressed up to 33 mm in to lie behind the lower one too. Each version is
    /// fitted without the other's parts instead, and both are written under the author's switches (<see cref="Join"/>), so
    /// the fit holds whichever the wearer turns on.
    /// </summary>
    internal sealed record Versions(string First, string Second);

    /// <summary>The garment's two versions, or null. Most of each copy's UVs must be the other's too: they stay as they were
    /// however far a bra squeezes one copy, and skin drawn only where a sleeve or stocking is switched off reaches far past
    /// the band left under it. Skin switched by IMC variants is <see cref="BodyRetarget.SwitchedSkin"/>'s.</summary>
    /// <param name="uv">The garment's UVs (<see cref="BodyRetarget.Uv"/>).</param>
    internal static Versions? VersionsOf(ModelParts garment, float[] uv)
    {
        var skin = garment.Parts.Where(p => p.Island < 0 && SecondSkinWriter.IsBodySkinMaterial(p.Material)).ToList();
        var tags = garment.AttributeNames.Take(32).Select((name, i) => (Name: name, Bit: 1u << i))
            .Where(t => BodyAtrSwitches.IsCustom(t.Name))
            .Select(t => (t.Name, t.Bit, Points: skin.Where(p => (p.AttributeMask & t.Bit) != 0)
                .SelectMany(p => p.Triangles).Select(v => (uv[v * 2], uv[v * 2 + 1])).ToHashSet()))
            .Where(t => t.Points.Count > 0).ToList();

        Versions? found = null;
        int most = 0;
        for (int a = 0; a < tags.Count; a++)
            for (int b = a + 1; b < tags.Count; b++)
            {
                if (garment.Parts.Any(p => (p.AttributeMask & tags[a].Bit) != 0 && (p.AttributeMask & tags[b].Bit) != 0)) continue;
                int shared = tags[a].Points.Count(tags[b].Points.Contains);
                if (shared <= most || shared * 2 <= Math.Max(tags[a].Points.Count, tags[b].Points.Count)) continue;
                (most, found) = (shared, new Versions(tags[a].Name, tags[b].Name));
            }
        return found;
    }

    /// <summary>Both versions fitted and joined; null when either cannot be, for the garment to be fitted as one.</summary>
    private static Outcome? FitVersions(ModelParts garment, byte[] garmentBytes, Versions versions, string description,
                                        Func<ModelParts, byte[], Outcome> fit, Action<string>? log)
    {
        try
        {
            if (Without(versions.Second) is { Model: { } first } outcome && Without(versions.First) is { Model: { } second } other
                && Join(first, second, versions) is { } joined)
                return outcome with
                {
                    Model = joined,
                    OtherPlanIndex = outcome.Plans + other.PlanIndex,
                    Plans = outcome.Plans + other.Plans,
                    Message = $"{outcome.Message} With {versions.Second} drawn instead of {versions.First}:{other.Message[description.Length..]}",
                };
            log?.Invoke($"refit versions: {versions.First} and {versions.Second} fitted as one, a fit was refused or the two do not go into one model");
        }
        catch (ModelAttributeWriter.ModelEditException ex)
        {
            log?.Invoke($"refit versions: {versions.First} and {versions.Second} fitted as one, {ex.Message}");
        }
        return null;

        Outcome Without(string tag)
        {
            var bytes = WithoutVersion(garmentBytes, garment, tag);
            return fit(ModelPartReader.Read(bytes)!, bytes);
        }
    }

    /// <summary>The garment without the parts <paramref name="tag"/> switches.</summary>
    internal static byte[] WithoutVersion(byte[] garmentBytes, ModelParts garment, string tag)
    {
        var kept = BodyRetarget.Without(garment, new HashSet<string> { tag }).Parts.Where(p => p.Island < 0)
            .Select(p => p.Label).ToHashSet(StringComparer.Ordinal);
        return ModelSubsetWriter.Keep(garmentBytes, garment, kept, out _, clearVariants: false);
    }

    /// <summary>One model of two fits, every part of each drawn only with its version's attribute; null when one model cannot
    /// hold both.</summary>
    internal static byte[]? Join(byte[] first, byte[] second, Versions versions)
    {
        if (SecondSkinWriter.DrawnMaterialNames(first).Union(SecondSkinWriter.DrawnMaterialNames(second)).Count() > SecondSkinWriter.MaxMaterials)
            return null;
        first = Tagged(first, versions.First);
        second = Tagged(second, versions.Second);
        var layers = SecondSkinWriter.DrawnMaterialNames(second).Select(material => new SecondSkinLayer
        {
            MaterialName = material,
            Geometry = [new ContentGeometry(second, m => string.Equals(m, material, StringComparison.Ordinal))],
        }).ToList();
        var joined = SecondSkinWriter.Build(Array.Empty<SecondSkinWriter.SourceSpec>(), layers, first, out _);
        return Faces(joined) == Faces(first) + Faces(second) ? joined : null;

        static int Faces(byte[] model) => ModelPartReader.Read(model)?.Parts.Where(p => p.Island < 0).Sum(p => p.Triangles.Length) ?? 0;
    }

    private static byte[] Tagged(byte[] model, string tag)
        => ModelAttributeWriter.AddAttribute(model, tag, ModelPartReader.Read(model)!.Parts.Where(p => p.Island < 0)
            .Select(p => (p.Mesh, p.Submesh)).ToList());
}
