using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;

namespace SmartMepRouter.Revit.Services
{
    /// <summary>
    /// Structure that can carry a hanger (floors, beams, roofs, foundations) in the host and loaded links,
    /// bucketed by plan position. <see cref="FindAbove"/> tests only the few elements over a point, using an
    /// exact solid/line intersection. Replaces a per-point ReferenceIntersector ray cast, which searched every
    /// face of the model and links (20+ minutes on the Snowdon Towers sample) and depended on a 3D view.
    /// </summary>
    internal sealed class StructureIndex
    {
        private const double Bucket = 10.0; // feet

        private static readonly BuiltInCategory[] Categories =
        {
            BuiltInCategory.OST_Floors, BuiltInCategory.OST_StructuralFraming,
            BuiltInCategory.OST_Roofs, BuiltInCategory.OST_StructuralFoundation
        };

        private sealed class Entry
        {
            public Element Element = null!;
            public Transform ToLocal = Transform.Identity;
            public XYZ Min = XYZ.Zero, Max = XYZ.Zero; // host coordinates
            public string Label = string.Empty;
            public List<Solid>? Solids;
        }

        private readonly Dictionary<(int, int), List<Entry>> _buckets = new Dictionary<(int, int), List<Entry>>();

        public int Count { get; private set; }

        public static StructureIndex Build(Document doc, bool includeLinks)
        {
            var index = new StructureIndex();
            index.AddDocument(doc, Transform.Identity, null);
            if (includeLinks)
            {
                foreach (RevitLinkInstance link in new FilteredElementCollector(doc).OfClass(typeof(RevitLinkInstance)).Cast<RevitLinkInstance>())
                {
                    Document? linkDoc = link.GetLinkDocument();
                    if (linkDoc != null) index.AddDocument(linkDoc, link.GetTotalTransform(), linkDoc.Title);
                }
            }
            return index;
        }

        private void AddDocument(Document d, Transform toHost, string? linkTitle)
        {
            Transform toLocal = toHost.Inverse;
            foreach (Element e in new FilteredElementCollector(d)
                         .WherePasses(new ElementMulticategoryFilter(Categories))
                         .WhereElementIsNotElementType())
            {
                BoundingBoxXYZ? bb = e.get_BoundingBox(null);
                if (bb == null) continue;
                HostBox(bb, toHost, out XYZ min, out XYZ max);
                var entry = new Entry
                {
                    Element = e,
                    ToLocal = toLocal,
                    Min = min,
                    Max = max,
                    Label = linkTitle == null ? $"{e.Category?.Name} {e.Id}" : $"linked {e.Category?.Name} {e.Id}"
                };
                for (int i = Cell(min.X); i <= Cell(max.X); i++)
                    for (int j = Cell(min.Y); j <= Cell(max.Y); j++)
                    {
                        if (!_buckets.TryGetValue((i, j), out List<Entry>? list)) _buckets[(i, j)] = list = new List<Entry>();
                        list.Add(entry);
                    }
                Count++;
            }
        }

        /// <summary>Distance straight up from <paramref name="p"/> to the underside of the nearest structure within <paramref name="maxUp"/>.</summary>
        public bool FindAbove(XYZ p, double maxUp, out double distance, out string label)
        {
            distance = double.MaxValue;
            label = string.Empty;
            if (!_buckets.TryGetValue((Cell(p.X), Cell(p.Y)), out List<Entry>? list)) return false;

            XYZ top = p + XYZ.BasisZ * maxUp;
            var opts = new SolidCurveIntersectionOptions { ResultType = SolidCurveIntersectionMode.CurveSegmentsInside };
            foreach (Entry e in list)
            {
                if (p.X < e.Min.X || p.X > e.Max.X || p.Y < e.Min.Y || p.Y > e.Max.Y) continue;
                if (e.Max.Z < p.Z || e.Min.Z > top.Z) continue;

                XYZ a = e.ToLocal.OfPoint(p), b = e.ToLocal.OfPoint(top);
                Line local = Line.CreateBound(a, b);
                foreach (Solid s in SolidsOf(e))
                {
                    SolidCurveIntersection hits;
                    try { hits = s.IntersectWithCurve(local, opts); }
                    catch (Autodesk.Revit.Exceptions.InvalidOperationException) { continue; }
                    for (int k = 0; k < hits.SegmentCount; k++)
                    {
                        Curve seg = hits.GetCurveSegment(k);
                        double d = Math.Min(seg.GetEndPoint(0).DistanceTo(a), seg.GetEndPoint(1).DistanceTo(a));
                        if (d < distance) { distance = d; label = e.Label; }
                    }
                }
            }
            return distance <= maxUp;
        }

        private static List<Solid> SolidsOf(Entry e)
        {
            if (e.Solids != null) return e.Solids;
            e.Solids = new List<Solid>();
            GeometryElement? geo = e.Element.get_Geometry(new Options { DetailLevel = ViewDetailLevel.Fine });
            if (geo != null) Collect(geo, e.Solids);
            return e.Solids;
        }

        private static void Collect(GeometryElement geo, List<Solid> into)
        {
            foreach (GeometryObject o in geo)
            {
                if (o is Solid s && s.Volume > 1e-6) into.Add(s);
                else if (o is GeometryInstance gi) Collect(gi.GetInstanceGeometry(), into);
            }
        }

        private static void HostBox(BoundingBoxXYZ bb, Transform toHost, out XYZ min, out XYZ max)
        {
            Transform t = toHost.Multiply(bb.Transform);
            double x0 = double.MaxValue, y0 = double.MaxValue, z0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue, z1 = double.MinValue;
            foreach (double x in new[] { bb.Min.X, bb.Max.X })
                foreach (double y in new[] { bb.Min.Y, bb.Max.Y })
                    foreach (double z in new[] { bb.Min.Z, bb.Max.Z })
                    {
                        XYZ q = t.OfPoint(new XYZ(x, y, z));
                        x0 = Math.Min(x0, q.X); y0 = Math.Min(y0, q.Y); z0 = Math.Min(z0, q.Z);
                        x1 = Math.Max(x1, q.X); y1 = Math.Max(y1, q.Y); z1 = Math.Max(z1, q.Z);
                    }
            min = new XYZ(x0, y0, z0);
            max = new XYZ(x1, y1, z1);
        }

        private static int Cell(double v) => (int)Math.Floor(v / Bucket);
    }
}
