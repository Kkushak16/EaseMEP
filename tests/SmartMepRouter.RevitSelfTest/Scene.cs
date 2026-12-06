using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;
using SmartMepRouter.Revit.Creation;

namespace SmartMepRouter.RevitSelfTest
{
    /// <summary>Test geometry built in empty space next to the sample model. All sizes in feet unless noted.</summary>
    internal sealed class Scene
    {
        public ElementId DuctMain = ElementId.InvalidElementId;
        public List<ElementId> DuctTerminals = new List<ElementId>();
        public ElementId PipeMain = ElementId.InvalidElementId;
        public List<ElementId> PipeTerminals = new List<ElementId>();
        public List<ElementId> SleeveRuns = new List<ElementId>();
        public ElementId RouteA = ElementId.InvalidElementId, RouteB = ElementId.InvalidElementId, LowWall = ElementId.InvalidElementId;
        public List<ElementId> AllCreated = new List<ElementId>();
        public ElementId SlabAbove = ElementId.InvalidElementId;
        public List<ElementId> HangerRuns = new List<ElementId>();
        public ElementId SlopeA = ElementId.InvalidElementId, SlopeB = ElementId.InvalidElementId;

        private static double Mm(double mm) => mm / 304.8;

        public static Scene Build(Document doc)
        {
            var s = new Scene();
            Level level = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().OrderBy(l => l.ProjectElevation).First();
            double z0 = level.ProjectElevation;

            // Empty space: 300 ft beyond the model's extents in +X.
            double maxX = 0, minY = 0;
            foreach (Element e in new FilteredElementCollector(doc).WhereElementIsNotElementType().WhereElementIsViewIndependent())
            {
                BoundingBoxXYZ? bb = e.get_BoundingBox(null);
                if (bb == null || bb.Max.X > 1e5 || bb.Min.Y < -1e5) continue;
                maxX = Math.Max(maxX, bb.Max.X);
                minY = Math.Min(minY, bb.Min.Y);
            }
            XYZ o = new XYZ(maxX + 300, minY, z0);
            SelfTestApp.Line($"scene origin {o.X:F0},{o.Y:F0},{o.Z:F1} ft on level '{level.Name}'");

            ElementId supply = new FilteredElementCollector(doc).OfClass(typeof(MechanicalSystemType)).Cast<MechanicalSystemType>()
                .Where(t => t.SystemClassification == MEPSystemClassification.SupplyAir).Select(t => t.Id).FirstOrDefault()
                ?? new FilteredElementCollector(doc).OfClass(typeof(MechanicalSystemType)).FirstElementId();
            ElementId rectType = DuctSystemResolver.ResolveDuctType(doc, SmartMepRouter.Core.Connectors.ConnectorShape.Rectangular);
            ElementId roundType = DuctSystemResolver.ResolveDuctType(doc, SmartMepRouter.Core.Connectors.ConnectorShape.Round);
            ElementId pipeType = new FilteredElementCollector(doc).OfClass(typeof(PipeType)).FirstElementId();
            ElementId pipeSys = new FilteredElementCollector(doc).OfClass(typeof(PipingSystemType)).Cast<PipingSystemType>()
                .OrderBy(t => t.SystemClassification == MEPSystemClassification.SupplyHydronic ? 0 : 1).Select(t => t.Id).FirstOrDefault()
                ?? ElementId.InvalidElementId;
            ElementId wallType = new FilteredElementCollector(doc).OfClass(typeof(WallType)).Cast<WallType>()
                .Where(w => w.Kind == WallKind.Basic).OrderByDescending(w => w.Width).Select(w => w.Id).First();
            ElementId floorType = new FilteredElementCollector(doc).OfClass(typeof(FloorType)).Cast<FloorType>()
                .Where(f => !f.IsFoundationSlab).Select(f => f.Id).First();
            SelfTestApp.Line($"types: supply={supply} rect={rectType} round={roundType} pipe={pipeType} pipeSys={pipeSys} wall={wallType} floor={floorType}");

            var failures = new RoutingFailuresPreprocessor();
            using (var t = new Transaction(doc, "EaseMEP self-test scene"))
            {
                FailureHandlingOptions fho = t.GetFailureHandlingOptions();
                fho.SetFailuresPreprocessor(failures);
                t.SetFailureHandlingOptions(fho);
                t.Start();

                XYZ P(double x, double y, double z) => o + new XYZ(x, y, z);
                ElementId Rect(XYZ a, XYZ b, double wMm, double hMm)
                {
                    Duct d = Duct.Create(doc, supply, rectType, level.Id, a, b);
                    d.get_Parameter(BuiltInParameter.RBS_CURVE_WIDTH_PARAM).Set(Mm(wMm));
                    d.get_Parameter(BuiltInParameter.RBS_CURVE_HEIGHT_PARAM).Set(Mm(hMm));
                    s.AllCreated.Add(d.Id);
                    return d.Id;
                }
                ElementId Round(XYZ a, XYZ b, double dMm)
                {
                    Duct d = Duct.Create(doc, supply, roundType, level.Id, a, b);
                    d.get_Parameter(BuiltInParameter.RBS_CURVE_DIAMETER_PARAM).Set(Mm(dMm));
                    s.AllCreated.Add(d.Id);
                    return d.Id;
                }
                ElementId PipeRun(XYZ a, XYZ b, double dMm)
                {
                    Pipe p = Pipe.Create(doc, pipeSys, pipeType, level.Id, a, b);
                    p.get_Parameter(BuiltInParameter.RBS_PIPE_DIAMETER_PARAM).Set(Mm(dMm));
                    s.AllCreated.Add(p.Id);
                    return p.Id;
                }

                // Connect to Main — duct: main 600x400 at 12 ft; a stub straight below, one offset sideways,
                // one round horizontal stub pointing at the main.
                s.DuctMain = Rect(P(0, 0, 12), P(60, 0, 12), 600, 400);
                s.DuctTerminals.Add(Rect(P(10, 0, 4), P(10, 0, 6), 300, 200));
                s.DuctTerminals.Add(Rect(P(25, 8, 4), P(25, 8, 6), 300, 200));
                s.DuctTerminals.Add(Round(P(45, -10, 12), P(45, -7, 12), 250));

                // Connect to Main — pipe.
                if (pipeType != ElementId.InvalidElementId && pipeSys != ElementId.InvalidElementId)
                {
                    s.PipeMain = PipeRun(P(0, 40, 10), P(50, 40, 10), 100);
                    s.PipeTerminals.Add(PipeRun(P(12, 40, 3), P(12, 40, 5), 25));
                    s.PipeTerminals.Add(PipeRun(P(30, 45, 3), P(30, 45, 5), 32));
                }

                // Auto Sleeves: a wall crossed by a duct and a pipe, a floor crossed by a vertical round duct.
                Wall w = Wall.Create(doc, Line.CreateBound(P(70, -20, 0), P(70, 20, 0)), wallType, level.Id, 15, 0, false, false);
                s.AllCreated.Add(w.Id);
                s.SleeveRuns.Add(Rect(P(65, 10, 8), P(75, 10, 8), 400, 300));
                if (s.PipeMain != ElementId.InvalidElementId) s.SleeveRuns.Add(PipeRun(P(65, 14, 6), P(75, 14, 6), 80));
                var loop = CurveLoop.Create(new List<Curve>
                {
                    Line.CreateBound(P(80, -10, 0), P(100, -10, 0)), Line.CreateBound(P(100, -10, 0), P(100, 10, 0)),
                    Line.CreateBound(P(100, 10, 0), P(80, 10, 0)), Line.CreateBound(P(80, 10, 0), P(80, -10, 0))
                });
                Floor f = Floor.Create(doc, new List<CurveLoop> { loop }, floorType, level.Id);
                s.AllCreated.Add(f.Id);
                s.SleeveRuns.Add(Round(P(90, 0, -3), P(90, 0, 5), 300));

                // Route engine: two duct stubs facing each other across a 6 ft high wall.
                Wall low = Wall.Create(doc, Line.CreateBound(P(110, -10, 0), P(110, 10, 0)), wallType, level.Id, 6, 0, false, false);
                s.LowWall = low.Id;
                s.AllCreated.Add(low.Id);
                s.RouteA = Rect(P(100, 0, 3), P(105, 0, 3), 300, 200);
                s.RouteB = Rect(P(120, 0, 3), P(115, 0, 3), 300, 200);

                // Auto Hangers: a 16 ft slab over a duct and a pipe.
                var slabLoop = CurveLoop.Create(new List<Curve>
                {
                    Line.CreateBound(P(-5, -25, 0), P(60, -25, 0)), Line.CreateBound(P(60, -25, 0), P(60, -10, 0)),
                    Line.CreateBound(P(60, -10, 0), P(-5, -10, 0)), Line.CreateBound(P(-5, -10, 0), P(-5, -25, 0))
                });
                Floor slab = Floor.Create(doc, new List<CurveLoop> { slabLoop }, floorType, level.Id);
                slab.get_Parameter(BuiltInParameter.FLOOR_HEIGHTABOVELEVEL_PARAM).Set(16.0);
                s.SlabAbove = slab.Id;
                s.AllCreated.Add(slab.Id);
                s.HangerRuns.Add(Rect(P(0, -15, 12), P(20, -15, 12), 600, 300));
                if (s.PipeMain != ElementId.InvalidElementId) s.HangerRuns.Add(PipeRun(P(0, -18, 11), P(30, -18, 11), 50));

                // Sloped drain: high stub facing +X, low stub 3 ft down facing -X, offset sideways.
                if (s.PipeMain != ElementId.InvalidElementId)
                {
                    s.SlopeA = PipeRun(P(130, 0, 6), P(132, 0, 6), 100);
                    s.SlopeB = PipeRun(P(160, 10, 3), P(158, 10, 3), 100);
                }

                TransactionStatus st = t.Commit();
                SelfTestApp.Check(st == TransactionStatus.Committed, $"test scene built ({s.AllCreated.Count} elements) {string.Join("; ", failures.ErrorDescriptions)}");
            }
            return s;
        }
    }
}
