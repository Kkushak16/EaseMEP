using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.UI;
using SmartMepRouter.Core.Geometry;
using SmartMepRouter.Revit.Controller;
using SmartMepRouter.Revit.Creation;
using SmartMepRouter.Revit.Extraction;
using SmartMepRouter.Revit.Preview;
using SmartMepRouter.Revit.Services;

namespace SmartMepRouter.RevitSelfTest
{
    /// <summary>
    /// Demo-footage capture (runs when EASEMEP_CAPTURE_DIR is set). On the temp copy of the sample model:
    /// picks an existing duct, drops a Keep-Out Zone across it (a real clash), deletes the duct and lets the
    /// real route engine re-connect the two open fittings around the zone. Each state is exported with
    /// Revit's own ExportImage from one fixed 3D camera, so the stills line up for cross-fades.
    /// The model is closed without saving by the caller.
    /// </summary>
    internal static class Capture
    {
        private static readonly Color Orange = new Color(240, 124, 64);
        private static readonly Color Blue = new Color(139, 124, 255); // EaseMEP accent, distinct from the model's blue systems
        private static readonly Color Zone = new Color(226, 96, 42);

        public static void Run(Document doc, string dir)
        {
            // Light canvas = white background + dark edges (the coordination look). It is a user preference, so restore it.
            UITheme theme = UIThemeManager.CurrentCanvasTheme;
            UIThemeManager.CurrentCanvasTheme = UITheme.Light;
            try { RunLight(doc, dir); }
            finally { UIThemeManager.CurrentCanvasTheme = theme; }
        }

        private static void RunLight(Document doc, string dir)
        {
            Directory.CreateDirectory(dir);
            View3D view = MakeView(doc);

            Candidate? pick = null;
            var all = new FilteredElementCollector(doc).OfClass(typeof(Duct)).Cast<Duct>().ToList();
            var reasons = new Dictionary<string, int>();
            var ducts = new List<Candidate>();
            foreach (Duct d in all)
            {
                Candidate? c = Candidate.From(d, out string why);
                if (c != null) ducts.Add(c); else reasons[why] = reasons.TryGetValue(why, out int n) ? n + 1 : 1;
            }
            ducts = ducts.OrderByDescending(c => c.Length).Take(40).ToList();
            SelfTestApp.Line($"capture: {all.Count} ducts, {ducts.Count} candidates; rejected: {string.Join(", ", reasons.Select(r => $"{r.Key}={r.Value}"))}");
            // Revit lists a duct's two ends in no fixed order; build direction matters to the fittings, so try both.
            foreach (Candidate c in ducts.SelectMany(d => new[] { d, d.Swapped() }))
            {
                using (var tg = new TransactionGroup(doc, "capture probe"))
                {
                    tg.Start();
                    RouteOutcome? o = null;
                    bool builds = false;
                    try
                    {
                        o = Reroute(doc, c, out PreparedRoute? pr);
                        if (o.Success && o.Path.Count >= 4 && pr != null) builds = RouteEngine.Build(doc, pr, o.Path).Success;
                    }
                    catch (Exception ex) { SelfTestApp.Line($"  {c.DuctId}: {ex.Message}"); }
                    tg.RollBack();
                    if (o != null && o.Success && o.Path.Count >= 4 && !builds) { SelfTestApp.Line($"  skip {c.DuctId}: route found but build failed"); continue; }
                    if (o != null && o.Success && o.Path.Count >= 4)
                    {
                        SelfTestApp.Line($"  picked duct {c.DuctId} ({c.Length * 0.3048:F1} m): {string.Join(" ", o.Messages)}");
                        pick = c;
                        break;
                    }
                    SelfTestApp.Line($"  skip {c.DuctId}: {(o == null ? "error" : o.Success ? "straight route" : string.Join(" ", o.Messages))}");
                }
            }
            if (pick == null) { SelfTestApp.Check(false, "capture: no duct could be re-routed with bends"); return; }

            // Cameras: one floor's ceiling zone for the overview, a tight box around the re-route for the rest.
            BoundingBoxXYZ local = pick.Box(doc, 14, 7);
            BoundingBoxXYZ floor = FloorBox(doc, pick);
            HideArchitecture(doc, view);

            Frame(doc, view, floor, "00_overview");
            Frame(doc, view, local, "01_existing");

            ElementId zone;
            using (var t = new Transaction(doc, "capture: keep-out"))
            {
                t.Start();
                zone = KeepOut(doc, pick);
                view.SetElementOverrides(zone, Fill(doc, Zone, 55));
                view.SetElementOverrides(pick.DuctId, Fill(doc, Orange, 0));
                t.Commit();
            }
            Frame(doc, view, local, "02_clash");

            using (var t = new Transaction(doc, "capture: remove duct"))
            {
                t.Start();
                doc.Delete(pick.DuctId);
                t.Commit();
            }
            Frame(doc, view, local, "03_gap");

            var sw = Stopwatch.StartNew();
            RouteOutcome outcome = Reroute(doc, pick, out PreparedRoute? prepared);
            SelfTestApp.Line($"capture route: {sw.ElapsedMilliseconds} ms incl. extraction; {string.Join(" ", outcome.Messages)}");
            if (!outcome.Success || prepared == null) { SelfTestApp.Check(false, "capture: re-route failed on replay"); return; }

            var preview = new RoutePreviewDrawer();
            preview.Show(doc, outcome.Path);
            Frame(doc, view, local, "04_preview");
            preview.Clear(doc);

            DuctCreationResult built = RouteEngine.Build(doc, prepared, outcome.Path);
            SelfTestApp.Check(built.Success, $"capture: built {built.DuctIds.Count} ducts, {built.FittingIds.Count} fittings {built.ErrorMessage}");
            if (!built.Success) return;
            Frame(doc, view, local, "05_built");

            using (var t = new Transaction(doc, "capture: highlight"))
            {
                t.Start();
                foreach (ElementId id in built.DuctIds.Concat(built.FittingIds)) view.SetElementOverrides(id, Fill(doc, Blue, 35));
                t.Commit();
            }
            Frame(doc, view, local, "06_selected");
            Frame(doc, view, floor, "07_overview_after");
            SelfTestApp.Line("capture: done");
        }

        // ── re-route between the two fittings the duct joined ─────────────────────────────────

        private static RouteOutcome Reroute(Document doc, Candidate c, out PreparedRoute? prepared)
        {
            prepared = null;
            using (var t = new Transaction(doc, "capture: zone + delete"))
            {
                t.Start();
                if (doc.GetElement(c.DuctId) != null)
                {
                    if (!new FilteredElementCollector(doc).OfClass(typeof(DirectShape)).Any(e => e.Name == "EaseMEP Keep-Out")) KeepOut(doc, c);
                    doc.Delete(c.DuctId);
                }
                t.Commit();
            }
            Connector? a = Open(doc, c.FitA, c.EndA), b = Open(doc, c.FitB, c.EndB);
            if (a == null || b == null) return new RouteOutcome();
            var start = new PickedConnector(c.FitA, a.Id, ConnectorReader.FromConnector(a, c.FitA)!, "A");
            var end = new PickedConnector(c.FitB, b.Id, ConnectorReader.FromConnector(b, c.FitB)!, "B");
            if (RouteEngine.Validate(start, end) != null) return new RouteOutcome();
            RouteSettings s = new RouteSettings { ClearanceMm = 50, InsulationMm = 0 }.ForConnector(start.Info);
            prepared = RouteEngine.Prepare(doc, start, end, s);
            return RouteEngine.Solve(prepared, CancellationToken.None);
        }

        private static Connector? Open(Document doc, ElementId owner, XYZ near) =>
            ConnectorReader.GetOpenConnectors(doc.GetElement(owner)).OrderBy(k => k.Origin.DistanceTo(near)).FirstOrDefault();

        /// <summary>A Keep-Out Zone (same name the router and the ribbon command use) across the middle of the duct.</summary>
        private static ElementId KeepOut(Document doc, Candidate c)
        {
            XYZ dir = (c.EndB - c.EndA).Normalize(), side = XYZ.BasisZ.CrossProduct(dir).Normalize();
            XYZ mid = (c.EndA + c.EndB) / 2;
            double halfL = 2.0, halfW = c.Width / 2 + 1.5, z0 = mid.Z - c.Height / 2 - 1.0, h = c.Height + 2.0;
            XYZ o = new XYZ(mid.X, mid.Y, z0);
            XYZ p1 = o - dir * halfL - side * halfW, p2 = o + dir * halfL - side * halfW, p3 = o + dir * halfL + side * halfW, p4 = o - dir * halfL + side * halfW;
            var loop = CurveLoop.Create(new List<Curve> { Line.CreateBound(p1, p2), Line.CreateBound(p2, p3), Line.CreateBound(p3, p4), Line.CreateBound(p4, p1) });
            Solid box = GeometryCreationUtilities.CreateExtrusionGeometry(new List<CurveLoop> { loop }, XYZ.BasisZ, h);
            DirectShape ds = DirectShape.CreateElement(doc, new ElementId(BuiltInCategory.OST_GenericModel));
            ds.SetShape(new List<GeometryObject> { box });
            ds.Name = "EaseMEP Keep-Out";
            return ds.Id;
        }

        // ── view + export ─────────────────────────────────────────────────────────────────────

        private static View3D MakeView(Document doc)
        {
            ViewFamilyType vft = new FilteredElementCollector(doc).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>()
                .First(v => v.ViewFamily == ViewFamily.ThreeDimensional);
            using (var t = new Transaction(doc, "capture: view"))
            {
                t.Start();
                View3D v = View3D.CreateIsometric(doc, vft.Id);
                v.Name = "EaseMEP Capture";
                v.DisplayStyle = DisplayStyle.ShadingWithEdges;
                v.DetailLevel = ViewDetailLevel.Fine;
                foreach (BuiltInCategory bic in new[] { BuiltInCategory.OST_Levels, BuiltInCategory.OST_Grids, BuiltInCategory.OST_SectionBox })
                {
                    var cat = new ElementId(bic);
                    if (v.CanCategoryBeHidden(cat)) v.SetCategoryHidden(cat, true);
                }
                XYZ fwd = new XYZ(-1, 1, -0.9).Normalize();
                XYZ up = fwd.CrossProduct(XYZ.BasisZ).CrossProduct(fwd).Normalize();
                if (up.Z < 0) up = -up;
                v.SetOrientation(new ViewOrientation3D(new XYZ(0, 0, 0) - fwd * 500, up, fwd));
                t.Commit();
                return v;
            }
        }

        private static void HideArchitecture(Document doc, View3D v)
        {
            var arch = new FilteredElementCollector(doc).OfClass(typeof(RevitLinkInstance))
                .Where(l => l.Name.IndexOf("Architect", StringComparison.OrdinalIgnoreCase) >= 0).Select(l => l.Id).ToList();
            if (arch.Count == 0) return;
            using (var t = new Transaction(doc, "capture: hide architecture"))
            {
                t.Start();
                v.HideElements(arch);
                t.Commit();
            }
        }

        private static void Frame(Document doc, View3D v, BoundingBoxXYZ box, string name)
        {
            using (var t = new Transaction(doc, "capture: box"))
            {
                t.Start();
                v.IsSectionBoxActive = true;
                v.SetSectionBox(box);
                t.Commit();
            }
            string dir = Environment.GetEnvironmentVariable("EASEMEP_CAPTURE_DIR")!;
            var before = new HashSet<string>(Directory.GetFiles(dir));
            var o = new ImageExportOptions
            {
                ExportRange = ExportRange.SetOfViews,
                FilePath = Path.Combine(dir, name),
                ZoomType = ZoomFitType.FitToPage,
                FitDirection = FitDirectionType.Horizontal,
                PixelSize = 7680, // the region of interest is a crop of this
                ImageResolution = ImageResolution.DPI_150,
                HLRandWFViewsFileType = ImageFileType.PNG,
                ShadowViewsFileType = ImageFileType.PNG,
            };
            o.SetViewsAndSheets(new List<ElementId> { v.Id });
            doc.ExportImage(o);
            string? made = Directory.GetFiles(dir).FirstOrDefault(f => !before.Contains(f));
            string target = Path.Combine(dir, name + ".png");
            if (made != null && made != target) { if (File.Exists(target)) File.Delete(target); File.Move(made, target); }
            SelfTestApp.Line($"capture: {name}.png {(File.Exists(target) ? "ok" : "MISSING")}");
        }

        private static OverrideGraphicSettings Fill(Document doc, Color c, int transparency)
        {
            ElementId solid = new FilteredElementCollector(doc).OfClass(typeof(FillPatternElement)).Cast<FillPatternElement>()
                .First(f => f.GetFillPattern().IsSolidFill).Id;
            return new OverrideGraphicSettings()
                .SetSurfaceForegroundPatternId(solid).SetSurfaceForegroundPatternColor(c)
                .SetProjectionLineColor(c).SetSurfaceTransparency(transparency);
        }

        private static BoundingBoxXYZ FloorBox(Document doc, Candidate c)
        {
            var all = new FilteredElementCollector(doc).OfClass(typeof(Duct)).Cast<Element>()
                .Select(e => e.get_BoundingBox(null)).Where(b => b != null).ToList();
            double z = (c.EndA.Z + c.EndB.Z) / 2;
            var level = all.Where(b => Math.Abs((b!.Min.Z + b.Max.Z) / 2 - z) < 6).ToList();
            return new BoundingBoxXYZ
            {
                Min = new XYZ(level.Min(b => b!.Min.X) - 5, level.Min(b => b!.Min.Y) - 5, z - 9),
                Max = new XYZ(level.Max(b => b!.Max.X) + 5, level.Max(b => b!.Max.Y) + 5, z + c.Height / 2 + 1.0),
            };
        }

        private sealed class Candidate
        {
            public ElementId DuctId = ElementId.InvalidElementId, FitA = ElementId.InvalidElementId, FitB = ElementId.InvalidElementId;
            public XYZ EndA = XYZ.Zero, EndB = XYZ.Zero;
            public double Length, Width, Height;

            public static Candidate? From(Duct d, out string why)
            {
                why = "not a line";
                if (!(d.Location is LocationCurve lc) || !(lc.Curve is Line l)) return null;
                XYZ p0 = l.GetEndPoint(0), p1 = l.GetEndPoint(1);
                why = "sloped"; if (Math.Abs(p0.Z - p1.Z) > 0.01) return null;
                why = "length"; if (l.Length < 6.5 || l.Length > 66) return null;
                var ends = d.ConnectorManager.Connectors.Cast<Connector>().Where(k => k.ConnectorType == ConnectorType.End).ToList();
                why = "end count"; if (ends.Count != 2) return null;
                why = "oval"; if (ends.Any(k => k.Shape == ConnectorProfileType.Oval)) return null;
                why = "open end"; if (ends.Any(k => !k.IsConnected)) return null;
                var owners = ends.Select(k => k.AllRefs.Cast<Connector>()
                    .FirstOrDefault(o => o.Owner != null && o.Owner.Id != d.Id && o.ConnectorType != ConnectorType.Logical)?.Owner).ToList();
                why = "end not a fitting"; if (owners.Any(o => !(o is FamilyInstance))) return null;
                bool round = ends[0].Shape == ConnectorProfileType.Round;
                double w = round ? ends[0].Radius * 2 : ends[0].Width, h = round ? w : ends[0].Height;
                return new Candidate
                {
                    DuctId = d.Id, FitA = owners[0]!.Id, FitB = owners[1]!.Id, EndA = ends[0].Origin, EndB = ends[1].Origin,
                    Length = l.Length, Width = w, Height = h,
                };
            }

            public Candidate Swapped() => new Candidate
            {
                DuctId = DuctId, FitA = FitB, FitB = FitA, EndA = EndB, EndB = EndA, Length = Length, Width = Width, Height = Height,
            };

            public BoundingBoxXYZ Box(Document doc, double h, double v) => new BoundingBoxXYZ
            {
                Min = new XYZ(Math.Min(EndA.X, EndB.X) - h, Math.Min(EndA.Y, EndB.Y) - h, Math.Min(EndA.Z, EndB.Z) - v - 3),
                Max = new XYZ(Math.Max(EndA.X, EndB.X) + h, Math.Max(EndA.Y, EndB.Y) + h, Math.Max(EndA.Z, EndB.Z) + Height / 2 + 1.0),
            };
        }
    }
}
