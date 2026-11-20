using System;
using System.Collections.Generic;
using Game.Core;
using NUnit.Framework;

namespace Game.Tests
{
    // ADR-484 (3): missile bombardment of the closed regions.
    public class BombardTests
    {
        // Four 1 km x 1 km regions side by side along x (region = floor(x / 1000)), all confirmed at t = 0.
        sealed class StripMap : IBombardMap
        {
            public int RegionCount => 4;
            public double ConfirmAt(int region) => 0;
            public float AreaKm2(int region) => 1f;
            public int RegionAt(float x, float z) => x < 0 || x >= 4000 || z < 0 || z >= 1000 ? -1 : (int)(x / 1000);
            public void RandomPoint(int region, Random rng, out float x, out float z)
            {
                x = region * 1000 + (float)rng.NextDouble() * 1000;
                z = (float)rng.NextDouble() * 1000;
            }
        }

        static List<BombardStrikePlan> Run(Func<int, bool> isBombard, double seconds, IReadOnlyList<BombardTarget> living, int seed = 7)
        {
            var planner = new BombardPlanner(seed, new StripMap(), isBombard, new BombardRules());
            var all = new List<BombardStrikePlan>();
            for (int i = 0; i <= (int)Math.Round(seconds * 10); i++) planner.Tick(i / 10.0, living, all);
            return all;
        }

        [Test]
        public void Density_Ramps_From6To20PerKm2Minute_Over2Minutes()
        {
            var r = new BombardRules();
            Assert.AreEqual(0f, r.Density(-1), 1e-4);
            Assert.AreEqual(6f, r.Density(0), 1e-4);
            Assert.AreEqual(13f, r.Density(60), 1e-4);
            Assert.AreEqual(20f, r.Density(120), 1e-4);
            Assert.AreEqual(20f, r.Density(600), 1e-4);
            // The count is the integral: first 2 minutes average 13/min, then 20/min.
            Assert.AreEqual(26.0, r.ExpectedCount(120, 1f), 1e-6);
            Assert.AreEqual(46.0, r.ExpectedCount(180, 1f), 1e-6);
            Assert.AreEqual(92.0, r.ExpectedCount(180, 2f), 1e-6);

            // The planner lays down that many in one bombarded square kilometre.
            var only0 = Run(r0 => r0 == 0, 60, new BombardTarget[0]);
            Assert.AreEqual(Math.Floor(r.ExpectedCount(60, 1f)), only0.Count);
            var first = Run(r0 => r0 == 0, 120, new BombardTarget[0]);
            Assert.AreEqual(26, first.Count);
            var late = Run(r0 => r0 == 0, 180, new BombardTarget[0]);
            Assert.AreEqual(20, late.Count - first.Count, "full density after the ramp");
        }

        [Test]
        public void About30Percent_AreAimedWithin30mOfALivingParticipant()
        {
            var living = new[] { new BombardTarget { X = 500, Z = 500, Region = 0 }, new BombardTarget { X = 2500, Z = 500, Region = 2 } };
            var strikes = Run(r => r == 0, 1800, living); // ~586 strikes
            int aimed = 0, near = 0;
            foreach (var s in strikes)
            {
                float d = (float)Math.Sqrt((s.X - 500) * (s.X - 500) + (s.Z - 500) * (s.Z - 500));
                if (s.Aimed) { aimed++; Assert.LessOrEqual(d, 30.01f, "an aimed strike lands within 30 m"); }
                if (d <= 30f) near++;
            }
            double share = aimed / (double)strikes.Count;
            Assert.That(share, Is.InRange(0.25, 0.35), $"aimed share {share:P1} of {strikes.Count}");
            // Random strikes almost never land that close (30 m disc ~ 0.3 % of 1 km²).
            Assert.Less(near - aimed, strikes.Count * 0.02);

            // Nobody in the region: nothing is aimed, everything still falls in the region.
            var empty = Run(r => r == 0, 600, new[] { new BombardTarget { X = 2500, Z = 500, Region = 2 } });
            foreach (var s in empty) Assert.IsFalse(s.Aimed);
        }

        [Test]
        public void Damage_IsLethalWithin4m_FallsToZeroAt8m_ThroughRoofs()
        {
            var r = new BombardRules();
            Assert.GreaterOrEqual(r.Damage(0f, 0f), 1000f);
            Assert.GreaterOrEqual(r.Damage(4f, 0f), 1000f, "4 m is lethal");
            Assert.AreEqual(100f, r.Damage(4.0001f, 0f), 0.1f);
            Assert.AreEqual(50f, r.Damage(6f, 0f), 1e-3f);
            Assert.AreEqual(0f, r.Damage(8f, 0f));
            Assert.AreEqual(0f, r.Damage(12f, 0f));
            Assert.Greater(r.Damage(5f, 0f), r.Damage(7f, 0f), "falls off");
            // Indoors: the strike lands on the roof 8 m above someone; the flat distance counts.
            Assert.GreaterOrEqual(r.Damage(2f, -8f), 1000f, "a roof does not shield");
            Assert.AreEqual(0f, r.Damage(2f, -40f), "far below (a cliff) is out of reach");
        }

        [Test]
        public void NoStrikes_InRegionsThatAreNotBombard()
        {
            var living = new[]
            {
                new BombardTarget { X = 990, Z = 500, Region = 0 },   // at the border with region 1
                new BombardTarget { X = 1500, Z = 500, Region = 1 },
                new BombardTarget { X = 3500, Z = 500, Region = 3 },
            };
            var map = new StripMap();
            var strikes = Run(r => r == 1 || r == 3, 600, living);
            Assert.Greater(strikes.Count, 100);
            foreach (var s in strikes)
            {
                Assert.That(s.Region, Is.EqualTo(1).Or.EqualTo(3));
                Assert.AreEqual(s.Region, map.RegionAt(s.X, s.Z), "lands inside its own region");
            }
            Assert.AreEqual(0, Run(r => false, 600, living).Count);
            // Before the confirmation nothing falls.
            var planner = new BombardPlanner(1, new LateMap(), r => true, new BombardRules());
            var none = new List<BombardStrikePlan>();
            for (double t = 0; t < 100; t += 0.5) planner.Tick(t, living, none);
            Assert.AreEqual(0, none.Count);
        }

        sealed class LateMap : IBombardMap
        {
            readonly StripMap _m = new StripMap();
            public int RegionCount => 4;
            public double ConfirmAt(int region) => 100;
            public float AreaKm2(int region) => 1f;
            public int RegionAt(float x, float z) => _m.RegionAt(x, z);
            public void RandomPoint(int region, Random rng, out float x, out float z) => _m.RandomPoint(region, rng, out x, out z);
        }

        [Test]
        public void Strikes_AreDeterministicFromTheSeed()
        {
            var a = Run(r => r == 0, 300, new BombardTarget[0], 11);
            var b = Run(r => r == 0, 300, new BombardTarget[0], 11);
            var c = Run(r => r == 0, 300, new BombardTarget[0], 12);
            Assert.AreEqual(a.Count, b.Count);
            for (int i = 0; i < a.Count; i++) { Assert.AreEqual(a[i].X, b[i].X); Assert.AreEqual(a[i].Z, b[i].Z); }
            Assert.AreNotEqual(a[0].X, c[0].X);
        }

        [Test]
        public void BotDodge_StepsOutOfTheRadius()
        {
            BombardRules.DodgeTarget(3f, 4f, 0f, 0f, 11f, out float x, out float z);
            Assert.AreEqual(11f, Math.Sqrt(x * x + z * z), 1e-3);
            Assert.Greater(x, 0f); Assert.Greater(z, 0f);
            BombardRules.DodgeTarget(0f, 0f, 0f, 0f, 11f, out x, out z);
            Assert.AreEqual(11f, Math.Sqrt(x * x + z * z), 1e-3);
        }

        [Test]
        public void StandIn_GivesTwoOrThreeBombardRegions_FinalIsGas()
        {
            for (int seed = 1; seed < 40; seed++)
            {
                var grid = new PollutionGrid(6, 1, 12f) ;
                for (int i = 0; i < 6; i++) { grid.Region[i] = (byte)i; }
                var m = new PollutionMatch(grid, new[] { 0, 1, 2, 3, 4, 5 }, seed);
                int bombs = 0;
                for (int r = 0; r < 6; r++) if (m.EndingOf(r) == RegionEnding.Bombard) bombs++;
                Assert.That(bombs, Is.InRange(2, 3), $"seed {seed}");
                Assert.AreEqual(RegionEnding.Gas, m.EndingOf(5), "the final region converges by gas");
            }
        }
    }
}
