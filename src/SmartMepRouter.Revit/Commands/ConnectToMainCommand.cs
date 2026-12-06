using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using SmartMepRouter.Revit.Extraction;
using SmartMepRouter.Revit.Services;

namespace SmartMepRouter.Revit.Commands
{
    /// <summary>
    /// Connect to Main: pick a main duct or pipe, then window/pick any number of terminals (air terminals,
    /// fixtures, equipment, open duct/pipe ends) and press Finish. Each terminal gets a clash-free branch
    /// joined to the main with a takeoff or tee. One undo step for the whole operation.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    [Regeneration(RegenerationOption.Manual)]
    public class ConnectToMainCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            UIDocument? uidoc = commandData.Application.ActiveUIDocument;
            if (uidoc == null) { message = "Open a project first."; return Result.Failed; }
            Document doc = uidoc.Document;

            MEPCurve main;
            try
            {
                Reference r = uidoc.Selection.PickObject(ObjectType.Element, new MainFilter(), "Connect to Main: pick the MAIN duct or pipe");
                main = (MEPCurve)doc.GetElement(r);
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }

            Domain domain = main is Duct ? Domain.DomainHvac : Domain.DomainPiping;
            IList<Reference> picked;
            try
            {
                picked = uidoc.Selection.PickObjects(ObjectType.Element, new TerminalFilter(domain, main.Id),
                    "Connect to Main: select the terminals to connect (window-select works), then click Finish");
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }

            XYZ mainMid = ((LocationCurve)main.Location).Curve.Evaluate(0.5, true);
            var terminals = new List<Connector>();
            foreach (Reference r in picked)
            {
                Element? e = doc.GetElement(r);
                // The open connector facing the main (an open duct stub has two ends).
                Connector? c = e == null ? null : ConnectorReader.GetOpenConnectors(e)
                    .Where(k => k.Domain == domain)
                    .OrderBy(k => k.Origin.DistanceTo(mainMid))
                    .FirstOrDefault();
                if (c != null) terminals.Add(c);
            }
            if (terminals.Count == 0)
            {
                TaskDialog.Show(CommandHelpers.Title, "None of the selected elements has a free connector of the main's system type.");
                return Result.Cancelled;
            }

            ConnectToMainReport report = ConnectToMainService.Connect(doc, main, terminals, CommandHelpers.LoadSettings());

            var created = report.CreatedIds.Where(id => doc.GetElement(id) != null).ToList();
            var failedIds = report.Results.Where(x => !x.Success && x.TerminalId != ElementId.InvalidElementId).Select(x => x.TerminalId).ToList();
            if (failedIds.Count > 0) uidoc.Selection.SetElementIds(failedIds);
            else if (created.Count > 0) uidoc.Selection.SetElementIds(created);

            var lines = new List<string>();
            foreach (TapResult t in report.Results)
                lines.Add($"{(t.Success ? "✓" : "✕")} {t.Label}: {string.Join(" ", t.Messages)}");
            if (failedIds.Count > 0)
            {
                lines.Add(string.Empty);
                lines.Add("The terminals that failed are selected. Tips: move the tap further from the main's ends, clear the space, or route them with Smart Route.");
            }
            CommandHelpers.Report($"Connect to Main: {report.Succeeded} of {report.Results.Count} terminal(s) connected", lines);
            return Result.Succeeded;
        }

        private sealed class MainFilter : ISelectionFilter
        {
            public bool AllowElement(Element elem) => elem is Duct || elem is Pipe;
            public bool AllowReference(Reference reference, XYZ position) => true;
        }

        private sealed class TerminalFilter : ISelectionFilter
        {
            private readonly Domain _domain;
            private readonly ElementId _main;
            public TerminalFilter(Domain domain, ElementId main) { _domain = domain; _main = main; }

            public bool AllowElement(Element elem) =>
                elem.Id != _main && ConnectorReader.GetOpenConnectors(elem).Any(c => c.Domain == _domain);

            public bool AllowReference(Reference reference, XYZ position) => true;
        }
    }
}
