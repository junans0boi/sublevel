using System.Collections.Generic;
using Game.Core;
using Game.Net;
using UnityEngine;

namespace Game.Gameplay
{
    // What a client sees and hears of a bombardment strike (ADR-484 (3)): a pulsing red ground ring for the lead time with
    // a falling whistle, then the grenade blast (flash, smoke, bang, shake), debris and a crater. The whistle is painted in
    // code (ASSET_LEDGER S-0067), so there is no file. Made on the first strike, one per scene.
    public sealed class BombardView : MonoBehaviour
    {
        const int RingPoints = 48;
        const int Pool = 24;
        const float BlastScale = 2.6f; // a missile, not a hand grenade: the grenade's flash and smoke this much bigger

        sealed class Marker
        {
            public LineRenderer Outer, Inner;
            public AudioSource Whistle;
            public Vector3 At;
            public float Start, Impact;
            public bool On;
        }

        static BombardView _instance;
        public static int MarkersShown { get; private set; }
        public static int BlastsShown { get; private set; }
        public static Vector3 LastStrike { get; private set; }

        readonly List<Marker> _markers = new List<Marker>(Pool);
        Material _material;
        AudioClip _whistle;
        ThrowableView _blastView;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { _instance = null; MarkersShown = 0; BlastsShown = 0; }

        // BombardSystem resets its own event at SubsystemRegistration, so this subscribes after that.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Hook() { BombardSystem.ClientStrike -= OnStrike; BombardSystem.ClientStrike += OnStrike; }

        static void OnStrike(Vector3 at, float lead)
        {
            if (Application.isBatchMode && SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null) return; // a headless server shows nothing
            if (_instance == null) _instance = new GameObject("BombardView").AddComponent<BombardView>();
            _instance.Show(at, lead);
        }

        void Show(Vector3 at, float lead)
        {
            LastStrike = at;
            if (lead <= 0f) { Blast(at); return; }
            var m = Take();
            m.At = at;
            m.Start = Time.time;
            m.Impact = Time.time + lead;
            m.On = true;
            var rules = BombardSystem.Instance != null ? BombardSystem.Instance.Rules : BombardRules.Current;
            Ring(m.Outer, at, rules.ZeroMeters);
            Ring(m.Inner, at, rules.LethalMeters);
            m.Outer.enabled = m.Inner.enabled = true;
            m.Whistle.transform.position = at + Vector3.up * 30f;
            m.Whistle.pitch = 3f / Mathf.Max(0.5f, lead); // the clip is painted for a 3 s lead
            m.Whistle.volume = GameSettings.EffectsVolume;
            m.Whistle.Play();
            MarkersShown++;
        }

        Marker Take()
        {
            foreach (var m in _markers) if (!m.On) return m;
            if (_markers.Count >= Pool) return _markers[0];
            var mk = new Marker { Outer = NewRing("Outer", 0.6f), Inner = NewRing("Inner", 0.45f) };
            var go = new GameObject("Whistle");
            go.transform.SetParent(transform, false);
            mk.Whistle = go.AddComponent<AudioSource>();
            mk.Whistle.playOnAwake = false;
            mk.Whistle.clip = WhistleClip();
            SpatialAudio.Apply(mk.Whistle, SpatialAudio.Category.Explosion);
            _markers.Add(mk);
            return mk;
        }

        LineRenderer NewRing(string name, float width)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.loop = true;
            lr.positionCount = RingPoints;
            lr.useWorldSpace = true;
            lr.widthMultiplier = width;
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lr.receiveShadows = false;
            if (_material == null)
            {
                var glow = ImpactFx.GlowSource;
                _material = glow != null ? new Material(glow) : new Material(Shader.Find("Sprites/Default"));
            }
            lr.sharedMaterial = _material;
            lr.enabled = false;
            return lr;
        }

        static void Ring(LineRenderer lr, Vector3 at, float radius)
        {
            for (int i = 0; i < RingPoints; i++)
            {
                float a = i * Mathf.PI * 2f / RingPoints;
                var p = at + new Vector3(Mathf.Cos(a) * radius, 0f, Mathf.Sin(a) * radius);
                // Hug sloped ground, but stay flat over walls and roof edges (no spikes up a facade).
                if (Physics.Raycast(p + Vector3.up * 1.5f, Vector3.down, out var hit, 3f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) p.y = hit.point.y;
                lr.SetPosition(i, p + Vector3.up * 0.12f);
            }
        }

        void Update()
        {
            float now = Time.time;
            foreach (var m in _markers)
            {
                if (!m.On) continue;
                if (now >= m.Impact)
                {
                    m.On = false;
                    m.Outer.enabled = m.Inner.enabled = false;
                    Blast(m.At);
                    continue;
                }
                // Faster and brighter pulses as the impact nears.
                float t = Mathf.InverseLerp(m.Start, m.Impact, now);
                float pulse = 0.55f + 0.45f * Mathf.Sin(now * Mathf.Lerp(8f, 30f, t));
                var c = new Color(1f, 0.12f, 0.05f, Mathf.Lerp(0.5f, 1f, t) * pulse);
                m.Outer.startColor = m.Outer.endColor = c;
                m.Inner.startColor = m.Inner.endColor = new Color(1f, 0.35f, 0.1f, c.a);
            }
        }

        void Blast(Vector3 at)
        {
            BlastsShown++;
            if (_blastView == null || !_blastView.isActiveAndEnabled)
            {
                var me = Combatant.LocalPlayer;
                _blastView = me != null ? me.GetComponent<ThrowableView>() : null;
                if (_blastView == null) _blastView = FindFirstObjectByType<ThrowableView>();
            }
            if (_blastView != null) _blastView.ShowBombBlast(at, BlastScale);
            ImpactFx.Crater(at, Vector3.up, 6.5f * ImpactFxTextures.MarkScale); // the hole is painted smaller than its cell
            ImpactFx.Debris(at, Vector3.up, Vector3.down, BulletSurface.Ground);
            ImpactFx.Debris(at, Vector3.up, Vector3.down, BulletSurface.Concrete);
        }

        // A falling whistle: a sine gliding 1500 -> 450 Hz over 3 s with a little breath noise, swelling toward the end.
        AudioClip WhistleClip()
        {
            if (_whistle != null) return _whistle;
            const int rate = 22050;
            const float seconds = 3f;
            int n = (int)(rate * seconds);
            var data = new float[n];
            var rng = new System.Random(484);
            double phase = 0;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)n;
                float f = Mathf.Lerp(1500f, 450f, t * t);
                phase += 2.0 * Mathf.PI * f / rate;
                float noise = (float)(rng.NextDouble() * 2 - 1) * 0.08f;
                float env = Mathf.Lerp(0.15f, 0.7f, t) * Mathf.Clamp01(i / (rate * 0.1f)) * Mathf.Clamp01((n - i) / (rate * 0.03f));
                data[i] = ((float)System.Math.Sin(phase) + noise) * env;
            }
            _whistle = AudioClip.Create("BombWhistle", n, 1, rate, false);
            _whistle.SetData(data, 0);
            return _whistle;
        }
    }
}
