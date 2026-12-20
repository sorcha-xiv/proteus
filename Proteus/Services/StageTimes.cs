using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;

namespace Proteus.Services;

/// <summary>Where a refit's time went: the seconds of each stage, in the order the stages first ended, for one log
/// line. A stage that runs again adds to its own entry.</summary>
internal sealed class StageTimes
{
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly List<string> order = [];
    private readonly Dictionary<string, double> seconds = [];

    /// <summary>Ends the stage under way, named <paramref name="stage"/>, and starts the next.</summary>
    public void Lap(string stage)
    {
        if (!seconds.TryGetValue(stage, out double before)) order.Add(stage);
        seconds[stage] = before + clock.Elapsed.TotalSeconds;
        clock.Restart();
    }

    public override string ToString()
        => string.Join(", ", order.Select(stage => $"{stage} {seconds[stage].ToString("0.0", CultureInfo.InvariantCulture)}"));
}
