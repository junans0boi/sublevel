using System.IO;
using Game.Core;
using Game.Gameplay;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// ADR-484: the rising gas surface over the World scene — a closing region part way up, and the final region's sloped
// convergence. tools/unity.sh run-gfx GasCapture.Shoot -> Logs/lookdev/gas_*.png
public static class GasCapture
{
    public static void Shoot()
    {
        int code = 0;
        try
        {
            EditorSceneManager.OpenScene("Assets/_Project/Scenes/World.unity", OpenSceneMode.Single);
            var text = Resources.Load<TextAsset>("GameData/world");
            var spec = text != null ? JsonUtility.FromJson<WorldSpec>(text.text) : null;
            if (spec == null || spec.Regions == null || spec.Regions.Length == 0) spec = WorldSpec.CreateDefault();
            var plan = WorldGenerator.Generate(spec);
            var grid = PollutionGridBuilder.Build(new WorldPlanTerrain(plan), 12f);
            int n = plan.Regions.Count;
            var order = PollutionOrder.Plan(n, PollutionGridBuilder.Adjacency(grid, n), 7);
            var m = new PollutionMatch(grid, order, 7, new PollutionRules(), new RegionEnding[n]); // all gas, so every surface shows
            var tl = m.Timeline;
            var view = new GameObject("GasSurfaceView").AddComponent<GasSurfaceView>();
            var cam = new GameObject("CaptureCam").AddComponent<Camera>();
            cam.fieldOfView = 60; cam.nearClipPlane = 0.1f; cam.farClipPlane = 3000f;
            SceneLook.EnablePost(cam);
            Directory.CreateDirectory("Logs/lookdev");

            int first = order[0];
            Vector3 Refuge(int r) { int c = tl.RefugeCell(r); return new Vector3(tl.CellX(c), grid.Ground[c], tl.CellZ(c)); }
            for (int step = 1; step <= 3; step++)
            {
                double t = tl.ConfirmAt(first) + 45.0 * step; // a quarter, half, three quarters of the 3 min rise
                view.Show(m, t);
                tl.GasPlane(first, t, out float level, out _);
                var top = Refuge(first);
                Debug.Log($"[GasCapture] region {first} t={t:0} level={level:0.0} top={top.y:0.0} visible={view.VisibleCount}");
                SceneLook.Shot(cam, $"Logs/lookdev/gas_rise_{step}.png", top + new Vector3(260f, 140f, -260f), new Vector3(top.x, level, top.z));
                SceneLook.Shot(cam, $"Logs/lookdev/gas_rise_{step}_low.png", top + new Vector3(330f, level - top.y + 25f, -330f), new Vector3(top.x, level, top.z));
            }
            int fin = tl.FinalRegion;
            foreach (double minute in new[] { 19.0, 22.0, 24.0 })
            {
                double t = minute * 60.0;
                view.Show(m, t);
                tl.GasPlane(fin, t, out float b, out float slope);
                var pole = new Vector3(tl.PoleX, grid.Ground[tl.PoleCell], tl.PoleZ);
                Debug.Log($"[GasCapture] final {fin} t={minute}m base={b:0.0} slope={slope:0.000} pole={pole} visible={view.VisibleCount}");
                SceneLook.Shot(cam, $"Logs/lookdev/gas_final_{minute:00}m.png", pole + new Vector3(420f, 260f, -420f), pole);
                SceneLook.Shot(cam, $"Logs/lookdev/gas_final_{minute:00}m_top.png", pole + new Vector3(0f, 700f, -120f), pole);
            }
        }
        catch (System.Exception e) { Debug.LogError("[GasCapture] failed: " + e); code = 1; }
        EditorApplication.Exit(code);
    }
}
