using System;
using System.Collections;
using System.IO;
using Game.Core;
using Game.Gameplay;
using Game.Net;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Game.Tests
{
    // ADR-484 (3): a strike shows its marker, lands after the lead, breaks a door and kills within 4 m.
    public class BombardPlayTests
    {
        sealed class Idle : IPlayerInput
        {
            public PlayerInputFrame Read() => new PlayerInputFrame { SelectSlot = -1 };
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            PlayerController.InputOverride = null;
            SceneManager.LoadScene("Bootstrap");
            yield return null;
            yield return null;
        }

        static IEnumerator WaitUntil(Func<bool> condition, float seconds, string what)
        {
            float end = Time.realtimeSinceStartup + seconds;
            while (!condition())
            {
                if (Time.realtimeSinceStartup > end) Assert.Fail("Timed out waiting for: " + what);
                yield return null;
            }
        }

        [UnityTest, Timeout(120000)]
        public IEnumerator Strike_BreaksADoor_AndKillsWithin4m()
        {
            PlayerController.InputOverride = new Idle();
            SceneManager.LoadScene("TestBox");
            yield return WaitUntil(() => PlayerController.Local != null && Combatant.LocalPlayer != null, 15f, "local player spawned");
            yield return null;
            var me = Combatant.LocalPlayer;
            var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            floor.transform.position = new Vector3(3000f, -0.5f, 3000f);
            floor.transform.localScale = new Vector3(80f, 1f, 60f);
            var system = DoorSystem.Instance;
            Assert.IsNotNull(system);
            var door = system.Add(Door.Create(system.transform, system.Count, new Vector3(3000f, 0f, 3002f), Quaternion.LookRotation(Vector3.back), 1.3f, 2.3f));
            var far = system.Add(Door.Create(system.transform, system.Count, new Vector3(3020f, 0f, 3002f), Quaternion.LookRotation(Vector3.back), 1.3f, 2.3f));
            Physics.SyncTransforms();
            PlayerController.Local.Teleport(new Vector3(3001f, 0.1f, 2999f));
            yield return new WaitForSeconds(0.5f);

            DamageCause cause = DamageCause.Shot;
            bool died = false;
            void OnDied(Combatant c, DamageInfo info) { if (c == me) { died = true; cause = info.Cause; } }
            Combatant.ServerDied += OnDied;
            int impacts = 0;
            void OnImpact(Vector3 _) => impacts++;
            BombardSystem.ServerImpacted += OnImpact;
            int markers = BombardView.MarkersShown, blasts = BombardView.BlastsShown;
            try
            {
                var bombs = BombardSystem.Ensure();
                bombs.ServerStrike(new Vector3(3000f, 0f, 3001f), 1f);
                Assert.AreEqual(1, bombs.LiveStrikes, "the marker is up");
                Assert.IsTrue(bombs.LiveStrikeNear(me.transform.position, 11f, out _), "bots can see it");
                yield return WaitUntil(() => BombardView.MarkersShown > markers, 2f, "marker shown on the client");
                Assert.AreNotEqual(DoorState.Broken, door.State, "nothing before the impact");
                Assert.IsFalse(died);
                yield return WaitUntil(() => impacts > 0, 3f, "impact");
                Assert.AreEqual(DoorState.Broken, door.State, "the door 1 m away broke");
                Assert.AreNotEqual(DoorState.Broken, far.State, "a door 20 m away stands");
                Assert.IsTrue(died, "2.2 m from the impact is lethal");
                Assert.AreEqual(DamageCause.Bombard, cause);
                yield return WaitUntil(() => BombardView.BlastsShown > blasts, 2f, "blast shown on the client");
                yield return null; // decal counts update on the batch's next tick
                yield return null;
                Assert.Greater(ImpactFx.LiveCraters, 0, "a crater is left");
            }
            finally
            {
                Combatant.ServerDied -= OnDied;
                BombardSystem.ServerImpacted -= OnImpact;
            }
        }
    }

    // Capture (tools/unity.sh test playmode with -testCategory Capture): a marker, then the explosion, in the World scene.
    [Explicit, Category("Capture")]
    public class BombardCaptureTests
    {
        sealed class Idle : IPlayerInput
        {
            public PlayerInputFrame Read() => new PlayerInputFrame { SelectSlot = -1 };
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            PlayerController.InputOverride = null;
            SceneManager.LoadScene("Bootstrap");
            yield return null;
            yield return null;
        }

        static void Shoot(Camera cam, string path)
        {
            const int w = 1280, h = 720;
            var rt = RenderTexture.GetTemporary(w, h, 24, RenderTextureFormat.ARGB32);
            cam.targetTexture = rt;
            cam.Render();
            cam.targetTexture = null;
            var active = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            tex.Apply();
            RenderTexture.active = active;
            RenderTexture.ReleaseTemporary(rt);
            File.WriteAllBytes(path, tex.EncodeToPNG());
            UnityEngine.Object.Destroy(tex);
        }

        [UnityTest, Timeout(180000)]
        public IEnumerator CaptureStrike()
        {
            string folder = Environment.GetEnvironmentVariable("BOMBARD_SHOTS");
            if (string.IsNullOrEmpty(folder)) folder = "Logs/bombardshots";
            folder = Path.GetFullPath(folder);
            Directory.CreateDirectory(folder);
            PlayerController.InputOverride = new Idle();
            SceneManager.LoadScene("World");
            float end = Time.realtimeSinceStartup + 60f;
            while (PlayerController.Local == null || Combatant.LocalPlayer == null || DoorSystem.Instance == null)
            {
                if (Time.realtimeSinceStartup > end) Assert.Fail("no local player");
                yield return null;
            }
            yield return new WaitForSeconds(0.5f);
            var pc = PlayerController.Local;
            Combatant.LocalPlayer.ServerDamageFilter = _ => 0f;
            // Open ground 6-7 m from a door (so the door breaks), seen from a spot with nothing in the way.
            var system = DoorSystem.Instance;
            Assert.Greater(system.Count, 0);
            Door door = null;
            Vector3 target = default, eye = default;
            bool found = false;
            for (int d = system.Count / 2; d < system.Count && !found; d += 7)
            {
                door = system[d];
                pc.Teleport(door.transform.position + Vector3.up * 0.2f + door.Forward * 3f);
                yield return new WaitForSeconds(0.3f); // the map streams in around the player
                for (int k = 0; k < 8 && !found; k++)
                {
                    var dir = Quaternion.Euler(0f, k * 45f, 0f) * Vector3.forward;
                    var p = door.transform.position + dir * 6.5f;
                    if (!Physics.Raycast(p + Vector3.up * 40f, Vector3.down, out var g, 80f) || Mathf.Abs(g.point.y - door.transform.position.y) > 1f) continue;
                    var ground = g.point;
                    for (int e = 0; e < 4 && !found; e++)
                    {
                        var away = Quaternion.Euler(0f, e * 90f, 0f) * dir;
                        var from = ground + away * 15f + Vector3.up * 8f;
                        if (Physics.Linecast(from, ground + Vector3.up * 0.3f, out var h) && (h.point - ground).sqrMagnitude > 1f) continue;
                        if (Physics.CheckSphere(from, 0.5f)) continue;
                        target = ground; eye = from; found = true;
                    }
                }
            }
            Assert.IsTrue(found, "an open spot near a door with a clear view");
            pc.Teleport(target + new Vector3(25f, 0.5f, 25f));
            yield return new WaitForSeconds(2f);

            var go = new GameObject("BombardShotCamera");
            var cam = go.AddComponent<Camera>();
            cam.enabled = false;
            if (pc.Camera != null) cam.CopyFrom(pc.Camera);
            cam.fieldOfView = 60f;
            cam.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(target - eye));

            var bombs = BombardSystem.Ensure();
            bombs.ServerStrike(target, 3f);
            yield return new WaitForSeconds(1.8f);
            Shoot(cam, Path.Combine(folder, "bombard_marker.png"));
            float impactAt = Time.time + 1.2f;
            while (Time.time < impactAt + 0.12f) yield return null;
            Shoot(cam, Path.Combine(folder, "bombard_blast.png"));
            yield return new WaitForSeconds(4f);
            Shoot(cam, Path.Combine(folder, "bombard_crater.png"));
            Debug.Log($"[BombardCapture] markers={BombardView.MarkersShown} blasts={BombardView.BlastsShown} craters={ImpactFx.LiveCraters} door={door.State} folder={folder}");
        }
    }
}
