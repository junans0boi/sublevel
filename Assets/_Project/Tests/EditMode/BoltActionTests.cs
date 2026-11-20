using System.IO;
using Game.Core;
using NUnit.Framework;
using UnityEngine;

namespace Game.Tests
{
    // ADR-488: the precision rifles are bolt actions. The server's schedule holds the next shot until the bolt has been
    // worked, the case flies out when the bolt opens, and the cycle's timeline is in order.
    public class BoltActionTests
    {
        const string DataFolder = "Assets/_Project/Data/Resources/GameData/";
        const double ServerEarly = 0.05; // rules.json Fire.ServerEarlySeconds

        static WeaponTable Weapons() => JsonUtility.FromJson<WeaponTable>(File.ReadAllText(DataFolder + "weapons.json"));

        static Loadout Holding(WeaponTable table, int weapon)
        {
            var l = new Loadout(table);
            l.AddWeapon(weapon, 5);
            return l;
        }

        [Test]
        public void EverySniperClassGun_IsABoltAction_WithACycleOfAboutOneSecond()
        {
            var table = Weapons();
            int bolts = 0;
            foreach (var s in WeaponSounds.Table)
            {
                var w = table.Find(s.WeaponId);
                Assert.AreEqual(s.Class == GunClass.Sniper, w.IsBoltAction, w.Name);
                if (!w.IsBoltAction) continue;
                bolts++;
                Assert.That(w.BoltCycleSeconds, Is.InRange(0.9f, 1.2f), w.Name);
                Assert.IsFalse(w.Auto, w.Name);
            }
            Assert.AreEqual(2, bolts, "Sentinel and Obelisk");
        }

        [Test]
        public void Server_RefusesASecondShotInsideTheBoltCycle_FromTheData()
        {
            var table = Weapons();
            foreach (int id in new[] { 5, 15 })
            {
                var w = table.Find(id);
                var l = Holding(table, id);
                double next = Loadout.IntervalAfter(w, FireMode.Single, 1, 0.12);
                Assert.GreaterOrEqual(next, w.BoltCycleSeconds, w.Name);
                Assert.IsTrue(l.TryFire(10.0, ServerEarly), w.Name);
                Assert.IsFalse(l.TryFire(10.0 + BoltMotion.CloseSeconds(w), ServerEarly), w.Name + ": bolt not shut yet");
                Assert.IsFalse(l.TryFire(10.0 + w.BoltCycleSeconds - ServerEarly - 0.01, ServerEarly), w.Name + ": cycle not over");
                Assert.IsTrue(l.TryFire(10.0 + next, ServerEarly), w.Name + ": cycle over");
                Assert.AreEqual(3, l.MagInSlot(0));
            }
        }

        [Test]
        public void Server_TheBoltCycleItselfHoldsTheShot_WhenItIsLongerThanTheFireInterval()
        {
            var table = new WeaponTable { Weapons = new[] { new WeaponDef { Id = 1, Name = "Test", Ammo = AmmoType.Rifle762, FireInterval = 0.2f, MagSize = 5, BoltCycleSeconds = 1.0f } } };
            var l = Holding(table, 1);
            Assert.IsTrue(l.TryFire(0.0, ServerEarly));
            Assert.IsFalse(l.TryFire(0.5, ServerEarly), "the fire interval alone would allow it");
            Assert.IsFalse(l.TryFire(0.94, ServerEarly));
            Assert.IsTrue(l.TryFire(1.0, ServerEarly));
        }

        [Test]
        public void Casing_FliesOutWhenTheBoltOpens_NotWithTheShot()
        {
            var table = Weapons();
            foreach (int id in new[] { 5, 15 })
            {
                var w = table.Find(id);
                Assert.IsTrue(CasingRules.TryGet(w, out var spec));
                Assert.AreEqual(EjectTiming.Bolt, spec.Timing, w.Name);
                Assert.AreEqual(BoltMotion.OpenSeconds(w), spec.DelaySeconds, 1e-5f, w.Name);
                Assert.Greater(spec.DelaySeconds, 0.2f, "well after the shot");
                // The bolt is fully back (the port open) exactly then.
                Assert.AreEqual(1f, BoltMotion.Travel(spec.DelaySeconds / w.BoltCycleSeconds), 1e-4f);
            }
            // The semi-automatic marksman rifles still throw theirs with the shot.
            Assert.IsTrue(CasingRules.TryGet(table.Find(12), out var dmr));
            Assert.AreEqual(EjectTiming.OnShot, dmr.Timing);
        }

        [Test]
        public void Cycle_OpensThenShuts_AndEndsAtRest()
        {
            Assert.Less(BoltMotion.OpenAt, BoltMotion.CloseAt);
            Assert.Less(BoltMotion.CloseAt, 1f);
            Assert.AreEqual(0f, BoltMotion.Travel(0f)); Assert.AreEqual(0f, BoltMotion.Lift(0f));
            Assert.Greater(BoltMotion.Lift(BoltMotion.OpenAt), 0.99f, "handle up while the bolt is back");
            Assert.AreEqual(0f, BoltMotion.Travel(BoltMotion.CloseAt), 1e-4f, "bolt home when it clacks");
            Assert.AreEqual(0f, BoltMotion.Lift(BoltMotion.CloseAt), 1e-4f, "handle down when it clacks");
            var end = BoltMotion.Pose(1f);
            Assert.AreEqual(0f, end.RollDeg, 1e-4f); Assert.AreEqual(0f, end.RightBlend, 1e-4f);
            Assert.Greater(BoltMotion.Pose(BoltMotion.OpenAt).RightBlend, 0.99f, "the right hand is on the handle");
        }
    }
}
