using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using SmartMepRouter.Core.Geometry;
using SmartMepRouter.Core.Spatial;
using SmartMepRouter.Revit.Extraction;

namespace SmartMepRouter.Revit.Commands
{
    /// <summary>
    /// Clash Check: tests ducts, pipes, cable trays and conduits (the current selection, or everything
    /// visible in the active view) against structure in the host and loaded links.
    /// Hard clashes = columns and beams. Penetrations = walls and floors (need sleeves / openings).
    /// Clashing runs are selected so the user can fix them or re-route them with Smart Route.
    /// </summary>
    [Transaction(TransactionMode.ReadOnly)]
    [Regeneration(RegenerationOption.Manual)]
    public class ClashCheckCommand : IExternalCommand
    {
        private static readonly BuiltInCategory[] RunCategories =
        {
            BuiltInCategory.OST_DuctCurves, BuiltInCategory.OST_PipeCurves,
            BuiltInCategory.OST_CableTray, BuiltInCategory.OST_Conduit
        };

        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            UIDocument? uidoc = commandData.Application.ActiveUIDocument;
            if (uidoc == null) { message = "Open a project first."; return Result.Failed; }
            Document doc = uidoc.Document;

            List<MEPCurve> runs = CollectRuns(uidoc);
            if (runs.Count == 0)
            {
                TaskDialog.Show(CommandHelpers.Title, "No ducts, pipes, cable trays or conduits in the selection or the active view.");
                return Result.Cancelled;
            }

            // One extraction over the bounding box of all runs, without inflation; each run then inflates
            // only its candidate obstacles by its own half-size.
            GetExtent(runs, out XYZ min, out XYZ max);
            var structure = Extract(doc, min, max, columnsAndBeams: true);
            var envelope = Extract(doc, min, max, columnsAndBeams: false);
            SpatialHash3D<IObstacle> structureIndex = CollisionVerifier.BuildSpatialIndex(structure.Obstacles);
            SpatialHash3D<IObstacle> envelopeIndex = CollisionVerifier.BuildSpatialIndex(envelope.Obstacles);

            var hard = new List<string>();
            var penetrations = new List<string>();
            var clashing = new HashSet<ElementId>();
            var candidates = new HashSet<IObstacle>();

            foreach (MEPCurve run in runs)
            {
                if (!(run.Location is LocationCurve lc)) continue;
                Vec3 a = lc.Curve.GetEndPoint(0).ToVec3();
                Vec3 b = lc.Curve.GetEndPoint(1).ToVec3();
                double half = HalfSize(run);

                foreach (IObstacle hit in Hits(structureIndex, a, b, half, candidates))
                {
                    hard.Add($"{run.Category?.Name} {run.Id} ✕ {Describe(doc, hit.Id)}");
                    clashing.Add(run.Id);
                }
                foreach (IObstacle hit in Hits(envelopeIndex, a, b, half, candidates))
                {
                    penetrations.Add($"{run.Category?.Name} {run.Id} through {Describe(doc, hit.Id)}");
                }
            }

            if (clashing.Count > 0) uidoc.Selection.SetElementIds(clashing.ToList());

            var lines = new List<string>
            {
                $"Checked {runs.Count} run(s) against {structure.Obstacles.Count} structural and {envelope.Obstacles.Count} wall/floor elements (host + links).",
                string.Empty,
                $"HARD CLASHES with columns / beams: {hard.Count}" + (clashing.Count > 0 ? " (clashing runs are selected)" : "")
            };
            lines.AddRange(hard.Take(25).Select(h => "  • " + h));
            if (hard.Count > 25) lines.Add($"  … and {hard.Count - 25} more");
            lines.Add(string.Empty);
            lines.Add($"PENETRATIONS through walls / floors (sleeve or opening needed): {penetrations.Count}");
            lines.AddRange(penetrations.Take(15).Select(p => "  • " + p));
            if (penetrations.Count > 15) lines.Add($"  … and {penetrations.Count - 15} more");
            if (penetrations.Count > 0) lines.Add("  → Run Auto Sleeves to place sleeves at these penetrations.");
            foreach (string w in structure.Warnings.Concat(envelope.Warnings).Distinct()) lines.Add("Warning: " + w);

            CommandHelpers.Report(hard.Count == 0 ? "No hard clashes found" : $"{hard.Count} hard clash(es) found", lines);
            return Result.Succeeded;
        }

        private static List<MEPCurve> CollectRuns(UIDocument uidoc)
        {
            Document doc = uidoc.Document;
            var selected = uidoc.Selection.GetElementIds()
                .Select(doc.GetElement)
                .OfType<MEPCurve>()
                .ToList();
            if (selected.Count > 0) return selected;

            View view = doc.ActiveView;
            return new FilteredElementCollector(doc, view.Id)
                .WherePasses(new ElementMulticategoryFilter(RunCategories))
                .WhereElementIsNotElementType()
                .OfType<MEPCurve>()
                .ToList();
        }

        private static ExtractionResult Extract(Document doc, XYZ min, XYZ max, bool columnsAndBeams)
        {
            var options = new ExtractionOptions
            {
                IncludeStructuralColumns = columnsAndBeams,
                IncludeStructuralFraming = columnsAndBeams,
                IncludeWalls = !columnsAndBeams,
                IncludeFloors = !columnsAndBeams,
                IncludeCeilings = false,
                IncludeDucts = false,
                IncludePipes = false,
                IncludeExistingMep = false,
                IncludeGenericModels = false,
                IncludeLinkedModels = true,
                ClearanceFeet = 0,
                InsulationFeet = 0,
                DuctWidthFeet = 0,
                DuctHeightFeet = 0,
                DiameterFeet = 0,
                CorridorMarginFeet = 3.0
            };
            return ObstacleExtractor.Extract(doc, min, max, options);
        }

        private static IEnumerable<IObstacle> Hits(SpatialHash3D<IObstacle> index, Vec3 a, Vec3 b, double half, HashSet<IObstacle> scratch)
        {
            scratch.Clear();
            index.QuerySegment(a, b, scratch, half);
            foreach (IObstacle o in scratch)
            {
                // Bounding boxes are conservative, so require the run's centre line to come within the
                // obstacle inflated by half the run size; a small negative tolerance avoids flagging runs
                // that merely touch a face.
                if (o.Inflate(Math.Max(0.0, half - 0.01)).IntersectsSegment(a, b)) yield return o;
            }
        }

        private static double HalfSize(MEPCurve c)
        {
            try
            {
                double d = c.Diameter;
                if (d > 0) return d / 2;
            }
            catch (Autodesk.Revit.Exceptions.InvalidOperationException) { }
            try
            {
                return Math.Max(c.Width, c.Height) / 2;
            }
            catch (Autodesk.Revit.Exceptions.InvalidOperationException)
            {
                return 0.1;
            }
        }

        private static void GetExtent(IEnumerable<MEPCurve> runs, out XYZ min, out XYZ max)
        {
            double x0 = double.MaxValue, y0 = double.MaxValue, z0 = double.MaxValue;
            double x1 = double.MinValue, y1 = double.MinValue, z1 = double.MinValue;
            foreach (MEPCurve r in runs)
            {
                BoundingBoxXYZ? bb = r.get_BoundingBox(null);
                if (bb == null) continue;
                x0 = Math.Min(x0, bb.Min.X); y0 = Math.Min(y0, bb.Min.Y); z0 = Math.Min(z0, bb.Min.Z);
                x1 = Math.Max(x1, bb.Max.X); y1 = Math.Max(y1, bb.Max.Y); z1 = Math.Max(z1, bb.Max.Z);
            }
            min = new XYZ(x0, y0, z0);
            max = new XYZ(x1, y1, z1);
        }

        /// <summary>"host_123" → "Structural Columns 123 (W12x26)"; link ids are shown as-is.</summary>
        private static string Describe(Document doc, string obstacleId)
        {
            List<ElementId> ids = Services.RouteEngine.ParseHostIds(new[] { obstacleId });
            if (ids.Count == 1 && doc.GetElement(ids[0]) is Element e)
                return $"{e.Category?.Name} {e.Id} ({e.Name})";
            return obstacleId.StartsWith("link_", StringComparison.Ordinal) ? "linked element " + obstacleId.Substring(5) : obstacleId;
        }
    }
}
