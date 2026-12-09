using System.Collections.Generic;
using Game.Core;
using Game.Net;
using UnityEngine;
using UnityEngine.Rendering;

namespace Game.Gameplay
{
    // The rising gas as a translucent red surface over each gassed region (ADR-484). One mesh per region over its
    // cells, built once per match: flat for a closing region, sloped by distance to the pole in the final region
    // (level = base + slope x d), so a frame only moves each mesh to its base height. Installs itself next to every
    // PollutionDirector like ZoneFogView.
    public class GasSurfaceView : MonoBehaviour
    {
        public static readonly Color Colour = new Color(0.75f, 0.08f, 0.06f, 0.42f);

        PollutionDirector _director;
        PollutionMatch _built;
        readonly List<(int region, Transform t)> _surfaces = new List<(int, Transform)>();
        Material _material;
        // The final region's sloped surface: heights are capped at the region's full level, so its far side is a flat
        // ceiling rather than a wall into the sky. Its vertices move instead of its transform.
        int _slopeRegion = -1;
        Mesh _slopeMesh;
        float[] _slopeDy;
        Vector3[] _slopeVerts;
        float _slopeTop, _slopeBase = float.NaN;

        public int SurfaceCount => _surfaces.Count;
        public int VisibleCount { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Hook()
        {
            PollutionDirector.Started -= Install;
            PollutionDirector.Started += Install;
        }

        static void Install(PollutionDirector director)
        {
            if (director == null || director.GetComponentInChildren<GasSurfaceView>() != null) return;
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) return; // a headless server draws nothing
            var go = new GameObject("GasSurfaceView");
            go.transform.SetParent(director.transform, false);
            go.AddComponent<GasSurfaceView>()._director = director;
        }

        void LateUpdate()
        {
            if (_director == null) return;
            if (_director.Match != null) Show(_director.Match, _director.Now);
        }

        // Builds the surfaces for this match (once) and puts each at its level now. Also used by the capture (GasCapture).
        public void Show(PollutionMatch m, double now)
        {
            if (!ReferenceEquals(m, _built)) Build(m);
            int visible = 0;
            foreach (var (region, t) in _surfaces)
            {
                bool on = m.Timeline.GasPlane(region, now, out float baseY, out _);
                if (t.gameObject.activeSelf != on) t.gameObject.SetActive(on);
                if (!on) continue;
                visible++;
                if (region == _slopeRegion) { Slope(baseY); continue; }
                var p = t.position;
                if (!Mathf.Approximately(p.y, baseY)) t.position = new Vector3(0f, baseY, 0f);
            }
            VisibleCount = visible;
        }

        void Slope(float baseY)
        {
            if (Mathf.Abs(baseY - _slopeBase) < 0.25f) return;
            _slopeBase = baseY;
            for (int i = 0; i < _slopeVerts.Length; i++) _slopeVerts[i].y = Mathf.Min(baseY + _slopeDy[i], _slopeTop);
            _slopeMesh.vertices = _slopeVerts;
            _slopeMesh.RecalculateBounds();
        }

        void Build(PollutionMatch m)
        {
            foreach (var (_, t) in _surfaces) if (t != null) Destroy(t.gameObject);
            _surfaces.Clear();
            _built = m;
            _slopeRegion = -1; _slopeBase = float.NaN;
            if (_material == null) _material = MakeMaterial();
            var tl = m.Timeline;
            var g = tl.Grid;
            int cw = g.Width + 1, ch = g.Height + 1;
            var index = new int[cw * ch];
            var verts = new List<Vector3>();
            var tris = new List<int>();
            for (int r = 0; r < m.RegionCount; r++)
            {
                if (tl.EndingOf(r) != RegionEnding.Gas) continue;
                tl.GasPlane(r, tl.ConfirmAt(r), out _, out float slope);
                for (int i = 0; i < index.Length; i++) index[i] = -1;
                verts.Clear(); tris.Clear();
                for (int y = 0; y < g.Height; y++)
                    for (int x = 0; x < g.Width; x++)
                    {
                        if (g.Region[y * g.Width + x] != r) continue;
                        int a = Corner(x, y), b = Corner(x + 1, y), c = Corner(x + 1, y + 1), d = Corner(x, y + 1);
                        tris.Add(a); tris.Add(c); tris.Add(b);
                        tris.Add(a); tris.Add(d); tris.Add(c);
                    }
                if (verts.Count == 0) continue;
                var mesh = new Mesh { name = "Gas" + r, indexFormat = IndexFormat.UInt32 };
                mesh.SetVertices(verts);
                mesh.SetTriangles(tris, 0);
                var cols = new Color[verts.Count];
                for (int i = 0; i < cols.Length; i++) cols[i] = Color.white;
                mesh.colors = cols;
                mesh.RecalculateNormals();
                mesh.RecalculateBounds();
                var go = new GameObject("GasSurface_" + r);
                go.transform.SetParent(transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = _material;
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = false;
                go.SetActive(false);
                _surfaces.Add((r, go.transform));
                if (slope != 0f)
                {
                    _slopeRegion = r; _slopeMesh = mesh;
                    _slopeVerts = verts.ToArray();
                    _slopeDy = new float[_slopeVerts.Length];
                    for (int i = 0; i < _slopeDy.Length; i++) _slopeDy[i] = _slopeVerts[i].y;
                    tl.GasPlane(r, tl.FinalFloodSeconds, out _slopeTop, out _); // the pole's top at the cap: the highest the gas needs to go
                    mesh.MarkDynamic();
                }

                int Corner(int x, int y)
                {
                    int k = y * cw + x;
                    if (index[k] >= 0) return index[k];
                    float wx = g.OriginX + x * g.CellMeters, wz = g.OriginZ + y * g.CellMeters;
                    float dy = slope == 0f ? 0f : slope * Mathf.Sqrt((wx - tl.PoleX) * (wx - tl.PoleX) + (wz - tl.PoleZ) * (wz - tl.PoleZ));
                    index[k] = verts.Count;
                    verts.Add(new Vector3(wx, dy, wz));
                    return index[k];
                }
            }
        }

        // Same template as the particle effects (kept by the build's shader stripping): unlit, alpha-blended, both sides.
        static Material MakeMaterial()
        {
            var template = Resources.Load<Material>("Weather/RainStreak");
            var m = template != null ? new Material(template) : new Material(Shader.Find("Universal Render Pipeline/Particles/Unlit"));
            m.name = "GasSurface";
            m.SetTexture("_BaseMap", Texture2D.whiteTexture);
            m.SetColor("_BaseColor", Colour);
            m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            m.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            m.SetFloat("_ZWrite", 0f);
            m.SetFloat("_Cull", 0f);
            m.renderQueue = (int)RenderQueue.Transparent;
            return m;
        }

        void OnDestroy()
        {
            foreach (var (_, t) in _surfaces) if (t != null) { var f = t.GetComponent<MeshFilter>(); if (f != null) Destroy(f.sharedMesh); }
            if (_material != null) Destroy(_material);
        }
    }
}
