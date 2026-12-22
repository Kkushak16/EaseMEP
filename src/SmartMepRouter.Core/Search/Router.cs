using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using SmartMepRouter.Core.Diagnostics;
using SmartMepRouter.Core.Geometry;
using SmartMepRouter.Core.Post;
using SmartMepRouter.Core.Spatial;

namespace SmartMepRouter.Core.Search
{
    /// <summary>
    /// Implements deterministic 3D rectilinear A* routing with turn penalties,
    /// vertical change penalties, minimum straight run constraints, and comprehensive
    /// failure diagnostic reporting (FR-13, FR-16, FR-18).
    /// Operates entirely in Revit internal decimal feet with zero Revit API references.
    /// </summary>
    public class Router
    {
        private readonly CostModel _costModel;

        public Router(CostModel? costModel = null)
        {
            _costModel = costModel ?? CostModel.Default;
        }

        /// <summary>
        /// Solves for a collision-free rectilinear route between start and end.
        /// </summary>
        /// <param name="grid">The sparse obstacle grid containing blocked cells.</param>
        /// <param name="startPos">Start position in decimal feet.</param>
        /// <param name="endPos">End position in decimal feet.</param>
        /// <param name="startDir">Required departure direction at start connector, or None.</param>
        /// <param name="endDir">Required outward normal at end connector (route arrives along -endDir), or None.</param>
        /// <param name="cancellationToken">Optional token; when signalled the search returns <see cref="RoutingStatus.Cancelled"/>.</param>
        /// <returns>A <see cref="RouteResult"/> containing status, simplified corner waypoints, or diagnostic failure report.</returns>
        public RouteResult Route(
            SparseGrid grid,
            Vec3 startPos,
            Vec3 endPos,
            Direction3D startDir = Direction3D.None,
            Direction3D endDir = Direction3D.None,
            CancellationToken cancellationToken = default)
        {
            var stopwatch = Stopwatch.StartNew();

            if (cancellationToken.IsCancellationRequested)
            {
                stopwatch.Stop();
                return CancelledResult(0, stopwatch.Elapsed.TotalMilliseconds);
            }

            GridCell startCell = grid.WorldToCell(startPos);
            GridCell goalCell = grid.WorldToCell(endPos);

            // Expected approach direction at goal is opposite to outward connector vector
            Direction3D expectedGoalArrivalDir = Direction3D.None;
            if (endDir != Direction3D.None)
            {
                var (edx, edy, edz) = endDir.ToOffset();
                expectedGoalArrivalDir = Direction3DExtensions.FromVector(new Vec3(-edx, -edy, -edz));
            }

            // 1. Check if start cell itself is blocked (FR-13)
            if (grid.IsBlocked(startCell, startDir))
            {
                stopwatch.Stop();
                var blockingIds = grid.GetBlockingObstacleIds(startCell);
                var report = new FailureReport(
                    FailureReasonCode.StartBlocked,
                    "The starting connector or point is inside an obstacle or clearance zone.",
                    blockingIds,
                    nodesExpanded: 0,
                    elapsedMs: stopwatch.Elapsed.TotalMilliseconds);
                return RouteResult.FromFailureReport(RoutingStatus.StartBlocked, report, nodesExpanded: 0, searchTimeMs: stopwatch.Elapsed.TotalMilliseconds);
            }

            // 2. Check if departure stub along start connector direction is blocked (FR-18)
            if (startDir != Direction3D.None && _costModel.StartStubCells > 0)
            {
                var (sdx, sdy, sdz) = startDir.ToOffset();
                for (int k = 1; k <= _costModel.StartStubCells; k++)
                {
                    GridCell stubCell = new GridCell(startCell.X + sdx * k, startCell.Y + sdy * k, startCell.Z + sdz * k);
                    if (grid.IsBlocked(stubCell, startDir))
                    {
                        stopwatch.Stop();
                        var blockingIds = grid.GetBlockingObstacleIds(stubCell);
                        var report = new FailureReport(
                            FailureReasonCode.StartStubBlocked,
                            $"Departure stub leg along start connector direction collides with an obstacle {k} cell(s) from connector.",
                            blockingIds,
                            nodesExpanded: 0,
                            elapsedMs: stopwatch.Elapsed.TotalMilliseconds);
                        return RouteResult.FromFailureReport(RoutingStatus.StartBlocked, report, nodesExpanded: 0, searchTimeMs: stopwatch.Elapsed.TotalMilliseconds);
                    }
                }
            }

            // 3. Check if goal cell itself is blocked (FR-13)
            if (grid.IsBlocked(goalCell, expectedGoalArrivalDir))
            {
                stopwatch.Stop();
                var blockingIds = grid.GetBlockingObstacleIds(goalCell);
                var report = new FailureReport(
                    FailureReasonCode.EndBlocked,
                    "The destination connector or point is inside an obstacle or clearance zone.",
                    blockingIds,
                    nodesExpanded: 0,
                    elapsedMs: stopwatch.Elapsed.TotalMilliseconds);
                return RouteResult.FromFailureReport(RoutingStatus.EndBlocked, report, nodesExpanded: 0, searchTimeMs: stopwatch.Elapsed.TotalMilliseconds);
            }

            // 4. Check if arrival stub along destination connector direction is blocked (FR-18)
            if (expectedGoalArrivalDir != Direction3D.None && _costModel.EndStubCells > 0)
            {
                var (adx, ady, adz) = expectedGoalArrivalDir.ToOffset();
                for (int k = 1; k <= _costModel.EndStubCells; k++)
                {
                    GridCell stubCell = new GridCell(goalCell.X - adx * k, goalCell.Y - ady * k, goalCell.Z - adz * k);
                    if (grid.IsBlocked(stubCell, expectedGoalArrivalDir))
                    {
                        stopwatch.Stop();
                        var blockingIds = grid.GetBlockingObstacleIds(stubCell);
                        var report = new FailureReport(
                            FailureReasonCode.EndStubBlocked,
                            $"Arrival stub leg along destination connector direction collides with an obstacle {k} cell(s) before connector.",
                            blockingIds,
                            nodesExpanded: 0,
                            elapsedMs: stopwatch.Elapsed.TotalMilliseconds);
                        return RouteResult.FromFailureReport(RoutingStatus.EndBlocked, report, nodesExpanded: 0, searchTimeMs: stopwatch.Elapsed.TotalMilliseconds);
                    }
                }
            }

            // 5. Degenerate case: start equals goal
            if (startCell == goalCell)
            {
                stopwatch.Stop();
                var singlePointList = new List<Vec3> { startPos };
                return new RouteResult(RoutingStatus.Success, singlePointList, 0.0, 0, 1, stopwatch.Elapsed.TotalMilliseconds);
            }

            // ---------------------------------------------------------------------------------
            // Search setup. States are (cell, incoming direction, capped run length). Each state is
            // packed into a single long key (dense corridor cell index x direction x run) so the
            // best-g map avoids struct hashing; transition validity, angle classes and move costs
            // are precomputed tables, so the inner loop does no trigonometry and no allocation.
            // ---------------------------------------------------------------------------------
            bool allow45 = _costModel.Allow45DegreeBends;
            Direction3D[] candidateDirections = allow45 ? Direction3DExtensions.AllDirections : Direction3DExtensions.AllCardinal;
            int maxRunToTrack = Math.Max(1, Math.Max(_costModel.MinRunCells, Math.Max(_costModel.StartStubCells, _costModel.EndStubCells)));
            int runStride = maxRunToTrack + 1;
            double cellSize = grid.CellSizeFeet;

            GridCell minCell = grid.MinCorridorCell;
            GridCell maxCell = grid.MaxCorridorCell;
            long spanX = (long)maxCell.X - minCell.X + 1;
            long spanY = (long)maxCell.Y - minCell.Y + 1;

            double[] moveCost = BuildMoveCostTable(cellSize);
            ZoneRange[] zones = BuildZoneRanges(grid);
            var heuristic = new Heuristic(_costModel, goalCell, expectedGoalArrivalDir, cellSize);

            int startStubCells = _costModel.StartStubCells;
            int minRunCells = _costModel.MinRunCells;
            var (stubDx, stubDy, stubDz) = startDir.ToOffset();

            var open = new OpenList(256);
            var bestNodeForState = new Dictionary<long, int>(1024);
            var nodes = new NodeStore(512);

            int startNodeIndex = nodes.Add(startCell, startDir, 0, -1, 0.0);
            long startKey = PackState(startCell, startDir, 0, minCell, spanX, spanY, runStride);
            bestNodeForState[startKey] = startNodeIndex;
            open.Push(heuristic.Evaluate(startCell, startDir), 0.0, startNodeIndex);

            int nodesExpanded = 0;
            int goalNodeIndex = -1;

            int minManhattanDist = Math.Abs(startCell.X - goalCell.X) + Math.Abs(startCell.Y - goalCell.Y) + Math.Abs(startCell.Z - goalCell.Z);
            GridCell closestCell = startCell;
            int maxBudget = _costModel.MaxNodesToExpand > 0 ? _costModel.MaxNodesToExpand : 150000;

            while (open.Count > 0)
            {
                open.Pop(out double currentG, out int currentIndex);
                ref NodeRecord current = ref nodes.Get(currentIndex);
                GridCell currCell = current.Cell;
                Direction3D currDir = current.Direction;
                int currRun = current.RunLength;

                // Stale heap entry: a cheaper route to this exact state was pushed later.
                long currKey = PackState(currCell, currDir, currRun, minCell, spanX, spanY, runStride);
                if (bestNodeForState[currKey] != currentIndex)
                    continue;

                // Track closest approach to goal for failure diagnostics
                int dist = Math.Abs(currCell.X - goalCell.X) + Math.Abs(currCell.Y - goalCell.Y) + Math.Abs(currCell.Z - goalCell.Z);
                if (dist < minManhattanDist)
                {
                    minManhattanDist = dist;
                    closestCell = currCell;
                }

                nodesExpanded++;

                // Goal check (before the budget check so a goal popped on the last budgeted
                // expansion is still accepted).
                if (currCell == goalCell)
                {
                    bool endDirMatches = (expectedGoalArrivalDir == Direction3D.None) ||
                                         (currDir == expectedGoalArrivalDir);

                    bool endStubMatches = (expectedGoalArrivalDir == Direction3D.None) ||
                                          (currRun >= _costModel.EndStubCells);

                    if (endDirMatches && endStubMatches)
                    {
                        goalNodeIndex = currentIndex;
                        break;
                    }
                }

                // Responsive cancellation check
                if ((nodesExpanded & 255) == 0 && cancellationToken.IsCancellationRequested)
                {
                    stopwatch.Stop();
                    return CancelledResult(nodesExpanded, stopwatch.Elapsed.TotalMilliseconds);
                }

                // Search budget protection
                if (nodesExpanded >= maxBudget)
                {
                    stopwatch.Stop();
                    Vec3 closestPt = grid.CellToWorld(closestCell);
                    double remainingDist = closestPt.DistanceTo(endPos);
                    var blocking = GetBlockingObstaclesNear(grid, closestCell, goalCell);
                    var budgetReport = new FailureReport(
                        FailureReasonCode.SearchBudgetExceeded,
                        $"Search exceeded node expansion budget ({maxBudget} nodes).",
                        blocking,
                        closestPointReached: closestPt,
                        remainingDistanceFeet: remainingDist,
                        nodesExpanded: nodesExpanded,
                        elapsedMs: stopwatch.Elapsed.TotalMilliseconds,
                        hitCorridorBoundary: grid.IsCellOnCorridorBoundary(closestCell));
                    return RouteResult.FromFailureReport(RoutingStatus.NoPath, budgetReport, nodesExpanded: nodesExpanded, searchTimeMs: stopwatch.Elapsed.TotalMilliseconds);
                }

                bool atStartCell = currCell == startCell;

                // The departure stub constraint applies only while still on the initial straight
                // leg leaving the start connector, not to every later run that happens to point the
                // same way (that over-constrained the search and could miss valid routes).
                bool inStartStub = startDir != Direction3D.None &&
                                   currDir == startDir &&
                                   currRun < startStubCells &&
                                   currCell.X == startCell.X + stubDx * currRun &&
                                   currCell.Y == startCell.Y + stubDy * currRun &&
                                   currCell.Z == startCell.Z + stubDz * currRun;

                int fromIndex = (int)currDir * DirCount;

                for (int i = 0; i < candidateDirections.Length; i++)
                {
                    Direction3D nextDir = candidateDirections[i];
                    int transition = fromIndex + (int)nextDir;

                    // 1. Reject reversals and non-standard / non-coplanar elbows (precomputed)
                    byte kind = TransitionKind[transition];
                    if (kind == TransitionInvalid)
                        continue;

                    bool isTurn = kind == TransitionTurn45 || kind == TransitionTurn90;

                    // 2. Enforce start connector stub (FR-18)
                    if (atStartCell && startDir != Direction3D.None && nextDir != startDir)
                        continue;

                    if (isTurn && inStartStub)
                        continue;

                    // 3. Enforce minimum straight length between turns (FR-16)
                    if (isTurn && currRun < minRunCells)
                        continue;

                    // Calculate next cell position
                    int d = (int)nextDir;
                    GridCell nextCell = new GridCell(currCell.X + OffX[d], currCell.Y + OffY[d], currCell.Z + OffZ[d]);

                    // 4. Obstacle & corridor collision check (supports directional inflation)
                    if (grid.IsBlocked(nextCell, nextDir))
                        continue;

                    // 5. Flanking swept collision check for diagonal moves (prevents corner-cutting between obstacles)
                    if (IsDiagonalDir[d])
                    {
                        GridCell f1 = new GridCell(currCell.X + Flank1X[d], currCell.Y + Flank1Y[d], currCell.Z + Flank1Z[d]);
                        GridCell f2 = new GridCell(currCell.X + Flank2X[d], currCell.Y + Flank2Y[d], currCell.Z + Flank2Z[d]);
                        if (grid.IsBlocked(f1, nextDir) || grid.IsBlocked(f2, nextDir))
                            continue;
                    }

                    // Transition run length, capped at maximum required constraint
                    int nextRun = (!isTurn && currDir != Direction3D.None)
                        ? Math.Min(currRun + 1, maxRunToTrack)
                        : 1;

                    double newG = currentG + moveCost[transition];
                    // Zone penalties are >= 0, so the heuristic stays admissible.
                    for (int z = 0; z < zones.Length; z++)
                    {
                        ref ZoneRange zr = ref zones[z];
                        if (nextCell.X >= zr.MinX && nextCell.X <= zr.MaxX &&
                            nextCell.Y >= zr.MinY && nextCell.Y <= zr.MaxY &&
                            nextCell.Z >= zr.MinZ && nextCell.Z <= zr.MaxZ)
                        {
                            newG += zr.PenaltyPerFoot * StepRatio[d] * cellSize;
                        }
                    }
                    long nextKey = PackState(nextCell, nextDir, nextRun, minCell, spanX, spanY, runStride);

                    if (bestNodeForState.TryGetValue(nextKey, out int existingIndex) &&
                        !(newG < nodes.Get(existingIndex).G - 1e-7))
                    {
                        continue;
                    }

                    int nextIndex = nodes.Add(nextCell, nextDir, nextRun, currentIndex, newG);
                    bestNodeForState[nextKey] = nextIndex;
                    open.Push(newG + heuristic.Evaluate(nextCell, nextDir), newG, nextIndex);
                }
            }

            stopwatch.Stop();
            double elapsedMs = stopwatch.Elapsed.TotalMilliseconds;

            if (goalNodeIndex == -1)
            {
                Vec3 closestWorld = grid.CellToWorld(closestCell);
                double remainingDist = closestWorld.DistanceTo(endPos);
                bool hitBoundary = grid.IsCellOnCorridorBoundary(closestCell);
                var blockingObstacles = GetBlockingObstaclesNear(grid, closestCell, goalCell);

                var reasonCode = hitBoundary ? FailureReasonCode.CorridorLimitReached : FailureReasonCode.NoPath;
                var report = new FailureReport(
                    reasonCode,
                    hitBoundary
                        ? "Search reached corridor boundaries without finding a route. Expanding corridor margin may resolve the path."
                        : "No collision-free route could be found within the search corridor.",
                    blockingObstacles,
                    closestPointReached: closestWorld,
                    remainingDistanceFeet: remainingDist,
                    nodesExpanded: nodesExpanded,
                    elapsedMs: elapsedMs,
                    hitCorridorBoundary: hitBoundary);

                return RouteResult.FromFailureReport(RoutingStatus.NoPath, report, nodesExpanded: nodesExpanded, searchTimeMs: elapsedMs);
            }

            // Reconstruct the lattice path (cell centres only)
            var latticePoints = new List<Vec3>();
            int trace = goalNodeIndex;
            while (trace != -1)
            {
                ref NodeRecord record = ref nodes.Get(trace);
                latticePoints.Add(grid.CellToWorld(record.Cell));
                trace = record.ParentIndex;
            }

            latticePoints.Reverse();

            // Simplify the pure lattice path first, then move its ends onto the exact connector
            // positions. Overwriting the first/last lattice point before simplification (old
            // behaviour) skewed the end legs of off-grid connectors and created spurious corners.
            List<Vec3> latticeCorners = PathSimplifier.CompressCollinear(latticePoints);
            List<Vec3> corners;
            if (latticeCorners.Count >= 2 &&
                EndpointAligner.TryAlignOrthogonal(latticeCorners, startPos, endPos, out List<Vec3> aligned))
            {
                corners = PathSimplifier.CompressCollinear(aligned);
            }
            else
            {
                // No direction-preserving alignment exists: snap the ends (legacy behaviour).
                if (latticeCorners.Count > 0)
                {
                    latticeCorners[0] = startPos;
                    latticeCorners[latticeCorners.Count - 1] = endPos;
                }
                corners = PathSimplifier.CompressCollinear(latticeCorners);
            }

            double totalLength = PathSimplifier.ComputeTotalLength(corners);
            int bends = PathSimplifier.CountBends(corners);

            return new RouteResult(
                RoutingStatus.Success,
                corners,
                totalLength,
                bends,
                nodesExpanded,
                elapsedMs);
        }

        private static RouteResult CancelledResult(int nodesExpanded, double elapsedMs)
        {
            var cancelReport = new FailureReport(
                FailureReasonCode.Cancelled,
                "The routing operation was cancelled by the user.",
                nodesExpanded: nodesExpanded,
                elapsedMs: elapsedMs);
            return RouteResult.FromFailureReport(RoutingStatus.Cancelled, cancelReport, nodesExpanded: nodesExpanded, searchTimeMs: elapsedMs);
        }

        private static long PackState(GridCell cell, Direction3D dir, int run, GridCell minCell, long spanX, long spanY, int runStride)
        {
            long cellIndex = (cell.X - (long)minCell.X) + spanX * ((cell.Y - (long)minCell.Y) + spanY * (cell.Z - (long)minCell.Z));
            return (cellIndex * DirCount + (int)dir) * runStride + run;
        }

        private double[] BuildMoveCostTable(double cellSize)
        {
            var table = new double[DirCount * DirCount];
            for (int from = 0; from < DirCount; from++)
            {
                for (int to = 1; to < DirCount; to++)
                {
                    int idx = from * DirCount + to;
                    byte kind = TransitionKind[idx];
                    if (kind == TransitionInvalid) continue;

                    double cost = _costModel.WeightLength * (StepRatio[to] * cellSize);
                    bool vertical = IsVerticalDir[to] || IsVerticalDir[from];
                    if (kind == TransitionTurn45)
                    {
                        cost += _costModel.WeightBend45;
                        if (vertical) cost += _costModel.WeightVertical * 0.5;
                    }
                    else if (kind == TransitionTurn90)
                    {
                        cost += _costModel.WeightBend;
                        if (vertical) cost += _costModel.WeightVertical;
                    }
                    table[idx] = cost;
                }
            }
            return table;
        }

        private struct ZoneRange
        {
            public int MinX, MinY, MinZ, MaxX, MaxY, MaxZ;
            public double PenaltyPerFoot;
        }

        /// <summary>Converts cost zones to inclusive cell ranges (cells whose centre lies in the zone).</summary>
        private ZoneRange[] BuildZoneRanges(SparseGrid grid)
        {
            var list = _costModel.CostZones;
            if (list == null || list.Count == 0) return Array.Empty<ZoneRange>();

            var ranges = new List<ZoneRange>(list.Count);
            double cs = grid.CellSizeFeet;
            foreach (var zone in list)
            {
                if (zone == null || zone.PenaltyPerFoot <= 0.0) continue;
                Vec3 lo = zone.Bounds.Min, hi = zone.Bounds.Max, o = grid.Origin;
                ranges.Add(new ZoneRange
                {
                    MinX = (int)Math.Ceiling((lo.X - o.X) / cs), MaxX = (int)Math.Floor((hi.X - o.X) / cs),
                    MinY = (int)Math.Ceiling((lo.Y - o.Y) / cs), MaxY = (int)Math.Floor((hi.Y - o.Y) / cs),
                    MinZ = (int)Math.Ceiling((lo.Z - o.Z) / cs), MaxZ = (int)Math.Floor((hi.Z - o.Z) / cs),
                    PenaltyPerFoot = zone.PenaltyPerFoot
                });
            }
            return ranges.ToArray();
        }

        private static IReadOnlyList<string> GetBlockingObstaclesNear(SparseGrid grid, GridCell fromCell, GridCell toCell)
        {
            var ids = new HashSet<string>();
            int dx = Math.Sign(toCell.X - fromCell.X);
            int dy = Math.Sign(toCell.Y - fromCell.Y);
            int dz = Math.Sign(toCell.Z - fromCell.Z);

            (int ox, int oy, int oz)[] directions =
            {
                (dx, 0, 0),
                (0, dy, 0),
                (0, 0, dz),
                (dx, dy, 0),
                (dx, 0, dz),
                (0, dy, dz)
            };

            foreach (var (ox, oy, oz) in directions)
            {
                if (ox == 0 && oy == 0 && oz == 0) continue;
                GridCell neighbor = new GridCell(fromCell.X + ox, fromCell.Y + oy, fromCell.Z + oz);
                var cellIds = grid.GetBlockingObstacleIds(neighbor);
                foreach (var id in cellIds)
                {
                    if (id != "CORRIDOR_BOUNDARY")
                        ids.Add(id);
                }
            }

            // Check ray cells towards goal up to 8 steps
            int curX = fromCell.X;
            int curY = fromCell.Y;
            int curZ = fromCell.Z;
            for (int step = 0; step < 8; step++)
            {
                if (curX != toCell.X) curX += dx;
                else if (curY != toCell.Y) curY += dy;
                else if (curZ != toCell.Z) curZ += dz;
                else break;

                GridCell rayCell = new GridCell(curX, curY, curZ);
                var cellIds = grid.GetBlockingObstacleIds(rayCell);
                foreach (var id in cellIds)
                {
                    if (id != "CORRIDOR_BOUNDARY")
                        ids.Add(id);
                }
                if (ids.Count >= 10) break;
            }

            return ids.ToList();
        }

        // -------------------------------------------------------------------------------------
        // Precomputed direction tables (indexed by (int)Direction3D, 0 = None)
        // -------------------------------------------------------------------------------------
        private const int DirCount = 19;
        private const byte TransitionInvalid = 0;
        private const byte TransitionStraight = 1;
        private const byte TransitionTurn45 = 2;
        private const byte TransitionTurn90 = 3;

        private static readonly int[] OffX = new int[DirCount];
        private static readonly int[] OffY = new int[DirCount];
        private static readonly int[] OffZ = new int[DirCount];
        private static readonly int[] Flank1X = new int[DirCount];
        private static readonly int[] Flank1Y = new int[DirCount];
        private static readonly int[] Flank1Z = new int[DirCount];
        private static readonly int[] Flank2X = new int[DirCount];
        private static readonly int[] Flank2Y = new int[DirCount];
        private static readonly int[] Flank2Z = new int[DirCount];
        private static readonly bool[] IsDiagonalDir = new bool[DirCount];
        private static readonly bool[] IsVerticalDir = new bool[DirCount];
        private static readonly double[] StepRatio = new double[DirCount];
        private static readonly byte[] TransitionKind = BuildDirectionTables();

        private static byte[] BuildDirectionTables()
        {
            var kinds = new byte[DirCount * DirCount];
            for (int d = 0; d < DirCount; d++)
            {
                var dir = (Direction3D)d;
                var (dx, dy, dz) = dir.ToOffset();
                OffX[d] = dx; OffY[d] = dy; OffZ[d] = dz;
                var (f1, f2) = dir.GetFlankingOffsets();
                Flank1X[d] = f1.dx; Flank1Y[d] = f1.dy; Flank1Z[d] = f1.dz;
                Flank2X[d] = f2.dx; Flank2Y[d] = f2.dy; Flank2Z[d] = f2.dz;
                IsDiagonalDir[d] = dir.IsDiagonal();
                IsVerticalDir[d] = dir.IsVertical();
                StepRatio[d] = dir.StepDistanceRatio();
            }

            for (int from = 0; from < DirCount; from++)
            {
                for (int to = 1; to < DirCount; to++)
                {
                    var a = (Direction3D)from;
                    var b = (Direction3D)to;
                    byte kind;
                    if (a != Direction3D.None && b.IsOpposite(a))
                        kind = TransitionInvalid;
                    else if (!Direction3DExtensions.IsValidHVACTransition(a, b, out double angleDeg))
                        kind = TransitionInvalid;
                    else if (a == Direction3D.None || a == b)
                        kind = TransitionStraight;
                    else if (Math.Abs(angleDeg - 45.0) < 1.0)
                        kind = TransitionTurn45;
                    else
                        kind = TransitionTurn90;
                    kinds[from * DirCount + to] = kind;
                }
            }
            return kinds;
        }

        /// <summary>
        /// Admissible and consistent heuristic over (cell, direction) states.
        /// Distance part: exact obstacle-free lattice distance (Manhattan for 6-connectivity; for
        /// 18-connectivity with planar diagonals: s - (2 - sqrt2) * min(floor(s/2), s - maxAxis)),
        /// which is tighter than Euclidean and still a true shortest-path metric, hence consistent.
        /// Bend part: a lower bound on the number of remaining elbows times the cheapest elbow.
        /// </summary>
        private readonly struct Heuristic
        {
            private readonly GridCell _goal;
            private readonly Direction3D _arrival;
            private readonly bool _allow45;
            private readonly double _lengthFactor;
            private readonly double _minTurnCost;

            public Heuristic(CostModel model, GridCell goal, Direction3D arrival, double cellSize)
            {
                _goal = goal;
                _arrival = arrival;
                _allow45 = model.Allow45DegreeBends;
                _lengthFactor = Math.Max(0.0, model.WeightLength) * cellSize;
                double verticalFloor = Math.Min(0.0, model.WeightVertical);
                double turn90 = model.WeightBend + verticalFloor;
                double turn45 = model.WeightBend45 + 0.5 * verticalFloor;
                _minTurnCost = Math.Max(0.0, _allow45 ? Math.Min(turn90, turn45) : turn90);
            }

            public double Evaluate(GridCell cell, Direction3D dir)
            {
                int gx = _goal.X - cell.X;
                int gy = _goal.Y - cell.Y;
                int gz = _goal.Z - cell.Z;
                int ax = Math.Abs(gx), ay = Math.Abs(gy), az = Math.Abs(gz);
                int sum = ax + ay + az;

                double dist;
                if (_allow45)
                {
                    int maxAxis = Math.Max(ax, Math.Max(ay, az));
                    int pairs = Math.Min(sum / 2, sum - maxAxis);
                    dist = sum - (2.0 - Direction3DExtensions.Sqrt2) * pairs;
                }
                else
                {
                    dist = sum;
                }

                double h = _lengthFactor * dist;
                if (_minTurnCost > 0.0)
                {
                    h += _minTurnCost * MinRemainingTurns(gx, gy, gz, dir);
                }
                return h;
            }

            private int MinRemainingTurns(int gx, int gy, int gz, Direction3D dir)
            {
                if (_allow45)
                {
                    // Diagonals can cover two axes per leg, so only the weak bound is valid: one more
                    // elbow is needed if the goal is not straight ahead or the arrival direction differs.
                    if (dir == Direction3D.None) return 0;
                    if (_arrival != Direction3D.None && _arrival != dir) return 1;
                    return IsStraightAhead(gx, gy, gz, (int)dir) ? 0 : 1;
                }

                // 6-connectivity: every leg moves along one signed axis. The remaining direction
                // sequence must contain the current direction, the required arrival direction and one
                // signed direction per axis with a non-zero offset, so it has at least |D| legs and
                // |D| - 1 elbows. If D is just an opposite pair, an extra intermediate leg is needed.
                int mask = 0;
                if (dir != Direction3D.None) mask |= 1 << (int)dir;
                if (_arrival != Direction3D.None) mask |= 1 << (int)_arrival;
                if (gx > 0) mask |= 1 << (int)Direction3D.PositiveX; else if (gx < 0) mask |= 1 << (int)Direction3D.NegativeX;
                if (gy > 0) mask |= 1 << (int)Direction3D.PositiveY; else if (gy < 0) mask |= 1 << (int)Direction3D.NegativeY;
                if (gz > 0) mask |= 1 << (int)Direction3D.PositiveZ; else if (gz < 0) mask |= 1 << (int)Direction3D.NegativeZ;

                int count = PopCount(mask);
                if (count == 2 && IsOppositePairMask(mask)) return 2;
                return count > 0 ? count - 1 : 0;
            }

            private static bool IsStraightAhead(int gx, int gy, int gz, int d)
            {
                int ox = OffX[d], oy = OffY[d], oz = OffZ[d];
                int k = -1;
                if (!AxisMultiple(gx, ox, ref k)) return false;
                if (!AxisMultiple(gy, oy, ref k)) return false;
                if (!AxisMultiple(gz, oz, ref k)) return false;
                return true;
            }

            private static bool AxisMultiple(int delta, int offset, ref int k)
            {
                if (offset == 0) return delta == 0;
                int m = delta * offset; // offset is +-1
                if (m < 0) return false;
                if (k < 0) { k = m; return true; }
                return k == m;
            }

            private static bool IsOppositePairMask(int mask)
            {
                const int px = 1 << (int)Direction3D.PositiveX, nx = 1 << (int)Direction3D.NegativeX;
                const int py = 1 << (int)Direction3D.PositiveY, ny = 1 << (int)Direction3D.NegativeY;
                const int pz = 1 << (int)Direction3D.PositiveZ, nz = 1 << (int)Direction3D.NegativeZ;
                return mask == (px | nx) || mask == (py | ny) || mask == (pz | nz);
            }

            private static int PopCount(int v)
            {
                int c = 0;
                while (v != 0) { v &= v - 1; c++; }
                return c;
            }
        }

        private struct NodeRecord
        {
            public GridCell Cell;
            public Direction3D Direction;
            public int RunLength;
            public int ParentIndex;
            public double G;
        }

        /// <summary>Growable array of search nodes addressed by index (no per-node allocation).</summary>
        private sealed class NodeStore
        {
            private NodeRecord[] _items;
            private int _count;

            public NodeStore(int capacity) { _items = new NodeRecord[Math.Max(16, capacity)]; }

            public int Add(GridCell cell, Direction3D dir, int run, int parent, double g)
            {
                if (_count == _items.Length) Array.Resize(ref _items, _items.Length * 2);
                ref NodeRecord r = ref _items[_count];
                r.Cell = cell;
                r.Direction = dir;
                r.RunLength = run;
                r.ParentIndex = parent;
                r.G = g;
                return _count++;
            }

            public ref NodeRecord Get(int index) => ref _items[index];
        }

        /// <summary>
        /// Binary min-heap specialised for A*: ordered by F, then higher G (deeper node, closer to the
        /// goal), then insertion order (node index) for deterministic FIFO tie-breaking.
        /// </summary>
        private sealed class OpenList
        {
            private struct Entry
            {
                public double F;
                public double G;
                public int Index;
            }

            private Entry[] _items;

            public int Count { get; private set; }

            public OpenList(int capacity) { _items = new Entry[Math.Max(16, capacity)]; }

            private static bool Less(in Entry a, in Entry b)
            {
                if (a.F < b.F) return true;
                if (a.F > b.F) return false;
                if (a.G > b.G) return true;
                if (a.G < b.G) return false;
                return a.Index < b.Index;
            }

            public void Push(double f, double g, int index)
            {
                if (Count == _items.Length) Array.Resize(ref _items, _items.Length * 2);
                var item = new Entry { F = f, G = g, Index = index };
                int i = Count++;
                while (i > 0)
                {
                    int parent = (i - 1) >> 1;
                    if (!Less(item, _items[parent])) break;
                    _items[i] = _items[parent];
                    i = parent;
                }
                _items[i] = item;
            }

            public void Pop(out double g, out int index)
            {
                Entry root = _items[0];
                g = root.G;
                index = root.Index;

                int last = --Count;
                if (last == 0) return;

                Entry item = _items[last];
                int i = 0;
                int half = last >> 1;
                while (i < half)
                {
                    int child = (i << 1) + 1;
                    int right = child + 1;
                    if (right < last && Less(_items[right], _items[child])) child = right;
                    if (!Less(_items[child], item)) break;
                    _items[i] = _items[child];
                    i = child;
                }
                _items[i] = item;
            }
        }
    }
}
