using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Proteus.Services;

/// <summary>
/// The body size a clothing mod names in its own words, among the sizes a body mod lists. Authors write one size many ways:
/// "Medium_Buff" for "Buff Medium", "sc small" for "Skullcrushers - Small Butt", "Large" for "SFW Undies - Large". Both
/// sides are read as the same few words, of three kinds: how large, buff or not, and which legs. A size answers a name when
/// it carries one of the name's words of every kind the sizes differ in. <see cref="SupportedBodies.SizeNamed"/> reads one
/// size word against a known body's table; this reads any body mod's own list.
/// </summary>
internal static class SizeNames
{
    private const RegexOptions Loose = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    private static readonly Regex Size = new(
        @"(?<![\p{L}\p{N}'’])(extra[ _-]?small|extra[ _-]?large|x[ _-]small|x[ _-]large|xxs|xs|xxl|xl|s|m|l|small|med|medium|large)(?![\p{L}\p{N}])", Loose);

    private static readonly Regex Buff = new(@"(?<![\p{L}\p{N}])buff(?![\p{L}\p{N}])", Loose);

    private static readonly Regex Legs = new(
        @"(?<![\p{L}\p{N}])(?:(?<wc>wc|watermelon(?:[ _-]?crushers?)?)|(?<sc>sc|skull[ _-]?crushers?)|(?<yanilla>yanilla))(?![\p{L}\p{N}])", Loose);

    /// <summary>The butt size a chest option may name beside its own: "X-Large - Small/Medium Butt".</summary>
    private static readonly Regex ButtSize = new(@"[\p{L}-]+(?:/[\p{L}-]+)* butt(?![\p{L}\p{N}])", Loose);

    private static readonly Regex AnyWord = new(@"[\p{L}\p{N}]+", Loose);

    /// <summary>A text's words by kind, and the rest of them.</summary>
    private sealed record Words(HashSet<string> Sizes, HashSet<string> Buffs, HashSet<string> Shapes, HashSet<string> Others)
    {
        public HashSet<string>[] Kinds => [Sizes, Buffs, Shapes];
    }

    /// <summary>
    /// The sizes <paramref name="name"/> can mean, the likeliest first: those without a word of a kind the name leaves out
    /// ("Large" is not "Buff Large" when both are listed), then those sharing more of its other words, such as the body's
    /// name, then as listed. Empty when it names none of them.
    /// </summary>
    /// <param name="name">Lines of text, the most telling first; the first to name a size decides.</param>
    public static IReadOnlyList<BodyOption> Named(string? name, IEnumerable<BodyOption> sizes)
    {
        var listed = sizes.Select(size => (Size: size, Words: Read(size.Name, size.Slot))).ToList();
        foreach (var line in (name ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            if (listed.Count == 0) break;
            var asked = Read(line, listed[0].Size.Slot);
            // A word none of the sizes carries says nothing here, a dress's "L" of legs that differ only by their shape, and
            // neither do all of them at once, "S-M-L".
            foreach (var (kind, index) in asked.Kinds.Select((kind, index) => (kind, index)))
            {
                var carried = listed.SelectMany(size => size.Words.Kinds[index]).ToHashSet(StringComparer.Ordinal);
                kind.IntersectWith(carried);
                if (kind.Count > 1 && kind.Count == carried.Count) kind.Clear();
            }
            // Beside legs told by their shape, a size alone is the chest's of the same dress: "S" is no small butt.
            if (asked.Shapes.Count == 0 && !asked.Others.Contains("butt") && listed.Any(size => size.Words.Shapes.Count > 0)) asked.Sizes.Clear();
            if (asked.Kinds.All(kind => kind.Count == 0)) continue;

            int Unasked(Words words) => words.Kinds.Zip(asked.Kinds).Count(pair => pair.Second.Count == 0 && pair.First.Count > 0);
            var meant = listed.Where(size => size.Words.Kinds.Zip(asked.Kinds).All(pair => pair.Second.Count == 0 || pair.First.Overlaps(pair.Second)))
                              .OrderBy(size => Unasked(size.Words))
                              .ThenByDescending(size => size.Words.Others.Count(asked.Others.Contains))
                              .Select(size => size.Size).ToList();
            if (meant.Count > 0) return meant;
        }
        return [];
    }

    /// <summary>Those of <paramref name="sizes"/> that carry a word of <paramref name="name"/> the others lack, such as the
    /// name of one of two bodies a folder holds ("YAB Watermelon Crushers" beside "Watermelon Crushers"); empty when no word
    /// tells them apart.</summary>
    public static IReadOnlyList<BodyOption> Sharing(string? name, IReadOnlyCollection<BodyOption> sizes)
    {
        var said = AnyWord.Matches(name ?? "").Select(m => m.Value.ToLowerInvariant()).Where(word => word.Length >= NameLength).ToHashSet(StringComparer.Ordinal);
        var listed = sizes.Select(size => (Size: size, Read(size.Name, size.Slot).Others)).ToList();
        said.RemoveWhere(word => listed.All(size => size.Others.Contains(word)));
        return [.. listed.Where(size => size.Others.Overlaps(said)).Select(size => size.Size)];
    }

    /// <summary>The shortest word that names a body (3 letters): "A" and "B" are shapes of one.</summary>
    private const int NameLength = 3;

    private static Words Read(string text, string slot)
    {
        text = text.Replace('_', ' ');
        if (slot == "_top") text = ButtSize.Replace(text, " ");
        var shapes = Legs.Matches(text).Select(m => m.Groups["wc"].Success ? "wc" : m.Groups["sc"].Success ? "sc" : "yanilla");
        return new(Size.Matches(text).Select(m => Canonical(m.Value)).ToHashSet(StringComparer.Ordinal),
                   Buff.IsMatch(text) ? ["buff"] : [],
                   shapes.ToHashSet(StringComparer.Ordinal),
                   AnyWord.Matches(text).Select(m => m.Value.ToLowerInvariant()).ToHashSet(StringComparer.Ordinal));
    }

    private static string Canonical(string size)
        => size.ToLowerInvariant().Replace(" ", "").Replace("-", "") switch
        {
            "small" => "s",
            "med" or "medium" => "m",
            "large" => "l",
            "extrasmall" or "xsmall" => "xs",
            "extralarge" or "xlarge" => "xl",
            var word => word,
        };
}
