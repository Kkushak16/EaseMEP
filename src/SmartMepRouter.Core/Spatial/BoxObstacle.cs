using System;
using SmartMepRouter.Core.Geometry;

namespace SmartMepRouter.Core.Spatial
{
    /// <summary>
    /// Represents an axis-aligned box obstacle in Revit internal decimal feet.
    /// </summary>
    public class BoxObstacle : IObstacle
    {
        public string Id { get; }
        public Aabb Bounds { get; }

        public BoxObstacle(string id, Aabb bounds)
        {
            Id = id ?? Guid.NewGuid().ToString("N");
            Bounds = bounds;
        }

        public BoxObstacle(string id, Vec3 min, Vec3 max)
            : this(id, new Aabb(min, max))
        {
        }

        public bool IntersectsCell(Aabb cellAabb)
        {
            return Bounds.Intersects(cellAabb);
        }

        public bool IntersectsSegment(Vec3 p1, Vec3 p2)
        {
            return SegmentIntersectsBox(p1, p2, Bounds.Min, Bounds.Max);
        }

        /// <summary>
        /// Slab test of segment p1-p2 against the closed box [min, max] (touching counts as intersecting).
        /// </summary>
        internal static bool SegmentIntersectsBox(Vec3 p1, Vec3 p2, Vec3 min, Vec3 max)
        {
            Vec3 dir = p2 - p1;
            if (dir.Length() < Vec3.Tolerance)
            {
                return new Aabb(min, max).Contains(p1);
            }

            double tMin = 0.0;
            double tMax = 1.0;

            if (!ClipAxis(p1.X, dir.X, min.X, max.X, ref tMin, ref tMax))
                return false;
            if (!ClipAxis(p1.Y, dir.Y, min.Y, max.Y, ref tMin, ref tMax))
                return false;
            if (!ClipAxis(p1.Z, dir.Z, min.Z, max.Z, ref tMin, ref tMax))
                return false;

            return tMin <= tMax;
        }

        /// <remarks>
        /// The inflated copy keeps the original <see cref="Id"/> so that blocking-element diagnostics
        /// report the real element ID (previously "&lt;id&gt;_inflated", which callers cannot resolve).
        /// </remarks>
        public IObstacle Inflate(double marginFeet)
        {
            return new BoxObstacle(Id, Bounds.Inflate(marginFeet));
        }

        public IObstacle Inflate(double marginX, double marginY, double marginZ)
        {
            return new BoxObstacle(Id, Bounds.Inflate(marginX, marginY, marginZ));
        }

        public IObstacle Inflate(Vec3 marginsFeet)
        {
            return new BoxObstacle(Id, Bounds.Inflate(marginsFeet));
        }

        private static bool ClipAxis(double start, double delta, double min, double max, ref double tMin, ref double tMax)
        {
            if (Math.Abs(delta) < 1e-9)
            {
                return start >= min - 1e-7 && start <= max + 1e-7;
            }

            double invDelta = 1.0 / delta;
            double t1 = (min - start) * invDelta;
            double t2 = (max - start) * invDelta;

            if (t1 > t2)
            {
                double temp = t1;
                t1 = t2;
                t2 = temp;
            }

            tMin = Math.Max(tMin, t1);
            tMax = Math.Min(tMax, t2);

            return tMin <= tMax;
        }
    }
}
