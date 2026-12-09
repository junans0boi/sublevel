using Game.Core;
using Game.Net;
using UnityEngine;

namespace Game.Gameplay
{
    // A bolt action worked after each shot (ADR-488), client-side only, on every side alike: the bolt clicks open
    // (CasingFx throws the case at the same moment) and clacks shut on BoltMotion's timeline, a handle on the gun model
    // turns up, slides back and returns, and CombatantAnimation reads Progress for the pose. Loading plays the bolt
    // opening (CombatantAudio's reload clip), a click per round pushed in and the bolt shutting at the end.
    // The server only holds the next shot back (Loadout.IntervalAfter); nothing here decides when a gun may fire.
    [RequireComponent(typeof(Combatant))]
    public class BoltFx : MonoBehaviour
    {
        const float HandleTravel = 0.07f, HandleLiftDeg = 70f, HandleRestDownDeg = 25f;

        readonly ShotGrouper _shots = new ShotGrouper(0.03);
        Combatant _combatant;
        WeaponVisual _weapons;
        CombatantAudio _audio;
        WeaponDef _cycling;
        float _cycleStart = -1f;
        int _phase; // 0 before the open, 1 open, 2 shut
        bool _wasReloading;
        float _reloadStart, _reloadSeconds;
        int _roundsToLoad, _roundsLoaded;
        bool _reloadShut;
        readonly Transform[] _handles = new Transform[64];
        static Mesh _cube, _ball;

        // 0..1 through the bolt cycle after this combatant's last shot, -1 when the bolt is shut and still.
        public float Progress { get; private set; } = -1f;
        // For the tests and captures.
        public int Opens { get; private set; }
        public int Closes { get; private set; }

        void Awake()
        {
            _combatant = GetComponent<Combatant>();
            _weapons = GetComponent<WeaponVisual>();
            _audio = GetComponent<CombatantAudio>();
            _combatant.ShotFired += OnShot;
        }

        void OnDestroy() => _combatant.ShotFired -= OnShot;

        void OnShot(Vector3 origin, Vector3 end)
        {
            if (!_shots.IsNewShot(Time.timeAsDouble)) return;
            var w = _combatant.ActiveWeapon;
            if (w == null || !w.IsBoltAction) return;
            _cycling = w;
            _cycleStart = Time.time;
            _phase = 0;
        }

        void Update()
        {
            StepCycle();
            StepReload();
        }

        void StepCycle()
        {
            // Put away or dead mid-cycle: the bolt is left as it is (no sounds for a gun not in hand).
            if (_cycleStart >= 0f && (_combatant.ActiveWeapon != _cycling || _combatant.Dead.Value)) _cycleStart = -1f;
            if (_cycleStart < 0f) { Progress = -1f; return; }
            float t = (Time.time - _cycleStart) / _cycling.BoltCycleSeconds;
            if (_phase == 0 && t >= BoltMotion.OpenAt) { _phase = 1; Opens++; if (_audio != null) _audio.PlayBolt(true); }
            if (_phase == 1 && t >= BoltMotion.CloseAt) { _phase = 2; Closes++; if (_audio != null) _audio.PlayBolt(false); }
            if (t >= 1f) _cycleStart = -1f;
            Progress = _cycleStart >= 0f ? t : -1f;
        }

        // Stripper-clip style (ADR-488): the reload keeps its time; the rounds click in through its middle and the bolt
        // shuts just before it ends. A reload cut short loads no more and leaves the bolt as it was.
        void StepReload()
        {
            var w = _combatant.ActiveWeapon;
            bool reloading = _combatant.Reloading.Value && w != null && w.IsBoltAction;
            if (reloading && !_wasReloading)
            {
                _reloadStart = Time.time;
                _reloadSeconds = Mathf.Max(0.5f, w.ReloadSeconds(_combatant.ActiveMag));
                _roundsToLoad = Mathf.Max(1, w.MagSize - _combatant.ActiveMag);
                _roundsLoaded = 0;
                _reloadShut = false;
            }
            _wasReloading = reloading;
            if (!reloading) return;
            float t = (Time.time - _reloadStart) / _reloadSeconds;
            // Rounds from 25% to 75% of the reload, the bolt shut at the last 0.25 s.
            if (_roundsLoaded < _roundsToLoad && t >= 0.25f + 0.5f * _roundsLoaded / _roundsToLoad)
            {
                _roundsLoaded++;
                if (_audio != null) _audio.PlayRoundIn();
            }
            if (!_reloadShut && Time.time >= _reloadStart + _reloadSeconds - 0.25f)
            {
                _reloadShut = true;
                Closes++;
                if (_audio != null) _audio.PlayBolt(false);
            }
        }

        // The handle rides on the gun model shown (in the hand and at the eye alike), after WeaponVisual placed it.
        void LateUpdate()
        {
            if (_weapons == null) return;
            int id = _weapons.ShownWeaponId;
            var w = id > 0 ? GameData.Weapons.Find(id) : null;
            if (w == null || !w.IsBoltAction || id >= _handles.Length) return;
            var handle = _handles[id] != null ? _handles[id] : _handles[id] = MakeHandle(id);
            if (handle == null) return;
            float t = Progress >= 0f && _cycling == w ? Progress : 0f;
            // Reloading: the bolt stands open (up and back) until it is shut at the end.
            if (_combatant.Reloading.Value && !_reloadShut) t = BoltMotion.OpenAt;
            handle.localPosition = handle.parent.InverseTransformVector(-HandleAxis(id) * (HandleTravel * BoltMotion.Travel(t))) + _handleRest[id];
            handle.localRotation = _handleTurn[id] * Quaternion.AngleAxis(HandleLiftDeg * BoltMotion.Lift(t), Vector3.forward);
        }

        readonly Vector3[] _handleRest = new Vector3[64];
        readonly Quaternion[] _handleTurn = new Quaternion[64];

        // The weapon's muzzle direction in the world (the fitted frame's forward).
        Vector3 HandleAxis(int id) => _weapons.TryEjectionPort(out _, out _, out _, out var forward) ? forward : Vector3.forward;

        // Where the bolt handle of a gun is in the world this frame (first-person arms reach for it), false if none.
        public bool TryHandle(out Vector3 at)
        {
            int id = _weapons != null ? _weapons.ShownWeaponId : 0;
            var h = id > 0 && id < _handles.Length ? _handles[id] : null;
            at = h != null ? h.position + h.right * 0.05f : default; // the ball
            return h != null;
        }

        // A stem out of the right face of the receiver behind the ejection port, with a ball on its end. Its own frame:
        // x along the stem, z along the muzzle; it hangs down HandleRestDownDeg when locked.
        Transform MakeHandle(int id)
        {
            var model = _weapons.ModelFor(id);
            if (model == null || !_weapons.TryEjectionPort(out var port, out var right, out var up, out var forward)) return null;
            var source = model.GetComponentInChildren<Renderer>();
            var root = new GameObject("BoltHandle").transform;
            root.SetParent(model.transform, false);
            _handleRest[id] = model.transform.InverseTransformPoint(port - forward * 0.05f - up * 0.015f);
            _handleTurn[id] = Quaternion.Inverse(model.transform.rotation) * Quaternion.LookRotation(forward, up) * Quaternion.AngleAxis(-HandleRestDownDeg, Vector3.forward);
            root.localPosition = _handleRest[id];
            root.localRotation = _handleTurn[id];
            if (_cube == null) _cube = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
            if (_ball == null) _ball = Resources.GetBuiltinResource<Mesh>("Sphere.fbx");
            Part(root, _cube, new Vector3(0.025f, 0f, 0f), new Vector3(0.05f, 0.009f, 0.009f), source);
            Part(root, _ball, new Vector3(0.05f, 0f, 0f), Vector3.one * 0.019f, source);
            // The stem's world scale is fixed whatever the model's scale: undo it.
            var s = model.transform.lossyScale;
            root.localScale = new Vector3(1f / s.x, 1f / s.y, 1f / s.z);
            return root;
        }

        static void Part(Transform root, Mesh mesh, Vector3 at, Vector3 size, Renderer like)
        {
            var go = new GameObject(mesh.name);
            go.transform.SetParent(root, false);
            go.transform.localPosition = at;
            go.transform.localScale = size;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            if (like != null) { r.sharedMaterial = like.sharedMaterial; r.gameObject.layer = like.gameObject.layer; }
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }
    }
}
