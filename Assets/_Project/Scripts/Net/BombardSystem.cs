using System;
using System.Collections.Generic;
using FishNet.Broadcast;
using FishNet.Connection;
using FishNet.Managing;
using FishNet.Transporting;
using Game.Core;
using UnityEngine;

namespace Game.Net
{
    // One strike, sent once when its marker goes up: the impact follows `Lead` seconds later.
    public struct BombardStrike : IBroadcast
    {
        public Vector3 At;
        public float Lead;
    }

    // Missile bombardment of the closed regions whose ending is Bombard (ADR-484 (3)). Server: plans strikes from the
    // match seed and the pollution clock (BombardPlanner), tells the clients near each one, and at the impact kills,
    // breaks doors, glass and vehicles. Client: raises ClientStrike for the view. Lives next to PollutionDirector.
    public sealed class BombardSystem : MonoBehaviour
    {
        public static BombardSystem Instance { get; private set; }
        public static BombardRules RulesOverride;
        // Client (the host too): a marker went up at `at`; the impact comes `lead` seconds later.
        public static event Action<Vector3, float> ClientStrike;
        // Server: a strike landed (tests, captures, stats).
        public static event Action<Vector3> ServerImpacted;
        public static int ServerStrikes { get; private set; }
        public static int ServerMessages { get; private set; }
        // Server cost of this system (planning, messages, impacts): total and worst frame, ms. Logged every 30 s while striking.
        public static double ServerMsTotal { get; private set; }
        public static double ServerMsMax { get; private set; }
        static readonly System.Diagnostics.Stopwatch Clock = new System.Diagnostics.Stopwatch();
        float _nextLog;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            Instance = null; RulesOverride = null; ClientStrike = null; ServerImpacted = null; ServerStrikes = 0; ServerMessages = 0;
            ServerMsTotal = 0; ServerMsMax = 0;
        }

        // After the director's own reset (SubsystemRegistration clears its Started event).
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Hook() { PollutionDirector.Started -= Attach; PollutionDirector.Started += Attach; }

        static void Attach(PollutionDirector d) { if (d != null && d.GetComponent<BombardSystem>() == null) d.gameObject.AddComponent<BombardSystem>(); }

        // Tests and scenes without a pollution director.
        public static BombardSystem Ensure() => Instance != null ? Instance : new GameObject("BombardSystem").AddComponent<BombardSystem>();

        public BombardRules Rules => RulesOverride ?? BombardRules.Current;

        struct Pending { public Vector3 At; public double ImpactAt; }

        NetworkManager _network;
        bool _bound;
        PollutionMatch _forMatch;
        BombardPlanner _planner;
        GridMap _map;
        readonly List<Pending> _pending = new List<Pending>(64);
        readonly List<BombardStrikePlan> _plans = new List<BombardStrikePlan>(16);
        readonly List<BombardTarget> _living = new List<BombardTarget>(100);
        readonly List<Combatant> _victims = new List<Combatant>(16);
        static readonly RaycastHit[] Hits = new RaycastHit[16];

        bool ServerActive => _network != null && _network.IsServerStarted;
        double Now => PollutionDirector.Instance != null && PollutionDirector.Instance.Ready ? PollutionDirector.Instance.Now : Time.timeAsDouble;

        // Review builds (hidden, like -fastzones): `-bombardstress` bombards every region at full density from the start (perf).
        bool _stress;

        void Awake()
        {
            Instance = this;
            _stress = Array.IndexOf(Environment.GetCommandLineArgs(), "-bombardstress") >= 0;
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
            if (_bound && _network != null) _network.ClientManager.UnregisterBroadcast<BombardStrike>(OnStrike);
        }

        void TryBind()
        {
            if (_bound || NetworkManager.Instances.Count == 0) return;
            _bound = true;
            _network = NetworkManager.Instances[0];
            _network.ClientManager.RegisterBroadcast<BombardStrike>(OnStrike);
        }

        // A live marker within `meters` (flat) of `at`: where it will land. For the bots (server).
        public bool LiveStrikeNear(Vector3 at, float meters, out Vector3 centre)
        {
            centre = default;
            float best = meters * meters;
            bool found = false;
            for (int i = 0; i < _pending.Count; i++)
            {
                var p = _pending[i].At;
                float d = (p.x - at.x) * (p.x - at.x) + (p.z - at.z) * (p.z - at.z);
                if (d > best) continue;
                best = d; centre = p; found = true;
            }
            return found;
        }

        public int LiveStrikes => _pending.Count;

        // Server: this region is being bombarded now (its ending is Bombard and it is confirmed).
        public bool Bombarding(int region)
        {
            var director = PollutionDirector.Instance;
            var match = director != null && director.Ready ? director.Match : null;
            return match != null && region >= 0 && region < match.RegionCount && match.EndingOf(region) == RegionEnding.Bombard
                && director.Now >= match.Timeline.ConfirmAt(region);
        }

        void Update()
        {
            TryBind();
            if (!ServerActive) return;
            Clock.Restart();
            ServerPlan();
            double now = Now;
            for (int i = 0; i < _pending.Count; i++)
            {
                if (_pending[i].ImpactAt > now) continue;
                var at = _pending[i].At;
                _pending.RemoveAt(i--);
                ServerImpact(at);
            }
            double ms = Clock.Elapsed.TotalMilliseconds;
            ServerMsTotal += ms;
            if (ms > ServerMsMax) ServerMsMax = ms;
            if (ServerStrikes > 0 && Time.unscaledTime >= _nextLog)
            {
                _nextLog = Time.unscaledTime + 30f;
                Debug.Log($"[Bombard] t={now:F0}s strikes={ServerStrikes} live={_pending.Count} messages={ServerMessages} living={_living.Count} cost_total_ms={ServerMsTotal:F1} worst_frame_ms={ServerMsMax:F3}");
            }
        }

        void ServerPlan()
        {
            var director = PollutionDirector.Instance;
            var match = director != null && director.Ready ? director.Match : null;
            if (match == null) return;
            if (match != _forMatch)
            {
                _forMatch = match;
                _map = new GridMap(match) { Stress = _stress };
                if (_stress) RulesOverride = new BombardRules { StartPerKm2Minute = BombardRules.Current.FullPerKm2Minute, RampSeconds = 0f };
                _planner = new BombardPlanner(match.Seed, _map, r => _stress || match.EndingOf(r) == RegionEnding.Bombard, Rules);
                _pending.Clear();
                var areas = new System.Text.StringBuilder();
                for (int r = 0; r < _map.RegionCount; r++) areas.Append(r).Append(match.EndingOf(r) == RegionEnding.Bombard ? "B" : "G").Append('=').Append(_map.AreaKm2(r).ToString("F2")).Append(' ');
                Debug.Log($"[Bombard] regions km2: {areas}stress={_stress}");
            }
            _living.Clear();
            foreach (var c in Combatant.All)
            {
                if (c == null || c.Dead.Value || !c.IsServerInitialized) continue;
                var p = c.transform.position;
                int cell = match.CellAt(p.x, p.z);
                if (cell < 0) continue;
                _living.Add(new BombardTarget { X = p.x, Z = p.z, Region = match.RegionOfCell(cell) });
            }
            _plans.Clear();
            _planner.Tick(director.Now, _living, _plans);
            foreach (var s in _plans) ServerStrike(new Vector3(s.X, 0f, s.Z), Rules.LeadSeconds);
        }

        // Server: put a marker over (x, z) and land a strike there `lead` seconds later (0 = now). The height is the
        // top of whatever stands there (a roof included): the blast goes through it anyway.
        public void ServerStrike(Vector3 xz, float lead)
        {
            var at = Ground(xz);
            ServerStrikes++;
            if (ServerActive) ServerTell(new BombardStrike { At = at, Lead = lead });
            else ClientStrike?.Invoke(at, lead);
            if (lead <= 0f) ServerImpact(at);
            else _pending.Add(new Pending { At = at, ImpactAt = Now + lead });
        }

        static Vector3 Ground(Vector3 xz)
        {
            var from = new Vector3(xz.x, 800f, xz.z);
            int n = Physics.RaycastNonAlloc(from, Vector3.down, Hits, 1600f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            float top = float.NegativeInfinity;
            for (int i = 0; i < n; i++)
            {
                var col = Hits[i].collider;
                if (col.GetComponentInParent<Combatant>() != null || col.GetComponentInParent<Vehicle>() != null) continue;
                if (Hits[i].point.y > top) top = Hits[i].point.y;
            }
            return new Vector3(xz.x, float.IsNegativeInfinity(top) ? xz.y : top, xz.z);
        }

        // One message per strike, only to clients near it (Interest, like a thrown item's blast). The dead spectate: all.
        void ServerTell(in BombardStrike msg)
        {
            var rules = InterestRules.Current;
            foreach (var conn in _network.ServerManager.Clients.Values)
            {
                if (conn == null || !conn.IsAuthenticated) continue;
                if (rules.Enabled)
                {
                    var me = conn.FirstObject != null ? conn.FirstObject.GetComponent<Combatant>() : null;
                    var obs = new InterestObserver { HasBody = false, NearestMeters = float.MaxValue, Dead = me != null && me.Dead.Value };
                    foreach (var owned in conn.Objects)
                    {
                        if (owned == null) continue;
                        obs.HasBody = true;
                        float d = Vector3.Distance(owned.transform.position, msg.At);
                        if (d < obs.NearestMeters) obs.NearestMeters = d;
                    }
                    if (!Interest.Observes(rules, InterestKind.Thrown, false, in obs, false)) continue;
                }
                _network.ServerManager.Broadcast(conn, msg);
                ServerMessages++;
            }
        }

        void ServerImpact(Vector3 at)
        {
            var r = Rules;
            _victims.Clear();
            foreach (var c in Combatant.All) if (c != null && !c.Dead.Value) _victims.Add(c);
            foreach (var v in _victims)
            {
                if (v == null) continue;
                var p = v.transform.position;
                float dmg = r.Damage(new Vector2(p.x - at.x, p.z - at.z).magnitude, p.y - at.y);
                if (dmg <= 0f) continue;
                // No cover, no vest, no prone (ADR-484: 방어 수단 없음); Limb = the vest is not worn down either.
                v.ServerTakeDamage(new DamageInfo { Amount = dmg, Attacker = null, Zone = HitZone.Limb, WeaponId = 0, Cause = DamageCause.Bombard });
            }
            _victims.Clear();
            DoorSystem.ServerBreakWithin(at, r.BreakMeters, r.VerticalMeters);
            GlassPanes.ServerBreakWithin(at, r.BreakMeters, r.VerticalMeters, -1);
            VehicleDamage.ServerBlastAll(at, d => r.Damage(d, 0f), 1f);
            BotNoise.Emit(at.x, at.y, at.z, BotRules.Current.GlassHearingRadius * 2f, -1, NoiseKind.Other);
            ServerImpacted?.Invoke(at);
        }

        void OnStrike(BombardStrike msg, Channel channel) => ClientStrike?.Invoke(msg.At, msg.Lead);

        // The pollution grid as the planner's map: land cells of each region, their area and the confirmation times.
        sealed class GridMap : IBombardMap
        {
            readonly PollutionMatch _m;
            readonly List<int>[] _cells;
            readonly float[] _area;

            public GridMap(PollutionMatch m)
            {
                _m = m;
                var g = m.Timeline.Grid;
                _cells = new List<int>[m.RegionCount];
                _area = new float[m.RegionCount];
                for (int r = 0; r < _cells.Length; r++) _cells[r] = new List<int>();
                for (int i = 0; i < g.Count; i++)
                    if (g.IsLand(i) && g.Region[i] < _cells.Length) _cells[g.Region[i]].Add(i);
                for (int r = 0; r < _cells.Length; r++) _area[r] = _cells[r].Count * g.CellMeters * g.CellMeters / 1e6f;
            }

            public bool Stress;
            public int RegionCount => _cells.Length;
            public double ConfirmAt(int region) => Stress ? 0 : _m.Timeline.ConfirmAt(region);
            public float AreaKm2(int region) => _area[region];
            public int RegionAt(float x, float z)
            {
                int cell = _m.CellAt(x, z);
                return cell < 0 || !_m.Timeline.Grid.IsLand(cell) ? -1 : _m.RegionOfCell(cell);
            }

            public void RandomPoint(int region, System.Random rng, out float x, out float z)
            {
                var g = _m.Timeline.Grid;
                var list = _cells[region];
                int cell = list.Count > 0 ? list[rng.Next(list.Count)] : 0;
                x = g.OriginX + ((cell % g.Width) + (float)rng.NextDouble()) * g.CellMeters;
                z = g.OriginZ + ((cell / g.Width) + (float)rng.NextDouble()) * g.CellMeters;
            }
        }
    }
}
