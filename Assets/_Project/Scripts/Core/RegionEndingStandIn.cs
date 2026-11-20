// TEMPORARY STAND-IN (bombard branch): the session gas-rise adds the real RegionEnding and PollutionMatch.EndingOf
// (ADR-484 (1)). The master deletes this whole file at merge. Kept as an extension method so a real instance method
// of the same name wins without a compile error; only the enum would clash.
using System;

namespace Game.Core
{
    public enum RegionEnding { Gas, Bombard }

    public static class RegionEndingStandIn
    {
        // Closing regions get Gas or Bombard from the seed, at least 2 of each (3:2 either way); the final region is gas.
        public static RegionEnding EndingOf(this PollutionMatch m, int region)
        {
            if (m == null) return RegionEnding.Gas;
            int k = m.Timeline.ClosingIndexOf(region), closing = m.RegionCount - 1;
            if (k < 0 || k >= closing) return RegionEnding.Gas;
            var rng = new Random(unchecked(m.Seed * 31 + 484));
            int bombards = Math.Min(closing, 2 + rng.Next(2));
            var idx = new int[closing];
            for (int i = 0; i < closing; i++) idx[i] = i;
            for (int i = closing - 1; i > 0; i--) { int j = rng.Next(i + 1); (idx[i], idx[j]) = (idx[j], idx[i]); }
            for (int i = 0; i < bombards; i++) if (idx[i] == k) return RegionEnding.Bombard;
            return RegionEnding.Gas;
        }
    }
}
