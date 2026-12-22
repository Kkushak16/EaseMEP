using System;
using System.Collections.Generic;
using SmartMepRouter.Core.Geometry;
using SmartMepRouter.Core.Search;
using SmartMepRouter.Core.Sizing;
using SmartMepRouter.Core.Spatial;
using Xunit;

namespace SmartMepRouter.Core.Tests
{
    public class CostZoneAndHydraulicsTests
    {
        private static readonly Aabb Corridor = new Aabb(new Vec3(-20, -20, -10), new Vec3(40, 40, 20));

        private static bool Passes(IReadOnlyList<Vec3> pts, Aabb zone)
        {
            // Sample each segment densely; any sample inside the zone means the route entered it.
            for (int i = 1; i < pts.Count; i++)
                for (int s = 0; s <= 40; s++)
                {
                    Vec3 p = pts[i - 1] + (pts[i] - pts[i - 1]) * (s / 40.0);
                    if (zone.Contains(p)) return true;
                }
            return false;
        }

        [Fact]
        public void CostZone_SteersRouteAroundPenalisedRegion()
        {
            var zone = new Aabb(new Vec3(3, -3, -3), new Vec3(7, 3, 3));
            var grid = new SparseGrid(Vec3.Zero, 1.0, Corridor);
            var start = Vec3.Zero;
            var goal = new Vec3(10, 0, 0);

            var plain = new Router().Route(grid, start, goal);
            Assert.True(plain.IsSuccess);
            Assert.True(Passes(plain.Points, zone));

            var model = CostModel.Default;
            model.CostZones.Add(new CostZone(zone, 20.0, "electrical room"));
            var steered = new Router(model).Route(grid, start, goal);

            Assert.True(steered.IsSuccess);
            Assert.False(Passes(steered.Points, zone));
            Assert.True(steered.LengthFeet > plain.LengthFeet);
        }

        [Fact]
        public void CostZone_CheapPenalty_StillCrossesWhenDetourCostsMore()
        {
            var zone = new Aabb(new Vec3(3, -3, -3), new Vec3(7, 3, 3));
            var grid = new SparseGrid(Vec3.Zero, 1.0, Corridor);
            var model = CostModel.Default;
            model.CostZones.Add(new CostZone(zone, 0.1));

            var result = new Router(model).Route(grid, Vec3.Zero, new Vec3(10, 0, 0));

            Assert.True(result.IsSuccess);
            Assert.Equal(0, result.BendCount);
        }

        [Fact]
        public void CostZone_RejectsNegativePenalty_AndCloneCopiesZones()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new CostZone(Corridor, -1.0));

            var model = CostModel.Default;
            model.CostZones.Add(new CostZone(Corridor, 1.0));
            var clone = model.Clone();
            clone.CostZones.Clear();
            Assert.Single(model.CostZones);
        }

        [Fact]
        public void EquivalentDiameter_SquareDuct_MatchesHuebscher()
        {
            // ASHRAE table: a 300 x 300 mm duct is equivalent to ~328 mm round.
            Assert.InRange(Hydraulics.EquivalentDiameter(0.3, 0.3), 0.325, 0.331);
        }

        [Fact]
        public void FrictionPerMetre_RoundAirDuct_MatchesAshraeChart()
        {
            // 500 L/s in a 300 mm galvanised round duct: ~7.1 m/s, ~1.86 Pa/m on the ASHRAE friction chart.
            double perM = Hydraulics.FrictionPerMetre(0.5, 0.3, Fluid.Air20C, Roughness.GalvanizedSteelDuct,
                out double v, out double re, out double f);
            Assert.InRange(v, 7.0, 7.15);
            Assert.InRange(re, 1.3e5, 1.5e5);
            Assert.InRange(f, 0.017, 0.020);
            Assert.InRange(perM, 1.7, 2.0);
        }

        [Fact]
        public void FrictionFactor_Laminar_Is64OverRe()
        {
            Assert.Equal(64.0 / 1000.0, Hydraulics.FrictionFactor(1000, 0.001), 12);
        }

        [Fact]
        public void SizeRound_HitsTargetFrictionRate()
        {
            double d = Hydraulics.SizeRound(0.5, 1.0, Fluid.Air20C, Roughness.GalvanizedSteelDuct);
            double perM = Hydraulics.FrictionPerMetre(0.5, d, Fluid.Air20C, Roughness.GalvanizedSteelDuct, out _, out _, out _);
            Assert.InRange(perM, 0.99, 1.0);
            Assert.True(d > 0.3); // lower friction target needs a bigger duct than the 1.86 Pa/m case

            double h = Hydraulics.SizeRectangularForWidth(0.5, 0.6, 1.0, Fluid.Air20C, Roughness.GalvanizedSteelDuct);
            Assert.InRange(Hydraulics.EquivalentDiameter(0.6, h), d - 1e-6, d + 1e-3);
        }

        [Fact]
        public void RunPressureDrop_CountsElbowsAndLength()
        {
            // 10 ft + 10 ft with one 90 degree turn, water in a 50 mm copper pipe at 1 L/s.
            var pts = new List<Vec3> { Vec3.Zero, new Vec3(10, 0, 0), new Vec3(10, 10, 0) };
            var r = Hydraulics.RunPressureDrop(pts, 0.001, 0.05, Fluid.Water20C, Roughness.CopperTube);

            Assert.Equal(1, r.ElbowCount);
            Assert.Equal(20 * 0.3048, r.StraightLengthM, 6);
            double dynamic = Fluid.Water20C.Density * r.VelocityMs * r.VelocityMs / 2.0;
            Assert.Equal(Hydraulics.DefaultElbowK90 * dynamic, r.FittingPa, 6);
            Assert.True(r.FrictionPa > 0);
            Assert.Equal(r.FrictionPa + r.FittingPa, r.TotalPa, 9);

            // A 45 degree turn costs 60 % of a 90 degree elbow.
            var pts45 = new List<Vec3> { Vec3.Zero, new Vec3(10, 0, 0), new Vec3(20, 10, 0) };
            var r45 = Hydraulics.RunPressureDrop(pts45, 0.001, 0.05, Fluid.Water20C, Roughness.CopperTube);
            Assert.Equal(0.6 * Hydraulics.DefaultElbowK90 * dynamic, r45.FittingPa, 6);
        }
    }
}
