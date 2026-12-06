using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using SmartMepRouter.Core.Geometry;
using SmartMepRouter.Revit.Extraction;
using Units = SmartMepRouter.Core.Geometry.Units;

namespace SmartMepRouter.Revit.Creation
{
    /// <summary>
    /// Shared creation pipeline for ducts, pipes and cable trays: straight segments, elbows at every
    /// corner, then links to the terminal connectors. Everything runs in one TransactionGroup so the
    /// whole route is one undo step and any failure rolls the model back unchanged (Rule R-A5).
    /// </summary>
    internal static class MepRouteAssembler
    {
        /// <summary>Segments shorter than this (decimal feet, ~3 mm) are skipped as degenerate.</summary>
        private const double MinSegmentFeet = 0.01;

        /// <summary>Creates one straight MEP curve between two points and applies its size.</summary>
        public delegate MEPCurve SegmentFactory(Document doc, XYZ p1, XYZ p2);

        public static DuctCreationResult Assemble(
            Document doc,
            IReadOnlyList<Vec3> routePoints,
            string operationName,
            SegmentFactory createSegment,
            Connector? startTerminal,
            Connector? endTerminal)
        {
            var createdCurveIds = new List<ElementId>();
            var createdFittingIds = new List<ElementId>();
            var warnings = new List<string>();

            using (var tg = new TransactionGroup(doc, "Smart MEP Router — " + operationName))
            {
                tg.Start();
                var failures = new RoutingFailuresPreprocessor();

                try
                {
                    using (var trans = new Transaction(doc, operationName))
                    {
                        FailureHandlingOptions handling = trans.GetFailureHandlingOptions();
                        handling.SetFailuresPreprocessor(failures);
                        handling.SetClearAfterRollback(true);
                        trans.SetFailureHandlingOptions(handling);
                        trans.Start();

                        // 1. Straight segments. Remember each segment's start point so elbows are placed at
                        //    the true corner even if a degenerate segment was skipped (previously the corner
                        //    index drifted by one after a skip and the wrong connectors were joined).
                        var curves = new List<MEPCurve>();
                        var segmentStarts = new List<XYZ>();
                        for (int i = 0; i < routePoints.Count - 1; i++)
                        {
                            XYZ p1 = routePoints[i].ToXyz();
                            XYZ p2 = routePoints[i + 1].ToXyz();
                            if (p1.DistanceTo(p2) < MinSegmentFeet) continue;

                            MEPCurve curve = createSegment(doc, p1, p2);
                            curves.Add(curve);
                            segmentStarts.Add(p1);
                            createdCurveIds.Add(curve.Id);
                        }

                        if (curves.Count == 0)
                        {
                            trans.RollBack();
                            tg.RollBack();
                            return DuctCreationResult.Failed("No valid segments could be created along the route.");
                        }

                        doc.Regenerate();

                        // 2. Elbows at every corner.
                        for (int i = 0; i < curves.Count - 1; i++)
                        {
                            XYZ corner = segmentStarts[i + 1];
                            Connector? c1 = GetClosestFreeConnector(curves[i], corner);
                            Connector? c2 = GetClosestFreeConnector(curves[i + 1], corner);
                            if (c1 == null || c2 == null)
                            {
                                trans.RollBack();
                                tg.RollBack();
                                return DuctCreationResult.Failed($"Corner {i + 1}: segment connectors not found.");
                            }

                            try
                            {
                                FamilyInstance elbow = doc.Create.NewElbowFitting(c1, c2);
                                if (elbow != null) createdFittingIds.Add(elbow.Id);
                            }
                            catch (Exception fittingEx)
                            {
                                trans.RollBack();
                                tg.RollBack();
                                return DuctCreationResult.Failed(
                                    $"Fitting placement failed at corner {i + 1} ({FormatPoint(corner)}): {fittingEx.Message}. " +
                                    "Check the routing preferences / fitting families of the type, or increase the segment length (the leg may be too short for the elbow).",
                                    failures.ErrorDescriptions,
                                    failures.FailingElementIds);
                            }
                        }

                        // 3. Terminal connections (FR-18).
                        LinkTerminal(curves[0], routePoints[0].ToXyz(), startTerminal, "Start", warnings);
                        LinkTerminal(curves[curves.Count - 1], routePoints[routePoints.Count - 1].ToXyz(), endTerminal, "End", warnings);

                        TransactionStatus status = trans.Commit();
                        if (status != TransactionStatus.Committed)
                        {
                            tg.RollBack();
                            string detail = failures.ErrorDescriptions.Count > 0
                                ? string.Join("; ", failures.ErrorDescriptions)
                                : "Revit transaction did not commit cleanly.";
                            return DuctCreationResult.Failed(detail, failures.ErrorDescriptions, failures.FailingElementIds, warnings);
                        }
                    }

                    tg.Assimilate();
                    if (failures.DismissedWarnings.Count > 0)
                    {
                        warnings.Add($"{failures.DismissedWarnings.Count} Revit warning(s) auto-dismissed: " +
                                     string.Join(" | ", Distinct(failures.DismissedWarnings, 3)));
                    }
                    return DuctCreationResult.Succeeded(createdCurveIds, createdFittingIds, warnings);
                }
                catch (Exception ex)
                {
                    if (tg.HasStarted()) tg.RollBack();
                    return DuctCreationResult.Failed($"{operationName} failed: {ex.Message}", failures.ErrorDescriptions, failures.FailingElementIds);
                }
            }
        }

        private static void LinkTerminal(MEPCurve curve, XYZ point, Connector? terminal, string which, List<string> warnings)
        {
            if (terminal == null) return;
            if (terminal.IsConnected && terminal.ConnectorType == ConnectorType.End)
            {
                warnings.Add($"{which} connector was already connected; the new run was placed but not linked to it.");
                return;
            }

            Connector? own = GetClosestFreeConnector(curve, point);
            if (own == null) return;

            double gap = own.Origin.DistanceTo(terminal.Origin);
            if (gap > 0.01)
            {
                warnings.Add($"{which} connector is {Units.FeetToMm(gap):F0} mm away from the run end; not linked.");
                return;
            }

            try
            {
                own.ConnectTo(terminal);
            }
            catch (Exception ex)
            {
                warnings.Add($"{which} terminal connector could not be linked: {ex.Message}");
            }
        }

        /// <summary>Nearest unconnected end connector of the curve; falls back to the nearest connector of any state.</summary>
        internal static Connector? GetClosestFreeConnector(MEPCurve curve, XYZ target)
        {
            ConnectorSet? set = curve?.ConnectorManager?.Connectors;
            if (set == null) return null;

            Connector? bestFree = null, bestAny = null;
            double dFree = double.MaxValue, dAny = double.MaxValue;
            foreach (Connector c in set)
            {
                if (c == null || c.ConnectorType != ConnectorType.End) continue;
                double d = c.Origin.DistanceTo(target);
                if (d < dAny) { dAny = d; bestAny = c; }
                if (!c.IsConnected && d < dFree) { dFree = d; bestFree = c; }
            }
            return bestFree ?? bestAny;
        }

        private static IEnumerable<string> Distinct(List<string> items, int max)
        {
            var seen = new HashSet<string>();
            foreach (string s in items)
            {
                if (seen.Count >= max) yield break;
                if (seen.Add(s)) yield return s;
            }
        }

        private static string FormatPoint(XYZ p) =>
            $"{Units.FeetToMm(p.X) / 1000:F2}, {Units.FeetToMm(p.Y) / 1000:F2}, {Units.FeetToMm(p.Z) / 1000:F2} m";
    }
}
