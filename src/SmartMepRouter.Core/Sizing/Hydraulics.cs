using System;
using System.Collections.Generic;
using SmartMepRouter.Core.Geometry;

namespace SmartMepRouter.Core.Sizing
{
    /// <summary>Fluid properties in SI units.</summary>
    public readonly struct Fluid
    {
        /// <summary>Density in kg/m3.</summary>
        public double Density { get; }

        /// <summary>Dynamic viscosity in Pa.s.</summary>
        public double Viscosity { get; }

        public Fluid(double density, double viscosity)
        {
            Density = density;
            Viscosity = viscosity;
        }

        /// <summary>Standard air at 20 C, 101.325 kPa.</summary>
        public static Fluid Air20C => new Fluid(1.204, 1.81e-5);

        /// <summary>Water at 20 C.</summary>
        public static Fluid Water20C => new Fluid(998.2, 1.002e-3);
    }

    /// <summary>Absolute wall roughness values in metres (ASHRAE Fundamentals, Duct Design / Pipe Sizing).</summary>
    public static class Roughness
    {
        public const double GalvanizedSteelDuct = 0.00009;
        public const double CommercialSteelPipe = 0.000046;
        public const double CopperTube = 0.0000015;
        public const double PvcPipe = 0.0000015;
    }

    /// <summary>Result of a pressure-drop estimate for one routed run.</summary>
    public sealed class PressureDropResult
    {
        public double StraightLengthM { get; set; }
        public double VelocityMs { get; set; }
        public double Reynolds { get; set; }
        public double FrictionFactor { get; set; }
        public double FrictionPa { get; set; }
        public double FittingPa { get; set; }
        public int ElbowCount { get; set; }
        public double TotalPa => FrictionPa + FittingPa;
    }

    /// <summary>
    /// Duct and pipe sizing and pressure-drop estimates: Darcy-Weisbach friction with the Swamee-Jain
    /// explicit friction factor, Huebscher equivalent diameter for rectangular ducts, and K-factor
    /// elbow losses. Closes part of the engineering gap to MagiCAD-style sizing; it is an estimate for
    /// early design, not a replacement for a full system balance.
    /// </summary>
    public static class Hydraulics
    {
        /// <summary>Default loss coefficient of a smooth-radius 90 degree elbow (r/D = 1.5).</summary>
        public const double DefaultElbowK90 = 0.22;

        /// <summary>Huebscher equivalent round diameter of a rectangular duct, same units as the inputs.</summary>
        public static double EquivalentDiameter(double width, double height)
        {
            if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException(nameof(width), "Duct sides must be positive.");
            return 1.30 * Math.Pow(width * height, 0.625) / Math.Pow(width + height, 0.25);
        }

        /// <summary>Darcy friction factor: 64/Re when laminar, Swamee-Jain otherwise.</summary>
        public static double FrictionFactor(double reynolds, double relativeRoughness)
        {
            if (reynolds <= 0) throw new ArgumentOutOfRangeException(nameof(reynolds));
            if (reynolds < 2300) return 64.0 / reynolds;
            double log = Math.Log10(relativeRoughness / 3.7 + 5.74 / Math.Pow(reynolds, 0.9));
            return 0.25 / (log * log);
        }

        /// <summary>Friction loss in Pa per metre of a full round conduit carrying <paramref name="flowM3s"/>.</summary>
        public static double FrictionPerMetre(double flowM3s, double diameterM, Fluid fluid, double roughnessM, out double velocity, out double reynolds, out double f)
        {
            if (flowM3s <= 0) throw new ArgumentOutOfRangeException(nameof(flowM3s), "Flow must be positive.");
            if (diameterM <= 0) throw new ArgumentOutOfRangeException(nameof(diameterM), "Diameter must be positive.");
            double area = Math.PI * diameterM * diameterM / 4.0;
            velocity = flowM3s / area;
            reynolds = fluid.Density * velocity * diameterM / fluid.Viscosity;
            f = FrictionFactor(reynolds, roughnessM / diameterM);
            return f / diameterM * fluid.Density * velocity * velocity / 2.0;
        }

        /// <summary>
        /// Smallest round diameter (m) whose friction loss does not exceed <paramref name="targetPaPerM"/>
        /// (equal-friction sizing). Bisection between 10 mm and 5 m.
        /// </summary>
        public static double SizeRound(double flowM3s, double targetPaPerM, Fluid fluid, double roughnessM)
        {
            if (targetPaPerM <= 0) throw new ArgumentOutOfRangeException(nameof(targetPaPerM), "Target friction rate must be positive.");
            double lo = 0.01, hi = 5.0;
            if (FrictionPerMetre(flowM3s, hi, fluid, roughnessM, out _, out _, out _) > targetPaPerM)
                throw new ArgumentOutOfRangeException(nameof(flowM3s), "Flow too large to size below 5 m diameter.");
            for (int i = 0; i < 60; i++)
            {
                double mid = 0.5 * (lo + hi);
                if (FrictionPerMetre(flowM3s, mid, fluid, roughnessM, out _, out _, out _) > targetPaPerM) lo = mid;
                else hi = mid;
            }
            return hi;
        }

        /// <summary>
        /// Rectangular duct height (m) for a fixed width that matches the friction rate of the round size.
        /// Use it to fit a duct under a beam: fix the depth you have, solve the width with sides swapped.
        /// </summary>
        public static double SizeRectangularForWidth(double flowM3s, double widthM, double targetPaPerM, Fluid fluid, double roughnessM)
        {
            double dRound = SizeRound(flowM3s, targetPaPerM, fluid, roughnessM);
            double lo = 0.01, hi = 10.0;
            for (int i = 0; i < 60; i++)
            {
                double mid = 0.5 * (lo + hi);
                if (EquivalentDiameter(widthM, mid) < dRound) lo = mid; else hi = mid;
            }
            return hi;
        }

        /// <summary>
        /// Pressure drop of a routed polyline (points in decimal feet, as the router returns them):
        /// straight friction plus one elbow loss per corner. Elbow K scales with the turn angle using
        /// the ASHRAE angle factor approximation K(a) = K90 * (0.2 + 0.8 * a / 90).
        /// For a rectangular duct pass <see cref="EquivalentDiameter"/>; velocity is then the round-equivalent velocity.
        /// shortcut: elbow K is one value per run, upgrade to per-fitting ASHRAE tables if fittings vary.
        /// </summary>
        public static PressureDropResult RunPressureDrop(
            IReadOnlyList<Vec3> pointsFeet, double flowM3s, double hydraulicDiameterM,
            Fluid fluid, double roughnessM, double elbowK90 = DefaultElbowK90)
        {
            if (pointsFeet == null) throw new ArgumentNullException(nameof(pointsFeet));

            double lengthFt = 0, kSum = 0;
            int elbows = 0;
            for (int i = 1; i < pointsFeet.Count; i++)
            {
                lengthFt += pointsFeet[i].DistanceTo(pointsFeet[i - 1]);
                if (i + 1 >= pointsFeet.Count) continue;

                Vec3 a = pointsFeet[i] - pointsFeet[i - 1];
                Vec3 b = pointsFeet[i + 1] - pointsFeet[i];
                double la = a.Length(), lb = b.Length();
                if (la < 1e-9 || lb < 1e-9) continue;
                double cos = Math.Max(-1.0, Math.Min(1.0, a.Dot(b) / (la * lb)));
                double angle = Math.Acos(cos) * 180.0 / Math.PI;
                if (angle < 1.0) continue;
                elbows++;
                kSum += elbowK90 * (0.2 + 0.8 * Math.Min(angle, 90.0) / 90.0);
            }

            double perM = FrictionPerMetre(flowM3s, hydraulicDiameterM, fluid, roughnessM, out double v, out double re, out double f);
            double lengthM = lengthFt * Units.MmPerFoot / 1000.0;
            return new PressureDropResult
            {
                StraightLengthM = lengthM,
                VelocityMs = v,
                Reynolds = re,
                FrictionFactor = f,
                FrictionPa = perM * lengthM,
                FittingPa = kSum * fluid.Density * v * v / 2.0,
                ElbowCount = elbows
            };
        }
    }
}
