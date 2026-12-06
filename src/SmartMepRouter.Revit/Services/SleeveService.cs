using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using CoreUnits = SmartMepRouter.Core.Geometry.Units;

namespace SmartMepRouter.Revit.Services
{
    public sealed class SleeveOptions
    {
        /// <summary>Gap between the run (incl. insulation) and the sleeve on each side.</summary>
        public double AnnularGapMm { get; set; } = 25.0;
        /// <summary>How far floor sleeves stand above the top of the slab (water-tightness).</summary>
        public double FloorProjectionMm { get; set; } = 50.0;
        /// <summary>Also cut a rectangular opening in host (not linked) walls and floors.</summary>
        public bool CutOpenings { get; set; }
        public bool IncludeLinks { get; set; } = true;
    }

    public sealed class SleeveReport
    {
        public int Placed { get; internal set; }
        public int AlreadySleeved { get; internal set; }
        public int Openings { get; internal set; }
        public List<string> Lines { get; } = new List<string>();
        public List<string> Warnings { get; } = new List<string>();
        public List<ElementId> CreatedIds { get; } = new List<ElementId>();
    }

    /// <summary>
    /// Auto Sleeves: finds where ducts, pipes, cable trays and conduits pass through walls and floors (host
    /// and linked models, using the exact solid geometry) and places a sleeve sized to the run plus an
    /// annular gap. Sleeves are Generic Model DirectShapes named "EaseMEP Sleeve" with the size, run and host
    /// written to Comments, so they schedule and tag like any element. Running it again skips penetrations
    /// that already have a sleeve. Optionally cuts an opening in host walls and floors.
    /// Must run on the Revit API thread. Shows no UI.
    /// </summary>
    public static class SleeveService
    {
        public const string SleeveName = "EaseMEP Sleeve";
        private const double MinPenetrationFeet = 0.03; // ~10 mm

        private static readonly BuiltInCategory[] HostCategories = { BuiltInCategory.OST_Walls, BuiltInCategory.OST_Floors };

        public static SleeveReport Place(Document doc, IList<MEPCurve> runs, SleeveOptions options)
        {
            var report = new SleeveReport();
            var existing = ExistingSleeves(doc);
            var links = options.IncludeLinks
                ? new FilteredElementCollector(doc).OfClass(typeof(RevitLinkInstance)).Cast<RevitLinkInstance>()
                    .Where(l => l.GetLinkDocument() != null).ToList()
                : new List<RevitLinkInstance>();

            var failures = new Creation.RoutingFailuresPreprocessor();
            using (var t = new Transaction(doc, "EaseMEP — Auto Sleeves"))
            {
                FailureHandlingOptions fho = t.GetFailureHandlingOptions();
                fho.SetFailuresPreprocessor(failures);
                t.SetFailureHandlingOptions(fho);
                t.Start();

                int number = existing.Count;
                foreach (MEPCurve run in runs)
                {
                    if (!(run.Location is LocationCurve lc) || !(lc.Curve is Line line)) continue;
                    Profile profile = Profile.Of(run, options.AnnularGapMm);

                    foreach (Penetration pen in FindPenetrations(doc, run, line, profile, links))
                    {
                        XYZ centre = (pen.Entry + pen.Exit) / 2;
                        if (existing.Any(bb => Contains(bb, centre)))
                        {
                            report.AlreadySleeved++;
                            continue;
                        }

                        try
                        {
                            DirectShape sleeve = CreateSleeve(doc, pen, profile, options);
                            number++;
                            string desc = $"{profile.Describe()} sleeve for {run.Category?.Name} {run.Id} through {pen.HostLabel}";
                            Set(sleeve, BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS, desc);
                            Set(sleeve, BuiltInParameter.ALL_MODEL_MARK, $"SLV-{number:000}");
                            report.CreatedIds.Add(sleeve.Id);
                            report.Placed++;
                            report.Lines.Add($"SLV-{number:000}: {desc}");

                            BoundingBoxXYZ? bb = sleeve.get_BoundingBox(null);
                            if (bb != null) existing.Add(bb);

                            if (options.CutOpenings && pen.HostElement != null)
                            {
                                string? err = TryCutOpening(doc, pen, profile);
                                if (err == null) report.Openings++;
                                else report.Warnings.Add($"Opening in {pen.HostLabel} not cut: {err}");
                            }
                        }
                        catch (Exception ex)
                        {
                            report.Warnings.Add($"Sleeve for {run.Category?.Name} {run.Id} through {pen.HostLabel} failed: {ex.Message}");
                        }
                    }
                }

                if (report.Placed == 0) t.RollBack();
                else if (t.Commit() != TransactionStatus.Committed)
                {
                    report.Warnings.Add("Revit rejected the change: " + string.Join("; ", failures.ErrorDescriptions));
                    report.Placed = report.Openings = 0;
                    report.CreatedIds.Clear();
                }
            }
            return report;
        }

        // ── Penetration search ────────────────────────────────────────────────────────────────

        internal sealed class Penetration
        {
            public XYZ Entry = XYZ.Zero;
            public XYZ Exit = XYZ.Zero;
            public bool IsFloor;
            public string HostLabel = string.Empty;
            /// <summary>Host-model wall/floor; null for linked elements (openings can't be cut in links).</summary>
            public Element? HostElement;
        }

        internal static List<Penetration> FindPenetrations(Document doc, MEPCurve run, Line line, Profile profile, IList<RevitLinkInstance> links)
        {
            var result = new List<Penetration>();
            double pad = profile.HalfExtent + 0.1;

            foreach (Element host in Candidates(doc, line, pad))
                Collect(host, line, Transform.Identity, host, $"{host.Category?.Name} {host.Id} ({host.Name})", result);

            foreach (RevitLinkInstance link in links)
            {
                Document? linkDoc = link.GetLinkDocument();
                if (linkDoc == null) continue;
                Transform toHost = link.GetTotalTransform();
                Transform toLink = toHost.Inverse;
                Line local = Line.CreateBound(toLink.OfPoint(line.GetEndPoint(0)), toLink.OfPoint(line.GetEndPoint(1)));
                foreach (Element e in Candidates(linkDoc, local, pad))
                    Collect(e, local, toHost, null, $"linked {e.Category?.Name} {e.Id} ({linkDoc.Title})", result);
            }
            return result;
        }

        private static IEnumerable<Element> Candidates(Document doc, Line line, double pad)
        {
            XYZ a = line.GetEndPoint(0), b = line.GetEndPoint(1);
            var outline = new Outline(
                new XYZ(Math.Min(a.X, b.X) - pad, Math.Min(a.Y, b.Y) - pad, Math.Min(a.Z, b.Z) - pad),
                new XYZ(Math.Max(a.X, b.X) + pad, Math.Max(a.Y, b.Y) + pad, Math.Max(a.Z, b.Z) + pad));
            return new FilteredElementCollector(doc)
                .WherePasses(new ElementMulticategoryFilter(HostCategories))
                .WhereElementIsNotElementType()
                .WherePasses(new BoundingBoxIntersectsFilter(outline))
                .Where(e => !(e is Wall w && w.WallType.Kind == WallKind.Curtain));
        }

        private static void Collect(Element e, Line line, Transform toHost, Element? hostElement, string label, List<Penetration> result)
        {
            bool isFloor = e is Floor;
            var opts = new SolidCurveIntersectionOptions { ResultType = SolidCurveIntersectionMode.CurveSegmentsInside };
            var spans = new List<(double, double)>();
            XYZ origin = line.GetEndPoint(0);
            XYZ dir = line.Direction;

            foreach (Solid s in Solids(e))
            {
                SolidCurveIntersection hits;
                try { hits = s.IntersectWithCurve(line, opts); }
                catch (Autodesk.Revit.Exceptions.InvalidOperationException) { continue; }
                for (int i = 0; i < hits.SegmentCount; i++)
                {
                    Curve seg = hits.GetCurveSegment(i);
                    double t0 = (seg.GetEndPoint(0) - origin).DotProduct(dir);
                    double t1 = (seg.GetEndPoint(1) - origin).DotProduct(dir);
                    spans.Add((Math.Min(t0, t1), Math.Max(t0, t1)));
                }
            }

            // The solid has a hole where an opening (door, shaft, an opening we cut earlier) is. A run through
            // that hole still crosses the wall/floor and still needs a sleeve, so fall back to the element's
            // thickness band.
            bool viaOpening = false;
            if (spans.Count == 0)
            {
                var band = BandSpan(e, origin, dir, line.Length);
                if (band != null) { spans.Add(band.Value); viaOpening = true; }
            }

            // Layered walls / joined geometry return touching spans: merge them into one penetration.
            foreach (var (t0, t1) in Merge(spans))
            {
                if (t1 - t0 < MinPenetrationFeet) continue;
                result.Add(new Penetration
                {
                    Entry = toHost.OfPoint(origin + dir * t0),
                    Exit = toHost.OfPoint(origin + dir * t1),
                    IsFloor = isFloor,
                    HostLabel = viaOpening ? label + " – existing opening" : label,
                    HostElement = hostElement
                });
            }
        }

        /// <summary>
        /// Where the run crosses the wall's thickness (straight walls, within its length and height) or the
        /// floor's thickness (inside its sketch boundary), ignoring openings. Null when it doesn't cross.
        /// </summary>
        private static (double, double)? BandSpan(Element e, XYZ origin, XYZ dir, double length)
        {
            BoundingBoxXYZ? bb = e.get_BoundingBox(null);
            if (bb == null) return null;
            double t0, t1;

            if (e is Wall wall && wall.Location is LocationCurve wl && wl.Curve is Line wallLine)
            {
                XYZ n = wallLine.Direction.CrossProduct(XYZ.BasisZ).Normalize();
                double k = dir.DotProduct(n);
                if (Math.Abs(k) < 1e-6) return null; // runs parallel to the wall
                double d0 = (origin - wallLine.GetEndPoint(0)).DotProduct(n);
                double half = wall.Width / 2;
                t0 = (-half - d0) / k; t1 = (half - d0) / k;
                if (t0 > t1) (t0, t1) = (t1, t0);
                t0 = Math.Max(0, t0); t1 = Math.Min(length, t1);
                if (t1 - t0 < MinPenetrationFeet) return null;

                XYZ mid = origin + dir * ((t0 + t1) / 2);
                double along = (mid - wallLine.GetEndPoint(0)).DotProduct(wallLine.Direction);
                if (along < 0 || along > wallLine.Length || mid.Z < bb.Min.Z || mid.Z > bb.Max.Z) return null;
                return (t0, t1);
            }

            if (e is Floor floor)
            {
                if (Math.Abs(dir.Z) < 1e-6) return null;
                t0 = (bb.Min.Z - origin.Z) / dir.Z; t1 = (bb.Max.Z - origin.Z) / dir.Z;
                if (t0 > t1) (t0, t1) = (t1, t0);
                t0 = Math.Max(0, t0); t1 = Math.Min(length, t1);
                if (t1 - t0 < MinPenetrationFeet) return null;
                XYZ mid = origin + dir * ((t0 + t1) / 2);
                return InsideOutline(floor, mid) ? (t0, t1) : ((double, double)?)null;
            }
            return null;
        }

        /// <summary>Point-in-polygon (XY) against the largest loop of the floor's sketch.</summary>
        private static bool InsideOutline(Floor floor, XYZ p)
        {
            if (!(floor.Document.GetElement(floor.SketchId) is Sketch sketch)) return false;
            List<XYZ>? outer = null;
            double bestArea = 0;
            foreach (CurveArray loop in sketch.Profile)
            {
                var pts = new List<XYZ>();
                foreach (Curve c in loop)
                {
                    IList<XYZ> t = c.Tessellate();
                    for (int i = 0; i < t.Count - 1; i++) pts.Add(t[i]);
                }
                double area = 0;
                for (int i = 0; i < pts.Count; i++)
                {
                    XYZ a = pts[i], b = pts[(i + 1) % pts.Count];
                    area += a.X * b.Y - b.X * a.Y;
                }
                if (Math.Abs(area) > bestArea) { bestArea = Math.Abs(area); outer = pts; }
            }
            if (outer == null) return false;

            bool inside = false;
            for (int i = 0, j = outer.Count - 1; i < outer.Count; j = i++)
            {
                XYZ a = outer[i], b = outer[j];
                if ((a.Y > p.Y) != (b.Y > p.Y) && p.X < (b.X - a.X) * (p.Y - a.Y) / (b.Y - a.Y) + a.X) inside = !inside;
            }
            return inside;
        }

        private static IEnumerable<(double, double)> Merge(List<(double, double)> spans)
        {
            spans.Sort((x, y) => x.Item1.CompareTo(y.Item1));
            (double, double)? cur = null;
            foreach (var s in spans)
            {
                if (cur == null) { cur = s; continue; }
                if (s.Item1 <= cur.Value.Item2 + 0.005) cur = (cur.Value.Item1, Math.Max(cur.Value.Item2, s.Item2));
                else { yield return cur.Value; cur = s; }
            }
            if (cur != null) yield return cur.Value;
        }

        private static IEnumerable<Solid> Solids(Element e)
        {
            GeometryElement? geo = e.get_Geometry(new Options { DetailLevel = ViewDetailLevel.Fine, ComputeReferences = false });
            if (geo == null) yield break;
            foreach (Solid s in Flatten(geo)) yield return s;
        }

        private static IEnumerable<Solid> Flatten(GeometryElement geo)
        {
            foreach (GeometryObject o in geo)
            {
                if (o is Solid s && s.Volume > 1e-6) yield return s;
                else if (o is GeometryInstance gi)
                    foreach (Solid inner in Flatten(gi.GetInstanceGeometry())) yield return inner;
            }
        }

        // ── Sleeve geometry ───────────────────────────────────────────────────────────────────

        internal sealed class Profile
        {
            public bool Round;
            public double Width, Height; // outer sleeve size (feet); Width = Height = diameter when round
            public XYZ U = XYZ.BasisX, V = XYZ.BasisY; // cross-section axes (rectangular only)
            public double HalfExtent => Math.Max(Width, Height) / 2;

            public string Describe() => Round
                ? $"Ø{CoreUnits.FeetToMm(Width):F0}"
                : $"{CoreUnits.FeetToMm(Width):F0}x{CoreUnits.FeetToMm(Height):F0}";

            public static Profile Of(MEPCurve run, double gapMm)
            {
                double gap = 2 * CoreUnits.MmToFeet(gapMm);
                double insulation = 2 * Param(run, BuiltInParameter.RBS_REFERENCE_INSULATION_THICKNESS);
                double d = Param(run, BuiltInParameter.RBS_PIPE_OUTER_DIAMETER);
                if (d <= 0) d = Param(run, BuiltInParameter.RBS_CURVE_DIAMETER_PARAM);
                if (d <= 0) d = Param(run, BuiltInParameter.RBS_CONDUIT_OUTER_DIAM_PARAM);
                if (d > 0)
                {
                    double size = d + insulation + gap;
                    return new Profile { Round = true, Width = size, Height = size };
                }

                var p = new Profile
                {
                    Width = Math.Max(Param(run, BuiltInParameter.RBS_CURVE_WIDTH_PARAM), CoreUnits.MmToFeet(50)) + insulation + gap,
                    Height = Math.Max(Param(run, BuiltInParameter.RBS_CURVE_HEIGHT_PARAM), CoreUnits.MmToFeet(50)) + insulation + gap
                };
                foreach (Connector c in run.ConnectorManager.Connectors)
                {
                    if (c.ConnectorType != ConnectorType.End) continue;
                    p.U = c.CoordinateSystem.BasisX;
                    p.V = c.CoordinateSystem.BasisY;
                    break;
                }
                return p;
            }
        }

        private static DirectShape CreateSleeve(Document doc, Penetration pen, Profile profile, SleeveOptions options)
        {
            XYZ axis = (pen.Exit - pen.Entry).Normalize();
            XYZ start = pen.Entry, end = pen.Exit;
            if (pen.IsFloor && options.FloorProjectionMm > 0)
            {
                // Stand proud of the slab top only.
                double extra = CoreUnits.MmToFeet(options.FloorProjectionMm);
                if (end.Z >= start.Z) end = end + axis * extra;
                else start = start - axis * extra;
            }
            double length = start.DistanceTo(end);

            CurveLoop loop = profile.Round
                ? Circle(start, axis, profile.Width / 2)
                : Rectangle(start, axis, profile);
            Solid solid = GeometryCreationUtilities.CreateExtrusionGeometry(new[] { loop }, axis, length);

            DirectShape ds = DirectShape.CreateElement(doc, new ElementId(BuiltInCategory.OST_GenericModel));
            ds.ApplicationId = "EaseMEP";
            ds.ApplicationDataId = "Sleeve";
            ds.SetShape(new List<GeometryObject> { solid });
            ds.SetName(SleeveName);
            return ds;
        }

        private static CurveLoop Circle(XYZ centre, XYZ axis, double r)
        {
            Plane plane = Plane.CreateByNormalAndOrigin(axis, centre);
            var loop = new CurveLoop();
            loop.Append(Arc.Create(plane, r, 0, Math.PI));
            loop.Append(Arc.Create(plane, r, Math.PI, 2 * Math.PI));
            return loop;
        }

        private static CurveLoop Rectangle(XYZ centre, XYZ axis, Profile p)
        {
            // Make U/V exactly perpendicular to the axis (connector bases already are for straight runs).
            XYZ u = (p.U - axis * p.U.DotProduct(axis)).Normalize();
            XYZ v = axis.CrossProduct(u).Normalize();
            XYZ hu = u * (p.Width / 2), hv = v * (p.Height / 2);
            XYZ[] c = { centre - hu - hv, centre + hu - hv, centre + hu + hv, centre - hu + hv };
            var loop = new CurveLoop();
            for (int i = 0; i < 4; i++) loop.Append(Line.CreateBound(c[i], c[(i + 1) % 4]));
            return loop;
        }

        /// <summary>Returns null on success, otherwise the reason.</summary>
        private static string? TryCutOpening(Document doc, Penetration pen, Profile profile)
        {
            XYZ axis = (pen.Exit - pen.Entry).Normalize();
            XYZ centre = (pen.Entry + pen.Exit) / 2;
            using (var st = new SubTransaction(doc))
            {
                st.Start();
                try
                {
                    if (pen.HostElement is Wall wall)
                    {
                        if (!(wall.Location is LocationCurve wl) || !(wl.Curve is Line wallLine))
                        {
                            st.RollBack();
                            return "only straight walls are supported";
                        }
                        XYZ along = wallLine.Direction;
                        double hAlong = Extent(profile, axis, along) + 0.5 * Math.Abs(axis.DotProduct(along)) * pen.Entry.DistanceTo(pen.Exit);
                        double hUp = Extent(profile, axis, XYZ.BasisZ) + 0.5 * Math.Abs(axis.Z) * pen.Entry.DistanceTo(pen.Exit);
                        // NewOpening takes two corners in the wall's plane; project the centre onto the wall line.
                        XYZ onWall = wallLine.Project(centre).XYZPoint;
                        XYZ c = new XYZ(onWall.X, onWall.Y, centre.Z);
                        doc.Create.NewOpening(wall, c - along * hAlong - XYZ.BasisZ * hUp, c + along * hAlong + XYZ.BasisZ * hUp);
                    }
                    else if (pen.HostElement is Floor floor)
                    {
                        double hx = Extent(profile, axis, XYZ.BasisX) + 0.5 * Math.Abs(axis.X) * pen.Entry.DistanceTo(pen.Exit);
                        double hy = Extent(profile, axis, XYZ.BasisY) + 0.5 * Math.Abs(axis.Y) * pen.Entry.DistanceTo(pen.Exit);
                        var pts = new[]
                        {
                            new XYZ(centre.X - hx, centre.Y - hy, centre.Z), new XYZ(centre.X + hx, centre.Y - hy, centre.Z),
                            new XYZ(centre.X + hx, centre.Y + hy, centre.Z), new XYZ(centre.X - hx, centre.Y + hy, centre.Z)
                        };
                        var arr = new CurveArray();
                        for (int i = 0; i < 4; i++) arr.Append(Line.CreateBound(pts[i], pts[(i + 1) % 4]));
                        doc.Create.NewOpening(floor, arr, true);
                    }
                    else
                    {
                        st.RollBack();
                        return "unsupported host";
                    }
                    st.Commit();
                    return null;
                }
                catch (Exception ex)
                {
                    st.RollBack();
                    return ex.Message;
                }
            }
        }

        /// <summary>Half-extent of the sleeve cross-section measured along <paramref name="dir"/>.</summary>
        private static double Extent(Profile p, XYZ axis, XYZ dir)
        {
            if (p.Round) return p.Width / 2;
            XYZ u = (p.U - axis * p.U.DotProduct(axis)).Normalize();
            XYZ v = axis.CrossProduct(u).Normalize();
            return Math.Abs(u.DotProduct(dir)) * p.Width / 2 + Math.Abs(v.DotProduct(dir)) * p.Height / 2;
        }

        // ── Helpers ───────────────────────────────────────────────────────────────────────────

        private static List<BoundingBoxXYZ> ExistingSleeves(Document doc) =>
            new FilteredElementCollector(doc)
                .OfClass(typeof(DirectShape))
                .WhereElementIsNotElementType()
                .Where(e => e.Name == SleeveName)
                .Select(e => e.get_BoundingBox(null))
                .OfType<BoundingBoxXYZ>()
                .ToList();

        private static bool Contains(BoundingBoxXYZ bb, XYZ p) =>
            p.X >= bb.Min.X - 0.01 && p.X <= bb.Max.X + 0.01 &&
            p.Y >= bb.Min.Y - 0.01 && p.Y <= bb.Max.Y + 0.01 &&
            p.Z >= bb.Min.Z - 0.01 && p.Z <= bb.Max.Z + 0.01;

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
