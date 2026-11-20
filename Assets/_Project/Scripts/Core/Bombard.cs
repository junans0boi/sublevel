using System;
using System.Collections.Generic;

namespace Game.Core
{
    // Missile bombardment of a closed region (ADR-484 (3)). Numbers are [제안] (DECISIONS ADR-486).
    [Serializable]
    public class BombardRules
    {
        public static BombardRules Current = new BombardRules();

        public float StartPerKm2Minute = 6f;   // density at the confirmation
        public float FullPerKm2Minute = 20f;   // density once the ramp is done
        public float RampSeconds = 120f;
        public float AimedShare = 0.3f;        // share of strikes put near a living participant of the region
        public float AimedMeters = 30f;
        public float LeadSeconds = 3f;         // marker + whistle before the impact
        public float LethalMeters = 4f;
        public float ZeroMeters = 8f;
        public float LethalDamage = 1000f;     // through any health: "즉사" (a squad knock rule still applies, ADR-072)
        public float EdgeDamage = 100f;        // just outside the lethal radius, falling linearly to 0 at ZeroMeters
        public float VerticalMeters = 15f;     // roofs do not shield: horizontal distance counts within this height
        public float BreakMeters = 8f;         // doors, glass and vehicles break within this
        public float BotDodgeMargin = 3f;      // bots step this far past the zero-damage radius

        // Strikes per km² per minute, `since` seconds after the confirmation.
        public float Density(double since)
        {
            if (since < 0) return 0f;
            float t = RampSeconds > 0f ? (float)Math.Min(1.0, since / RampSeconds) : 1f;
            return StartPerKm2Minute + (FullPerKm2Minute - StartPerKm2Minute) * t;
        }

        // Expected strikes in a region of `areaKm2` from the confirmation until `since` (the integral of Density).
        public double ExpectedCount(double since, float areaKm2)
        {
            if (since <= 0 || areaKm2 <= 0f) return 0;
            double a = StartPerKm2Minute, b = FullPerKm2Minute, r = Math.Max(1e-6, RampSeconds);
            double s = Math.Min(since, r);
            double perKm2Seconds = a * s + (b - a) * s * s / (2 * r) + (since > r ? b * (since - r) : 0);
            return perKm2Seconds / 60.0 * areaKm2;
        }

        // Where a bot standing at (ax, az) steps to get `radius` metres away from a strike at (sx, sz): straight away
        // from it (any way when right on it).
        public static void DodgeTarget(float ax, float az, float sx, float sz, float radius, out float x, out float z)
        {
            float dx = ax - sx, dz = az - sz, d = (float)Math.Sqrt(dx * dx + dz * dz);
            if (d < 1e-3f) { dx = 1f; dz = 0f; d = 1f; }
            x = sx + dx / d * radius;
            z = sz + dz / d * radius;
        }

        // Health taken at `flatMeters` horizontally and `dyMeters` vertically from the impact.
        public float Damage(float flatMeters, float dyMeters)
        {
            if (Math.Abs(dyMeters) > VerticalMeters || flatMeters >= ZeroMeters) return 0f;
            if (flatMeters <= LethalMeters) return LethalDamage;
            return EdgeDamage * (ZeroMeters - flatMeters) / Math.Max(1e-3f, ZeroMeters - LethalMeters);
        }
    }

    public struct BombardStrikePlan
    {
        public int Region, Index;
        public float X, Z;
        public bool Aimed;
    }

    public struct BombardTarget
    {
        public float X, Z;
        public int Region;
    }

    // Where the planner may put a strike. The server implements it over the pollution grid; tests over a fake map.
    public interface IBombardMap
    {
        int RegionCount { get; }
        double ConfirmAt(int region);
        float AreaKm2(int region);
        int RegionAt(float x, float z);         // -1 off the land
        void RandomPoint(int region, Random rng, out float x, out float z);
    }

    // Decides when and where strikes fall. Deterministic: strike k of region r always draws from the same random
    // stream (seed, r, k); only the aimed ones depend on where people stand at that moment.
    public sealed class BombardPlanner
    {
        readonly int _seed;
        readonly Func<int, bool> _isBombard;
        readonly BombardRules _rules;
        readonly IBombardMap _map;
        readonly int[] _emitted;
        readonly List<BombardTarget> _near = new List<BombardTarget>(32);

        public BombardPlanner(int seed, IBombardMap map, Func<int, bool> isBombard, BombardRules rules = null)
        {
            _seed = seed;
            _map = map;
            _isBombard = isBombard;
            _rules = rules ?? BombardRules.Current;
            _emitted = new int[map.RegionCount];
        }

        public int Emitted(int region) => _emitted[region];

        // Adds the strikes due by `now` (match seconds) to `output`. `living`: participants alive now.
        public void Tick(double now, IReadOnlyList<BombardTarget> living, List<BombardStrikePlan> output)
        {
            for (int r = 0; r < _emitted.Length; r++)
            {
                if (!_isBombard(r)) continue;
                double since = now - _map.ConfirmAt(r);
                if (!(since > 0)) continue;
                long due = (long)Math.Floor(_rules.ExpectedCount(since, _map.AreaKm2(r)));
                while (_emitted[r] < due) output.Add(Plan(r, _emitted[r]++, living));
            }
        }

        BombardStrikePlan Plan(int region, int index, IReadOnlyList<BombardTarget> living)
        {
            var rng = new Random(unchecked(_seed * 486187739 + region * 1000003 + index * 7919 + 484));
            var s = new BombardStrikePlan { Region = region, Index = index };
            bool aimed = rng.NextDouble() < _rules.AimedShare;
            if (aimed)
            {
                _near.Clear();
                for (int i = 0; i < living.Count; i++) if (living[i].Region == region) _near.Add(living[i]);
                if (_near.Count > 0)
                {
                    var t = _near[rng.Next(_near.Count)];
                    s.Aimed = true;
                    s.X = t.X; s.Z = t.Z;
                    // A few tries to stay inside the region; else right on the target.
                    for (int tries = 0; tries < 4; tries++)
                    {
                        double a = rng.NextDouble() * Math.PI * 2, d = Math.Sqrt(rng.NextDouble()) * _rules.AimedMeters;
                        float x = t.X + (float)(Math.Cos(a) * d), z = t.Z + (float)(Math.Sin(a) * d);
                        if (_map.RegionAt(x, z) != region) continue;
                        s.X = x; s.Z = z;
                        break;
                    }
                    return s;
                }
            }
            _map.RandomPoint(region, rng, out s.X, out s.Z);
            return s;
        }
    }
}
