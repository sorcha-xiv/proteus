using System;
using System.Text.Json;

namespace Proteus.Services;

internal static partial class SingleRefit
{
    /// <summary>
    /// The legs of the outfit being refitted, fitted once for all its pieces. A top or shoe is kept outside the refit of
    /// the legs worn with it (<see cref="LegsBeneath"/>), and a caller asks for those legs as a piece of their own too, by
    /// the same request: one fit answers them all, whichever comes first.
    /// <para/>
    /// Pieces asked for back to back are one outfit. After a <see cref="Gap"/> the legs are fitted again, since a body mod's
    /// files or the UV maps may have changed under an equal request. For one refit at a time, as the refit IPC runs them.
    /// </summary>
    internal sealed class KeptLegs(TimeProvider clock)
    {
        /// <summary>The longest wait between one piece's end and the next one's start within an outfit. A caller polls for
        /// each piece before it asks for the next.</summary>
        internal static readonly TimeSpan Gap = TimeSpan.FromSeconds(5);

        private (string Request, string Shoes, Outcome Fit)? kept;
        private long ended;

        /// <summary>Runs one piece's refit, first letting go of legs kept from an earlier outfit.</summary>
        internal Outcome Piece(Func<Outcome> refit)
        {
            if (clock.GetElapsedTime(ended) > Gap) kept = null;
            try { return refit(); }
            finally { ended = clock.GetTimestamp(); }
        }

        /// <summary>The fit kept for an equal request, else <paramref name="refit"/>'s, kept. A shoe knows no top, so its legs
        /// are the kept ones whatever chest their waistband went onto: that is out of any shoe's reach.</summary>
        internal Outcome Legs(Request legs, Func<Outcome> refit)
        {
            // As text: two equal requests hold separate dictionaries of ticked options.
            string asked = JsonSerializer.Serialize(legs), shoes = JsonSerializer.Serialize(legs with { TargetTop = null, OutfitTop = null });
            if (kept is { } last && (last.Request == asked || last.Shoes == asked)) return last.Fit;
            var fit = refit();
            kept = (asked, shoes, fit);
            return fit;
        }
    }
}
