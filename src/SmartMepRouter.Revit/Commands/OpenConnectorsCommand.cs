using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using SmartMepRouter.Revit.Extraction;

namespace SmartMepRouter.Revit.Commands
{
    /// <summary>
    /// Open Ends audit: finds every duct, pipe, tray, conduit, fitting and accessory in the active view
    /// (or the selection) that has an unconnected end, selects them and lists them by category.
    /// Unconnected ends break system calculations, schedules and flow analysis — this is a typical
    /// pre-issue QA check that otherwise takes a manual walk through the model.
    /// </summary>
    [Transaction(TransactionMode.ReadOnly)]
    [Regeneration(RegenerationOption.Manual)]
    public class OpenConnectorsCommand : IExternalCommand
    {
        private static readonly BuiltInCategory[] Categories =
        {
            BuiltInCategory.OST_DuctCurves, BuiltInCategory.OST_DuctFitting, BuiltInCategory.OST_DuctAccessory,
            BuiltInCategory.OST_FlexDuctCurves,
            BuiltInCategory.OST_PipeCurves, BuiltInCategory.OST_PipeFitting, BuiltInCategory.OST_PipeAccessory,
            BuiltInCategory.OST_FlexPipeCurves,
            BuiltInCategory.OST_CableTray, BuiltInCategory.OST_CableTrayFitting,
            BuiltInCategory.OST_Conduit, BuiltInCategory.OST_ConduitFitting
        };

        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            UIDocument? uidoc = commandData.Application.ActiveUIDocument;
            if (uidoc == null) { message = "Open a project first."; return Result.Failed; }
            Document doc = uidoc.Document;

            ICollection<ElementId> selection = uidoc.Selection.GetElementIds();
            IEnumerable<Element> scope = selection.Count > 0
                ? selection.Select(doc.GetElement).Where(e => e != null)
                : new FilteredElementCollector(doc, doc.ActiveView.Id)
                    .WherePasses(new ElementMulticategoryFilter(Categories))
                    .WhereElementIsNotElementType();

            var open = new List<ElementId>();
            var byCategory = new Dictionary<string, int>();
            int checkedCount = 0, openEnds = 0;

            foreach (Element e in scope)
            {
                checkedCount++;
                List<Connector> ends = ConnectorReader.GetOpenConnectors(e);
                if (ends.Count == 0) continue;
                open.Add(e.Id);
                openEnds += ends.Count;
                string cat = e.Category?.Name ?? "Other";
                byCategory[cat] = byCategory.TryGetValue(cat, out int n) ? n + 1 : 1;
            }

            if (open.Count > 0) uidoc.Selection.SetElementIds(open);

            var lines = new List<string>
            {
                $"Checked {checkedCount} element(s) in {(selection.Count > 0 ? "the selection" : "the active view")}.",
                $"{openEnds} open end(s) on {open.Count} element(s)" + (open.Count > 0 ? " — they are now selected." : "."),
                string.Empty
            };
            lines.AddRange(byCategory.OrderByDescending(kv => kv.Value).Select(kv => $"  • {kv.Key}: {kv.Value}"));
            if (open.Count > 0)
            {
                lines.Add(string.Empty);
                lines.Add("Tip: use Quick Route to connect an open end to its target, or delete stray stubs.");
            }

            CommandHelpers.Report(open.Count == 0 ? "No open ends found" : $"{open.Count} element(s) with open ends", lines);
            return Result.Succeeded;
        }
    }
}
