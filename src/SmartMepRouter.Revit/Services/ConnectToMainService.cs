using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;
using SmartMepRouter.Core.Connectors;
using SmartMepRouter.Core.Geometry;
using SmartMepRouter.Core.Spatial;
using SmartMepRouter.Revit.Controller;
using SmartMepRouter.Revit.Creation;
using SmartMepRouter.Revit.Extraction;
using CoreUnits = SmartMepRouter.Core.Geometry.Units;

namespace SmartMepRouter.Revit.Services
{
    /// <summary>Outcome for one terminal.</summary>
    public sealed class TapResult
    {
        public ElementId TerminalId { get; internal set; } = ElementId.InvalidElementId;
        public string Label { get; internal set; } = string.Empty;
        public bool Success { get; internal set; }
        /// <summary>"takeoff" or "tee" when connected.</summary>
        public string FittingKind { get; internal set; } = string.Empty;
        public List<string> Messages { get; } = new List<string>();
        public List<ElementId> CreatedIds { get; } = new List<ElementId>();
        public List<ElementId> BlockingIds { get; } = new List<ElementId>();
    }

    public sealed class ConnectToMainReport
    {
        public List<TapResult> Results { get; } = new List<TapResult>();
        public int Succeeded => Results.Count(r => r.Success);
        public IEnumerable<ElementId> CreatedIds => Results.SelectMany(r => r.CreatedIds);
    }

    /// <summary>
    /// Connect-to-Main: routes a branch from each terminal connector (air terminal, fixture, equipment or an
    /// open duct/pipe end) to the nearest point on a selected main duct or pipe, then joins it with a
    /// takeoff (tap) or a tee. Branches arrive perpendicular to the main, avoid the same obstacles as
    /// Smart Route, and each terminal is its own sub-step: a failure rolls back only that branch.
    /// Must run on the Revit API thread. Shows no UI.
    /// </summary>
    public static class ConnectToMainService
    {
        private static readonly XYZ[] Axes =
        {
            XYZ.BasisX, -XYZ.BasisX, XYZ.BasisY, -XYZ.BasisY, XYZ.BasisZ, -XYZ.BasisZ
        };

        public static ConnectToMainReport Connect(Document doc, MEPCurve main, IList<Connector> terminals, RouteSettings baseSettings)
        {
            if (doc == null) throw new ArgumentNullException(nameof(doc));
            if (main == null) throw new ArgumentNullException(nameof(main));
            var report = new ConnectToMainReport();

            MepDiscipline? mainDiscipline = main is Duct ? MepDiscipline.Duct : main is Pipe ? MepDiscipline.Pipe : (MepDiscipline?)null;
            if (mainDiscipline == null)
            {
                report.Results.Add(Fail(ElementId.InvalidElementId, "Main", "The main must be a duct or a pipe (cable trays and conduits have no tees in the API)."));
                return report;
            }

            // The main is split by every tee, so keep all of its pieces and pick the right one per terminal.
            var mainPieces = new List<ElementId> { main.Id };

            // Large branches first (they need the most room), then nearest first.
            XYZ mainMid = ((LocationCurve)main.Location).Curve.Evaluate(0.5, true);
            var ordered = terminals
                .Where(c => c != null)
                .OrderByDescending(c => Size(c))
                .ThenBy(c => c.Origin.DistanceTo(mainMid))
                .ToList();

            using (var outer = new TransactionGroup(doc, "EaseMEP — Connect to Main"))
            {
                outer.Start();
                foreach (Connector terminal in ordered)
                {
                    TapResult r = ConnectOne(doc, terminal, mainPieces, mainDiscipline.Value, baseSettings);
                    report.Results.Add(r);
                }

                if (report.Succeeded > 0) outer.Assimilate();
                else outer.RollBack();
            }
            return report;
        }

        private static TapResult ConnectOne(Document doc, Connector terminal, List<ElementId> mainPieces, MepDiscipline discipline, RouteSettings baseSettings)
        {
            Element owner = terminal.Owner;
            string label = $"{owner.Category?.Name} {owner.Id}";
            var r = new TapResult { TerminalId = owner.Id, Label = label };

            if (terminal.IsConnected)
                return Fail(r, "already connected");

            ConnectorInfo? info = ConnectorReader.FromConnector(terminal, owner.Id);
            if (info == null) return Fail(r, "connector could not be read");
            if (info.Discipline != discipline)
                return Fail(r, $"is {info.Discipline}, the main is {discipline}");

            // 1. Tap point: projection of the terminal onto the nearest main piece, kept away from the ends
            //    so the fitting fits.
            double branchSize = Math.Max(info.DiameterFeet, Math.Max(info.WidthFeet, info.HeightFeet));
            if (branchSize <= 0) branchSize = CoreUnits.MmToFeet(100);
            if (!TryFindTap(doc, terminal.Origin, mainPieces, branchSize, out MEPCurve? piece, out XYZ tap, out XYZ normal, out double mainHalf, out string? why))
                return Fail(r, why ?? "no usable tap point on the main");

            // 2. Route from the terminal to a point just outside the main's clearance zone, approaching
            //    perpendicular to it; the final straight leg then runs into the main.
            RouteSettings settings = baseSettings.ForConnector(info);
            double clearance = CoreUnits.MmToFeet(settings.ClearanceMm) + CoreUnits.MmToFeet(Math.Max(0, settings.InsulationMm));
            double standoff = mainHalf + clearance + branchSize / 2 + RouteEngine.CellSizeFeet;
            XYZ approach = tap + normal * standoff;

            var start = new PickedConnector(owner.Id, terminal.Id, info, label);
            var endInfo = new ConnectorInfo
            {
                Id = "-2",
                Position = approach.ToVec3(),
                Direction = normal.ToVec3(),
                Shape = info.Shape,
                WidthFeet = info.WidthFeet,
                HeightFeet = info.HeightFeet,
                DiameterFeet = info.DiameterFeet,
                Discipline = info.Discipline
            };
            var end = new PickedConnector(ElementId.InvalidElementId, -2, endInfo, "tap on main");

            PreparedRoute prepared = RouteEngine.Prepare(doc, start, end, settings);
            List<Vec3> path;
            // Terminal faces the main on the tap's normal line: a straight branch, no search needed. The part
            // outside the main's clearance zone must still be clash-free.
            bool straight = IsStraightDrop(terminal, tap, normal) &&
                ((terminal.Origin - tap).DotProduct(normal) <= standoff ||
                 !CollisionVerifier.Verify(new List<Vec3> { terminal.Origin.ToVec3(), approach.ToVec3() }, prepared.UniformObstacles).HasCollisions);
            if (straight)
            {
                path = new List<Vec3> { terminal.Origin.ToVec3(), tap.ToVec3() };
            }
            else
            {
                RouteOutcome outcome = RouteEngine.Solve(prepared, CancellationToken.None);
                if (!outcome.Success)
                {
                    r.BlockingIds.AddRange(RouteEngine.ParseHostIds(outcome.BlockingElementIds));
                    return Fail(r, "no clash-free branch route: " + string.Join(" ", outcome.Messages.Take(1)));
                }
                path = AppendLeg(outcome.Path, tap.ToVec3());
            }

            using (var tg = new TransactionGroup(doc, "EaseMEP — tap " + label))
            {
                tg.Start();

                DuctCreationResult built = RouteEngine.Build(doc, prepared, path);
                if (!built.Success)
                {
                    tg.RollBack();
                    r.BlockingIds.AddRange(built.FailingElementIds);
                    return Fail(r, "branch could not be built: " + built.ErrorMessage);
                }
                r.CreatedIds.AddRange(built.DuctIds);
                r.CreatedIds.AddRange(built.FittingIds);

                MEPCurve? lastBranch = built.DuctIds.Count == 0 ? null : doc.GetElement(built.DuctIds[built.DuctIds.Count - 1]) as MEPCurve;
                Connector? branchEnd = lastBranch == null ? null : MepRouteAssembler.GetClosestFreeConnector(lastBranch, tap);
                if (branchEnd == null)
                {
                    tg.RollBack();
                    return Fail(r, "branch end connector not found");
                }

                if (!TryJoin(doc, piece!, branchEnd, tap, discipline, mainPieces, r, out string joinError))
                {
                    tg.RollBack();
                    r.CreatedIds.Clear();
                    return Fail(r, "fitting could not be placed (" + joinError + "). Check the Junction routing preference of the main's type.");
                }

                tg.Assimilate();
            }

            r.Success = true;
            r.Messages.Add($"connected with a {r.FittingKind} ({path.Count - 1} segment(s))");
            return r;
        }

        /// <summary>Takeoff first for ducts (keeps the main whole), tee first for pipes; each attempt is rolled back on failure.</summary>
        private static bool TryJoin(Document doc, MEPCurve piece, Connector branchEnd, XYZ tap, MepDiscipline discipline,
                                    List<ElementId> mainPieces, TapResult r, out string error)
        {
            var errors = new List<string>();
            Func<bool>[] attempts = discipline == MepDiscipline.Duct
                ? new Func<bool>[] { () => Takeoff(), () => Tee() }
                : new Func<bool>[] { () => Tee(), () => Takeoff() };

            foreach (Func<bool> attempt in attempts)
            {
                if (attempt()) { error = string.Empty; return true; }
            }
            error = string.Join("; ", errors);
            return false;

            bool Takeoff() => Run("takeoff", () =>
            {
                FamilyInstance f = doc.Create.NewTakeoffFitting(branchEnd, piece);
                if (f == null) throw new InvalidOperationException("no takeoff family");
                r.CreatedIds.Add(f.Id);
            });

            bool Tee() => Run("tee", () =>
            {
                ElementId newId = discipline == MepDiscipline.Duct
                    ? MechanicalUtils.BreakCurve(doc, piece.Id, tap)
                    : PlumbingUtils.BreakCurve(doc, piece.Id, tap);
                doc.Regenerate();
                var other = (MEPCurve)doc.GetElement(newId);
                Connector? a = ConnectorNear(piece, tap);
                Connector? b = ConnectorNear(other, tap);
                if (a == null || b == null) throw new InvalidOperationException("main split connectors not found");
                FamilyInstance f = doc.Create.NewTeeFitting(a, b, branchEnd);
                if (f == null) throw new InvalidOperationException("no tee family");
                r.CreatedIds.Add(f.Id);
                mainPieces.Add(newId);
            });

            bool Run(string kind, Action action)
            {
                var failures = new RoutingFailuresPreprocessor();
                using (var t = new Transaction(doc, "EaseMEP — " + kind))
                {
                    FailureHandlingOptions fho = t.GetFailureHandlingOptions();
                    fho.SetFailuresPreprocessor(failures);
                    fho.SetClearAfterRollback(true);
                    t.SetFailureHandlingOptions(fho);
                    t.Start();
                    try
                    {
                        int before = r.CreatedIds.Count;
                        action();
                        if (t.Commit() == TransactionStatus.Committed)
                        {
                            r.FittingKind = kind;
                            return true;
                        }
                        r.CreatedIds.RemoveRange(before, r.CreatedIds.Count - before);
                        errors.Add(kind + ": " + (failures.ErrorDescriptions.FirstOrDefault() ?? "rolled back"));
                    }
                    catch (Exception ex)
                    {
                        if (t.HasStarted() && !t.HasEnded()) t.RollBack();
                        errors.Add(kind + ": " + ex.Message);
                    }
                    return false;
                }
            }
        }

        private static Connector? ConnectorNear(MEPCurve c, XYZ p)
        {
            Connector? best = null;
            double d = 0.05; // within ~15 mm
            foreach (Connector k in c.ConnectorManager.Connectors)
            {
                if (k.ConnectorType != ConnectorType.End || k.IsConnected) continue;
                double dk = k.Origin.DistanceTo(p);
                if (dk < d) { d = dk; best = k; }
            }
            return best;
        }

        /// <summary>
        /// Projects the terminal onto every main piece and keeps the nearest one whose clamped projection is
        /// far enough from its ends. The approach direction is the world axis perpendicular to the main that
        /// points most towards the terminal, so the branch arrives square to the main.
        /// </summary>
        internal static bool TryFindTap(Document doc, XYZ terminal, List<ElementId> pieces, double branchSize,
                                        out MEPCurve? best, out XYZ tap, out XYZ normal, out double mainHalf, out string? why)
        {
            best = null; tap = XYZ.Zero; normal = XYZ.BasisZ; mainHalf = 0; why = null;
            double bestDist = double.MaxValue;

            foreach (ElementId id in pieces)
            {
                if (!(doc.GetElement(id) is MEPCurve c) || !(c.Location is LocationCurve lc) || !(lc.Curve is Line line))
                    continue;

                XYZ a = line.GetEndPoint(0), b = line.GetEndPoint(1);
                XYZ axis = (b - a).Normalize();
                double len = a.DistanceTo(b);
                double half = HalfSizeOf(c, XYZ.BasisZ);
                double margin = Math.Max(half, branchSize) + branchSize / 2 + CoreUnits.MmToFeet(150);
                if (len < 2 * margin) { why ??= "the main is too short for a fitting here"; continue; }

                double t = Math.Max(margin, Math.Min(len - margin, (terminal - a).DotProduct(axis)));
                XYZ p = a + axis * t;

                XYZ toTerminal = terminal - p;
                XYZ? n = null;
                double bestDot = 0;
                foreach (XYZ ax in Axes)
                {
                    if (Math.Abs(ax.DotProduct(axis)) > 0.01) continue;
                    double dot = ax.DotProduct(toTerminal);
                    if (dot > bestDot) { bestDot = dot; n = ax; }
                }
                if (n == null) { why ??= "the main is not axis-aligned, or the terminal lies on its axis"; continue; }

                double h = HalfSizeOf(c, n);
                if (bestDot < h + branchSize / 2) { why ??= "the terminal is too close to the main"; continue; }

                double dist = toTerminal.GetLength();
                if (dist < bestDist)
                {
                    bestDist = dist; best = c; tap = p; normal = n; mainHalf = h;
                }
            }
            return best != null;
        }

        /// <summary>Half the main's size measured along <paramref name="dir"/> (width sideways, height vertically).</summary>
        private static double HalfSizeOf(MEPCurve c, XYZ dir)
        {
            double d = Param(c, BuiltInParameter.RBS_PIPE_OUTER_DIAMETER);
            if (d <= 0) d = Param(c, BuiltInParameter.RBS_CURVE_DIAMETER_PARAM);
            if (d > 0) return d / 2;
            double w = Param(c, BuiltInParameter.RBS_CURVE_WIDTH_PARAM);
            double h = Param(c, BuiltInParameter.RBS_CURVE_HEIGHT_PARAM);
            if (w <= 0 && h <= 0) return 0.25;
            bool horizontalMain = Math.Abs(((Line)((LocationCurve)c.Location).Curve).Direction.Z) < 0.01;
            if (!horizontalMain) return Math.Max(w, h) / 2;
            return Math.Abs(dir.Z) > 0.5 ? h / 2 : w / 2;
        }

        private static double Param(Element e, BuiltInParameter bip)
        {
            Parameter? p = e.get_Parameter(bip);
            return p != null && p.HasValue && p.StorageType == StorageType.Double ? p.AsDouble() : 0.0;
        }

        private static double Size(Connector c)
        {
            try
            {
                return c.Shape == ConnectorProfileType.Round ? c.Radius * 2 : Math.Max(c.Width, c.Height);
            }
            catch (Autodesk.Revit.Exceptions.InvalidOperationException) { return 0; }
        }

        /// <summary>True when the terminal lies on the tap's normal line and its connector faces the main.</summary>
        private static bool IsStraightDrop(Connector terminal, XYZ tap, XYZ normal)
        {
            XYZ off = terminal.Origin - tap;
            XYZ lateral = off - normal * off.DotProduct(normal);
            if (lateral.GetLength() > 0.003 || off.DotProduct(normal) <= 0) return false;
            return terminal.CoordinateSystem.BasisZ.DotProduct(-normal) > 0.999;
        }

        /// <summary>Adds the final leg into the main, merging it with the last segment when they are collinear.</summary>
        private static List<Vec3> AppendLeg(IReadOnlyList<Vec3> path, Vec3 tap)
        {
            var result = path.ToList();
            if (result.Count >= 2)
            {
                Vec3 a = result[result.Count - 2], b = result[result.Count - 1];
                XYZ d1 = (b.ToXyz() - a.ToXyz()).Normalize();
                XYZ d2 = (tap.ToXyz() - b.ToXyz()).Normalize();
                if (d1.DotProduct(d2) > 0.9999) result.RemoveAt(result.Count - 1);
            }
            result.Add(tap);
            return result;
        }

        private static TapResult Fail(TapResult r, string message)
        {
            r.Success = false;
            r.Messages.Add(message);
            return r;
        }

        private static TapResult Fail(ElementId id, string label, string message) =>
            Fail(new TapResult { TerminalId = id, Label = label }, message);
    }
}
