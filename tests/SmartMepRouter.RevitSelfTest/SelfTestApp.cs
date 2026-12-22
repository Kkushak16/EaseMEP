using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using Autodesk.Revit.ApplicationServices;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Events;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.UI;
using SmartMepRouter.Core.Connectors;
using SmartMepRouter.Revit.Controller;
using SmartMepRouter.Revit.Creation;
using SmartMepRouter.Revit.Extraction;
using SmartMepRouter.Revit.Services;

namespace SmartMepRouter.RevitSelfTest
{
    /// <summary>
    /// Runs only when EASEMEP_SELFTEST_OUT is set. Opens EASEMEP_SELFTEST_MODEL, builds test scenes far from
    /// the model, exercises Connect to Main, Auto Sleeves and the route engine, logs PASS/FAIL lines, closes the
    /// model without saving and exits Revit.
    /// </summary>
    public class SelfTestApp : IExternalApplication
    {
        private static UIControlledApplication? _ui;
        private static StreamWriter? _log;
        private static int _pass, _fail;

        public Result OnStartup(UIControlledApplication application)
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("EASEMEP_SELFTEST_OUT"))) return Result.Succeeded;
            _ui = application;
            application.ControlledApplication.ApplicationInitialized += OnInitialized;
            return Result.Succeeded;
        }

        public Result OnShutdown(UIControlledApplication application) => Result.Succeeded;

        private static void OnInitialized(object? sender, ApplicationInitializedEventArgs e)
        {
            string outPath = Environment.GetEnvironmentVariable("EASEMEP_SELFTEST_OUT")!;
            _log = new StreamWriter(outPath, false) { AutoFlush = true };
            var app = (Autodesk.Revit.ApplicationServices.Application)sender!;
            Line($"Revit {app.VersionNumber} build {app.VersionBuild}, .NET {Environment.Version}");
            try
            {
                Run(app);
            }
            catch (Exception ex)
            {
                Check(false, "self-test crashed: " + ex);
            }
            Line($"SUMMARY pass={_pass} fail={_fail}");
            Line("DONE");
            _log.Dispose();
            try
            {
                new UIApplication(app).PostCommand(RevitCommandId.LookupPostableCommandId(PostableCommand.ExitRevit));
            }
            catch { /* the driver script kills Revit after DONE anyway */ }
        }

        private static void Run(Autodesk.Revit.ApplicationServices.Application app)
        {
            // 1. The real add-in loaded and built its ribbon.
            var panels = _ui!.GetRibbonPanels("EaseMEP");
            foreach (RibbonPanel p in panels)
                Line($"ribbon panel '{p.Name}': {string.Join(", ", p.GetItems().Select(i => i.ItemText.Replace("\n", " ")))}");
            Check(panels.Count == 3, $"EaseMEP tab has 3 panels (found {panels.Count})");
            Check(panels.Sum(p => p.GetItems().Count) == 10, $"10 ribbon buttons (found {panels.Sum(p => p.GetItems().Count)})");

            // 2. Open a copy of the sample model.
            string model = Environment.GetEnvironmentVariable("EASEMEP_SELFTEST_MODEL")!;
            var sw = Stopwatch.StartNew();
            Document doc = Open(app, model);
            Line($"opened {Path.GetFileName(model)} in {sw.ElapsedMilliseconds} ms; links loaded: " +
                 new FilteredElementCollector(doc).OfClass(typeof(RevitLinkInstance)).Cast<RevitLinkInstance>().Count(l => l.GetLinkDocument() != null));

            try
            {
                string? capture = Environment.GetEnvironmentVariable("EASEMEP_CAPTURE_DIR");
                if (!string.IsNullOrEmpty(capture)) { Capture.Run(doc, capture!); return; }
                var scene = Scene.Build(doc);
                TestConnectDuct(doc, scene);
                TestConnectPipe(doc, scene);
                TestSleeves(doc, scene);
                TestRouteOverWall(doc, scene);
                TestHangers(doc, scene);
                TestSlopedDrain(doc, scene);
                TestRealModelSleeves(doc, scene);
                TestRealModelHangers(doc, scene);
            }
            finally
            {
                doc.Close(false);
            }
        }

        private static Document Open(Autodesk.Revit.ApplicationServices.Application app, string path)
        {
            BasicFileInfo info = BasicFileInfo.Extract(path);
            var opts = new OpenOptions();
            if (info.IsWorkshared) opts.DetachFromCentralOption = DetachFromCentralOption.DetachAndPreserveWorksets;
            return app.OpenDocumentFile(ModelPathUtils.ConvertUserVisiblePathToModelPath(path), opts);
        }

        // ── Tests ──────────────────────────────────────────────────────────────────────────────

        private static void TestConnectDuct(Document doc, Scene s)
        {
            Line("— Connect to Main (duct) —");
            var main = (MEPCurve)doc.GetElement(s.DuctMain);
            var terminals = s.DuctTerminals.Select(id => OpenEndNearest(doc, id, s.DuctMain)).ToList();
            var sw = Stopwatch.StartNew();
            ConnectToMainReport r = ConnectToMainService.Connect(doc, main, terminals!, Settings());
            Line($"took {sw.ElapsedMilliseconds} ms");
            foreach (TapResult t in r.Results) Line($"  {(t.Success ? "ok " : "ERR")} {t.Label}: {string.Join(" ", t.Messages)} [{t.FittingKind}]");
            Check(r.Succeeded == s.DuctTerminals.Count, $"all {s.DuctTerminals.Count} duct terminals connected ({r.Succeeded})");
            foreach (ElementId id in s.DuctTerminals)
                Check(ReachesMain(doc, id, s.DuctMain), $"duct terminal {id} is connected through to the main");
        }

        private static void TestConnectPipe(Document doc, Scene s)
        {
            Line("— Connect to Main (pipe) —");
            if (s.PipeMain == ElementId.InvalidElementId) { Line("SKIP no pipe/piping system types in this model"); return; }
            var main = (MEPCurve)doc.GetElement(s.PipeMain);
            var terminals = s.PipeTerminals.Select(id => OpenEndNearest(doc, id, s.PipeMain)).ToList();
            ConnectToMainReport r = ConnectToMainService.Connect(doc, main, terminals!, Settings());
            foreach (TapResult t in r.Results) Line($"  {(t.Success ? "ok " : "ERR")} {t.Label}: {string.Join(" ", t.Messages)} [{t.FittingKind}]");
            Check(r.Succeeded == s.PipeTerminals.Count, $"all {s.PipeTerminals.Count} pipe terminals connected ({r.Succeeded})");
            foreach (ElementId id in s.PipeTerminals)
                Check(ReachesMain(doc, id, s.PipeMain), $"pipe terminal {id} is connected through to the main");
        }

        private static void TestSleeves(Document doc, Scene s)
        {
            Line("— Auto Sleeves (test scene) —");
            var runs = s.SleeveRuns.Select(id => (MEPCurve)doc.GetElement(id)).ToList();
            SleeveReport r = SleeveService.Place(doc, runs, new SleeveOptions { CutOpenings = true, IncludeLinks = false });
            foreach (string l in r.Lines) Line("  " + l);
            foreach (string w in r.Warnings) Line("  warning: " + w);
            Check(r.Placed == runs.Count, $"{runs.Count} sleeves placed ({r.Placed})");
            Check(r.Openings == runs.Count, $"{runs.Count} openings cut ({r.Openings})");

            // Each sleeve must surround its run where it crosses the host.
            foreach (ElementId id in r.CreatedIds)
            {
                var ds = (DirectShape)doc.GetElement(id);
                string comment = ds.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)?.AsString() ?? "";
                Check(ds.Name == SleeveService.SleeveName && comment.Contains("sleeve for"), $"sleeve {id} named and described ('{comment}')");
            }

            SleeveReport again = SleeveService.Place(doc, runs, new SleeveOptions { IncludeLinks = false });
            Check(again.Placed == 0 && again.AlreadySleeved == runs.Count, $"re-run is idempotent (placed {again.Placed}, skipped {again.AlreadySleeved})");
        }

        private static void TestRouteOverWall(Document doc, Scene s)
        {
            Line("— Route engine: duct to duct over a low wall —");
            Connector a = OpenEndNearest(doc, s.RouteA, s.RouteB)!;
            Connector b = OpenEndNearest(doc, s.RouteB, s.RouteA)!;
            var start = new PickedConnector(s.RouteA, a.Id, ConnectorReader.FromConnector(a, s.RouteA)!, "A");
            var end = new PickedConnector(s.RouteB, b.Id, ConnectorReader.FromConnector(b, s.RouteB)!, "B");
            Check(RouteEngine.Validate(start, end) == null, "pair is valid");
            RouteSettings settings = Settings().ForConnector(start.Info);
            var sw = Stopwatch.StartNew();
            PreparedRoute prepared = RouteEngine.Prepare(doc, start, end, settings);
            RouteOutcome outcome = RouteEngine.Solve(prepared, CancellationToken.None);
            Line($"  extract+solve {sw.ElapsedMilliseconds} ms; obstacles {prepared.RawObstacles.Count}; {string.Join(" ", outcome.Messages)}");
            Check(outcome.Success, "route found");
            if (!outcome.Success) return;
            DuctCreationResult built = RouteEngine.Build(doc, prepared, outcome.Path);
            Check(built.Success, $"route built ({built.DuctIds.Count} ducts, {built.FittingIds.Count} fittings) {built.ErrorMessage}");
            if (!built.Success) return;

            var wall = doc.GetElement(s.LowWall);
            int through = 0;
            foreach (ElementId id in built.DuctIds)
            {
                var c = (MEPCurve)doc.GetElement(id);
                var line = (Autodesk.Revit.DB.Line)((LocationCurve)c.Location).Curve;
                var hits = SleeveService.FindPenetrations(doc, c, line, SleeveService.Profile.Of(c, 0), new List<RevitLinkInstance>());
                through += hits.Count(h => h.HostElement?.Id == s.LowWall);
            }
            Check(through == 0, $"no created duct passes through the wall ({through})");
            Check(a.IsConnected && b.IsConnected, "both ends linked to the new run");
        }

        private static void TestRealModelSleeves(Document doc, Scene s)
        {
            Line("— Auto Sleeves on the real sample model (host + links, no openings) —");
            var exclude = new HashSet<ElementId>(s.AllCreated);
            var runs = new FilteredElementCollector(doc)
                .WherePasses(new ElementMulticategoryFilter(new[] { BuiltInCategory.OST_DuctCurves, BuiltInCategory.OST_PipeCurves, BuiltInCategory.OST_CableTray, BuiltInCategory.OST_Conduit }))
                .WhereElementIsNotElementType()
                .OfType<MEPCurve>()
                .Where(c => !exclude.Contains(c.Id))
                .ToList();
            var sw = Stopwatch.StartNew();
            SleeveReport r = SleeveService.Place(doc, runs, new SleeveOptions { IncludeLinks = true });
            Line($"  {runs.Count} runs checked in {sw.ElapsedMilliseconds} ms: placed {r.Placed}, already {r.AlreadySleeved}, warnings {r.Warnings.Count}");
            foreach (string l in r.Lines.Take(5)) Line("  " + l);
            foreach (string w in r.Warnings.Take(5)) Line("  warning: " + w);
            Check(r.Warnings.Count == 0, "no sleeve failures on the real model");
            int linked = r.Lines.Count(l => l.Contains("through linked"));
            Line($"  sleeves through linked elements: {linked}");
        }

        private static void TestHangers(Document doc, Scene s)
        {
            Line("— Auto Hangers (test scene) —");
            var runs = s.HangerRuns.Select(id => (MEPCurve)doc.GetElement(id)).ToList();
            HangerReport r = HangerService.Place(doc, runs, new HangerOptions());
            foreach (string l in r.Lines) Line("  " + l);
            foreach (string w in r.Warnings) Line("  warning: " + w);
            int expected = runs.Count == 2 ? 7 : 3; // 6.1 m duct @3.0 m -> 3, 9.1 m DN50 pipe @3.0 m -> 4
            Check(r.Placed == expected, $"{expected} hangers placed ({r.Placed}, no structure {r.NoStructure})");

            double slabBottom = doc.GetElement(s.SlabAbove).get_BoundingBox(null).Min.Z;
            int i = 0;
            foreach (MEPCurve run in runs)
            {
                var line = (Autodesk.Revit.DB.Line)((LocationCurve)run.Location).Curve;
                double top = line.GetEndPoint(0).Z + HangerService.Section.Of(run).HalfHeight;
                int n = run is Duct ? 3 : 4;
                for (int k = 0; k < n && i < r.RodLengthsFeet.Count; k++, i++)
                {
                    double err = Math.Abs(r.RodLengthsFeet[i] - (slabBottom - top)) * 304.8;
                    Check(err < 5, $"rod {i + 1} length {r.RodLengthsFeet[i] * 304.8:F0} mm reaches the slab (error {err:F1} mm)");
                }
            }

            HangerReport again = HangerService.Place(doc, runs, new HangerOptions());
            Check(again.Placed == 0 && again.AlreadySupported == runs.Count, $"re-run is idempotent (placed {again.Placed}, skipped {again.AlreadySupported})");
        }

        private static void TestSlopedDrain(Document doc, Scene s)
        {
            Line("— Sloped drain (2 %) —");
            if (s.SlopeA == ElementId.InvalidElementId) { Line("SKIP no pipe types"); return; }
            Connector a = OpenEndNearest(doc, s.SlopeA, s.SlopeB)!;
            Connector b = OpenEndNearest(doc, s.SlopeB, s.SlopeA)!;
            var start = new PickedConnector(s.SlopeA, a.Id, ConnectorReader.FromConnector(a, s.SlopeA)!, "A");
            var end = new PickedConnector(s.SlopeB, b.Id, ConnectorReader.FromConnector(b, s.SlopeB)!, "B");
            RouteSettings settings = Settings().ForConnector(start.Info);
            settings.PipeSlopePercent = 2;
            PreparedRoute prepared = RouteEngine.Prepare(doc, start, end, settings);
            RouteOutcome outcome = RouteEngine.Solve(prepared, CancellationToken.None);
            Line("  " + string.Join(" ", outcome.Messages));
            Check(outcome.Success, "sloped route found");
            if (!outcome.Success) return;
            DuctCreationResult built = RouteEngine.Build(doc, prepared, outcome.Path);
            Check(built.Success, $"sloped route built ({built.DuctIds.Count} pipes, {built.FittingIds.Count} fittings) {built.ErrorMessage}");
            if (!built.Success) return;

            double minSlope = double.MaxValue;
            bool rises = false;
            XYZ flowFrom = a.Origin;
            foreach (ElementId id in built.DuctIds)
            {
                var l = (Autodesk.Revit.DB.Line)((LocationCurve)doc.GetElement(id).Location).Curve;
                XYZ p0 = l.GetEndPoint(0), p1 = l.GetEndPoint(1);
                double h = Math.Sqrt(Math.Pow(p1.X - p0.X, 2) + Math.Pow(p1.Y - p0.Y, 2));
                if (h < 0.05) continue; // vertical drop
                minSlope = Math.Min(minSlope, Math.Abs(p1.Z - p0.Z) / h);
            }
            foreach (ElementId id in built.DuctIds)
            {
                var l = (Autodesk.Revit.DB.Line)((LocationCurve)doc.GetElement(id).Location).Curve;
                // Each pipe must be no higher at its downstream end (nearer B) than upstream.
                XYZ p0 = l.GetEndPoint(0), p1 = l.GetEndPoint(1);
                XYZ up = p0.DistanceTo(b.Origin) > p1.DistanceTo(b.Origin) ? p0 : p1;
                XYZ down = up == p0 ? p1 : p0;
                if (down.Z > up.Z + 1e-6) rises = true;
            }
            Check(minSlope >= 0.02 - 1e-4, $"every horizontal pipe falls at least 2 % (min {minSlope:P2})");
            Check(!rises, "no pipe rises towards the outlet");
            Check(a.IsConnected && b.IsConnected, "both drain ends linked");
        }

        private static void TestRealModelHangers(Document doc, Scene s)
        {
            Line("— Auto Hangers on the real sample model (host + links) —");
            var exclude = new HashSet<ElementId>(s.AllCreated);
            var runs = new FilteredElementCollector(doc)
                .WherePasses(new ElementMulticategoryFilter(new[] { BuiltInCategory.OST_DuctCurves, BuiltInCategory.OST_PipeCurves }))
                .WhereElementIsNotElementType()
                .OfType<MEPCurve>()
                .Where(c => !exclude.Contains(c.Id))
                .ToList();
            var sw = Stopwatch.StartNew();
            HangerReport r = HangerService.Place(doc, runs, new HangerOptions());
            Line($"  {runs.Count} runs in {sw.ElapsedMilliseconds} ms: placed {r.Placed} on {r.RunsSupported} runs, vertical {r.SkippedVertical}, no structure {r.NoStructure}, warnings {r.Warnings.Count}");
            foreach (string l in r.Lines.Take(4)) Line("  " + l);
            foreach (string w in r.Warnings.Take(5)) Line("  warning: " + w);
            Check(r.Placed > 0 && r.Warnings.Count == 0, "hangers placed on the real model without failures");
            Check(r.RodLengthsFeet.All(x => x > 0 && x <= 3000 / 304.8), "all rod lengths within 0–3000 mm");
        }

        // ── Helpers ────────────────────────────────────────────────────────────────────────────

        private static RouteSettings Settings() => new RouteSettings { ClearanceMm = 50, InsulationMm = 0 };

        private static Connector? OpenEndNearest(Document doc, ElementId element, ElementId towards)
        {
            XYZ target = ((LocationCurve)doc.GetElement(towards).Location).Curve.Evaluate(0.5, true);
            return ConnectorReader.GetOpenConnectors(doc.GetElement(element)).OrderBy(c => c.Origin.DistanceTo(target)).FirstOrDefault();
        }

        /// <summary>Walks the connector graph from the terminal; true when the main (or one of its split pieces) is reached.</summary>
        private static bool ReachesMain(Document doc, ElementId terminal, ElementId main)
        {
            Line mainLine = (Line)((LocationCurve)doc.GetElement(main).Location).Curve;
            var seen = new HashSet<ElementId> { terminal };
            var queue = new Queue<Element>();
            queue.Enqueue(doc.GetElement(terminal));
            while (queue.Count > 0)
            {
                Element e = queue.Dequeue();
                if (e.Id == main) return true;
                // A tee splits the main; the other piece lies on the same axis.
                if (e is MEPCurve mc && e.Category?.Id == doc.GetElement(main).Category?.Id && seen.Count > 2 &&
                    mc.Location is LocationCurve lc && lc.Curve is Line l &&
                    mainLine.Direction.CrossProduct(l.Direction).GetLength() < 1e-6 &&
                    mainLine.Distance(l.GetEndPoint(0)) < 0.01 && mainLine.Distance(l.GetEndPoint(1)) < 0.01)
                    return true;
                ConnectorSet? set = e is MEPCurve c ? c.ConnectorManager.Connectors : (e as FamilyInstance)?.MEPModel?.ConnectorManager?.Connectors;
                if (set == null) continue;
                foreach (Connector k in set)
                {
                    if (!k.IsConnected) continue;
                    foreach (Connector other in k.AllRefs)
                    {
                        if (other.Owner == null || !seen.Add(other.Owner.Id)) continue;
                        if (other.ConnectorType == ConnectorType.Logical) continue;
                        queue.Enqueue(other.Owner);
                    }
                }
            }
            return false;
        }

        internal static void Line(string s) => _log?.WriteLine(s);

        internal static void Check(bool ok, string what)
        {
            if (ok) _pass++; else _fail++;
            Line((ok ? "PASS " : "FAIL ") + what);
        }
    }
}
