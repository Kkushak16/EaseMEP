using System;
using System.Collections.Generic;
using SmartMepRouter.Core.Geometry;
using SmartMepRouter.Core.Search;

namespace SmartMepRouter.Core.Spatial
{
    /// <summary>
    /// Represents a sparse, corridor-bounded 3D rectilinear grid.
    /// Uses decimal feet for spatial dimensions and aligns origin to the start connector.
    /// Tracks blocking obstacle IDs per cell for diagnostic failure reporting (FR-13).
    /// </summary>
    public class SparseGrid
    {
        private readonly HashSet<GridCell> _blockedCells;
        private readonly HashSet<GridCell>? _blockedCellsX;
        private readonly HashSet<GridCell>? _blockedCellsY;
        private readonly HashSet<GridCell>? _blockedCellsZ;
        private readonly Dictionary<GridCell, List<string>> _cellObstacleIds;

        // Inclusive integer cell range whose centres lie inside the corridor (precomputed so the
        // A* inner loop does not convert every probed cell back to world coordinates).
        private readonly int _minCellX, _minCellY, _minCellZ;
        private readonly int _maxCellX, _maxCellY, _maxCellZ;

        public Vec3 Origin { get; }
        public double CellSizeFeet { get; }
        public Aabb CorridorBounds { get; }
        public bool HasDirectionalBlocking { get; }

        public int BlockedCount => _blockedCells.Count;
        public int BlockedCountX => _blockedCellsX?.Count ?? _blockedCells.Count;
        public int BlockedCountY => _blockedCellsY?.Count ?? _blockedCells.Count;
        public int BlockedCountZ => _blockedCellsZ?.Count ?? _blockedCells.Count;

        /// <summary>
        /// Initializes a new instance of <see cref="SparseGrid"/>.
        /// </summary>
        /// <param name="origin">Origin point in decimal feet (typically start connector position).</param>
        /// <param name="cellSizeFeet">Side length of each cubic grid cell in decimal feet.</param>
        /// <param name="corridorBounds">Bounding box in decimal feet within which cells are valid.</param>
        /// <param name="enableDirectional">If true, allocates separate blocked cell sets per movement axis (FR-17).</param>
        public SparseGrid(Vec3 origin, double cellSizeFeet, Aabb corridorBounds, bool enableDirectional = false)
        {
            if (cellSizeFeet <= 0.0)
                throw new ArgumentOutOfRangeException(nameof(cellSizeFeet), "Cell size must be strictly positive.");

            Origin = origin;
            CellSizeFeet = cellSizeFeet;
            CorridorBounds = corridorBounds;
            _blockedCells = new HashSet<GridCell>();
            _cellObstacleIds = new Dictionary<GridCell, List<string>>();

            HasDirectionalBlocking = enableDirectional;
            if (enableDirectional)
            {
                _blockedCellsX = new HashSet<GridCell>();
                _blockedCellsY = new HashSet<GridCell>();
                _blockedCellsZ = new HashSet<GridCell>();
            }

            ComputeCorridorCellRange(origin.X, corridorBounds.Min.X, corridorBounds.Max.X, cellSizeFeet, out _minCellX, out _maxCellX);
            ComputeCorridorCellRange(origin.Y, corridorBounds.Min.Y, corridorBounds.Max.Y, cellSizeFeet, out _minCellY, out _maxCellY);
            ComputeCorridorCellRange(origin.Z, corridorBounds.Min.Z, corridorBounds.Max.Z, cellSizeFeet, out _minCellZ, out _maxCellZ);
        }

        /// <summary>Smallest cell index (per axis) whose centre lies inside the corridor.</summary>
        public GridCell MinCorridorCell => new GridCell(_minCellX, _minCellY, _minCellZ);

        /// <summary>Largest cell index (per axis) whose centre lies inside the corridor.</summary>
        public GridCell MaxCorridorCell => new GridCell(_maxCellX, _maxCellY, _maxCellZ);

        /// <summary>
        /// Finds the inclusive index range i for which <c>origin + i * cell</c> satisfies the exact same
        /// tolerance predicate as <see cref="Aabb.Contains"/>. Uses the identical floating-point
        /// expression so the integer range test is bit-for-bit equivalent to the world-space test.
        /// </summary>
        private static void ComputeCorridorCellRange(double origin, double min, double max, double cell, out int lo, out int hi)
        {
            double loEstimate = Math.Floor((min - origin) / cell) - 2;
            double hiEstimate = Math.Ceiling((max - origin) / cell) + 2;
            loEstimate = Math.Max(int.MinValue / 2, Math.Min(int.MaxValue / 2, loEstimate));
            hiEstimate = Math.Max(int.MinValue / 2, Math.Min(int.MaxValue / 2, hiEstimate));

            int a = (int)loEstimate;
            while (a <= (int)hiEstimate && !(origin + a * cell >= min - Vec3.Tolerance)) a++;
            int b = (int)hiEstimate;
            while (b >= a && !(origin + b * cell <= max + Vec3.Tolerance)) b--;

            lo = a;
            hi = b; // empty range when hi < lo
        }

        /// <summary>
        /// Converts a continuous coordinate in decimal feet to integer grid cell coordinates.
        /// </summary>
        public GridCell WorldToCell(Vec3 world)
        {
            int x = (int)Math.Round((world.X - Origin.X) / CellSizeFeet);
            int y = (int)Math.Round((world.Y - Origin.Y) / CellSizeFeet);
            int z = (int)Math.Round((world.Z - Origin.Z) / CellSizeFeet);
            return new GridCell(x, y, z);
        }

        /// <summary>
        /// Converts integer grid cell coordinates to continuous world coordinates in decimal feet.
        /// </summary>
        public Vec3 CellToWorld(GridCell cell)
        {
            return new Vec3(
                Origin.X + cell.X * CellSizeFeet,
                Origin.Y + cell.Y * CellSizeFeet,
                Origin.Z + cell.Z * CellSizeFeet);
        }

        /// <summary>
        /// Returns true if the cell is inside the corridor bounding box.
        /// </summary>
        public bool IsInsideCorridor(GridCell cell)
        {
            return cell.X >= _minCellX && cell.X <= _maxCellX &&
                   cell.Y >= _minCellY && cell.Y <= _maxCellY &&
                   cell.Z >= _minCellZ && cell.Z <= _maxCellZ;
        }

        /// <summary>
        /// Checks if a cell is blocked or outside the allowed corridor bounds.
        /// When directional blocking is enabled, checks the specific movement axis blocked set.
        /// </summary>
        public bool IsBlocked(GridCell cell, Direction3D direction = Direction3D.None)
        {
            if (!IsInsideCorridor(cell))
                return true;

            if (HasDirectionalBlocking && direction != Direction3D.None)
            {
                switch (direction)
                {
                    case Direction3D.PositiveX:
                    case Direction3D.NegativeX:
                        return _blockedCellsX!.Contains(cell);

                    case Direction3D.PositiveY:
                    case Direction3D.NegativeY:
                        return _blockedCellsY!.Contains(cell);

                    case Direction3D.PositiveZ:
                    case Direction3D.NegativeZ:
                        return _blockedCellsZ!.Contains(cell);

                    // Planar 45-degree diagonals: the cross-section is rotated 45 degrees, so its
                    // half-width projects onto BOTH in-plane axes. The union of the two axis-travel
                    // sets is a cross shape that misses obstacles near the rotated corners, so use the
                    // isotropic (max half-extent) set which encloses the rotated cross-section.
                    default:
                        return _blockedCells.Contains(cell);
                }
            }

            return _blockedCells.Contains(cell);
        }

        /// <summary>
        /// Retrieves the list of obstacle IDs that contributed to blocking the given cell (FR-13).
        /// </summary>
        public IReadOnlyList<string> GetBlockingObstacleIds(GridCell cell)
        {
            if (_cellObstacleIds.TryGetValue(cell, out var ids))
            {
                return ids;
            }

            if (!IsInsideCorridor(cell))
            {
                return new[] { "CORRIDOR_BOUNDARY" };
            }

            return Array.Empty<string>();
        }

        /// <summary>
        /// Returns true if the cell lies directly on or within one cell of the corridor bounds.
        /// </summary>
        public bool IsCellOnCorridorBoundary(GridCell cell)
        {
            Vec3 pos = CellToWorld(cell);
            double tol = CellSizeFeet * 1.05;
            return Math.Abs(pos.X - CorridorBounds.Min.X) <= tol ||
                   Math.Abs(pos.X - CorridorBounds.Max.X) <= tol ||
                   Math.Abs(pos.Y - CorridorBounds.Min.Y) <= tol ||
                   Math.Abs(pos.Y - CorridorBounds.Max.Y) <= tol ||
                   Math.Abs(pos.Z - CorridorBounds.Min.Z) <= tol ||
                   Math.Abs(pos.Z - CorridorBounds.Max.Z) <= tol;
        }

        /// <summary>
        /// Explicitly marks a cell as blocked or unblocked.
        /// </summary>
        public void SetBlocked(GridCell cell, bool blocked = true, string? obstacleId = null)
        {
            if (blocked)
            {
                AddHardBlocked(cell);
                if (!string.IsNullOrEmpty(obstacleId))
                {
                    RecordCellObstacle(cell, obstacleId!);
                }
            }
            else
            {
                _blockedCells.Remove(cell);
                _blockedCellsX?.Remove(cell);
                _blockedCellsY?.Remove(cell);
                _blockedCellsZ?.Remove(cell);
                _cellObstacleIds.Remove(cell);
            }
        }

        /// <summary>
        /// Marks all grid cells intersecting the given AABB as blocked.
        /// </summary>
        public void BlockAabb(Aabb box, string? obstacleId = null)
        {
            GridCell minCell = WorldToCell(box.Min);
            GridCell maxCell = WorldToCell(box.Max);

            int minX = Math.Min(minCell.X, maxCell.X);
            int maxX = Math.Max(minCell.X, maxCell.X);
            int minY = Math.Min(minCell.Y, maxCell.Y);
            int maxY = Math.Max(minCell.Y, maxCell.Y);
            int minZ = Math.Min(minCell.Z, maxCell.Z);
            int maxZ = Math.Max(minCell.Z, maxCell.Z);

            for (int x = minX; x <= maxX; x++)
            {
                for (int y = minY; y <= maxY; y++)
                {
                    for (int z = minZ; z <= maxZ; z++)
                    {
                        GridCell cell = new GridCell(x, y, z);
                        if (IsInsideCorridor(cell) && GetVoxelizationBounds(cell).Intersects(box))
                        {
                            AddHardBlocked(cell);
                            if (!string.IsNullOrEmpty(obstacleId))
                            {
                                RecordCellObstacle(cell, obstacleId!);
                            }
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Returns the bounding box of a specific cell in decimal feet.
        /// </summary>
        public Aabb GetCellBounds(GridCell cell)
        {
            double half = CellSizeFeet * 0.5;
            Vec3 center = CellToWorld(cell);
            return new Aabb(
                new Vec3(center.X - half, center.Y - half, center.Z - half),
                new Vec3(center.X + half, center.Y + half, center.Z + half));
        }

        /// <summary>
        /// Conservative voxelization of any obstacle into the sparse grid.
        /// Uses exact cell intersection (including 15-axis SAT for OBBs).
        /// </summary>
        public void BlockObstacle(IObstacle obstacle)
        {
            BlockObstacleToSet(obstacle, _blockedCells);
            if (HasDirectionalBlocking)
            {
                // A non-directional obstacle blocks travel in every direction. Previously it was only
                // added to the isotropic set, which directional grids never consult for cardinal moves,
                // so it was silently ignored by straight runs.
                BlockObstacleToSet(obstacle, _blockedCellsX!);
                BlockObstacleToSet(obstacle, _blockedCellsY!);
                BlockObstacleToSet(obstacle, _blockedCellsZ!);
            }
        }

        private void AddHardBlocked(GridCell cell)
        {
            _blockedCells.Add(cell);
            if (HasDirectionalBlocking)
            {
                _blockedCellsX!.Add(cell);
                _blockedCellsY!.Add(cell);
                _blockedCellsZ!.Add(cell);
            }
        }

        /// <summary>
        /// Voxelizes an obstacle with direction-dependent inflation margins per travel axis (FR-17).
        /// For X travel: cross-section is in YZ plane (width along Y, height along Z).
        /// For Y travel: cross-section is in XZ plane (width along X, height along Z).
        /// For Z travel: cross-section is in XY plane (width along X, height along Y).
        /// </summary>
        public void BlockObstacleDirectional(
            IObstacle rawObstacle,
            double clearanceAndInsulationFeet,
            double widthFeet,
            double heightFeet)
        {
            if (!HasDirectionalBlocking)
            {
                // Fallback to isotropic conservative inflation
                double isotropicMargin = clearanceAndInsulationFeet + Math.Max(widthFeet, heightFeet) * 0.5;
                BlockObstacleToSet(rawObstacle.Inflate(isotropicMargin), _blockedCells);
                return;
            }

            double halfW = widthFeet * 0.5;
            double halfH = heightFeet * 0.5;
            double c = clearanceAndInsulationFeet;

            // 1. Move along X: cross section has halfW along Y, halfH along Z
            IObstacle obsX = rawObstacle.Inflate(c, c + halfW, c + halfH);
            BlockObstacleToSet(obsX, _blockedCellsX!);

            // 2. Move along Y: cross section has halfW along X, halfH along Z
            IObstacle obsY = rawObstacle.Inflate(c + halfW, c, c + halfH);
            BlockObstacleToSet(obsY, _blockedCellsY!);

            // 3. Move along Z (riser): the plan orientation of the cross-section is not known
            //    (width/height are both horizontal and depend on the connector's rotation), so
            //    reserve the larger half-extent on both X and Y.
            double maxHalf = Math.Max(halfW, halfH);
            IObstacle obsZ = rawObstacle.Inflate(c + maxHalf, c + maxHalf, c);
            BlockObstacleToSet(obsZ, _blockedCellsZ!);

            // Conservative isotropic fallback for general checks and diagonal travel
            IObstacle obsIso = rawObstacle.Inflate(c + maxHalf);
            BlockObstacleToSet(obsIso, _blockedCells);
        }

        private void BlockObstacleToSet(IObstacle obstacle, HashSet<GridCell> targetSet)
        {
            GridCell minCell = WorldToCell(obstacle.Bounds.Min);
            GridCell maxCell = WorldToCell(obstacle.Bounds.Max);

            int minX = Math.Min(minCell.X, maxCell.X);
            int maxX = Math.Max(minCell.X, maxCell.X);
            int minY = Math.Min(minCell.Y, maxCell.Y);
            int maxY = Math.Max(minCell.Y, maxCell.Y);
            int minZ = Math.Min(minCell.Z, maxCell.Z);
            int maxZ = Math.Max(minCell.Z, maxCell.Z);

            for (int x = minX; x <= maxX; x++)
            {
                for (int y = minY; y <= maxY; y++)
                {
                    for (int z = minZ; z <= maxZ; z++)
                    {
                        GridCell cell = new GridCell(x, y, z);
                        if (IsInsideCorridor(cell))
                        {
                            Aabb cellBounds = GetVoxelizationBounds(cell);
                            if (obstacle.IntersectsCell(cellBounds))
                            {
                                targetSet.Add(cell);
                                if (!string.IsNullOrEmpty(obstacle.Id))
                                {
                                    RecordCellObstacle(cell, obstacle.Id);
                                }
                            }
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Cell bounds shrunk by a few tolerances so that an obstacle merely touching a cell face
        /// (zero-volume contact) does not block it. Without this, the touching case was decided by
        /// banker's rounding in <see cref="WorldToCell"/> (2.5 rounds to 2, 3.5 rounds to 4) and the
        /// same obstacle blocked 1 or 3 cells depending on the parity of its cell index.
        /// </summary>
        private Aabb GetVoxelizationBounds(GridCell cell)
        {
            double half = CellSizeFeet * 0.5 - 4.0 * Vec3.Tolerance;
            if (half < 0) half = 0;
            Vec3 center = CellToWorld(cell);
            return new Aabb(
                new Vec3(center.X - half, center.Y - half, center.Z - half),
                new Vec3(center.X + half, center.Y + half, center.Z + half));
        }

        private void RecordCellObstacle(GridCell cell, string obstacleId)
        {
            if (!_cellObstacleIds.TryGetValue(cell, out var list))
            {
                list = new List<string>(1);
                _cellObstacleIds[cell] = list;
            }
            if (!list.Contains(obstacleId))
            {
                list.Add(obstacleId);
            }
        }
    }
}
