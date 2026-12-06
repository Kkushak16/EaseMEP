using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Electrical;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;
using CoreUnits = SmartMepRouter.Core.Geometry.Units;

namespace SmartMepRouter.Revit.Services
{
    public sealed class HangerOptions
    {
        /// <summary>Distance from each end of a run to its first/last hanger.</summary>
        public double EndOffsetMm { get; set; } = 450;
        /// <summary>Rods longer than this are not placed (no structure close enough above).</summary>
        public double MaxRodMm { get; set; } = 3000;
        /// <summary>Optional override; 0 = use the standard spacing table.</summary>
        public double SpacingOverrideMm { get; set; }
    }

    public sealed class HangerReport
    {
        public int Placed { get; internal set; }
        public int RunsSupported { get; internal set; }
        public int AlreadySupported { get; internal set; }
        public int SkippedVertical { get; internal set; }
        public int NoStructure { get; internal set; }
        public List<string> Lines { get; } = new List<string>();
        public List<string> Warnings { get; } = new List<string>();
        public List<ElementId> CreatedIds { get; } = new List<ElementId>();
        /// <summary>Rod lengths (feet) of the placed hangers, for checks.</summary>
        public List<double> RodLengthsFeet { get; } = new List<double>();
    }

    /// <summary>
    /// Auto Hangers: places supports along horizontal ducts, pipes, cable trays and conduits at standard
    /// maximum spacing, with a hanger close to each end. The threaded rod runs up to the nearest floor, beam
    /// or roof found by a ray cast (host and linked models). Hangers are Generic Model DirectShapes named
    /// "EaseMEP Hanger" (Mark HGR-###, rod length and spacing rule in Comments). Runs that already carry
    /// EaseMEP hangers are skipped. Must run on the Revit API thread. Shows no UI.
    /// </summary>
    public static class HangerService
    {
        public const string HangerName = "EaseMEP Hanger";

        private static readonly double RodDiameter = CoreUnits.MmToFeet(10);
        private static readonly double BarSection = CoreUnits.MmToFeet(41);   // strut channel
        private static readonly double BarOverhang = CoreUnits.MmToFeet(75);

        public static HangerReport Place(Document doc, IList<MEPCurve> runs, HangerOptions options)
        {
            var report = new HangerReport();
            View3D? view = Find3DView(doc);
            ReferenceIntersector? ray = view == null ? null : new ReferenceIntersector(
                new ElementMulticategoryFilter(new[]
                {
                    BuiltInCategory.OST_Floors, BuiltInCategory.OST_StructuralFraming, BuiltInCategory.OST_Roofs,
                    BuiltInCategory.OST_StructuralFoundation
                }),
                FindReferenceTarget.Face, view)
            { FindReferencesInRevitLinks = true };
            if (ray == null) report.Warnings.Add("No usable 3D view (non-template, no section box): rods go to the level above instead of the structure.");

            List<XYZ> existing = ExistingHangerPoints(doc);
            double maxRod = CoreUnits.MmToFeet(options.MaxRodMm);

            var failures = new Creation.RoutingFailuresPreprocessor();
            using (var t = new Transaction(doc, "EaseMEP — Auto Hangers"))
            {
                FailureHandlingOptions fho = t.GetFailureHandlingOptions();
                fho.SetFailuresPreprocessor(failures);
                t.SetFailureHandlingOptions(fho);
                t.Start();
                int number = existing.Count;

                foreach (MEPCurve run in runs)
                {
                    if (!(run.Location is LocationCurve lc) || !(lc.Curve is Line line)) continue;
                    XYZ dir = line.Direction;
                    if (Math.Abs(dir.Z) > 0.05) { report.SkippedVertical++; continue; }

                    Section sec = Section.Of(run);
                    double spacing = MaxSpacing(run, sec, out string rule);
                    if (options.SpacingOverrideMm > 0)
                    {
                        spacing = CoreUnits.MmToFeet(options.SpacingOverrideMm);
                        rule = $"max {options.SpacingOverrideMm / 1000:F1} m (user)";
                    }
                    List<XYZ> points = Stations(line, spacing, CoreUnits.MmToFeet(options.EndOffsetMm));
                    if (points.Count == 0) continue;

                    // A run that already has EaseMEP hangers on its axis is skipped as a whole (re-run safe).
                    if (points.Any(p => existing.Any(e => Near(e, p, line, sec))))
                    {
                        report.AlreadySupported++;
                        continue;
                    }

                    int placedOnRun = 0;
                    foreach (XYZ p in points)
                    {
                        XYZ top = p + XYZ.BasisZ * sec.HalfHeight;
                        if (!TryFindStructure(doc, ray, top, maxRod, out double rod, out string what))
                        {
                            report.NoStructure++;
                            continue;
                        }

                        try
                        {
                            DirectShape h = CreateHanger(doc, p, dir, sec, rod);
                            number++;
                            string desc = $"{rule}; rod {CoreUnits.FeetToMm(rod):F0} mm to {what}; {run.Category?.Name} {run.Id}";
                            Set(h, BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS, desc);
                            Set(h, BuiltInParameter.ALL_MODEL_MARK, $"HGR-{number:000}");
                            report.CreatedIds.Add(h.Id);
                            report.RodLengthsFeet.Add(rod);
                            report.Placed++;
                            placedOnRun++;
                            existing.Add(p);
                            if (report.Lines.Count < 200) report.Lines.Add($"HGR-{number:000}: {desc}");
                        }
                        catch (Exception ex)
                        {
                            report.Warnings.Add($"Hanger on {run.Category?.Name} {run.Id} failed: {ex.Message}");
                        }
                    }
                    if (placedOnRun > 0) report.RunsSupported++;
                }

                if (report.Placed == 0) t.RollBack();
                else if (t.Commit() != TransactionStatus.Committed)
                {
                    report.Warnings.Add("Revit rejected the change: " + string.Join("; ", failures.ErrorDescriptions));
                    report.Placed = 0;
                    report.CreatedIds.Clear();
                }
            }
            return report;
        }

        // ── Spacing ───────────────────────────────────────────────────────────────────────────

        /// <summary>
        /// Maximum hanger spacing (feet). Pipes: MSS SP-58 / ASME B31.9 steel pipe, water service.
        /// Ducts: SMACNA (3.0 m, 2.4 m above 1500 mm). Cable tray 2.0 m. Conduit 3.0 m (NEC).
        /// Always confirm against the project specification.
        /// </summary>
        internal static double MaxSpacing(MEPCurve run, Section sec, out string rule)
        {
            double m;
            if (run is Pipe)
            {
                double dn = CoreUnits.FeetToMm(Param(run, BuiltInParameter.RBS_PIPE_DIAMETER_PARAM));
                m = dn <= 25 ? 2.1 : dn <= 50 ? 3.0 : dn <= 100 ? 3.7 : dn <= 150 ? 4.3 : 5.2;
                rule = $"DN{dn:F0} pipe, max {m:F1} m (MSS SP-58)";
            }
            else if (run is Duct)
            {
                m = CoreUnits.FeetToMm(sec.Width) > 1500 ? 2.4 : 3.0;
                rule = $"duct, max {m:F1} m (SMACNA)";
            }
            else if (run is CableTray)
            {
                m = 2.0;
                rule = "cable tray, max 2.0 m";
            }
            else
            {
                m = 3.0;
                rule = "conduit, max 3.0 m (NEC)";
            }
            return CoreUnits.MmToFeet(m * 1000);
        }

        /// <summary>Evenly spaced stations: one near each end, none further apart than <paramref name="spacing"/>.</summary>
        internal static List<XYZ> Stations(Line line, double spacing, double endOffset)
        {
            var result = new List<XYZ>();
            double len = line.Length;
            if (len < CoreUnits.MmToFeet(600)) return result; // short pieces are carried by their neighbours
            double e = Math.Min(endOffset, len / 4);
            double span = len - 2 * e;
            int intervals = Math.Max(1, (int)Math.Ceiling(span / spacing - 1e-9));
            XYZ a = line.GetEndPoint(0), d = line.Direction;
            for (int i = 0; i <= intervals; i++) result.Add(a + d * (e + span * i / intervals));
            return result;
        }

        // ── Structure above ───────────────────────────────────────────────────────────────────

        private static bool TryFindStructure(Document doc, ReferenceIntersector? ray, XYZ top, double maxRod, out double rod, out string what)
        {
            rod = 0; what = string.Empty;
            if (ray != null)
            {
                ReferenceWithContext? hit = ray.FindNearest(top, XYZ.BasisZ);
                if (hit == null || hit.Proximity > maxRod || hit.Proximity < CoreUnits.MmToFeet(20)) return false;
                rod = hit.Proximity;
                what = Describe(doc, hit.GetReference());
                return true;
            }

            // Fallback: the next level above.
            Level? above = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>()
                .Where(l => l.ProjectElevation > top.Z + CoreUnits.MmToFeet(20))
                .OrderBy(l => l.ProjectElevation).FirstOrDefault();
            if (above == null || above.ProjectElevation - top.Z > maxRod) return false;
            rod = above.ProjectElevation - top.Z;
            what = "level " + above.Name;
            return true;
        }

        private static string Describe(Document doc, Reference r)
        {
            Element? e = doc.GetElement(r.ElementId);
            if (e is RevitLinkInstance link && r.LinkedElementId != ElementId.InvalidElementId)
            {
                Element? le = link.GetLinkDocument()?.GetElement(r.LinkedElementId);
                return $"linked {le?.Category?.Name} {r.LinkedElementId}";
            }
            return $"{e?.Category?.Name} {e?.Id}";
        }

        private static View3D? Find3DView(Document doc)
        {
            var views = new FilteredElementCollector(doc).OfClass(typeof(View3D)).Cast<View3D>()
                .Where(v => !v.IsTemplate && !v.IsSectionBoxActive)
                .ToList();
            return views.FirstOrDefault(v => v.Name == "{3D}") ?? views.FirstOrDefault();
        }

        // ── Geometry ──────────────────────────────────────────────────────────────────────────

        internal sealed class Section
        {
            public double Width, HalfHeight;
            public bool Round;

            public static Section Of(MEPCurve run)
            {
                double ins = Param(run, BuiltInParameter.RBS_REFERENCE_INSULATION_THICKNESS);
                double d = Param(run, BuiltInParameter.RBS_PIPE_OUTER_DIAMETER);
                if (d <= 0) d = Param(run, BuiltInParameter.RBS_CURVE_DIAMETER_PARAM);
                if (d <= 0) d = Param(run, BuiltInParameter.RBS_CONDUIT_OUTER_DIAM_PARAM);
                if (d > 0) return new Section { Width = d + 2 * ins, HalfHeight = d / 2 + ins, Round = true };
                double w = Param(run, BuiltInParameter.RBS_CURVE_WIDTH_PARAM);
                double h = Param(run, BuiltInParameter.RBS_CURVE_HEIGHT_PARAM);
                return new Section { Width = Math.Max(w, CoreUnits.MmToFeet(50)) + 2 * ins, HalfHeight = Math.Max(h, CoreUnits.MmToFeet(50)) / 2 + ins };
            }
        }

        /// <summary>
        /// Trapeze: a strut bar under the run, one rod each side (pipes/conduit ≤ 100 mm get a single
        /// centre rod), rods up to the structure.
        /// </summary>
        private static DirectShape CreateHanger(Document doc, XYZ centre, XYZ dir, Section sec, double rod)
        {
            XYZ side = XYZ.BasisZ.CrossProduct(dir).Normalize();
            double barLen = sec.Width + 2 * BarOverhang;
            XYZ barTop = centre - XYZ.BasisZ * sec.HalfHeight;
            var solids = new List<GeometryObject>
            {
                Box(barTop - XYZ.BasisZ * BarSection / 2, side, dir, barLen, BarSection, BarSection)
            };

            double rodTop = sec.HalfHeight * 2 + rod;               // from bar top to structure
            bool single = sec.Round && CoreUnits.FeetToMm(sec.Width) <= 100;
            IEnumerable<double> offsets = single ? new[] { 0.0 } : new[] { -(sec.Width / 2 + BarOverhang / 2), sec.Width / 2 + BarOverhang / 2 };
            foreach (double o in offsets)
            {
                solids.Add(Rod(barTop + side * o, rodTop));
            }

            DirectShape ds = DirectShape.CreateElement(doc, new ElementId(BuiltInCategory.OST_GenericModel));
            ds.ApplicationId = "EaseMEP";
            ds.ApplicationDataId = "Hanger";
            ds.SetShape(solids);
            ds.SetName(HangerName);
            return ds;
        }

        private static Solid Box(XYZ centre, XYZ u, XYZ v, double lu, double lv, double h)
        {
            XYZ bottom = centre - XYZ.BasisZ * h / 2;
            XYZ hu = u * lu / 2, hv = v * lv / 2;
            XYZ[] c = { bottom - hu - hv, bottom + hu - hv, bottom + hu + hv, bottom - hu + hv };
            var loop = new CurveLoop();
            for (int i = 0; i < 4; i++) loop.Append(Line.CreateBound(c[i], c[(i + 1) % 4]));
            return GeometryCreationUtilities.CreateExtrusionGeometry(new[] { loop }, XYZ.BasisZ, h);
        }

        private static Solid Rod(XYZ foot, double length)
        {
            Plane plane = Plane.CreateByNormalAndOrigin(XYZ.BasisZ, foot);
            var loop = new CurveLoop();
            loop.Append(Arc.Create(plane, RodDiameter / 2, 0, Math.PI));
            loop.Append(Arc.Create(plane, RodDiameter / 2, Math.PI, 2 * Math.PI));
            return GeometryCreationUtilities.CreateExtrusionGeometry(new[] { loop }, XYZ.BasisZ, length);
        }

        // ── Helpers ───────────────────────────────────────────────────────────────────────────

        /// <summary>Station points of existing EaseMEP hangers (centre of the bar top, i.e. under the run axis).</summary>
        private static List<XYZ> ExistingHangerPoints(Document doc) =>
            new FilteredElementCollector(doc).OfClass(typeof(DirectShape)).WhereElementIsNotElementType()
                .Where(e => e.Name == HangerName)
                .Select(e => e.get_BoundingBox(null))
                .OfType<BoundingBoxXYZ>()
                .Select(bb => new XYZ((bb.Min.X + bb.Max.X) / 2, (bb.Min.Y + bb.Max.Y) / 2, bb.Min.Z))
                .ToList();

        /// <summary>True when an existing hanger (bar bottom point) sits under this run near station p.</summary>
        private static bool Near(XYZ hanger, XYZ p, Line line, Section sec)
        {
            XYZ d = hanger - p;
            double along = Math.Abs(d.DotProduct(line.Direction));
            XYZ lateral = d - line.Direction * d.DotProduct(line.Direction);
            double horizontal = Math.Sqrt(lateral.X * lateral.X + lateral.Y * lateral.Y);
            double below = p.Z - hanger.Z;
            return along < CoreUnits.MmToFeet(600) && horizontal < CoreUnits.MmToFeet(50) &&
                   below > 0 && below < sec.HalfHeight + BarSection + CoreUnits.MmToFeet(20);
        }

        private static double Param(Element e, BuiltInParameter bip)
        {
            Parameter? p = e.get_Parameter(bip);
            return p != null && p.HasValue && p.StorageType == StorageType.Double ? p.AsDouble() : 0.0;
        }

        private static void Set(Element e, BuiltInParameter bip, string value)
        {
            Parameter? p = e.get_Parameter(bip);
            if (p != null && !p.IsReadOnly) p.Set(value);
        }
    }
}
