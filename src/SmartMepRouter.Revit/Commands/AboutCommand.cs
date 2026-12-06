using System;
using System.IO;
using System.Reflection;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace SmartMepRouter.Revit.Commands
{
    /// <summary>About / quick-start dialog.</summary>
    [Transaction(TransactionMode.ReadOnly)]
    public class AboutCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            string version = Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "dev";
            string settings = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SmartMepRouter");
            var dlg = new TaskDialog(CommandHelpers.Title)
            {
                MainInstruction = $"EaseMEP — Smart MEP Router {version}",
                MainContent =
                    "Smart Route — dialog: pick two connectors (or connector → free point), Preview, Generate.\n" +
                    "Quick Route — pick start/end, built instantly with the last dialog settings. Repeats until Esc.\n" +
                    "Batch Route — pick many pairs, all routed in one undo step; large runs first.\n" +
                    "Connect to Main — pick a main, select terminals: branches + takeoffs/tees in one go.\n" +
                    "Clash Check — runs vs. columns/beams (host + links) and wall/floor penetrations.\n" +
                    "Auto Sleeves — sleeves (and optional openings) at every wall/floor penetration.\n" +
                    "Auto Hangers — supports at standard spacing, rods measured to the structure above.\n" +
                    "Pipe slope — set 'Pipe Slope (gravity)' in Smart Route; Quick/Batch Route use it too.\n" +
                    "Open Ends — selects every MEP element with an unconnected end.\n" +
                    "Keep-Out Zone — drag a rectangle in plan to reserve a no-go volume.\n\n" +
                    "Every route is re-checked for collisions before creation, and failures roll the model back unchanged.",
                FooterText = "Developed by Kushak  ·  Settings and logs: " + settings
            };
            dlg.Show();
            return Result.Succeeded;
        }
    }
}
