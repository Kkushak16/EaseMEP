using System.Collections.Generic;
using System.Text;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using SmartMepRouter.Core.Connectors;
using SmartMepRouter.Revit.Controller;
using SmartMepRouter.Revit.Extraction;
using SmartMepRouter.Revit.Services;
using SmartMepRouter.UI.Settings;

namespace SmartMepRouter.Revit.Commands
{
    /// <summary>Picking and reporting helpers shared by the one-shot ribbon commands.</summary>
    internal static class CommandHelpers
    {
        public const string Title = "EaseMEP";

        /// <summary>Settings saved by the Smart Route dialog; one-shot commands reuse them.</summary>
        public static RouteSettings LoadSettings() => RouteSettings.From(new SettingsStore().Load());

        /// <summary>Picks a connector; returns null when the user presses Esc.</summary>
        public static PickedConnector? PickConnector(UIDocument uidoc, string prompt)
        {
            while (true)
            {
                Reference r;
                try
                {
                    r = uidoc.Selection.PickObject(ObjectType.Element, new ConnectorPickFilter(), prompt);
                }
                catch (Autodesk.Revit.Exceptions.OperationCanceledException)
                {
                    return null;
                }

                Element? element = uidoc.Document.GetElement(r);
                ConnectorInfo? info = element == null ? null : ConnectorReader.GetNearestConnector(element, r.GlobalPoint);
                if (element != null && info != null && int.TryParse(info.Id, out int id))
                    return new PickedConnector(element.Id, id, info, $"{element.Name} [{element.Id}]");

                TaskDialog.Show(Title, "That element has no usable MEP connector. Pick again or press Esc.");
            }
        }

        /// <summary>Settings for one pair: discipline and profile follow the start connector.</summary>
        public static RouteSettings ForPair(RouteSettings baseSettings, PickedConnector start) => baseSettings.ForConnector(start.Info);

        public static void Report(string heading, IEnumerable<string> lines)
        {
            var sb = new StringBuilder();
            foreach (string l in lines) if (l != null) sb.AppendLine(l);
            var dlg = new TaskDialog(Title)
            {
                MainInstruction = heading,
                MainContent = sb.Length > 3500 ? sb.ToString(0, 3500) + "\n…" : sb.ToString()
            };
            dlg.Show();
        }
    }
}
