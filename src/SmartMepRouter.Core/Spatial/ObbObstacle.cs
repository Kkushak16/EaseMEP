using System;
using SmartMepRouter.Core.Geometry;

namespace SmartMepRouter.Core.Spatial
{
    /// <summary>
    /// Represents an Oriented Bounding Box (OBB) obstacle in Revit internal decimal feet.
    /// Supports exact Separating Axis Theorem (SAT) cell collision checks and segment intersection.
    /// </summary>
    public class ObbObstacle : IObstacle
    {
        public string Id { get; }
        public Vec3 Center { get; }
        public Vec3 HalfExtents { get; }
        public Vec3 AxisX { get; }
        public Vec3 AxisY { get; }
        public Vec3 AxisZ { get; }
        public Aabb Bounds { get; }

        // Rotation matrix R[j,i] = component j of OBB axis i (cell axes are world axes), cached so
        // that SAT cell tests during voxelization allocate nothing.
        private readonly double _r00, _r01, _r02, _r10, _r11, _r12, _r20, _r21, _r22;
        private readonly double _a00, _a01, _a02, _a10, _a11, _a12, _a20, _a21, _a22;

        public ObbObstacle(string id, Vec3 center, Vec3 halfExtents, Vec3 axisX, Vec3 axisY, Vec3 axisZ)
        {
            Id = id ?? Guid.NewGuid().ToString("N");
            Center = center;
            HalfExtents = new Vec3(Math.Abs(halfExtents.X), Math.Abs(halfExtents.Y), Math.Abs(halfExtents.Z));
            AxisX = axisX.Normalize();
            AxisY = axisY.Normalize();
            AxisZ = axisZ.Normalize();
            Bounds = ComputeBoundingAabb(center, HalfExtents, AxisX, AxisY, AxisZ);

            _r00 = AxisX.X; _r01 = AxisY.X; _r02 = AxisZ.X;
            _r10 = AxisX.Y; _r11 = AxisY.Y; _r12 = AxisZ.Y;
            _r20 = AxisX.Z; _r21 = AxisY.Z; _r22 = AxisZ.Z;
            const double eps = 1e-7;
            _a00 = Math.Abs(_r00) + eps; _a01 = Math.Abs(_r01) + eps; _a02 = Math.Abs(_r02) + eps;
            _a10 = Math.Abs(_r10) + eps; _a11 = Math.Abs(_r11) + eps; _a12 = Math.Abs(_r12) + eps;
            _a20 = Math.Abs(_r20) + eps; _a21 = Math.Abs(_r21) + eps; _a22 = Math.Abs(_r22) + eps;
        }

        /// <summary>
        /// Creates an OBB with a rotation around the vertical Z axis (yaw angle in radians).
        /// </summary>
        public static ObbObstacle FromYaw(string id, Vec3 center, Vec3 halfExtents, double yawRadians)
        {
            double cos = Math.Cos(yawRadians);
            double sin = Math.Sin(yawRadians);
            Vec3 axisX = new Vec3(cos, sin, 0);
            Vec3 axisY = new Vec3(-sin, cos, 0);
            Vec3 axisZ = new Vec3(0, 0, 1);
            return new ObbObstacle(id, center, halfExtents, axisX, axisY, axisZ);
        }

        public bool IntersectsCell(Aabb cellAabb)
        {
            // Early out: broadphase AABB test
            if (!Bounds.Intersects(cellAabb))
                return false;

            // Full 3D Separating Axis Theorem (SAT) test: 15 axes.
            // Box A = cell (world axes), Box B = this OBB. r[j,i] = A_j . B_i.
            Vec3 cellCenter = cellAabb.Center;
            Vec3 cellHalf = cellAabb.Extents;
            double t0 = cellCenter.X - Center.X;
            double t1 = cellCenter.Y - Center.Y;
            double t2 = cellCenter.Z - Center.Z;
            double ax = cellHalf.X, ay = cellHalf.Y, az = cellHalf.Z;
            double bx = HalfExtents.X, by = HalfExtents.Y, bz = HalfExtents.Z;

            // 1. Cell axes A0, A1, A2
            if (Math.Abs(t0) > ax + bx * _a00 + by * _a01 + bz * _a02) return false;
            if (Math.Abs(t1) > ay + bx * _a10 + by * _a11 + bz * _a12) return false;
            if (Math.Abs(t2) > az + bx * _a20 + by * _a21 + bz * _a22) return false;

            // 2. OBB axes B0, B1, B2
            if (Math.Abs(t0 * _r00 + t1 * _r10 + t2 * _r20) > ax * _a00 + ay * _a10 + az * _a20 + bx) return false;
            if (Math.Abs(t0 * _r01 + t1 * _r11 + t2 * _r21) > ax * _a01 + ay * _a11 + az * _a21 + by) return false;
            if (Math.Abs(t0 * _r02 + t1 * _r12 + t2 * _r22) > ax * _a02 + ay * _a12 + az * _a22 + bz) return false;

            // 3. Nine cross-product axes A_i x B_j
            if (CheckCrossAxis(t2 * _r10 - t1 * _r20, ay * _a20 + az * _a10, by * _a02 + bz * _a01)) return false; // A0 x B0
            if (CheckCrossAxis(t2 * _r11 - t1 * _r21, ay * _a21 + az * _a11, bx * _a02 + bz * _a00)) return false; // A0 x B1
            if (CheckCrossAxis(t2 * _r12 - t1 * _r22, ay * _a22 + az * _a12, bx * _a01 + by * _a00)) return false; // A0 x B2
            if (CheckCrossAxis(t0 * _r20 - t2 * _r00, ax * _a20 + az * _a00, by * _a12 + bz * _a11)) return false; // A1 x B0
            if (CheckCrossAxis(t0 * _r21 - t2 * _r01, ax * _a21 + az * _a01, bx * _a12 + bz * _a10)) return false; // A1 x B1
            if (CheckCrossAxis(t0 * _r22 - t2 * _r02, ax * _a22 + az * _a02, bx * _a11 + by * _a10)) return false; // A1 x B2
            if (CheckCrossAxis(t1 * _r00 - t0 * _r10, ax * _a10 + ay * _a00, by * _a22 + bz * _a21)) return false; // A2 x B0
            if (CheckCrossAxis(t1 * _r01 - t0 * _r11, ax * _a11 + ay * _a01, bx * _a22 + bz * _a20)) return false; // A2 x B1
            if (CheckCrossAxis(t1 * _r02 - t0 * _r12, ax * _a12 + ay * _a02, bx * _a21 + by * _a20)) return false; // A2 x B2

            return true;
        }

        public bool IntersectsSegment(Vec3 p1, Vec3 p2)
        {
            // Transform segment into OBB's local coordinate system
            Vec3 localP1 = WorldToLocal(p1);
            Vec3 localP2 = WorldToLocal(p2);

            // Test against local AABB [-HalfExtents, +HalfExtents]
            return BoxObstacle.SegmentIntersectsBox(localP1, localP2, -HalfExtents, HalfExtents);
        }

        public IObstacle Inflate(double marginFeet)
        {
            Vec3 delta = new Vec3(marginFeet, marginFeet, marginFeet);
            return new ObbObstacle(Id, Center, HalfExtents + delta, AxisX, AxisY, AxisZ);
        }

        public IObstacle Inflate(double marginX, double marginY, double marginZ)
        {
            double dx = Math.Abs(AxisX.X) * marginX + Math.Abs(AxisX.Y) * marginY + Math.Abs(AxisX.Z) * marginZ;
            double dy = Math.Abs(AxisY.X) * marginX + Math.Abs(AxisY.Y) * marginY + Math.Abs(AxisY.Z) * marginZ;
            double dz = Math.Abs(AxisZ.X) * marginX + Math.Abs(AxisZ.Y) * marginY + Math.Abs(AxisZ.Z) * marginZ;
            Vec3 delta = new Vec3(dx, dy, dz);
            return new ObbObstacle(Id, Center, HalfExtents + delta, AxisX, AxisY, AxisZ);
        }

        public IObstacle Inflate(Vec3 marginsFeet)
        {
            return Inflate(marginsFeet.X, marginsFeet.Y, marginsFeet.Z);
        }

        public Vec3 WorldToLocal(Vec3 worldPt)
        {
            Vec3 d = worldPt - Center;
            return new Vec3(
                Dot(d, AxisX),
                Dot(d, AxisY),
                Dot(d, AxisZ));
        }

        private static bool CheckCrossAxis(double dist, double rA, double rB)
        {
            return Math.Abs(dist) > rA + rB;
        }

        private static double Dot(Vec3 a, Vec3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;

        private static Aabb ComputeBoundingAabb(Vec3 center, Vec3 halfExtents, Vec3 ax, Vec3 ay, Vec3 az)
        {
            double hx = halfExtents.X * Math.Abs(ax.X) + halfExtents.Y * Math.Abs(ay.X) + halfExtents.Z * Math.Abs(az.X);
            double hy = halfExtents.X * Math.Abs(ax.Y) + halfExtents.Y * Math.Abs(ay.Y) + halfExtents.Z * Math.Abs(az.Y);
            double hz = halfExtents.X * Math.Abs(ax.Z) + halfExtents.Y * Math.Abs(ay.Z) + halfExtents.Z * Math.Abs(az.Z);

            Vec3 extents = new Vec3(hx, hy, hz);
            return new Aabb(center - extents, center + extents);
        }
    }
}
