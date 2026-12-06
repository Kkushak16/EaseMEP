using System;
using System.Collections.Generic;
using System.Threading;
using SmartMepRouter.Core.Diagnostics;
using SmartMepRouter.Core.Geometry;
using SmartMepRouter.Core.Spatial;

namespace SmartMepRouter.Core.Search
{
    /// <summary>
    /// One connector pair to route in a batch. Fields mirror the per-pair arguments of
    /// <see cref="CorridorWideningRouter.RouteWithWidening"/> and have the same meaning:
    /// when <see cref="EnableDirectional"/> is false the <see cref="Obstacles"/> are used as-is
    /// (the caller is expected to have inflated them for this run, as the Revit extractor does);
    /// when true they are inflated per travel axis by clearance + half the duct size.
    /// All lengths are decimal feet.
    /// </summary>
    public sealed class BatchRouteRequest
    {
        /// <summary>Optional caller tag (e.g. "pair 3"); used in reserved-obstacle IDs and diagnostics.</summary>
        public string? Id { get; set; }

        public Vec3 StartPos { get; set; }
        public Vec3 EndPos { get; set; }

        /// <summary>Model obstacles for this pair (same contract as RouteWithWidening's obstacles).</summary>
        public IReadOnlyList<IObstacle> Obstacles { get; set; } = Array.Empty<IObstacle>();

        public Aabb CorridorBounds { get; set; }
        public double CellSizeFeet { get; set; } = 0.5;
        public Direction3D StartDir { get; set; } = Direction3D.None;
        public Direction3D EndDir { get; set; } = Direction3D.None;
        public bool EnableDirectional { get; set; }

        /// <summary>Duct/tray width (or pipe diameter) in feet.</summary>
        public double DuctWidthFeet { get; set; }

        /// <summary>Duct/tray height (or pipe diameter) in feet.</summary>
        public double DuctHeightFeet { get; set; }

        public double ClearanceAndInsulationFeet { get; set; }

        /// <summary>Largest cross-section dimension; primary batch ordering key (descending).</summary>
        public double SizeFeet => Math.Max(DuctWidthFeet, DuctHeightFeet);

        /// <summary>Straight-line connector distance; secondary batch ordering key (ascending).</summary>
        public double DistanceFeet => StartPos.DistanceTo(EndPos);
    }

    /// <summary>Outcome for one request of a batch.</summary>
    public sealed class BatchRouteItemResult
    {
        internal BatchRouteItemResult(int requestIndex, string? id, int order, RouteResult result, IReadOnlyList<IObstacle> reservedObstacles)
        {
            RequestIndex = requestIndex;
            Id = id;
            Order = order;
            Result = result;
            ReservedObstacles = reservedObstacles;
        }

        /// <summary>Index of the request in the input list.</summary>
        public int RequestIndex { get; }

        /// <summary>The request's <see cref="BatchRouteRequest.Id"/>.</summary>
        public string? Id { get; }

        /// <summary>0-based position in the routing sequence (0 = routed first).</summary>
        public int Order { get; }

        /// <summary>The individual routing result (same type the single-pair pipeline returns).</summary>
        public RouteResult Result { get; }

        /// <summary>
        /// The space this route reserved for the routes after it: one box/OBB per segment, sized by the
        /// run's own cross-section plus its own clearance. Empty when routing failed.
        /// </summary>
        public IReadOnlyList<IObstacle> ReservedObstacles { get; }
    }

    /// <summary>Outcome of a whole batch.</summary>
    public sealed class BatchRouteResult
    {
        internal BatchRouteResult(IReadOnlyList<BatchRouteItemResult> items, IReadOnlyList<int> routingOrder, bool wasCancelled)
        {
            Items = items;
            RoutingOrder = routingOrder;
            WasCancelled = wasCancelled;
            int ok = 0;
            foreach (var item in items) if (item.Result.IsSuccess) ok++;
            SuccessCount = ok;
        }

        /// <summary>One entry per request, in the same order as the input list.</summary>
        public IReadOnlyList<BatchRouteItemResult> Items { get; }

        /// <summary>Request indices in the order they were routed.</summary>
        public IReadOnlyList<int> RoutingOrder { get; }

        public int SuccessCount { get; }
        public bool AllSucceeded => SuccessCount == Items.Count;
        public bool WasCancelled { get; }
    }

    /// <summary>
    /// Routes several connector pairs sequentially so that they do not clash with each other.
    /// Pairs are routed largest-size-first, then shortest-distance-first (ties keep input order).
    /// Every successful route is turned into obstacles (one per segment, inflated by the run's own
    /// half-size and clearance) that are added to the obstacle set of every later pair; the later
    /// pair's own size and clearance are then applied on top exactly as for model obstacles, so two
    /// runs end up separated by at least both clearances.
    /// </summary>
    public class BatchRouter
    {
        private readonly CorridorWideningRouter _router;

        public BatchRouter(Router? innerRouter = null, CorridorWideningOptions? options = null)
        {
            _router = new CorridorWideningRouter(innerRouter, options);
        }

        /// <summary>
        /// Routes all requests. Never throws for routing failures: each item carries its own
        /// <see cref="RouteResult"/>. On cancellation the remaining items get <see cref="RoutingStatus.Cancelled"/>.
        /// </summary>
        public BatchRouteResult RouteAll(IReadOnlyList<BatchRouteRequest> requests, CancellationToken cancellationToken = default)
        {
            if (requests == null) throw new ArgumentNullException(nameof(requests));

            int[] order = ComputeRoutingOrder(requests);
            var items = new BatchRouteItemResult[requests.Count];

            // Bodies of the routes solved so far (own size + own clearance), with their source request.
            var reserved = new List<IObstacle>();
            bool cancelled = false;

            for (int position = 0; position < order.Length; position++)
            {
                int index = order[position];
                BatchRouteRequest request = requests[index] ?? throw new ArgumentException($"Request {index} is null.", nameof(requests));

                if (cancelled || cancellationToken.IsCancellationRequested)
                {
                    cancelled = true;
                    items[index] = new BatchRouteItemResult(index, request.Id, position, CancelledResult(), Array.Empty<IObstacle>());
                    continue;
                }

                IReadOnlyList<IObstacle> obstacles = ComposeObstacles(request, reserved);

                RouteResult result = _router.RouteWithWidening(
                    request.StartPos,
                    request.EndPos,
                    obstacles,
                    request.CorridorBounds,
                    request.CellSizeFeet,
                    request.StartDir,
                    request.EndDir,
                    request.EnableDirectional,
                    request.DuctWidthFeet,
                    request.DuctHeightFeet,
                    request.ClearanceAndInsulationFeet,
                    cancellationToken);

                IReadOnlyList<IObstacle> body = Array.Empty<IObstacle>();
                if (result.IsSuccess)
                {
                    body = BuildRouteObstacles(
                        result.Points,
                        request.DuctWidthFeet,
                        request.DuctHeightFeet,
                        request.ClearanceAndInsulationFeet,
                        "route:" + (request.Id ?? index.ToString(System.Globalization.CultureInfo.InvariantCulture)));
                    reserved.AddRange(body);
                }
                else if (result.Status == RoutingStatus.Cancelled)
                {
                    cancelled = true;
                }

                items[index] = new BatchRouteItemResult(index, request.Id, position, result, body);
            }

            return new BatchRouteResult(items, order, cancelled);
        }

        /// <summary>
        /// Routing order: largest <see cref="BatchRouteRequest.SizeFeet"/> first, then shortest
        /// <see cref="BatchRouteRequest.DistanceFeet"/>, then input order.
        /// </summary>
        public static int[] ComputeRoutingOrder(IReadOnlyList<BatchRouteRequest> requests)
        {
            if (requests == null) throw new ArgumentNullException(nameof(requests));
            var order = new int[requests.Count];
            for (int i = 0; i < order.Length; i++) order[i] = i;

            // Stable insertion sort (batches are small; Array.Sort is not stable).
            for (int i = 1; i < order.Length; i++)
            {
                int key = order[i];
                int j = i - 1;
                while (j >= 0 && Compare(requests[order[j]], requests[key]) > 0)
                {
                    order[j + 1] = order[j];
                    j--;
                }
                order[j + 1] = key;
            }
            return order;
        }

        private static int Compare(BatchRouteRequest a, BatchRouteRequest b)
        {
            const double eps = 1e-9;
            if (a.SizeFeet > b.SizeFeet + eps) return -1;
            if (a.SizeFeet < b.SizeFeet - eps) return 1;
            if (a.DistanceFeet < b.DistanceFeet - eps) return -1;
            if (a.DistanceFeet > b.DistanceFeet + eps) return 1;
            return 0;
        }

        private static IReadOnlyList<IObstacle> ComposeObstacles(BatchRouteRequest request, List<IObstacle> reserved)
        {
            if (reserved.Count == 0)
            {
                return request.Obstacles ?? Array.Empty<IObstacle>();
            }

            var all = new List<IObstacle>((request.Obstacles?.Count ?? 0) + reserved.Count);
            if (request.Obstacles != null) all.AddRange(request.Obstacles);

            if (request.EnableDirectional)
            {
                // Directional grids inflate raw obstacles by this run's clearance + half size per axis.
                all.AddRange(reserved);
            }
            else
            {
                // Non-directional obstacles are used as-is, so pre-inflate the reserved bodies by this
                // run's clearance + largest half-extent (same rule as the Revit extractor).
                double margin = request.ClearanceAndInsulationFeet + request.SizeFeet * 0.5;
                foreach (IObstacle body in reserved)
                {
                    all.Add(margin > 0 ? body.Inflate(margin) : body);
                }
            }
            return all;
        }

        /// <summary>
        /// Builds the obstacle volume occupied by a routed run: one obstacle per segment, extended past
        /// each end by the largest half-extent so elbow corners are covered. Axis-aligned segments become
        /// <see cref="BoxObstacle"/>s; 45-degree segments become <see cref="ObbObstacle"/>s. Horizontal-ish
        /// segments put the width horizontally and the height vertically; vertical segments reserve the
        /// larger half-extent on both plan axes (riser orientation is unknown).
        /// </summary>
        /// <param name="path">Route corners in decimal feet.</param>
        /// <param name="widthFeet">Run width (or diameter).</param>
        /// <param name="heightFeet">Run height (or diameter).</param>
        /// <param name="clearanceFeet">Clearance + insulation added on every side.</param>
        /// <param name="id">Obstacle ID reported in blocking diagnostics.</param>
        public static IReadOnlyList<IObstacle> BuildRouteObstacles(IReadOnlyList<Vec3> path, double widthFeet, double heightFeet, double clearanceFeet, string id)
        {
            var result = new List<IObstacle>();
            if (path == null || path.Count == 0) return result;

            double halfW = Math.Max(0.0, widthFeet) * 0.5;
            double halfH = Math.Max(0.0, heightFeet) * 0.5;
            double c = Math.Max(0.0, clearanceFeet);
            double maxHalf = Math.Max(halfW, halfH);

            if (path.Count == 1)
            {
                result.Add(new BoxObstacle(id, new Aabb(path[0], path[0]).Inflate(maxHalf + c)));
                return result;
            }

            for (int i = 0; i < path.Count - 1; i++)
            {
                Vec3 a = path[i];
                Vec3 b = path[i + 1];
                Vec3 seg = b - a;
                double len = seg.Length();
                if (len < Vec3.Tolerance) continue;

                Vec3 u = seg / len;
                bool isVertical = Math.Abs(u.Z) > 1.0 - 1e-9;

                Vec3 side;
                double sideHalf, upHalf;
                if (isVertical)
                {
                    side = Vec3.UnitX;
                    sideHalf = maxHalf;
                    upHalf = maxHalf;
                }
                else
                {
                    side = u.Cross(Vec3.UnitZ).Normalize();
                    sideHalf = halfW;
                    upHalf = halfH;
                }
                Vec3 up = side.Cross(u).Normalize();

                Vec3 halfExtents = new Vec3(len * 0.5 + maxHalf + c, sideHalf + c, upHalf + c);
                Vec3 center = (a + b) * 0.5;
                var obb = new ObbObstacle(id, center, halfExtents, u, side, up);

                bool axisAligned = IsAxis(u) && IsAxis(side) && IsAxis(up);
                result.Add(axisAligned ? new BoxObstacle(id, obb.Bounds) : (IObstacle)obb);
            }

            return result;
        }

        private static bool IsAxis(Vec3 v)
        {
            double ax = Math.Abs(v.X), ay = Math.Abs(v.Y), az = Math.Abs(v.Z);
            return Math.Max(ax, Math.Max(ay, az)) > 1.0 - 1e-9;
        }

        private static RouteResult CancelledResult()
        {
            var report = new FailureReport(FailureReasonCode.Cancelled, "The batch was cancelled before this pair was routed.");
            return RouteResult.FromFailureReport(RoutingStatus.Cancelled, report);
        }
    }
}
