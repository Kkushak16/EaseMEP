using System;
using System.Linq;
using System.Threading;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using SmartMepRouter.Revit.Controller;
using SmartMepRouter.Revit.Creation;
using SmartMepRouter.Revit.Services;

namespace SmartMepRouter.Revit.Commands
{
    /// <summary>
    /// Quick Route: pick start → pick end → the run is built immediately with the saved dialog settings,
    /// then it asks for the next pair. Esc ends. Each run is its own undo step. No dialog, no preview —
    /// the same collision verification still gates every build.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    [Regeneration(RegenerationOption.Manual)]
    public class QuickRouteCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            UIDocument? uidoc = commandData.Application.ActiveUIDocument;
            if (uidoc == null) { message = "Open a project first."; return Result.Failed; }
            Document doc = uidoc.Document;
            RouteSettings baseSettings = CommandHelpers.LoadSettings();

            int built = 0, failed = 0;
            while (true)
            {
                PickedConnector? start = CommandHelpers.PickConnector(uidoc, "Quick Route: pick the START element (Esc to finish)");
                if (start == null) break;
                PickedConnector? end = CommandHelpers.PickConnector(uidoc, "Quick Route: pick the END element (Esc to finish)");
                if (end == null) break;

                string? invalid = RouteEngine.Validate(start, end);
                if (invalid != null)
                {
                    TaskDialog.Show(CommandHelpers.Title, invalid);
                    continue;
                }

                RouteSettings settings = CommandHelpers.ForPair(baseSettings, start);
                PreparedRoute prepared = RouteEngine.Prepare(doc, start, end, settings);
                RouteOutcome outcome = RouteEngine.Solve(prepared, CancellationToken.None);

                if (!outcome.Success)
                {
                    failed++;
                    var hostIds = RouteEngine.ParseHostIds(outcome.BlockingElementIds);
                    if (hostIds.Count > 0) uidoc.Selection.SetElementIds(hostIds);
                    CommandHelpers.Report("No route found — model unchanged", outcome.Messages.Concat(new[]
                    {
                        hostIds.Count > 0 ? "The blocking host elements are now selected." : string.Empty,
                        "Tip: open Smart Route to adjust clearance, obstacle filters or allow 45° bends."
                    }));
                    continue;
                }

                DuctCreationResult result = RouteEngine.Build(doc, prepared, outcome.Path);
                if (result.Success)
                {
                    built++;
                    if (result.Warnings.Count > 0)
                        CommandHelpers.Report($"Route built with {result.Warnings.Count} warning(s)", result.Warnings);
                }
                else
                {
                    failed++;
                    CommandHelpers.Report("Generation failed — model unchanged", new[] { result.ErrorMessage ?? "Unknown error" });
                }
            }

            if (built + failed > 0)
                TaskDialog.Show(CommandHelpers.Title, $"Quick Route finished: {built} run(s) built, {failed} failed.");
            return Result.Succeeded;
        }
    }
}
