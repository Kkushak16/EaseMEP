using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using SmartMepRouter.Revit.Services;

namespace SmartMepRouter.Revit.Commands
{
    /// <summary>
    /// Auto Hangers: supports along the selected horizontal runs (or all in the active view) at standard
    /// spacing, with rods up to the structure above. Runs that already have EaseMEP hangers are skipped.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    [Regeneration(RegenerationOption.Manual)]
    public class AutoHangersCommand : IExternalCommand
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
                MainInstruction = $"Place hangers on {runs.Count} {scope} run(s)?",
                MainContent =
                    "Maximum spacing: pipes by size per MSS SP-58 (DN≤25 2.1 m, ≤50 3.0 m, ≤100 3.7 m, ≤150 4.3 m, larger 5.2 m); " +
                    "ducts 3.0 m (2.4 m over 1500 mm wide, SMACNA); cable tray 2.0 m; conduit 3.0 m. One hanger within 450 mm of each end.\n\n" +
                    "Rods go up to the nearest floor, beam or roof (host or linked) within 3 m. Vertical runs and runs that already have EaseMEP hangers are skipped.\n\n" +
                    "Check the spacing against your project specification.",
                CommonButtons = TaskDialogCommonButtons.Ok | TaskDialogCommonButtons.Cancel
            };
            if (ask.Show() != TaskDialogResult.Ok) return Result.Cancelled;

            HangerReport report = HangerService.Place(doc, runs, new HangerOptions());
            if (report.CreatedIds.Count > 0) uidoc.Selection.SetElementIds(report.CreatedIds);

            var lines = new List<string>
            {
                $"Hangers placed: {report.Placed} on {report.RunsSupported} run(s)",
                $"Runs already supported: {report.AlreadySupported}   Vertical runs skipped: {report.SkippedVertical}",
                $"Stations with no structure within 3 m above: {report.NoStructure}",
                string.Empty
            };
            lines.AddRange(report.Lines.Take(15));
            if (report.Lines.Count > 15) lines.Add($"… and {report.Placed - 15} more");
            lines.AddRange(report.Warnings.Take(10).Select(w => "Warning: " + w));
            if (report.Placed > 0)
                lines.Add("New hangers are selected. They are Generic Models named \"EaseMEP Hanger\" (Mark HGR-###, rod length in Comments).");
            CommandHelpers.Report(report.Placed == 0 ? "No hangers placed" : $"{report.Placed} hanger(s) placed", lines);
            return Result.Succeeded;
        }
    }
}
