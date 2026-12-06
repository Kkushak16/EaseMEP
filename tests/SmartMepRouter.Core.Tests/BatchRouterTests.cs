using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using SmartMepRouter.Core.Geometry;
using SmartMepRouter.Core.Search;
using SmartMepRouter.Core.Spatial;
using Xunit;

namespace SmartMepRouter.Core.Tests
{
    public class BatchRouterTests
    {
        private static readonly Aabb Corridor = new Aabb(new Vec3(-10, -15, -6), new Vec3(30, 15, 6));

        private static BatchRouteRequest Pair(string id, Vec3 s, Vec3 e, double size, bool directional, Direction3D sd = Direction3D.None, Direction3D ed = Direction3D.None)
        {
            return new BatchRouteRequest
            {
                Id = id,
                StartPos = s,
                EndPos = e,
                CorridorBounds = Corridor,
                CellSizeFeet = 0.5,
                StartDir = sd,
                EndDir = ed,
                EnableDirectional = directional,
                DuctWidthFeet = size,
                DuctHeightFeet = size,
                ClearanceAndInsulationFeet = 0.25
            };
        }

        [Fact]
        public void ComputeRoutingOrder_LargestFirstThenShortestThenInputOrder()
        {
            var requests = new List<BatchRouteRequest>
            {
                Pair("small-long", new Vec3(0, 0, 0), new Vec3(20, 0, 0), 0.5, false),
                Pair("big-long", new Vec3(0, 0, 0), new Vec3(20, 0, 0), 2.0, false),
                Pair("small-short", new Vec3(0, 0, 0), new Vec3(5, 0, 0), 0.5, false),
                Pair("big-short", new Vec3(0, 0, 0), new Vec3(5, 0, 0), 2.0, false),
                Pair("small-short-dup", new Vec3(0, 0, 0), new Vec3(5, 0, 0), 0.5, false),
            };

            int[] order = BatchRouter.ComputeRoutingOrder(requests);

            Assert.Equal(new[] { "big-short", "big-long", "small-short", "small-short-dup", "small-long" },
                         order.Select(i => requests[i].Id).ToArray());
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void RouteAll_CrossingPairs_SecondRouteAvoidsFirst(bool directional)
        {
            // A runs along X at y=0; B runs along Y at x=10 and would cross A head-on in the same plane.
            // endDir is the outward connector normal, so arriving while travelling +X means endDir = -X.
            var a = Pair("A", new Vec3(0, 0, 0), new Vec3(20, 0, 0), 1.0, directional, Direction3D.PositiveX, Direction3D.NegativeX);
            var b = Pair("B", new Vec3(10, -10, 0), new Vec3(10, 10, 0), 0.5, directional, Direction3D.PositiveY, Direction3D.NegativeY);

            // Sanity: B on its own goes straight through A's centreline.
            RouteResult alone = new CorridorWideningRouter().RouteWithWidening(
                b.StartPos, b.EndPos, Array.Empty<IObstacle>(), b.CorridorBounds, b.CellSizeFeet, b.StartDir, b.EndDir,
                directional, b.DuctWidthFeet, b.DuctHeightFeet, b.ClearanceAndInsulationFeet);
            Assert.Equal(0, alone.BendCount);

            // Input order puts the smaller pair first; the batch must still route A first.
            BatchRouteResult batch = new BatchRouter().RouteAll(new List<BatchRouteRequest> { b, a });

            Assert.True(batch.AllSucceeded);
            Assert.False(batch.WasCancelled);
            Assert.Equal(new[] { 1, 0 }, batch.RoutingOrder.ToArray());
            Assert.Equal("B", batch.Items[0].Id);
            Assert.Equal(1, batch.Items[0].Order);
            Assert.Equal(0, batch.Items[1].Order);

            BatchRouteItemResult itemA = batch.Items[1];
            BatchRouteItemResult itemB = batch.Items[0];
            Assert.NotEmpty(itemA.ReservedObstacles);
            Assert.NotEmpty(itemB.ReservedObstacles);

            // B's centreline must keep B's half size + clearance away from A's reserved body.
            double bMargin = b.ClearanceAndInsulationFeet + b.SizeFeet * 0.5;
            var aInflated = itemA.ReservedObstacles.Select(o => o.Inflate(bMargin)).ToList();
            Assert.True(CollisionVerifier.IsPathCollisionFree(itemB.Result.Points, aInflated),
                "Second route clashes with the first route's reserved space.");

            Assert.True(itemB.Result.BendCount >= 2, "B must detour around A.");
            Assert.StartsWith("route:", itemA.ReservedObstacles[0].Id);
        }

        [Fact]
        public void RouteAll_FailedPair_ReservesNothingAndOthersStillRoute()
        {
            // Start of "blocked" lies inside a model obstacle.
            var blocker = new BoxObstacle("wall", new Vec3(-1, 4, -1), new Vec3(1, 6, 1));
            var blocked = Pair("blocked", new Vec3(0, 5, 0), new Vec3(10, 5, 0), 2.0, false);
            blocked.Obstacles = new List<IObstacle> { blocker };
            var ok = Pair("ok", new Vec3(0, -5, 0), new Vec3(10, -5, 0), 0.5, false);

            BatchRouteResult batch = new BatchRouter().RouteAll(new List<BatchRouteRequest> { blocked, ok });

            Assert.Equal(RoutingStatus.StartBlocked, batch.Items[0].Result.Status);
            Assert.Empty(batch.Items[0].ReservedObstacles);
            Assert.True(batch.Items[1].Result.IsSuccess);
            Assert.Equal(1, batch.SuccessCount);
        }

        [Fact]
        public void RouteAll_Cancelled_MarksEveryPairCancelled()
        {
            using var cts = new CancellationTokenSource();
            cts.Cancel();
            var requests = new List<BatchRouteRequest>
            {
                Pair("a", new Vec3(0, 0, 0), new Vec3(10, 0, 0), 1.0, false),
                Pair("b", new Vec3(0, 5, 0), new Vec3(10, 5, 0), 1.0, false),
            };

            BatchRouteResult batch = new BatchRouter().RouteAll(requests, cts.Token);

            Assert.True(batch.WasCancelled);
            Assert.All(batch.Items, i => Assert.Equal(RoutingStatus.Cancelled, i.Result.Status));
        }

        [Fact]
        public void BuildRouteObstacles_CoversDuctBodyIncludingElbowCorner()
        {
            var path = new List<Vec3> { new Vec3(0, 0, 0), new Vec3(10, 0, 0), new Vec3(10, 10, 0), new Vec3(15, 15, 0) };
            IReadOnlyList<IObstacle> body = BatchRouter.BuildRouteObstacles(path, 2.0, 1.0, 0.1, "r");

            Assert.Equal(3, body.Count);
            Assert.IsType<BoxObstacle>(body[0]);
            Assert.IsType<BoxObstacle>(body[1]);
            Assert.IsType<ObbObstacle>(body[2]);

            // Outer elbow corner of the X->Y bend (x = 10 + 1.1, y = -1.1) is reserved.
            Assert.Contains(body, o => o.IntersectsSegment(new Vec3(11.0, -1.0, 0), new Vec3(11.0, -1.0, 0)));
            // Width is horizontal (±1.1 in Y for the X leg), height vertical (±0.6 in Z).
            Assert.True(body[0].Bounds.Max.Y >= 1.1 - 1e-9 && body[0].Bounds.Max.Z <= 0.6 + 1e-9);
            // A point 1.5 ft beside the diagonal leg is outside its reserved width (1.1).
            Vec3 mid = new Vec3(12.5, 12.5, 0);
            Vec3 perp = new Vec3(Math.Sqrt(0.5), -Math.Sqrt(0.5), 0) * 1.5;
            Assert.False(body[2].IntersectsSegment(mid + perp, mid + perp));
        }
    }
}
