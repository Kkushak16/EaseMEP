using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using SmartMepRouter.Core.Connectors;
using SmartMepRouter.Revit.Controller;
using SmartMepRouter.Revit.Creation;
using SmartMepRouter.Revit.Services;
using CoreUnits = SmartMepRouter.Core.Geometry.Units;

namespace SmartMepRouter.Revit.Commands
{
    /// <summary>
    /// Batch Route: collect many start/end pairs first, then route them all in one go.
    /// Pairs are ordered least-flexible first (largest cross-section, then longest), and every finished run
    /// is real model geometry before the next search, so later runs automatically avoid earlier ones.
    /// The whole batch is one undo step.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    [Regeneration(RegenerationOption.Manual)]
    public class BatchRouteCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            UIDocument? uidoc = commandData.Application.ActiveUIDocument;
            if (uidoc == null) { message = "Open a project first."; return Result.Failed; }
            Document doc = uidoc.Document;

            // 1. Collect pairs.
            var pairs = new List<(PickedConnector Start, PickedConnector End)>();
            while (true)
            {
                int n = pairs.Count + 1;
                PickedConnector? start = CommandHelpers.PickConnector(uidoc, $"Batch Route pair {n}: pick START (Esc when all pairs are picked)");
                if (start == null) break;
                PickedConnector? end = CommandHelpers.PickConnector(uidoc, $"Batch Route pair {n}: pick END (Esc cancels this pair)");
                if (end == null) break;

                string? invalid = RouteEngine.Validate(start, end);
                if (invalid != null) { TaskDialog.Show(CommandHelpers.Title, $"Pair {n} skipped: {invalid}"); continue; }
                pairs.Add((start, end));
            }

            if (pairs.Count == 0) return Result.Cancelled;

            // 2. Order: big, inflexible runs first; long runs before short ones of the same size.
            var ordered = pairs
                .OrderByDescending(p => CrossSection(p.Start.Info))
                .ThenByDescending(p => p.Start.Info.Position.DistanceTo(p.End.Info.Position))
                .ToList();

            RouteSettings baseSettings = CommandHelpers.LoadSettings();
            var log = new List<string>();
            var createdIds = new List<ElementId>();
            int ok = 0;

            using (var group = new TransactionGroup(doc, "EaseMEP — Batch Route"))
            {
                group.Start();
                for (int i = 0; i < ordered.Count; i++)
                {
                    var (start, end) = ordered[i];
                    string tag = $"#{i + 1} {start.Label} → {end.Label}";
                    try
                    {
                        if (RouteEngine.HasMoved(doc, start) || RouteEngine.HasMoved(doc, end))
                        {
                            log.Add($"✗ {tag}: a connector changed during the batch (already used by an earlier run?).");
                            continue;
                        }

                        RouteSettings settings = CommandHelpers.ForPair(baseSettings, start);
                        PreparedRoute prepared = RouteEngine.Prepare(doc, start, end, settings);
                        RouteOutcome outcome = RouteEngine.Solve(prepared, CancellationToken.None);
                        if (!outcome.Success)
                        {
                            log.Add($"✗ {tag}: {outcome.Messages.FirstOrDefault() ?? "no route"}");
                            continue;
                        }

                        DuctCreationResult result = RouteEngine.Build(doc, prepared, outcome.Path);
                        if (result.Success)
                        {
                            ok++;
                            createdIds.AddRange(result.DuctIds);
                            createdIds.AddRange(result.FittingIds);
                            log.Add($"✓ {tag}: {result.DuctIds.Count} {RouteEngine.NounFor(settings.Discipline)}, {result.FittingIds.Count} fittings" +
                                    (result.Warnings.Count > 0 ? $" ({result.Warnings.Count} warning(s))" : ""));
                        }
                        else
                        {
                            log.Add($"✗ {tag}: {result.ErrorMessage}");
                        }
                    }
                    catch (Exception ex)
                    {
                        log.Add($"✗ {tag}: {ex.Message}");
                    }
                }

                if (ok > 0) group.Assimilate();
                else group.RollBack();
            }

            if (createdIds.Count > 0) uidoc.Selection.SetElementIds(createdIds);
            CommandHelpers.Report(
                $"Batch Route: {ok} of {ordered.Count} run(s) built" + (ok > 0 ? " — Ctrl+Z undoes the whole batch" : " — model unchanged"),
                log);
            return Result.Succeeded;
        }

        private static double CrossSection(ConnectorInfo i)
        {
            if (i.Shape == ConnectorShape.Round && i.DiameterFeet > 0) return Math.PI * i.DiameterFeet * i.DiameterFeet / 4.0;
            if (i.WidthFeet > 0 && i.HeightFeet > 0) return i.WidthFeet * i.HeightFeet;
            return CoreUnits.MmToFeet(50) * CoreUnits.MmToFeet(50);
        }
    }
}
