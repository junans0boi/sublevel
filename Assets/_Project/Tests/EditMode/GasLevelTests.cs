using System;
using Game.Core;
using NUnit.Framework;

namespace Game.Tests
{
    // ADR-484: region endings (gas / bombardment) and the rising gas level, the final region's sloped convergence.
    public class GasLevelTests
    {
        static readonly int[][] Adj = { new[] { 1, 3, 4 }, new[] { 0, 4, 2 }, new[] { 1 }, new[] { 0, 4, 5 }, new[] { 0, 3, 1, 5 }, new[] { 3, 4 } };

        // 6 regions in vertical strips on a 60 x 12 land block with a sea ring; the ground is a hill rising to the east.
        static PollutionGrid Hills()
        {
            int w = 62, h = 14;
            var g = new PollutionGrid(w, h, 12f);
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int i = y * w + x;
                    bool land = x >= 1 && y >= 1 && x < w - 1 && y < h - 1;
                    g.Region[i] = land ? (byte)Math.Min(5, (x - 1) / 10) : PollutionGrid.Sea;
                    g.Ground[i] = land ? 2f + (x % 10) * 3f + y : 0f;
                }
            return g;
        }

        static readonly RegionEnding[] AllGas = new RegionEnding[6];

        [Test]
        public void Endings_FiveClosingRegions_SplitThreeTwo_FinalIsGas()
        {
            bool sawThreeGas = false, sawTwoGas = false;
            for (int seed = 1; seed <= 300; seed++)
            {
                var order = PollutionOrder.Plan(6, Adj, seed);
                var e = RegionEndings.Assign(order, seed);
                int gas = 0, bomb = 0;
                for (int k = 0; k < 5; k++) { if (e[order[k]] == RegionEnding.Gas) gas++; else bomb++; }
                Assert.That(gas, Is.InRange(2, 3), "seed " + seed);
                Assert.That(bomb, Is.InRange(2, 3), "seed " + seed);
                Assert.AreEqual(RegionEnding.Gas, e[order[5]], "the final region is gas");
                sawThreeGas |= gas == 3; sawTwoGas |= gas == 2;
                CollectionAssert.AreEqual(e, RegionEndings.Assign(order, seed), "deterministic");
                var tl = new PollutionTimeline(Hills(), order, new PollutionRules(), e);
                Assert.AreEqual(RegionEnding.Gas, tl.EndingOf(order[5]));
            }
            Assert.IsTrue(sawThreeGas && sawTwoGas, "both 3:2 and 2:3 happen");
        }

        [Test]
        public void Match_EndingOf_FollowsTheSeed_AndTheSnapshot()
        {
            var g = Hills();
            var m = new PollutionMatch(g, Adj, 6, 42);
            var client = PollutionMatch.FromSnapshot(g, m.Snapshot, m.Rules, out bool ok);
            Assert.IsTrue(ok);
            for (int r = 0; r < 6; r++) Assert.AreEqual(m.EndingOf(r), client.EndingOf(r));
        }

        [Test]
        public void Level_RisesMonotonically_InEveryRegion()
        {
            var g = Hills();
            var tl = new PollutionTimeline(g, new[] { 0, 1, 2, 3, 4, 5 }, new PollutionRules(), AllGas);
            for (int cell = 0; cell < g.Count; cell += 7)
            {
                if (g.IsSea(cell)) continue;
                float last = float.NegativeInfinity;
                for (double t = 0; t <= 1600; t += 2.5)
                {
                    float lv = tl.GasLevel(cell, t);
                    Assert.GreaterOrEqual(lv, last, "cell " + cell + " t " + t);
                    last = lv;
                }
            }
        }

        [Test]
        public void ClosingRegion_LowestToHighestPlusMargin_OverTheRiseTime_FasterLater()
        {
            var g = Hills();
            var r = new PollutionRules();
            var tl = new PollutionTimeline(g, new[] { 0, 1, 2, 3, 4, 5 }, r, AllGas);
            int cell = 5 * g.Width + 3; // region 0
            float confirm = tl.ConfirmAt(0);
            Assert.AreEqual(float.NegativeInfinity, tl.GasLevel(cell, confirm - 1));
            float low = float.MaxValue, high = float.MinValue;
            for (int i = 0; i < g.Count; i++) if (!g.IsSea(i) && g.Region[i] == 0) { low = Math.Min(low, g.Ground[i]); high = Math.Max(high, g.Ground[i]); }
            Assert.AreEqual(low, tl.GasLevel(cell, confirm), 1e-3f);
            Assert.AreEqual(high + 5f, tl.GasLevel(cell, confirm + 180), 1e-3f, "stage 1 rises in 3 min");
            float c1 = tl.ConfirmAt(1);
            int cell1 = 5 * g.Width + 13;
            Assert.AreEqual(tl.GasPlane(1, c1 + 162, out float top1, out _) ? top1 : 0f, tl.GasLevel(cell1, c1 + 162), 1e-3f);
            Assert.IsTrue(tl.GasPlane(1, c1 + 161, out float almost, out _));
            Assert.Less(almost, top1, "stage 2 takes 3 x 0.9 = 2.7 min");
        }

        [Test]
        public void Rooftop_AboveTheLevel_TakesNoDamage_GroundBelowItDoes()
        {
            var g = Hills();
            var tl = new PollutionTimeline(g, new[] { 0, 1, 2, 3, 4, 5 }, new PollutionRules(), AllGas);
            int cell = 5 * g.Width + 2; // low ground of region 0
            double t = tl.ConfirmAt(0) + 120;
            float level = tl.GasLevel(cell, t);
            float x = tl.CellX(cell), z = tl.CellZ(cell), ground = g.Ground[cell];
            Assert.Greater(level, ground + 1.5f, "the ground here is under the gas");
            Assert.Greater(tl.DamagePerSecondAt(x, ground, z, t), 0f);
            Assert.AreEqual(0f, tl.DamagePerSecondAt(x, level + 1f, z, t), "a roof 1 m above the level");
            Assert.AreEqual(0f, tl.DamagePerSecondAt(x, level - 1f, z, t), "feet 1 m below: the breathing height (1.5 m) is above it");
            Assert.Greater(tl.DamagePerSecondAt(x, level - 2f, z, t), 0f, "feet 2 m below: in it");
        }

        [Test]
        public void BombardedRegion_TakesNoGasDamage()
        {
            var g = Hills();
            var e = new RegionEnding[6]; e[0] = RegionEnding.Bombard;
            var tl = new PollutionTimeline(g, new[] { 0, 1, 2, 3, 4, 5 }, new PollutionRules(), e);
            int cell = 5 * g.Width + 2;
            Assert.AreEqual(RegionEnding.Bombard, tl.EndingOf(0));
            Assert.IsFalse(tl.GasPlane(0, 1000, out _, out _));
            Assert.AreEqual(0f, tl.DamagePerSecond(cell, 1000));
            Assert.IsTrue(tl.Doomed(tl.CellX(cell), 100f, tl.CellZ(cell), tl.ConfirmAt(0), 0f), "bots leave it anyway");
        }

        [Test]
        public void FinalRegion_FarFloodsFirst_AllUnderBy25Minutes_CoverUseless_DpsRamps()
        {
            var g = Hills();
            var r = new PollutionRules();
            var tl = new PollutionTimeline(g, new[] { 0, 1, 2, 3, 4, 5 }, r, AllGas);
            Assert.AreEqual(5, tl.FinalRegion);
            Assert.GreaterOrEqual(tl.PoleCell, 0);
            Assert.AreEqual(5, g.Region[tl.PoleCell]);
            double confirm = tl.ConfirmAt(5), cap = 25 * 60;
            Assert.AreEqual(cap, tl.FinalFloodSeconds, 1e-3);
            // Halfway, a cell far from the pole has a higher level than one near it.
            double mid = (confirm + cap) / 2;
            int near = tl.PoleCell, far = -1; float farD = -1f;
            for (int i = 0; i < g.Count; i++)
            {
                if (g.IsSea(i) || g.Region[i] != 5) continue;
                float d = (tl.CellX(i) - tl.PoleX) * (tl.CellX(i) - tl.PoleX) + (tl.CellZ(i) - tl.PoleZ) * (tl.CellZ(i) - tl.PoleZ);
                if (d > farD) { farD = d; far = i; }
            }
            Assert.Greater(tl.GasLevel(far, mid), tl.GasLevel(near, mid));
            // Just before 25:00 every body in the final region breathes the gas; from 25:00 on, even a tower top does.
            for (int i = 0; i < g.Count; i++)
            {
                if (g.IsSea(i) || g.Region[i] != 5) continue;
                Assert.IsTrue(tl.UnderGas(tl.CellX(i), g.Ground[i], tl.CellZ(i), cap - 0.5), "cell " + i);
                Assert.IsTrue(tl.UnderGas(tl.CellX(i), g.Ground[i] + 200f, tl.CellZ(i), cap), "cell " + i);
            }
            Assert.AreEqual(r.FinalDpsStart, tl.GasDps(5, confirm), 1e-3f);
            Assert.AreEqual(r.FinalDpsEnd, tl.GasDps(5, cap), 1e-3f);
            var cover = GasCover.Antidote(cap - 1, r);
            Assert.AreEqual(tl.DamagePerSecond(near, cap - 1), tl.DamagePerSecond(near, cap - 1, cover), 1e-4f, "no cover in the final region");
            // The refuge (last ground reached) is in the final region.
            Assert.AreEqual(5, g.Region[tl.RefugeCell(5)]);
        }

        [Test]
        public void LevelLine_ReadsAboveOrBelow()
        {
            Assert.AreEqual("", PollutionHud.LevelLine(default));
            Assert.AreEqual("가스 수위 +3m 위", PollutionHud.LevelLine(new PollutionHudModel { HasGasLevel = true, GasMarginMeters = 3.2f }));
            Assert.AreEqual("가스 수위 2m 아래", PollutionHud.LevelLine(new PollutionHudModel { HasGasLevel = true, GasMarginMeters = -2.4f }));
            Assert.AreEqual("폐쇄 경보 · 북령 1:30 후 확정", PollutionHud.BannerText(new PollutionHudModel { BannerVisible = true, BannerSeconds = 90f, BannerEnding = RegionEnding.Bombard }, "북령"));
        }
    }
}
