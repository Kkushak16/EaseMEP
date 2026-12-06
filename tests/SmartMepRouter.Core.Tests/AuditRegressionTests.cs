using System;
using System.Collections.Generic;
using System.Threading;
using SmartMepRouter.Core.Geometry;
using SmartMepRouter.Core.Post;
using SmartMepRouter.Core.Search;
using SmartMepRouter.Core.Spatial;
using Xunit;

namespace SmartMepRouter.Core.Tests
{
    /// <summary>
    /// Regression tests for defects found during the routing-engine audit.
    /// </summary>
    public class AuditRegressionTests
    {
        private static void AssertAllSegmentsAxisAligned(IReadOnlyList<Vec3> pts)
        {
            for (int i = 0; i < pts.Count - 1; i++)
            {
                Vec3 d = pts[i + 1] - pts[i];
                int nonZero = (Math.Abs(d.X) > 1e-6 ? 1 : 0) + (Math.Abs(d.Y) > 1e-6 ? 1 : 0) + (Math.Abs(d.Z) > 1e-6 ? 1 : 0);
                Assert.True(nonZero == 1, $"Segment {i} {pts[i]} -> {pts[i + 1]} is not axis-aligned.");
            }
        }

        [Fact]
        public void Router_OffGridEndpoint_ProducesOrthogonalSegmentsWithoutSpuriousBend()
        {
            var grid = new SparseGrid(new Vec3(0, 0, 0), 1.0, new Aabb(new Vec3(-5, -5, -5), new Vec3(15, 15, 5)));
            var router = new Router();

            // End connector is 0.3 ft off the lattice, perpendicular to the forced +Y arrival leg.
            Vec3 start = new Vec3(0, 0, 0);
            Vec3 end = new Vec3(6.3, 4, 0);
            RouteResult result = router.Route(grid, start, end, Direction3D.PositiveX, Direction3D.NegativeY);

            Assert.True(result.IsSuccess);
            Assert.Equal(start, result.Points[0]);
            Assert.Equal(end, result.Points[result.Points.Count - 1]);
            AssertAllSegmentsAxisAligned(result.Points);
            Assert.Equal(1, result.BendCount);
            Assert.Equal(6.3 + 4.0, result.LengthFeet, 6);
        }

        [Fact]
        public void EndpointAligner_ThreePointRoute_InfeasibleOffset_NeverReturnsSkewedLeg()
        {
            // Start is 0.3 ft higher than the end but the route has no vertical leg: no orthogonal
            // alignment exists. The old aligner snapped the shared corner to both ends in turn and
            // produced a skewed first leg; the aligner must fall back to the orthogonal route instead.
            var corners = new List<Vec3> { new Vec3(0, 0, 0), new Vec3(5, 0, 0), new Vec3(5, 5, 0) };
            var exactStart = new Vec3(0, 0, 0.3);
            var exactEnd = new Vec3(5, 5, 0);

            List<Vec3> aligned = EndpointAligner.Align(corners, exactStart, exactEnd);

            AssertAllSegmentsAxisAligned(aligned);
        }

        [Fact]
        public void EndpointAligner_FourPointRoute_EndOffset_IsNotUndoneByMiddleSegmentAdjustment()
        {
            // X -> Z -> Y route; the end connector is offset 0.3 ft along X. The shift must propagate
            // back to the first corner rather than being reverted by the middle-segment adjustment.
            var corners = new List<Vec3> { new Vec3(0, 0, 0), new Vec3(5, 0, 0), new Vec3(5, 0, 4), new Vec3(5, 5, 4) };
            var exactStart = new Vec3(0, 0, 0);
            var exactEnd = new Vec3(5.3, 5, 4);

            List<Vec3> aligned = EndpointAligner.Align(corners, exactStart, exactEnd);

            Assert.Equal(4, aligned.Count);
            Assert.Equal(exactStart, aligned[0]);
            Assert.Equal(exactEnd, aligned[3]);
            AssertAllSegmentsAxisAligned(aligned);
        }

        [Fact]
        public void Router_StartStub_DoesNotConstrainLaterRunsInSameDirection()
        {
            // Start stub of 3 cells along +X. Later in the route a 1-cell +X jog is required.
            // The stub constraint must only apply to the initial departure leg.
            var grid = new SparseGrid(new Vec3(0, 0, 0), 1.0, new Aabb(new Vec3(-1, -1, 0), new Vec3(5, 5, 0)));
            grid.SetBlocked(new GridCell(4, 0, 0));
            grid.SetBlocked(new GridCell(4, 1, 0));
            grid.SetBlocked(new GridCell(5, 0, 0));
            grid.SetBlocked(new GridCell(5, 1, 0));
            grid.SetBlocked(new GridCell(5, 2, 0));
            grid.SetBlocked(new GridCell(5, 3, 0));

            var cost = new CostModel { StartStubCells = 3, EndStubCells = 1, MinRunCells = 1, WeightBend = 1.0, WeightVertical = 0.0 };
            RouteResult result = new Router(cost).Route(grid, new Vec3(0, 0, 0), new Vec3(4, 4, 0), Direction3D.PositiveX, Direction3D.NegativeY);

            Assert.True(result.IsSuccess, result.Message);
            // Optimal: +X 3, +Y 2, +X 1, +Y 2 = 8 ft.
            Assert.Equal(8.0, result.LengthFeet, 6);
        }

        [Fact]
        public void Router_GoalReachedOnLastBudgetedExpansion_Succeeds()
        {
            var grid = new SparseGrid(new Vec3(0, 0, 0), 1.0, new Aabb(new Vec3(-5, -5, -5), new Vec3(15, 15, 5)));
            var unlimited = new Router(new CostModel { MaxNodesToExpand = 1_000_000 });
            RouteResult reference = unlimited.Route(grid, new Vec3(0, 0, 0), new Vec3(6, 4, 0));
            Assert.True(reference.IsSuccess);

            var exact = new Router(new CostModel { MaxNodesToExpand = reference.NodesExpanded });
            RouteResult result = exact.Route(grid, new Vec3(0, 0, 0), new Vec3(6, 4, 0));
            Assert.True(result.IsSuccess, $"Budget {reference.NodesExpanded} should be sufficient: {result.Message}");
        }

        [Fact]
        public void Router_PreCancelledToken_ReturnsCancelledEvenForTinySearch()
        {
            var grid = new SparseGrid(new Vec3(0, 0, 0), 1.0, new Aabb(new Vec3(-5, -5, -5), new Vec3(15, 15, 5)));
            using var cts = new CancellationTokenSource();
            cts.Cancel();

            RouteResult result = new Router().Route(grid, new Vec3(0, 0, 0), new Vec3(3, 0, 0), cancellationToken: cts.Token);
            Assert.Equal(RoutingStatus.Cancelled, result.Status);

            var widening = new CorridorWideningRouter();
            RouteResult wideResult = widening.RouteWithWidening(
                new Vec3(0, 0, 0), new Vec3(3, 0, 0), new List<IObstacle>(),
                new Aabb(new Vec3(-5, -5, -5), new Vec3(15, 15, 5)), 1.0, cancellationToken: cts.Token);
            Assert.Equal(RoutingStatus.Cancelled, wideResult.Status);
        }

        [Fact]
        public void BlockObstacle_TouchingCellBoundaries_IsIndependentOfCellParity()
        {
            var corridor = new Aabb(new Vec3(-10, -10, -10), new Vec3(10, 10, 10));

            // Two identical obstacles, translated by one cell, both exactly spanning one cell along X.
            var gridA = new SparseGrid(new Vec3(0, 0, 0), 1.0, corridor);
            gridA.BlockObstacle(new BoxObstacle("a", new Vec3(1.5, -0.4, -0.4), new Vec3(2.5, 0.4, 0.4)));

            var gridB = new SparseGrid(new Vec3(0, 0, 0), 1.0, corridor);
            gridB.BlockObstacle(new BoxObstacle("b", new Vec3(2.5, -0.4, -0.4), new Vec3(3.5, 0.4, 0.4)));

            Assert.Equal(1, gridA.BlockedCount);
            Assert.Equal(1, gridB.BlockedCount);
        }

        [Fact]
        public void DirectionalInflation_VerticalRun_UsesLargerCrossSectionDimensionOnBothAxes()
        {
            // Riser orientation in plan is unknown, so Z travel must reserve max(W,H)/2 on X and Y.
            var grid = new SparseGrid(new Vec3(0, 0, 0), 0.1, new Aabb(new Vec3(-5, -5, -5), new Vec3(5, 5, 5)), enableDirectional: true);
            var obstacle = new BoxObstacle("beam", new Vec3(-0.1, 0.6, -2), new Vec3(0.1, 1.0, 2));
            grid.BlockObstacleDirectional(obstacle, 0.0, 2.0, 0.5);

            Assert.True(grid.IsBlocked(new GridCell(0, 0, 0), Direction3D.PositiveZ));
        }

        [Fact]
        public void DirectionalInflation_DiagonalMove_CoversRotatedCrossSection()
        {
            // Duct half-width 1.0 travelling along +X+Y. An obstacle 0.85 ft perpendicular from the
            // centreline collides with the duct but lies outside both the X-travel and Y-travel sets.
            var grid = new SparseGrid(new Vec3(0, 0, 0), 0.1, new Aabb(new Vec3(-5, -5, -5), new Vec3(5, 5, 5)), enableDirectional: true);
            var obstacle = new BoxObstacle("pipe", new Vec3(0.55, -0.65, -0.05), new Vec3(0.65, -0.55, 0.05));
            grid.BlockObstacleDirectional(obstacle, 0.0, 2.0, 0.5);

            Assert.True(grid.IsBlocked(new GridCell(0, 0, 0), Direction3D.PosXPosY));
        }

        [Fact]
        public void DirectionalGrid_NonDirectionalBlocking_BlocksCardinalMoves()
        {
            // SetBlocked / BlockObstacle on a directional grid used to fill only the isotropic set,
            // which cardinal moves never consult, so the blocked cells were silently ignored.
            var grid = new SparseGrid(new Vec3(0, 0, 0), 1.0, new Aabb(new Vec3(-5, -5, -5), new Vec3(5, 5, 5)), enableDirectional: true);
            grid.SetBlocked(new GridCell(1, 0, 0));
            grid.BlockObstacle(new BoxObstacle("col", new Vec3(2.8, -0.2, -0.2), new Vec3(3.2, 0.2, 0.2)));

            Assert.True(grid.IsBlocked(new GridCell(1, 0, 0), Direction3D.PositiveX));
            Assert.True(grid.IsBlocked(new GridCell(1, 0, 0), Direction3D.PositiveY));
            Assert.True(grid.IsBlocked(new GridCell(3, 0, 0), Direction3D.PositiveZ));

            grid.SetBlocked(new GridCell(1, 0, 0), false);
            Assert.False(grid.IsBlocked(new GridCell(1, 0, 0), Direction3D.PositiveX));
        }

        [Fact]
        public void Inflate_PreservesObstacleId_ForBlockingDiagnostics()
        {
            var box = new BoxObstacle("host_123", new Vec3(0, 0, 0), new Vec3(1, 1, 1));
            var obb = ObbObstacle.FromYaw("link_456", new Vec3(0, 0, 0), new Vec3(1, 1, 1), 0.3);

            Assert.Equal("host_123", box.Inflate(0.5).Id);
            Assert.Equal("host_123", box.Inflate(0.1, 0.2, 0.3).Id);
            Assert.Equal("link_456", obb.Inflate(0.5).Id);
            Assert.Equal("link_456", obb.Inflate(new Vec3(0.1, 0.2, 0.3)).Id);
        }

        [Fact]
        public void SpatialHash_ObstacleEndingJustBeforeBucketBoundary_IsStillFound()
        {
            // Obstacle max X sits within tolerance of a 5 ft bucket boundary; the segment lies exactly on it.
            var obstacle = new BoxObstacle("edge", new Vec3(1, 0, 0), new Vec3(4.99999995, 10, 1));
            var obstacles = new List<IObstacle> { obstacle };
            var path = new List<Vec3> { new Vec3(5.0, -5, 0.5), new Vec3(5.0, 15, 0.5) };

            bool brute = CollisionVerifier.IsPathCollisionFree(path, obstacles);
            bool hashed = CollisionVerifier.IsPathCollisionFree(path, CollisionVerifier.BuildSpatialIndex(obstacles, 5.0));

            Assert.Equal(brute, hashed);
        }

        [Fact]
        public void SpatialHash_ReinsertWithNewBounds_RemovesStaleBuckets()
        {
            var hash = new SpatialHash3D<string>(1.0);
            hash.Insert("a", new Aabb(new Vec3(0.1, 0.1, 0.1), new Vec3(0.9, 0.9, 0.9)));
            hash.Insert("a", new Aabb(new Vec3(10.1, 10.1, 10.1), new Vec3(10.9, 10.9, 10.9)));

            var results = new HashSet<string>();
            hash.Query(new Aabb(new Vec3(0.2, 0.2, 0.2), new Vec3(0.8, 0.8, 0.8)), results);
            Assert.Empty(results);
        }

        [Fact]
        public void Router_FortyFiveMode_FindsOptimalCostWithTighterHeuristic()
        {
            // With diagonal moves enabled the result must remain cost-optimal: an open-space
            // 45-degree offset costs exactly length + two 45-degree bends.
            var grid = new SparseGrid(new Vec3(0, 0, 0), 1.0, new Aabb(new Vec3(-5, -5, -2), new Vec3(30, 15, 2)));
            var cost = new CostModel { Allow45DegreeBends = true, WeightBend = 10, WeightBend45 = 1, WeightVertical = 0 };
            RouteResult result = new Router(cost).Route(grid, new Vec3(0, 0, 0), new Vec3(20, 4, 0), Direction3D.PositiveX, Direction3D.NegativeX);

            Assert.True(result.IsSuccess);
            Assert.Equal(16.0 + 4.0 * Math.Sqrt(2.0), result.LengthFeet, 6);
            Assert.Equal(2, result.BendCount);
        }
    }
}
