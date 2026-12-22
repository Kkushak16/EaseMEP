using System;
using System.Collections.Generic;
using System.Threading;
using Autodesk.Revit.DB;
using SmartMepRouter.Core.Connectors;
using SmartMepRouter.Core.Geometry;
using SmartMepRouter.Core.Post;
using SmartMepRouter.Core.Search;
using SmartMepRouter.Core.Sizing;
using SmartMepRouter.Core.Spatial;
using SmartMepRouter.Revit.Commands;
using SmartMepRouter.Revit.Controller;
using SmartMepRouter.Revit.Creation;
using SmartMepRouter.Revit.Extraction;
using CoreUnits = SmartMepRouter.Core.Geometry.Units;

namespace SmartMepRouter.Revit.Services
{
    /// <summary>Everything the Revit-free search needs, captured on the API thread.</summary>
    public sealed class PreparedRoute
    {
        internal PreparedRoute(PickedConnector start, PickedConnector end, RouteSettings settings, ExtractionResult extraction,
                               ExtractionOptions options, ConnectorShape shape, double widthFeet, double heightFeet, double diameterFeet)
        {
            Start = start; End = end; Settings = settings; Extraction = extraction; Options = options;
            RawObstacles = extraction.Obstacles;
            double inflation = options.ClearanceFeet + options.InsulationFeet + Math.Max(widthFeet, heightFeet) * 0.5;
            var inflated = new List<IObstacle>(RawObstacles.Count);
            foreach (IObstacle o in RawObstacles) inflated.Add(o.Inflate(inflation));
            UniformObstacles = inflated;
            Shape = shape; WidthFeet = widthFeet; HeightFeet = heightFeet; DiameterFeet = diameterFeet;
        }

        public PickedConnector Start { get; }
        public PickedConnector End { get; }
        public RouteSettings Settings { get; }
        public ExtractionResult Extraction { get; }

        /// <summary>Obstacles exactly as modelled (no clearance). Used by the directional search.</summary>
        public IReadOnlyList<IObstacle> RawObstacles { get; }

        /// <summary>
        /// Obstacles inflated by clearance + insulation + max half-size in every direction. Conservative;
        /// used by the non-directional search, endpoint alignment and the independent collision check.
        /// </summary>
        public IReadOnlyList<IObstacle> UniformObstacles { get; }
        public ExtractionOptions Options { get; }
        public ConnectorShape Shape { get; }
        public double WidthFeet { get; }
        public double HeightFeet { get; }
        public double DiameterFeet { get; }

        /// <summary>Soft keep-out zones: they add cost to the search instead of blocking it.</summary>
        public List<CostZone> CostZones { get; } = new List<CostZone>();
    }

    /// <summary>Outcome of a search: a verified path, or messages explaining why there is none.</summary>
    public sealed class RouteOutcome
    {
        public bool Success { get; internal set; }
        public IReadOnlyList<Vec3> Path { get; internal set; } = Array.Empty<Vec3>();
        public List<string> Messages { get; } = new List<string>();
        public List<string> BlockingElementIds { get; } = new List<string>();
        public double SearchTimeMs { get; internal set; }
    }

    /// <summary>
    /// Single routing pipeline used by the dialog, Quick Route and Batch Route:
    /// validate → extract (API thread) → search + verify (any thread) → build (API thread).
    /// </summary>
    public static class RouteEngine
    {
        /// <summary>Grid cell edge in decimal feet (about 152 mm).</summary>
        public const double CellSizeFeet = 0.5;

        private const int WideningRetries = 2;
        private const double WideningStepFeet = 5.0;

        /// <summary>Returns a user-facing reason the pair cannot be routed, or null when it is valid.</summary>
        public static string? Validate(PickedConnector? start, PickedConnector? end)
        {
            if (start == null || end == null) return null;
            if (start.IsFreePoint) return "The start must be a connector (only the end may be a free point).";
            if (!end.IsFreePoint && start.OwnerId == end.OwnerId && start.ConnectorId == end.ConnectorId)
                return "Start and end are the same connector.";
            if (!end.IsFreePoint && start.Info.Discipline != end.Info.Discipline)
                return $"Discipline mismatch: start is {start.Info.Discipline}, end is {end.Info.Discipline}. Pick connectors of the same system type.";
            if (start.Info.Position.DistanceTo(end.Info.Position) < CellSizeFeet)
                return "Start and end are closer than one grid cell (~150 mm); connect them manually.";
            return null;
        }

        /// <summary>Extracts obstacles and freezes sizes. Must run on the Revit API thread.</summary>
        public static PreparedRoute Prepare(Document doc, PickedConnector start, PickedConnector end, RouteSettings settings)
        {
            ConnectorInfo s = start.Info;
            ConnectorShape shape;
            double width, height, diameter;

            switch (settings.Discipline)
            {
                case MepDiscipline.Pipe:
                    shape = ConnectorShape.Round;
                    diameter = s.DiameterFeet > 0 ? s.DiameterFeet : CoreUnits.MmToFeet(75.0);
                    width = height = diameter;
                    break;
                case MepDiscipline.CableTray:
                    shape = ConnectorShape.Rectangular;
                    width = s.WidthFeet > 0 ? s.WidthFeet : CoreUnits.MmToFeet(300.0);
                    height = s.HeightFeet > 0 ? s.HeightFeet : CoreUnits.MmToFeet(100.0);
                    diameter = Math.Max(width, height);
                    break;
                default:
                    shape = settings.IsRectangular ? ConnectorShape.Rectangular : ConnectorShape.Round;
                    diameter = s.DiameterFeet > 0 ? s.DiameterFeet : CoreUnits.MmToFeet(300.0);
                    width = s.WidthFeet > 0 ? s.WidthFeet : CoreUnits.MmToFeet(300.0);
                    height = s.HeightFeet > 0 ? s.HeightFeet : CoreUnits.MmToFeet(200.0);
                    if (shape == ConnectorShape.Round) width = height = diameter;
                    break;
            }

            var options = new ExtractionOptions
            {
                Shape = shape,
                IncludeStructuralColumns = settings.IncludeColumns,
                IncludeStructuralFraming = settings.IncludeFraming,
                IncludeWalls = settings.IncludeWalls,
                IncludeCeilings = settings.IncludeCeilings,
                IncludeExistingMep = settings.IncludeExistingMep,
                IncludeGenericModels = settings.IncludeKeepOutZones,
                IncludeLinkedModels = settings.IncludeLinks,
                ClearanceFeet = CoreUnits.MmToFeet(settings.ClearanceMm),
                InsulationFeet = CoreUnits.MmToFeet(Math.Max(0.0, settings.InsulationMm)),
                DuctWidthFeet = width,
                DuctHeightFeet = height,
                DiameterFeet = diameter,
                WideningMarginFeet = WideningRetries * WideningStepFeet,
                SkipInflation = true
            };
            options.ExcludedElementIds.Add(start.OwnerId);
            if (!end.IsFreePoint) options.ExcludedElementIds.Add(end.OwnerId);

            // Soft zones: take EaseMEP keep-out shapes out of the obstacle set and hand them to the cost model.
            var zones = new List<CostZone>();
            if (settings.IncludeKeepOutZones && settings.SoftKeepOutZones)
            {
                foreach (DirectShape ds in new FilteredElementCollector(doc).OfClass(typeof(DirectShape)))
                {
                    if (ds.Name != KeepOutZoneCommand.ZoneName) continue;
                    BoundingBoxXYZ? bb = ds.get_BoundingBox(null);
                    if (bb == null) continue;
                    options.ExcludedElementIds.Add(ds.Id);
                    zones.Add(new CostZone(new Aabb(bb.Min.ToVec3(), bb.Max.ToVec3()), settings.ZonePenalty, "host_" + ds.Id));
                }
            }

            ExtractionResult extraction = ObstacleExtractor.Extract(doc, s.Position.ToXyz(), end.Info.Position.ToXyz(), options);
            var prepared = new PreparedRoute(start, end, settings, extraction, options, shape, width, height, diameter);
            prepared.CostZones.AddRange(zones);
            return prepared;
        }

        /// <summary>Revit-free search, alignment and verification. Safe on a worker thread.</summary>
        public static RouteOutcome Solve(PreparedRoute p, CancellationToken token)
        {
            var outcome = new RouteOutcome();
            CostModel cost = p.Settings.PreferShortest ? CostModel.ShortestLength : CostModel.FewerBends;
            cost.Allow45DegreeBends = p.Settings.Allow45DegreeBends;
            cost.ApplyCellSize(CellSizeFeet);
            cost.CostZones.AddRange(p.CostZones);

            Direction3D startDir = Direction3DExtensions.FromVector(p.Start.Info.Direction);
            // A free point has no approach direction (zero vector); a virtual tap point on a main carries one.
            Vec3 ed = p.End.Info.Direction;
            Direction3D endDir = ed.X * ed.X + ed.Y * ed.Y + ed.Z * ed.Z < 1e-12 ? Direction3D.None : Direction3DExtensions.FromVector(ed);
            bool directional = p.Shape == ConnectorShape.Rectangular;

            var router = new CorridorWideningRouter(
                new Router(cost),
                new CorridorWideningOptions { MaxRetries = WideningRetries, ExpansionMarginFeet = WideningStepFeet, EnableWideningOnNoPath = true });

            RouteResult result = router.RouteWithWidening(
                p.Start.Info.Position,
                p.End.Info.Position,
                // Directional mode inflates per travel direction inside the grid, so it needs raw geometry;
                // passing pre-inflated obstacles (as before) counted clearance and half-size twice.
                directional ? p.RawObstacles : p.UniformObstacles,
                p.Extraction.CorridorBounds,
                CellSizeFeet,
                startDir,
                endDir,
                enableDirectional: directional,
                ductWidthFeet: p.WidthFeet,
                ductHeightFeet: p.HeightFeet,
                clearanceAndInsulationFeet: p.Options.ClearanceFeet + p.Options.InsulationFeet,
                cancellationToken: token);

            outcome.SearchTimeMs = result.SearchTimeMs;
            if (!result.IsSuccess)
            {
                outcome.Messages.Add(result.FailureReport != null ? result.FailureReport.FormattedSummary() : $"{result.Status}: {result.Message}");
                outcome.BlockingElementIds.AddRange(result.BlockingElementIds);
                return outcome;
            }

            List<Vec3> aligned = EndpointAligner.Align(result.Points, p.Start.Info.Position, p.End.Info.Position, p.UniformObstacles);

            // Gravity drainage: give every horizontal leg a constant fall towards the lower end.
            if (p.Settings.Discipline == MepDiscipline.Pipe && p.Settings.PipeSlopePercent > 0)
            {
                SlopeResult sloped = SlopeShaper.Apply(aligned, p.Settings.PipeSlopePercent / 100.0);
                if (!sloped.Success)
                {
                    outcome.Messages.Add("Sloped route not possible: " + sloped.Error);
                    return outcome;
                }
                aligned = sloped.Points;
            }

            // R-T2: independent exact collision check before anything reaches the Revit layer.
            CollisionVerificationResult verification = CollisionVerifier.Verify(aligned, p.UniformObstacles);
            if (verification.HasCollisions)
            {
                outcome.Messages.Add("Route rejected: the independent collision check found a clash with " +
                                     string.Join(", ", verification.CollidingObstacleIds) +
                                     ". Increase clearance, move the connectors, or allow 45° bends.");
                outcome.BlockingElementIds.AddRange(verification.CollidingObstacleIds);
                return outcome;
            }

            // An elbow needs at least about one profile size of straight leg; 150 mm is the floor.
            double minLeg = Math.Max(CoreUnits.MmToFeet(150.0), Math.Max(p.WidthFeet, p.HeightFeet));
            FittingFeasibilityResult feasibility = FittingFeasibility.Verify(aligned, minLeg);
            if (!feasibility.IsFeasible)
            {
                foreach (string v in feasibility.Violations)
                    outcome.Messages.Add("Fabrication warning: " + v);
            }

            outcome.Success = true;
            outcome.Path = aligned;
            outcome.Messages.Add($"Route solved in {result.SearchTimeMs:F0} ms: {aligned.Count - 1} segments, {PathSimplifier.CountBends(aligned)} elbows, " +
                                 $"{CoreUnits.FeetToMm(PathSimplifier.ComputeTotalLength(aligned)) / 1000.0:F2} m, 0 collisions" +
                                 (p.Settings.Discipline == MepDiscipline.Pipe && p.Settings.PipeSlopePercent > 0 ? $", sloped {p.Settings.PipeSlopePercent:0.##}%" : string.Empty));
            if (p.CostZones.Count > 0)
                outcome.Messages.Add($"Soft keep-out zones: {p.CostZones.Count} (avoidance cost {p.Settings.ZonePenalty:0.#}x).");
            string? pressure = PressureDropSummary(p, aligned);
            if (pressure != null) outcome.Messages.Add(pressure);
            return outcome;
        }

        /// <summary>
        /// Pressure-drop estimate of the solved path, or null for cable trays or when no flow is known.
        /// Ducts: standard air in galvanised steel. Pipes: water at 20 C in commercial steel.
        /// </summary>
        public static string? PressureDropSummary(PreparedRoute p, IReadOnlyList<Vec3> path)
        {
            if (p.Settings.Discipline == MepDiscipline.CableTray) return null;

            const double CubicMetresPerCubicFoot = 0.028316846592;
            double flowM3s = p.Settings.DesignFlowLps > 0
                ? p.Settings.DesignFlowLps / 1000.0
                : p.Start.Info.FlowCfs * CubicMetresPerCubicFoot;
            if (flowM3s <= 0)
                return "Pressure drop: no design flow on the start connector. Enter a Design Flow to get an estimate.";

            bool pipe = p.Settings.Discipline == MepDiscipline.Pipe;
            double feetToM = CoreUnits.MmPerFoot / 1000.0;
            double dh = p.Shape == ConnectorShape.Rectangular
                ? Hydraulics.EquivalentDiameter(p.WidthFeet, p.HeightFeet) * feetToM
                : p.DiameterFeet * feetToM;
            if (dh <= 0) return null;

            PressureDropResult r = Hydraulics.RunPressureDrop(
                path, flowM3s, dh,
                pipe ? Fluid.Water20C : Fluid.Air20C,
                pipe ? Roughness.CommercialSteelPipe : Roughness.GalvanizedSteelDuct);

            return $"Est. pressure drop: {r.TotalPa:F0} Pa (friction {r.FrictionPa:F0} + {r.ElbowCount} elbows {r.FittingPa:F0}), " +
                   $"{flowM3s * 1000.0:F0} L/s, {r.VelocityMs:F1} m/s, {r.FrictionPa / Math.Max(r.StraightLengthM, 1e-9):F2} Pa/m.";
        }

        /// <summary>Creates the native elements. Must run on the Revit API thread.</summary>
        public static DuctCreationResult Build(Document doc, PreparedRoute p, IReadOnlyList<Vec3> path)
        {
            Connector? startConn = ResolveConnector(doc, p.Start);
            Connector? endConn = p.End.IsFreePoint ? null : ResolveConnector(doc, p.End);

            switch (p.Settings.Discipline)
            {
                case MepDiscipline.Pipe:
                    return PipeBuilder.CreatePipeRoute(doc, path, new PipeCreationOptions
                    {
                        DiameterFeet = p.DiameterFeet,
                        StartTerminalConnector = startConn,
                        EndTerminalConnector = endConn
                    });
                case MepDiscipline.CableTray:
                    return CableTrayBuilder.CreateCableTrayRoute(doc, path, new CableTrayCreationOptions
                    {
                        WidthFeet = p.WidthFeet,
                        HeightFeet = p.HeightFeet,
                        StartTerminalConnector = startConn,
                        EndTerminalConnector = endConn
                    });
                default:
                    return DuctBuilder.CreateDuctRoute(doc, path, new DuctCreationOptions
                    {
                        Shape = p.Shape,
                        WidthFeet = p.WidthFeet,
                        HeightFeet = p.HeightFeet,
                        DiameterFeet = p.DiameterFeet,
                        StartTerminalConnector = startConn,
                        EndTerminalConnector = endConn
                    });
            }
        }

        public static string NounFor(MepDiscipline d) =>
            d == MepDiscipline.Pipe ? "pipes" : d == MepDiscipline.CableTray ? "cable trays" : "ducts";

        /// <summary>Re-reads the live connector; returns null if the element was deleted or changed.</summary>
        public static Connector? ResolveConnector(Document doc, PickedConnector picked)
        {
            if (picked.IsFreePoint) return null;
            Element? owner = doc.GetElement(picked.OwnerId);
            if (owner == null) return null;
            ConnectorSet? connectors = ConnectorReader.GetConnectorSet(owner);
            if (connectors == null) return null;
            foreach (Connector c in connectors)
            {
                if (c.Id == picked.ConnectorId) return c;
            }
            return null;
        }

        /// <summary>
        /// True when the picked connector moved since it was picked (user edited the model between Pick and
        /// Generate). Building onto stale coordinates would leave a gap or a misaligned link.
        /// </summary>
        public static bool HasMoved(Document doc, PickedConnector picked)
        {
            if (picked.IsFreePoint) return false;
            Connector? live = ResolveConnector(doc, picked);
            return live == null || live.Origin.DistanceTo(picked.Info.Position.ToXyz()) > 0.003;
        }

        /// <summary>Converts "host_123" blocking ids from the router to host ElementIds (links are skipped).</summary>
        public static List<ElementId> ParseHostIds(IEnumerable<string> ids)
        {
            var result = new List<ElementId>();
            foreach (string id in ids)
            {
                if (id.StartsWith("host_", StringComparison.Ordinal) &&
                    long.TryParse(id.Substring(5), out long value))
                {
                    result.Add(new ElementId(value)); // Int64 ctor exists in every targeted API (2024+)
                }
            }
            return result;
        }
    }
}
