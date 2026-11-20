using System;
using System.Collections.Generic;
using Game.Core;
using UnityEngine;

namespace Game.Net
{
    // What ZoneDirector used to tell the screens, the supply director, the elevators and the recorder, now answered
    // from the pollution (T10): the same names, so consumers only change the type they ask. A contaminated region
    // reads as ZoneState.Closed; Lockdown and Bombardment no longer exist for it.
    public partial class PollutionDirector
    {
        // A dedicated server's `--region`: the region id (or index) the plan must end in. null = random.
        public static string FinalRegionOverride;

        // The map's regions (names, centres), set by Game.Gameplay from WorldInfo. Kept across sessions.
        public static Func<ZoneGeometry> GeometrySource;
        // Raised once per scene when the director exists.
        public static event Action<PollutionDirector> Started;
        public static event Action<int, ZoneState> ServerRegionStateChanged;
        public static event Action<int, ZoneState> ClientRegionStateChanged;
        public static event Action<int> ServerFinalRevealed;
        public static event Action<int> ClientFinalRevealed;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetCompatStatics()
        {
            GeometrySource = null; Started = null; FinalRegionOverride = null;
            ServerRegionStateChanged = null; ClientRegionStateChanged = null; ServerFinalRevealed = null; ClientFinalRevealed = null;
        }

        ZoneGeometry _geo;
        ZoneState[] _seen = new ZoneState[0];
        bool _finalSeen;

        public ZoneGeometry Geometry => EnsureGeometry() ? _geo : null;
        public bool ServerReady => _serverRunning;
        public int RegionCount => _match != null ? _match.RegionCount : EnsureGeometry() ? _geo.RegionCount : 0;

        bool EnsureGeometry()
        {
            if (_geo == null && GeometrySource != null)
            {
                var g = GeometrySource();
                if (g != null && g.RegionCount > 0) _geo = g;
            }
            return _geo != null;
        }

        static ZoneState ToZone(PollutionState s) => s == PollutionState.Contaminated ? ZoneState.Closed : s == PollutionState.Warning ? ZoneState.Warning : ZoneState.Safe;

        public ZoneState StateOf(int region) => _match != null && region >= 0 && region < _match.RegionCount ? ToZone(_match.Timeline.StateOf(region, Now)) : ZoneState.Safe;

        public ZoneState StateOf(string regionId) => EnsureGeometry() ? StateOf(_geo.RegionIndexOf(regionId)) : ZoneState.Safe;

        public string RegionNameOf(int region) => EnsureGeometry() && region >= 0 && region < _geo.RegionCount ? _geo.RegionName[region] : "";
        public string RegionIdOf(int region) => EnsureGeometry() && region >= 0 && region < _geo.RegionCount ? _geo.RegionId[region] : "";
        public int RegionIndexAt(Vector3 position) => EnsureGeometry() ? _geo.RegionAt(position.x, position.z) : -1;

        public string RegionIdAt(Vector3 position)
        {
            int r = RegionIndexAt(position);
            return r < 0 ? "" : _geo.RegionId[r];
        }

        public ZoneState StateAt(Vector3 position) => StateOf(RegionIndexAt(position));

        // Seconds until a warned region is confirmed; -1 when it is safe or already confirmed.
        public float SecondsLeft(int region)
        {
            if (_match == null || region < 0 || region >= _match.RegionCount) return -1f;
            return _match.Timeline.StateOf(region, Now) == PollutionState.Warning ? (float)Math.Max(0.0, _match.Timeline.ConfirmAt(region) - Now) : -1f;
        }

        public Vector3 RegionCentre(int region) =>
            EnsureGeometry() && region >= 0 && region < _geo.RegionCount ? new Vector3(_geo.CentreX[region], _geo.CentreY[region], _geo.CentreZ[region]) : Vector3.zero;

        // The final region is named once all the others are confirmed or announced... here: when the one before it is
        // announced (the last warning), so nobody learns it early.
        public bool FinalRegionRevealed => _match != null && _match.RegionCount > 0 && _match.Timeline.StateOf(_match.Timeline.Order[_match.RegionCount - 2 < 0 ? 0 : _match.RegionCount - 2], Now) != PollutionState.Safe;
        public int FinalRegion => FinalRegionRevealed ? _match.FinalRegion : -1;

        // Every region but the final one is confirmed.
        public bool OnlyFinalRegionLeft
        {
            get
            {
                if (_match == null) return false;
                for (int r = 0; r < _match.RegionCount; r++)
                    if (r != _match.FinalRegion && _match.Timeline.StateOf(r, Now) != PollutionState.Contaminated) return false;
                return true;
            }
        }

        public const float DoomedLeadSeconds = 45f;

        // The gas is over this point or will be within DoomedLeadSeconds, or its region is being bombarded (ADR-484):
        // bots leave, hunters leave it for last. A spot high above a rising level is not doomed yet.
        public bool IsDoomed(Vector3 p) => _match != null && _match.Timeline.Doomed(p.x, p.y, p.z, Now, DoomedLeadSeconds);

        // Gas or bombardment for a region (ADR-484); the map and the announcements name it from the warning on.
        public RegionEnding EndingOf(int region) => _match != null ? _match.EndingOf(region) : RegionEnding.Gas;

        // The ground of a region the gas reaches last (its highest; in the final region the high ground near the pole).
        public bool TryRefuge(int region, out Vector3 at)
        {
            at = default;
            int cell = _match != null ? _match.Timeline.RefugeCell(region) : -1;
            if (cell < 0) return false;
            var tl = _match.Timeline;
            at = new Vector3(tl.CellX(cell), tl.Grid.Ground[cell], tl.CellZ(cell));
            return true;
        }

        // Where a bot in the gas (or about to be) should go: the middle of the nearest region the gas is not at yet;
        // when none is left, the refuge of the final region (or of its own), with toRegion = -1. False when it is not doomed.
        public bool TryEscapeTarget(Vector3 from, int skip, out Vector3 target, out int pass, out int toRegion)
        {
            target = default; pass = -1; toRegion = -1;
            if (_match == null || !IsDoomed(from)) return false;
            float best = float.MaxValue;
            for (int r = 0; r < _match.RegionCount; r++)
            {
                if (r == skip || _match.Timeline.StateOf(r, Now) == PollutionState.Contaminated) continue;
                var c = RegionCentre(r);
                if (IsDoomed(c)) continue;
                float d = (c.x - from.x) * (c.x - from.x) + (c.z - from.z) * (c.z - from.z);
                if (d < best) { best = d; toRegion = r; target = c; }
            }
            if (toRegion >= 0) return true;
            return TryRefuge(BotPollutionPlan.RefugeRegion(_match.Timeline, RegionIndexAt(from), FinalRegionRevealed), out target);
        }

        // Region transitions, from the clock: the match is deterministic, so every peer sees the same moments.
        void CompatTick()
        {
            if (_match == null) { if (_seen.Length != 0) { _seen = new ZoneState[0]; _finalSeen = false; } return; }
            int n = _match.RegionCount;
            if (_seen.Length != n) { _seen = new ZoneState[n]; _finalSeen = false; }
            bool server = _network != null && _network.IsServerStarted, client = _network != null && _network.IsClientStarted;
            for (int r = 0; r < n; r++)
            {
                var now = StateOf(r);
                if (now == _seen[r]) continue;
                _seen[r] = now;
                if (server) ServerRegionStateChanged?.Invoke(r, now);
                if (client) ClientRegionStateChanged?.Invoke(r, now);
            }
            if (!_finalSeen && FinalRegionRevealed)
            {
                _finalSeen = true;
                if (server) ServerFinalRevealed?.Invoke(_match.FinalRegion);
                if (client) ClientFinalRevealed?.Invoke(_match.FinalRegion);
            }
        }
    }
}
