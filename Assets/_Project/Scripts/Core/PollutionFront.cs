using System;
using System.Collections.Generic;

namespace Game.Core
{
    // The map as the pollution sees it: one cell grid (pollution_sim.html uses 12 m cells). Built by the map
    // generator (S1) or by a test. Arrays are row-major, index = y * Width + x.
    public sealed class PollutionGrid
    {
        public const byte Sea = 255;

        public int Width, Height;
        public float CellMeters = 12f;
        public float OriginX, OriginZ; // world position of the grid corner (the terrain box corner); 0 when the world origin is the corner
        public byte[] Region;    // region index 0..n-1 on land and river, Sea (255) in the sea
        public float[] SlopeDeg; // terrain slope in degrees (0 on rivers)
        public byte[] Road;      // 0 none, 1 unpaved, 2 paved or bridge
        public bool[] River;     // river cell: slows the front (RiverFactor)
        public float[] Ground;   // ground height in metres (world Y) at the cell centre: the gas level is measured against it

        public int Count => Width * Height;
        public bool IsSea(int i) => Region[i] == Sea;
        // Land counts for area; river cells carry a region but are not land.
        public bool IsLand(int i) => Region[i] != Sea && !River[i];
        public int CellAt(float xMeters, float zMeters)
        {
            int x = Math.Max(0, Math.Min(Width - 1, (int)Math.Floor((xMeters - OriginX) / CellMeters)));
            int y = Math.Max(0, Math.Min(Height - 1, (int)Math.Floor((zMeters - OriginZ) / CellMeters)));
            return y * Width + x;
        }

        public PollutionGrid(int width, int height, float cellMeters = 12f)
        {
            Width = width; Height = height; CellMeters = cellMeters;
            int n = width * height;
            Region = new byte[n]; SlopeDeg = new float[n]; Road = new byte[n]; River = new bool[n]; Ground = new float[n];
        }
    }

    // How a closing region ends (ADR-484): heavy gas rising from its lowest ground (오염), or missiles (폐쇄, the
    // bombardment track). The final region always ends in gas.
    public enum RegionEnding : byte { Gas = 0, Bombard = 1 }

    public static class RegionEndings
    {
        // Endings by region from the match seed: the closing regions (all but the last of `order`) split as evenly as
        // they can, an odd count gets its extra one at random (5 -> 3:2 either way). Fewer than 4 closing regions are
        // all gas (no split worth having). The final region is Gas.
        public static RegionEnding[] Assign(int[] order, int seed)
        {
            int n = 0;
            foreach (int r in order) n = Math.Max(n, r + 1);
            var result = new RegionEnding[n];
            int closing = order.Length - 1;
            if (closing < 4) return result;
            var rng = new Random(unchecked(seed * 977 + 41));
            int bombard = closing / 2 + (closing % 2 == 1 ? rng.Next(2) : 0);
            var pick = new int[closing];
            for (int k = 0; k < closing; k++) pick[k] = order[k];
            for (int k = closing - 1; k > 0; k--) { int j = rng.Next(k + 1); int t = pick[k]; pick[k] = pick[j]; pick[j] = t; }
            for (int k = 0; k < bombard; k++) result[pick[k]] = RegionEnding.Bombard;
            return result;
        }
    }

    // When the front reaches every cell, and what that means for a combatant (ADR-169): a cost-based Dijkstra
    // flood on the grid, ported from pollution_sim.html `computeFront`. Deterministic: the same grid, order and
    // rules give the same field on every machine. Times are match minutes.
    public sealed class PollutionTimeline
    {
        public readonly PollutionRules Rules;
        public readonly PollutionGrid Grid;
        public readonly int[] Order;             // regions in confirmation order; the last is the final region
        public readonly float[] ConfirmSeconds;  // by closing index
        public readonly float[] ArriveMinutes;   // by cell; 1e9 where the front never comes (sea)
        readonly int[] _closingOf;

        public int RegionCount => Order.Length;
        public int FinalRegion => Order.Length > 0 ? Order[Order.Length - 1] : -1;

        // ---- Gas level (ADR-484) ----
        readonly RegionEnding[] _endings;      // by region; missing = Gas
        readonly float[] _low = new float[256], _top = new float[256], _rise = new float[256];
        readonly int[] _refuge = new int[256]; // by region: the cell the gas reaches last (-1 = none)
        public readonly int PoleCell = -1;     // the final region's convergence point: where the old front arrived last
        public readonly float PoleX, PoleZ;
        readonly float _finalReach = 1f;       // farthest final-region cell from the pole, metres
        public readonly float FinalFloodSeconds; // everything is under gas from here on (the match length cap)

        public PollutionTimeline(PollutionGrid grid, int[] order, PollutionRules rules = null, RegionEnding[] endings = null)
        {
            Rules = rules ?? PollutionRules.Current;
            Grid = grid; Order = order;
            ConfirmSeconds = Rules.ConfirmSeconds(order.Length);
            _closingOf = new int[256];
            for (int i = 0; i < _closingOf.Length; i++) _closingOf[i] = -1;
            for (int k = 0; k < order.Length; k++) _closingOf[order[k]] = k;
            ArriveMinutes = Flood();
            _endings = endings ?? new RegionEnding[0];
            float lastConfirm = ConfirmSeconds.Length > 0 ? ConfirmSeconds[ConfirmSeconds.Length - 1] : 0f;
            FinalFloodSeconds = Math.Max(lastConfirm + 1f, Rules.FinalFloodMinutes * 60f);
            // Lowest and highest ground per region, the rise time by closing stage, and the pole.
            for (int r = 0; r < 256; r++) { _low[r] = float.PositiveInfinity; _top[r] = float.NegativeInfinity; _refuge[r] = -1; }
            int fin = FinalRegion;
            float poleArrive = -1f;
            for (int i = 0; i < grid.Count; i++)
            {
                if (grid.IsSea(i)) continue;
                int r = grid.Region[i];
                float h = grid.Ground[i];
                if (h < _low[r]) _low[r] = h;
                if (h > _top[r]) _top[r] = h;
                if (r == fin && ArriveMinutes[i] < 1e8f && ArriveMinutes[i] > poleArrive) { poleArrive = ArriveMinutes[i]; PoleCell = i; }
            }
            for (int r = 0; r < 256; r++) if (_top[r] > float.NegativeInfinity) _top[r] += Rules.GasTopMargin;
            for (int k = 0; k < order.Length; k++) _rise[order[k]] = Math.Max(1f, Rules.GasRiseMinutes * 60f * (float)Math.Pow(Rules.GasRiseStageFactor, k));
            if (PoleCell >= 0)
            {
                PoleX = CellX(PoleCell); PoleZ = CellZ(PoleCell);
                for (int i = 0; i < grid.Count; i++)
                    if (!grid.IsSea(i) && grid.Region[i] == fin) _finalReach = Math.Max(_finalReach, PoleDistance(CellX(i), CellZ(i)));
            }
            // The refuge: the highest ground of a region; in the final region the ground the sloped level reaches last.
            var best = new float[256];
            for (int r = 0; r < 256; r++) best[r] = float.NegativeInfinity;
            for (int i = 0; i < grid.Count; i++)
            {
                if (grid.IsSea(i) || grid.River[i]) continue;
                int r = grid.Region[i];
                float v = grid.Ground[i] - (r == fin ? FinalSlope * PoleDistance(CellX(i), CellZ(i)) : 0f);
                if (v > best[r]) { best[r] = v; _refuge[r] = i; }
            }
        }

        public float CellX(int cell) => Grid.OriginX + (cell % Grid.Width + 0.5f) * Grid.CellMeters;
        public float CellZ(int cell) => Grid.OriginZ + (cell / Grid.Width + 0.5f) * Grid.CellMeters;
        float PoleDistance(float x, float z) => (float)Math.Sqrt((x - PoleX) * (x - PoleX) + (z - PoleZ) * (z - PoleZ));
        // Steep enough that the high ground near the pole is the last dry land, not a far peak (ADR-484 (4)).
        float FinalSlope { get { int f = FinalRegion; return f < 0 || _top[f] == float.NegativeInfinity ? 0f : (_top[f] - _low[f]) / Math.Max(1f, Math.Min(Rules.FinalSafeRadius, _finalReach)); } }

        public RegionEnding EndingOf(int region) => region >= 0 && region < _endings.Length && region != FinalRegion ? _endings[region] : RegionEnding.Gas;

        // The gas surface of a region now: level at (x, z) = baseY + slope x (distance to the pole). False before its
        // confirmation, for a bombarded region and for a region that is not closing. Time is clamped at the full level
        // (the plane a view draws); the damage adds the cap (FinalFloodSeconds) on top.
        public bool GasPlane(int region, double seconds, out float baseY, out float slope)
        {
            baseY = 0f; slope = 0f;
            int k = ClosingIndexOf(region);
            if (k < 0 || EndingOf(region) != RegionEnding.Gas || seconds < ConfirmSeconds[k] || _top[region] == float.NegativeInfinity) return false;
            float low = _low[region], span = _top[region] - low;
            if (region == FinalRegion)
            {
                // level(t, d) = base(t) + slope x d: at the confirmation the farthest lowest ground starts to flood, at the cap the pole's top is reached.
                double u = Math.Min(1.0, (seconds - ConfirmSeconds[k]) / Math.Max(1.0, FinalFloodSeconds - ConfirmSeconds[k]));
                slope = FinalSlope;
                float start = low - slope * _finalReach;
                baseY = start + (_top[region] - start) * (float)u;
                return true;
            }
            baseY = low + span * (float)Math.Min(1.0, (seconds - ConfirmSeconds[k]) / _rise[region]);
            return true;
        }

        // World Y of the gas surface over (x, z): -inf where there is no gas, +inf everywhere gassed from the cap on.
        public float GasLevelAt(float x, float z, double seconds)
        {
            int cell = Grid.CellAt(x, z);
            if (Grid.IsSea(cell) || !GasPlane(Grid.Region[cell], seconds, out float b, out float s)) return float.NegativeInfinity;
            if (seconds >= FinalFloodSeconds) return float.PositiveInfinity;
            return s == 0f ? b : b + s * PoleDistance(x, z);
        }

        public float GasLevel(int cell, double seconds) => GasLevelAt(CellX(cell), CellZ(cell), seconds);

        // A combatant whose feet are at `feetY` breathes the gas when its level is above feetY + GasBreathHeight.
        public bool UnderGas(float x, float feetY, float z, double seconds) => GasLevelAt(x, z, seconds) > feetY + Rules.GasBreathHeight;

        // Health per second in the gas: the stage table, in the final region a ramp from FinalDpsStart to FinalDpsEnd.
        public float GasDps(int region, double seconds)
        {
            if (region != FinalRegion) return Rules.DamagePerSecond(Confirmed(seconds));
            double c = ConfirmAt(region);
            float u = (float)Math.Max(0.0, Math.Min(1.0, (seconds - c) / Math.Max(1.0, FinalFloodSeconds - c)));
            return Rules.FinalDpsStart + (Rules.FinalDpsEnd - Rules.FinalDpsStart) * u;
        }

        // Health per second at this position with no protection / with a gas cover (never in the final region).
        public float DamagePerSecondAt(float x, float feetY, float z, double seconds)
        {
            if (!UnderGas(x, feetY, z, seconds)) return 0f;
            return GasDps(Grid.Region[Grid.CellAt(x, z)], seconds);
        }

        public float DamagePerSecondAt(float x, float feetY, float z, double seconds, GasCover cover) =>
            DamagePerSecondAt(x, feetY, z, seconds) * cover.Multiplier(seconds, Grid.Region[Grid.CellAt(x, z)] == FinalRegion);

        // The gas reaches this spot within `leadSeconds` (a bombarded region: once it is confirmed). Bots leave such places.
        public bool Doomed(float x, float feetY, float z, double seconds, float leadSeconds)
        {
            int cell = Grid.CellAt(x, z);
            if (Grid.IsSea(cell)) return false;
            int r = Grid.Region[cell];
            if (ClosingIndexOf(r) < 0) return false;
            if (EndingOf(r) == RegionEnding.Bombard) return seconds + leadSeconds >= ConfirmAt(r);
            return UnderGas(x, feetY, z, seconds + leadSeconds);
        }

        // The ground of a region the gas reaches last, -1 when it has none.
        public int RefugeCell(int region) => region >= 0 && region < 256 ? _refuge[region] : -1;

        // ---- Region level (what the server replicates) ----

        public int ClosingIndexOf(int region) => region >= 0 && region < _closingOf.Length ? _closingOf[region] : -1;
        public float ConfirmAt(int region) { int k = ClosingIndexOf(region); return k < 0 ? float.PositiveInfinity : ConfirmSeconds[k]; }
        public float WarningAt(int region) => ConfirmAt(region) - Rules.WarningLeadSeconds;

        public PollutionState StateOf(int region, double seconds)
        {
            int k = ClosingIndexOf(region);
            if (k < 0) return PollutionState.Safe;
            if (seconds >= ConfirmSeconds[k]) return PollutionState.Contaminated;
            return seconds >= ConfirmSeconds[k] - Rules.WarningLeadSeconds ? PollutionState.Warning : PollutionState.Safe;
        }

        public void States(double seconds, PollutionState[] result)
        {
            for (int r = 0; r < result.Length; r++) result[r] = StateOf(r, seconds);
        }

        // Regions confirmed by this time (0..RegionCount).
        public int Confirmed(double seconds)
        {
            int n = 0;
            while (n < ConfirmSeconds.Length && ConfirmSeconds[n] <= seconds) n++;
            return n;
        }

        // The next region that goes into warning or confirmation: its closing index, or -1 when all are confirmed.
        public int NextConfirmIndex(double seconds)
        {
            int n = Confirmed(seconds);
            return n < ConfirmSeconds.Length ? n : -1;
        }

        // ---- Cell level ----

        // The ground of this cell is under the gas (the map shades it).
        public bool Contaminated(int cell, double seconds) => GasLevel(cell, seconds) > Grid.Ground[cell];

        // Health per second a combatant standing on the ground of this cell loses with no protection / with a cover.
        public float DamagePerSecond(int cell, double seconds) => DamagePerSecondAt(CellX(cell), Grid.Ground[cell], CellZ(cell), seconds);

        public float DamagePerSecond(int cell, double seconds, GasCover cover) => DamagePerSecondAt(CellX(cell), Grid.Ground[cell], CellZ(cell), seconds, cover);

        // ---- The old inward front (ADR-169). Since ADR-484 it only finds the final region's pole and feeds the
        // simulator parity tests; the gas level above decides the damage. ----

        // The match ends when the land the front has not reached falls to this area; the match length in minutes.
        public float EndMinutes(float endAreaKm2 = 0.03f)
        {
            var land = new List<float>();
            for (int i = 0; i < Grid.Count; i++) if (Grid.IsLand(i) && ArriveMinutes[i] < 1e8f) land.Add(ArriveMinutes[i]);
            if (land.Count == 0) return 0f;
            land.Sort();
            float cellKm2 = Grid.CellMeters * Grid.CellMeters / 1e6f;
            int endIdx = Math.Min(land.Count - 1, Math.Max(0, land.Count - (int)Math.Ceiling(endAreaKm2 / cellKm2)));
            return land[endIdx];
        }

        // Area in km2 of land the front has not reached by this time.
        public float SafeAreaKm2(double seconds)
        {
            int n = 0;
            for (int i = 0; i < Grid.Count; i++) if (Grid.IsLand(i) && ArriveMinutes[i] * 60.0 > seconds) n++;
            return n * Grid.CellMeters * Grid.CellMeters / 1e6f;
        }

        // ---- The flood ----

        float[] Speeds()
        {
            var g = Grid; var r = Rules;
            var sp = new float[g.Count];
            for (int i = 0; i < sp.Length; i++)
            {
                if (g.IsSea(i)) continue;
                float t = Math.Max(0f, Math.Min(1f, (g.SlopeDeg[i] - r.FlatMaxDeg) / (r.SteepMinDeg - r.FlatMaxDeg)));
                float s = r.FlatSpeed + (r.SteepSpeed - r.FlatSpeed) * t;
                if (g.River[i]) s *= r.RiverFactor;
                int rc = g.Road[i];
                if (rc > 0) { float rs = rc >= 2 ? r.RoadSpeed : (r.RoadSpeed + r.FlatSpeed) * 0.5f; if (rs > s) s = rs; }
                sp[i] = Math.Max(s, 1f);
            }
            return sp;
        }

        static readonly int[] Dx = { 1, -1, 0, 0, 1, 1, -1, -1 };
        static readonly int[] Dy = { 0, 0, 1, -1, 1, -1, 1, -1 };

        float[] Flood()
        {
            var g = Grid; var r = Rules;
            int w = g.Width, h = g.Height, n = g.Count;
            var confirmMin = new double[256];
            var mu = new double[256];
            for (int k = 0; k < Order.Length; k++)
            {
                confirmMin[Order[k]] = ConfirmSeconds[k] / 60.0;
                mu[Order[k]] = (1.0 + r.StageAccel * k) * (k == Order.Length - 1 ? r.FinalFactor : 1.0);
            }
            var sp = Speeds();
            var inv = new double[n];
            for (int i = 0; i < n; i++) inv[i] = g.IsSea(i) ? 0.0 : 1.0 / sp[i];
            var arrive = new double[n];
            for (int i = 0; i < n; i++) arrive[i] = 1e9;
            var heap = new MinHeap(n * 2);
            // The front starts on every coast cell (the grid border counts as coast) at its region's confirmation.
            for (int i = 0; i < n; i++)
            {
                if (g.IsSea(i) || ClosingIndexOf(g.Region[i]) < 0) continue;
                int x = i % w, y = i / w;
                bool coast = false;
                for (int k = 0; k < 8 && !coast; k++)
                {
                    int nx = x + Dx[k], ny = y + Dy[k];
                    if (nx < 0 || ny < 0 || nx >= w || ny >= h || g.IsSea(ny * w + nx)) coast = true;
                }
                if (!coast) continue;
                arrive[i] = confirmMin[g.Region[i]];
                heap.Push(arrive[i], i);
            }
            double cell = g.CellMeters, diag = cell * 1.4142;
            while (heap.Count > 0)
            {
                int u = heap.Pop(out double t);
                if (t > arrive[u]) continue;
                int ux = u % w, uy = u / w;
                for (int k = 0; k < 8; k++)
                {
                    int nx = ux + Dx[k], ny = uy + Dy[k];
                    if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                    int v = ny * w + nx;
                    if (g.IsSea(v)) continue;
                    int rv = g.Region[v];
                    if (ClosingIndexOf(rv) < 0) continue;
                    double nt = t + (k < 4 ? cell : diag) * 0.5 * (inv[u] + inv[v]) / mu[rv];
                    if (nt < confirmMin[rv]) nt = confirmMin[rv]; // never spreads into a region before it is confirmed
                    if (nt < arrive[v]) { arrive[v] = nt; heap.Push(nt, v); }
                }
            }
            var result = new float[n];
            for (int i = 0; i < n; i++) result[i] = (float)arrive[i];
            return result;
        }

        sealed class MinHeap
        {
            double[] _k; int[] _v; int _n;
            public int Count => _n;
            public MinHeap(int cap) { _k = new double[Math.Max(16, cap)]; _v = new int[_k.Length]; }
            public void Push(double key, int val)
            {
                if (_n == _k.Length) { Array.Resize(ref _k, _n * 2); Array.Resize(ref _v, _n * 2); }
                int i = _n++;
                while (i > 0) { int p = (i - 1) >> 1; if (_k[p] <= key) break; _k[i] = _k[p]; _v[i] = _v[p]; i = p; }
                _k[i] = key; _v[i] = val;
            }
            public int Pop(out double key)
            {
                int rv = _v[0]; key = _k[0];
                int n = --_n;
                if (n > 0)
                {
                    double k = _k[n]; int v = _v[n]; int i = 0;
                    for (;;)
                    {
                        int c = 2 * i + 1;
                        if (c >= n) break;
                        if (c + 1 < n && _k[c + 1] < _k[c]) c++;
                        if (_k[c] >= k) break;
                        _k[i] = _k[c]; _v[i] = _v[c]; i = c;
                    }
                    _k[i] = k; _v[i] = v;
                }
                return rv;
            }
        }
    }
}
