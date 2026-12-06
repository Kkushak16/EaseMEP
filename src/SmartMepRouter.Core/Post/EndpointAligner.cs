using System;
using System.Collections.Generic;
using SmartMepRouter.Core.Geometry;
using SmartMepRouter.Core.Spatial;

namespace SmartMepRouter.Core.Post
{
    /// <summary>
    /// Aligns route endpoints and adjacent intermediate corners to exact connector coordinates
    /// while preserving strict rectilinear orthogonality and re-verifying obstacle collisions (R-T2).
    /// All coordinates are in Revit internal decimal feet.
    /// </summary>
    public static class EndpointAligner
    {
        /// <summary>
        /// Aligns a simplified polyline route to exact start and end connector positions.
        /// </summary>
        /// <param name="corners">Compressed corner vertices from path search.</param>
        /// <param name="exactStart">Exact start connector position in decimal feet.</param>
        /// <param name="exactEnd">Exact end connector position in decimal feet.</param>
        /// <param name="obstacles">Obstacle set for collision re-verification.</param>
        /// <returns>A new list of aligned corners if collision-free, or original corners if adjustment fails.</returns>
        public static List<Vec3> Align(
            IReadOnlyList<Vec3> corners,
            Vec3 exactStart,
            Vec3 exactEnd,
            IReadOnlyList<IObstacle>? obstacles = null)
        {
            if (corners == null || corners.Count < 2)
            {
                return new List<Vec3> { exactStart, exactEnd };
            }

            if (!TryAlignOrthogonal(corners, exactStart, exactEnd, out List<Vec3> aligned))
            {
                // No alignment exists that keeps every leg parallel to its original direction
                // (e.g. a connector offset along an axis the route never travels). Snapping anyway
                // would create skewed legs next to elbows, so keep the original route.
                return new List<Vec3>(corners);
            }

            // Simplify collinear points that may have collapsed during alignment
            List<Vec3> result = PathSimplifier.CompressCollinear(aligned);

            // Independent collision re-verification (Rule R-T2)
            if (obstacles != null && !CollisionVerifier.IsPathCollisionFree(result, obstacles))
            {
                // Return original route if alignment created a collision
                return new List<Vec3>(corners);
            }

            return result;
        }

        /// <summary>
        /// Moves the route ends onto the exact connector positions while keeping every leg parallel to
        /// its original direction. An endpoint offset is propagated along the polyline: each leg absorbs
        /// the component of the offset along its own direction (it just gets longer or shorter) and passes
        /// the perpendicular remainder on to the next corner. Works for cardinal and 45-degree legs and for
        /// any number of corners. No obstacle checking is performed.
        /// </summary>
        /// <param name="corners">Route corners (at least two points).</param>
        /// <param name="exactStart">Exact start connector position in decimal feet.</param>
        /// <param name="exactEnd">Exact end connector position in decimal feet.</param>
        /// <param name="aligned">The aligned corners when successful; otherwise a copy of <paramref name="corners"/>.</param>
        /// <returns>False when no direction-preserving alignment exists (an offset reaches the opposite end,
        /// or a leg would collapse or reverse).</returns>
        public static bool TryAlignOrthogonal(IReadOnlyList<Vec3> corners, Vec3 exactStart, Vec3 exactEnd, out List<Vec3> aligned)
        {
            if (corners == null) throw new ArgumentNullException(nameof(corners));
            aligned = new List<Vec3>(corners);
            int n = corners.Count;
            if (n < 2) return false;

            var dirs = new Vec3[n - 1];
            for (int i = 0; i < n - 1; i++)
            {
                dirs[i] = (corners[i + 1] - corners[i]).Normalize();
            }

            const double residualEps = 1e-9;

            // Start side: propagate forward.
            Vec3 r = exactStart - aligned[0];
            aligned[0] = exactStart;
            for (int i = 0; i < n - 1 && r.LengthSquared() > residualEps * residualEps; i++)
            {
                r = r - dirs[i] * r.Dot(dirs[i]);
                if (r.LengthSquared() <= residualEps * residualEps) break;
                aligned[i + 1] = aligned[i + 1] + r;
            }

            // End side: propagate backward.
            r = exactEnd - aligned[n - 1];
            aligned[n - 1] = exactEnd;
            for (int i = n - 2; i >= 0 && r.LengthSquared() > residualEps * residualEps; i--)
            {
                r = r - dirs[i] * r.Dot(dirs[i]);
                if (r.LengthSquared() <= residualEps * residualEps) break;
                aligned[i] = aligned[i] + r;
            }

            bool ok = aligned[0].Equals(exactStart) && aligned[n - 1].Equals(exactEnd);
            for (int i = 0; ok && i < n - 1; i++)
            {
                Vec3 seg = aligned[i + 1] - aligned[i];
                double len = seg.Length();
                if (dirs[i].LengthSquared() < 0.5)
                {
                    // Degenerate input leg: must stay degenerate.
                    ok = len < Vec3.Tolerance;
                    continue;
                }
                if (len < Vec3.Tolerance || !(seg / len).Equals(dirs[i]))
                {
                    ok = false;
                }
            }

            if (!ok)
            {
                aligned = new List<Vec3>(corners);
            }
            return ok;
        }
    }
}
