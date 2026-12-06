using System;
using System.Collections.Generic;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using CoreUnits = SmartMepRouter.Core.Geometry.Units;

namespace SmartMepRouter.Revit.Commands
{
    /// <summary>
    /// Keep-Out Zone: drag a rectangle in a plan view to create a no-go volume (a Generic Model
    /// DirectShape named "EaseMEP Keep-Out") that the router treats as an obstacle — for future
    /// equipment, access/maintenance space, light fittings, ceiling bands reserved for another trade, etc.
    /// The zone spans from the view's level up to the next level (or 3 m). Delete it like any element.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    [Regeneration(RegenerationOption.Manual)]
    public class KeepOutZoneCommand : IExternalCommand
    {
        public const string ZoneName = "EaseMEP Keep-Out";

        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            UIDocument? uidoc = commandData.Application.ActiveUIDocument;
            if (uidoc == null) { message = "Open a project first."; return Result.Failed; }
            Document doc = uidoc.Document;

            if (!(doc.ActiveView is ViewPlan plan) || plan.GenLevel == null)
            {
                TaskDialog.Show(CommandHelpers.Title, "Open a floor or ceiling plan view, then run Keep-Out Zone and drag a rectangle.");
                return Result.Cancelled;
            }

            PickedBox box;
            try
            {
                box = uidoc.Selection.PickBox(PickBoxStyle.Directional, "Drag a rectangle for the keep-out zone");
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException)
            {
                return Result.Cancelled;
            }

            double x0 = Math.Min(box.Min.X, box.Max.X), x1 = Math.Max(box.Min.X, box.Max.X);
            double y0 = Math.Min(box.Min.Y, box.Max.Y), y1 = Math.Max(box.Min.Y, box.Max.Y);
            if (x1 - x0 < 0.1 || y1 - y0 < 0.1)
            {
                TaskDialog.Show(CommandHelpers.Title, "The rectangle is too small (minimum about 30 mm).");
                return Result.Cancelled;
            }

            double bottom = plan.GenLevel.ProjectElevation;
            double top = NextLevelElevation(doc, bottom) ?? bottom + CoreUnits.MmToFeet(3000);

            using (var t = new Transaction(doc, "EaseMEP — Keep-Out Zone"))
            {
                t.Start();
                var profile = new CurveLoop();
                var p0 = new XYZ(x0, y0, bottom);
                var p1 = new XYZ(x1, y0, bottom);
                var p2 = new XYZ(x1, y1, bottom);
                var p3 = new XYZ(x0, y1, bottom);
                profile.Append(Line.CreateBound(p0, p1));
                profile.Append(Line.CreateBound(p1, p2));
                profile.Append(Line.CreateBound(p2, p3));
                profile.Append(Line.CreateBound(p3, p0));

                Solid solid = GeometryCreationUtilities.CreateExtrusionGeometry(
                    new List<CurveLoop> { profile }, XYZ.BasisZ, top - bottom);

                DirectShape ds = DirectShape.CreateElement(doc, new ElementId(BuiltInCategory.OST_GenericModel));
                ds.SetShape(new List<GeometryObject> { solid });
                ds.Name = ZoneName;
                ds.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)?.Set("No-go zone for EaseMEP routing");
                t.Commit();
                uidoc.Selection.SetElementIds(new List<ElementId> { ds.Id });
            }

            return Result.Succeeded;
        }

        private static double? NextLevelElevation(Document doc, double elevation)
        {
            double? best = null;
            foreach (Level l in new FilteredElementCollector(doc).OfClass(typeof(Level)))
            {
                double e = l.ProjectElevation;
                if (e > elevation + 0.5 && (best == null || e < best)) best = e;
            }
            return best;
        }
    }
}
