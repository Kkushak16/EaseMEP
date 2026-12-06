using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using SmartMepRouter.Revit.Services;

namespace SmartMepRouter.Revit.Commands
{
    /// <summary>
    /// Auto Sleeves: places a sleeve wherever the selected runs (or all runs in the active view) pass through
    /// a wall or floor, in the host or a loaded link. Optionally cuts openings in host walls/floors.
    /// Already-sleeved penetrations are skipped, so it is safe to run again after changes.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    [Regeneration(RegenerationOption.Manual)]
    public class AutoSleevesCommand : IExternalCommand
    {
        private static readonly BuiltInCategory[] RunCategories =
        {
            BuiltInCategory.OST_DuctCurves, BuiltInCategory.OST_PipeCurves,
            BuiltInCategory.OST_CableTray, BuiltInCategory.OST_Conduit
        };

        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            UIDocument? uidoc = commandData.Application.ActiveUIDocument;
            if (uidoc == null) { message = "Open a project first."; return Result.Failed; }
            Document doc = uidoc.Document;

            List<MEPCurve> runs = uidoc.Selection.GetElementIds().Select(doc.GetElement).OfType<MEPCurve>().ToList();
            string scope = "selected";
            if (runs.Count == 0)
            {
                runs = new FilteredElementCollector(doc, doc.ActiveView.Id)
                    .WherePasses(new ElementMulticategoryFilter(RunCategories))
                    .WhereElementIsNotElementType()
                    .OfType<MEPCurve>()
                    .ToList();
                scope = "visible";
            }
            if (runs.Count == 0)
            {
                TaskDialog.Show(CommandHelpers.Title, "Select ducts, pipes, cable trays or conduits, or open a view that shows some.");
                return Result.Cancelled;
            }

            var ask = new TaskDialog(CommandHelpers.Title)
            {
                MainInstruction = $"Place sleeves for {runs.Count} {scope} run(s)?",
                MainContent = "Sleeves are sized to the run (incl. insulation) + 25 mm gap each side; floor sleeves stand 50 mm above the slab. " +
                              "Penetrations that already have an EaseMEP sleeve are skipped.",
                CommonButtons = TaskDialogCommonButtons.Cancel
            };
            ask.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, "Sleeves only", "Recommended. Nothing in the walls or floors is changed.");
            ask.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, "Sleeves + cut openings",
                "Also cuts a rectangular opening in each host (not linked) wall and floor. Coordinate with the architect / structural engineer first.");
            TaskDialogResult choice = ask.Show();
            if (choice != TaskDialogResult.CommandLink1 && choice != TaskDialogResult.CommandLink2) return Result.Cancelled;

            var options = new SleeveOptions { CutOpenings = choice == TaskDialogResult.CommandLink2 };
            SleeveReport report = SleeveService.Place(doc, runs, options);

            if (report.CreatedIds.Count > 0) uidoc.Selection.SetElementIds(report.CreatedIds);

            var lines = new List<string>
            {
                $"Placed: {report.Placed}   Already sleeved: {report.AlreadySleeved}" + (options.CutOpenings ? $"   Openings cut: {report.Openings}" : string.Empty),
                string.Empty
            };
            lines.AddRange(report.Lines.Take(20));
            if (report.Lines.Count > 20) lines.Add($"… and {report.Lines.Count - 20} more");
            lines.AddRange(report.Warnings.Take(10).Select(w => "Warning: " + w));
            if (report.Placed > 0)
                lines.Add("New sleeves are selected. They are Generic Models named \"EaseMEP Sleeve\" (Mark SLV-###, size in Comments) for schedules and tags.");
            CommandHelpers.Report(report.Placed == 0 && report.AlreadySleeved == 0 ? "No wall or floor penetrations found" : $"{report.Placed} sleeve(s) placed", lines);
            return Result.Succeeded;
        }
    }
}
