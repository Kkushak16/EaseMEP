using System;
using System.Collections.Generic;
using SmartMepRouter.Core.Geometry;

namespace SmartMepRouter.Core.Post
{
    /// <summary>Result of <see cref="SlopeShaper.Apply"/>.</summary>
    public sealed class SlopeResult
    {
        /// <summary>True when the path could be sloped.</summary>
        public bool Success { get; internal set; }
        /// <summary>The sloped path (same endpoints as the input).</summary>
        public List<Vec3> Points { get; internal set; } = new List<Vec3>();
        /// <summary>Why the path could not be sloped.</summary>
        public string? Error { get; internal set; }
        /// <summary>Total fall the horizontal legs need, in feet.</summary>
        public double RequiredFallFeet { get; internal set; }
    }

    /// <summary>
    /// Turns an orthogonal route into a gravity-drainage route: every leg with a horizontal component falls
    /// at <c>slope</c> (e.g. 0.01 = 1 %) towards the lower end, and the vertical drops of the route absorb the
    /// rest of the height difference. Both endpoints keep their exact position so the terminal connectors
    /// still meet. Fails if the route would have to rise anywhere or the ends are not far enough apart in
    /// height for the required fall.
    /// </summary>
    public static class SlopeShaper
    {
        private const double Tol = 1e-6;

        /// <summary>Applies a constant fall; flow runs from the higher end to the lower end.</summary>
        public static SlopeResult Apply(IReadOnlyList<Vec3> path, double slope)
        {
            var result = new SlopeResult();
            if (path == null || path.Count < 2) return Fail(result, "The route needs at least two points.");
            if (slope <= 0) { result.Success = true; result.Points = new List<Vec3>(path); return result; }

            var pts = new List<Vec3>(path);
            bool reversed = pts[0].Z < pts[pts.Count - 1].Z - Tol;
            if (reversed) pts.Reverse();
            if (pts.Count == 2)
            {
                // A single leg: give it a midpoint so a drop (if needed) can sit between two elbows.
                Vec3 a = pts[0], b = pts[1];
                pts.Insert(1, new Vec3((a.X + b.X) / 2, (a.Y + b.Y) / 2, (a.Z + b.Z) / 2));
            }

            int n = pts.Count - 1;
            var horizontal = new double[n];
            var dz = new double[n];
            double totalH = 0, drops = 0;
            for (int i = 0; i < n; i++)
            {
                Vec3 d = pts[i + 1] - pts[i];
                horizontal[i] = Math.Sqrt(d.X * d.X + d.Y * d.Y);
                dz[i] = d.Z;
                if (dz[i] > Tol)
                    return Fail(result, "The route rises on its way to the lower end; a gravity drain can't go up. Move the obstruction or the connectors, or route it as a pumped pipe.");
                totalH += horizontal[i];
                drops -= dz[i];
            }

            double fall = slope * totalH;
            result.RequiredFallFeet = fall;
            double available = pts[0].Z - pts[n].Z;
            double spare = available - fall;
            if (spare < -Tol)
            {
                return Fail(result, $"Not enough height for {slope * 100:0.##}% slope: the run needs {Units.FeetToMm(fall):F0} mm of fall " +
                                    $"but the ends are only {Units.FeetToMm(available):F0} mm apart. Lower the end connector or reduce the slope.");
            }

            var outPts = new List<Vec3> { pts[0] };
            double z = pts[0].Z;
            // No vertical leg to absorb the spare height: drop straight down after the first leg, so the pipe
            // still leaves the start connector in the connector's direction.
            bool needDrop = drops <= Tol && spare > Tol;
            double scale = drops > Tol ? spare / drops : 0.0;
            for (int i = 0; i < n; i++)
            {
                if (needDrop && i == 1)
                {
                    z -= spare;
                    outPts.Add(new Vec3(pts[1].X, pts[1].Y, z));
                }
                z += dz[i] * scale - slope * horizontal[i];
                outPts.Add(new Vec3(pts[i + 1].X, pts[i + 1].Y, z));
            }
            // Land exactly on the end connector.
            outPts[outPts.Count - 1] = pts[n];

            // Vertical legs that were scaled to nothing leave duplicate points behind.
            var clean = new List<Vec3> { outPts[0] };
            for (int i = 1; i < outPts.Count; i++)
            {
                if ((outPts[i] - clean[clean.Count - 1]).Length() > 1e-4) clean.Add(outPts[i]);
            }
            if (reversed) clean.Reverse();

            result.Success = true;
            result.Points = clean;
            return result;
        }

        private static SlopeResult Fail(SlopeResult r, string message)
        {
            r.Success = false;
            r.Error = message;
            return r;
        }
    }
}
