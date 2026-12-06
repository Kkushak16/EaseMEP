using System.Collections.Generic;
using System.Linq;
using SmartMepRouter.Core.Geometry;
using SmartMepRouter.Core.Post;
using Xunit;

namespace SmartMepRouter.Core.Tests
{
    public class SlopeShaperTests
    {
        private const double S = 0.02; // 2 %

        private static void AssertFallsEverywhere(List<Vec3> p)
        {
            for (int i = 0; i < p.Count - 1; i++)
            {
                Vec3 d = p[i + 1] - p[i];
                double h = System.Math.Sqrt(d.X * d.X + d.Y * d.Y);
                Assert.True(d.Z <= 1e-9, $"leg {i} rises");
                if (h > 1e-9) Assert.True(-d.Z / h >= S - 1e-9, $"leg {i} falls {-d.Z / h:P2}, needs {S:P0}");
            }
        }

        [Fact]
        public void LShapedRouteWithDrop_KeepsEndpointsAndFallsAtSlope()
        {
            var path = new List<Vec3> { new Vec3(0, 0, 10), new Vec3(10, 0, 10), new Vec3(10, 0, 5), new Vec3(10, 20, 5) };
            SlopeResult r = SlopeShaper.Apply(path, S);

            Assert.True(r.Success, r.Error);
            Assert.Equal(path[0], r.Points[0]);
            Assert.Equal(path[path.Count - 1], r.Points[r.Points.Count - 1]);
            Assert.Equal(4, r.Points.Count);
            AssertFallsEverywhere(r.Points);
            Assert.Equal(30 * S, r.RequiredFallFeet, 6);
        }

        [Fact]
        public void FlatRouteBetweenDifferentHeights_InsertsDropAfterFirstLeg()
        {
            // Router output with no vertical leg, but the end is 2 ft lower.
            var path = new List<Vec3> { new Vec3(0, 0, 10), new Vec3(10, 0, 10), new Vec3(10, 10, 8) };
            SlopeResult r = SlopeShaper.Apply(path, S);

            Assert.True(r.Success, r.Error);
            AssertFallsEverywhere(r.Points);
            // First leg keeps the start connector's horizontal direction (plus the fall).
            Vec3 first = r.Points[1] - r.Points[0];
            Assert.Equal(10, first.X, 6);
            Assert.Equal(path[2], r.Points[r.Points.Count - 1]);
        }

        [Fact]
        public void RouteThatRises_IsRejected()
        {
            var path = new List<Vec3> { new Vec3(0, 0, 10), new Vec3(0, 0, 12), new Vec3(10, 0, 12), new Vec3(10, 0, 5) };
            SlopeResult r = SlopeShaper.Apply(path, S);
            Assert.False(r.Success);
            Assert.Contains("rises", r.Error);
        }

        [Fact]
        public void NotEnoughHeight_IsRejectedWithRequiredFall()
        {
            // 50 ft of horizontal run at 2 % needs 1 ft; the ends are only 0.5 ft apart.
            var path = new List<Vec3> { new Vec3(0, 0, 10), new Vec3(50, 0, 10), new Vec3(50, 0, 9.5) };
            SlopeResult r = SlopeShaper.Apply(path, S);
            Assert.False(r.Success);
            Assert.Contains("Not enough height", r.Error);
            Assert.Equal(1.0, r.RequiredFallFeet, 6);
        }

        [Fact]
        public void LowerStart_FlowsTowardsStart()
        {
            var path = new List<Vec3> { new Vec3(0, 0, 4), new Vec3(0, 10, 4), new Vec3(0, 10, 9), new Vec3(20, 10, 9) };
            SlopeResult r = SlopeShaper.Apply(path, S);

            Assert.True(r.Success, r.Error);
            Assert.Equal(path[0], r.Points[0]);
            Assert.Equal(path[3], r.Points[r.Points.Count - 1]);
            var flow = Enumerable.Reverse(r.Points).ToList();
            AssertFallsEverywhere(flow);
        }

        [Fact]
        public void ZeroSlope_ReturnsPathUnchanged()
        {
            var path = new List<Vec3> { new Vec3(0, 0, 0), new Vec3(5, 0, 0) };
            SlopeResult r = SlopeShaper.Apply(path, 0);
            Assert.True(r.Success);
            Assert.Equal(path, r.Points);
        }
    }
}
