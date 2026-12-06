using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Windows.Media;
using Autodesk.Revit.UI;

namespace SmartMepRouter.Revit
{
    /// <summary>
    /// External application entry point. Builds the "EaseMEP" ribbon tab:
    ///  • Routing      — Smart Route (dialog), Quick Route, Batch Route, Connect to Main
    ///  • Coordination — Clash Check, Auto Sleeves, Open Ends, Keep-Out Zone
    ///  • Help         — About / guide
    /// </summary>
    public class App : IExternalApplication
    {
        public const string TabName = "EaseMEP";
        private const string Ns = "SmartMepRouter.Revit.Commands.";

        public Result OnStartup(UIControlledApplication application)
        {
            try
            {
                try { application.CreateRibbonTab(TabName); }
                catch (Autodesk.Revit.Exceptions.ArgumentException) { /* tab already exists */ }

                string asm = Assembly.GetExecutingAssembly().Location;

                RibbonPanel routing = GetOrCreatePanel(application, "Routing");
                Add(routing, asm, "EaseMEP_SmartRoute", "Smart\nRoute", Ns + "RoutingCommand", "⇄", Color.FromRgb(0x1F, 0x6F, 0xEB),
                    "Open the routing dialog: pick two connectors (or a connector and a free point), preview a clash-free path, then generate ducts, pipes or cable trays.",
                    "Obstacles come from the host model and loaded links (structure, walls, existing MEP, keep-out zones). Every path is re-verified for collisions before anything is created, and the whole run is one undo step.");
                Add(routing, asm, "EaseMEP_QuickRoute", "Quick\nRoute", Ns + "QuickRouteCommand", "⚡", Color.FromRgb(0x0E, 0x9F, 0x6E),
                    "Pick start, pick end — the run is built immediately with the last-used Smart Route settings. Repeats until Esc.",
                    "The fastest way to connect many terminals one after another. Each run is its own undo step.");
                Add(routing, asm, "EaseMEP_BatchRoute", "Batch\nRoute", Ns + "BatchRouteCommand", "≡", Color.FromRgb(0x7C, 0x3A, 0xED),
                    "Pick many start/end pairs, then route them all at once. Large runs go first and later runs avoid earlier ones.",
                    "The whole batch is a single undo step. A summary lists which pairs succeeded and why any failed.");

                Add(routing, asm, "EaseMEP_ConnectToMain", "Connect\nto Main", Ns + "ConnectToMainCommand", "⊤", Color.FromRgb(0x08, 0x91, 0xB2),
                    "Pick a main duct or pipe, then select any number of terminals: each gets a clash-free branch joined to the main with a takeoff or tee.",
                    "Works with air terminals, fixtures, equipment and open duct/pipe ends. Branches arrive square to the main. Terminals that can't be connected are listed and selected; the rest are one undo step.");

                RibbonPanel coordination = GetOrCreatePanel(application, "Coordination");
                Add(coordination, asm, "EaseMEP_ClashCheck", "Clash\nCheck", Ns + "ClashCheckCommand", "✕", Color.FromRgb(0xDC, 0x26, 0x26),
                    "Check the selected runs (or all runs in the active view) against columns and beams, and list wall/floor penetrations that need sleeves.",
                    "Includes loaded linked models. Clashing runs are selected so you can re-route them.");
                Add(coordination, asm, "EaseMEP_AutoSleeves", "Auto\nSleeves", Ns + "AutoSleevesCommand", "◎", Color.FromRgb(0x65, 0xA3, 0x0D),
                    "Place a sleeve wherever the selected runs (or all runs in the view) pass through a wall or floor, including linked models.",
                    "Sleeves are sized to the run + insulation + 25 mm gap, marked SLV-### with the size in Comments. Already-sleeved penetrations are skipped, so re-run it after changes. Optionally cuts openings in host walls and floors.");
                Add(coordination, asm, "EaseMEP_AutoHangers", "Auto\nHangers", Ns + "AutoHangersCommand", "⊥", Color.FromRgb(0x92, 0x40, 0x0E),
                    "Place hangers along the selected horizontal runs (or all runs in the view) at standard spacing, with rods up to the slab or beam above.",
                    "Spacing: pipes by size (MSS SP-58), ducts 3.0 m (SMACNA), trays 2.0 m, conduit 3.0 m; one hanger near each end. Rod length is measured to the real structure, including linked models. Marked HGR-### with the rod length in Comments; re-running skips supported runs.");
                Add(coordination, asm, "EaseMEP_OpenEnds", "Open\nEnds", Ns + "OpenConnectorsCommand", "○", Color.FromRgb(0xD9, 0x77, 0x06),
                    "Find and select every duct, pipe, tray, conduit, fitting and accessory with an unconnected end in the active view or selection.",
                    "Open ends break system calculations and schedules; run this before issuing the model.");
                Add(coordination, asm, "EaseMEP_KeepOut", "Keep-Out\nZone", Ns + "KeepOutZoneCommand", "⊘", Color.FromRgb(0x47, 0x55, 0x69),
                    "Drag a rectangle in a plan view to reserve a no-go volume (level to next level) that the router will avoid.",
                    "Use it for future equipment, maintenance access or ceiling space reserved for another trade. It is a Generic Model you can move, resize or delete.");

                RibbonPanel help = GetOrCreatePanel(application, "Help");
                Add(help, asm, "EaseMEP_About", "About", Ns + "AboutCommand", "?", Color.FromRgb(0x33, 0x41, 0x55),
                    "Version, quick-start guide and where settings are stored.", "Developed by Kushak.");

                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                // Previously failures were swallowed and the tab silently disappeared. Log them so the
                // cause can be found, but don't block Revit startup.
                TryLog(ex);
                return Result.Failed;
            }
        }

        public Result OnShutdown(UIControlledApplication application) => Result.Succeeded;

        private static RibbonPanel GetOrCreatePanel(UIControlledApplication app, string name)
        {
            foreach (RibbonPanel p in app.GetRibbonPanels(TabName))
                if (p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) return p;
            return app.CreateRibbonPanel(TabName, name);
        }

        private static void Add(RibbonPanel panel, string asm, string id, string text, string cls, string glyph, Color color,
                                string tooltip, string? longDescription)
        {
            var data = new PushButtonData(id, text, asm, cls)
            {
                ToolTip = tooltip,
                LargeImage = RibbonIcons.Create(glyph, color, 32),
                Image = RibbonIcons.Create(glyph, color, 16)
            };
            if (!string.IsNullOrEmpty(longDescription)) data.LongDescription = longDescription;
            panel.AddItem(data);
        }

        internal static void TryLog(Exception ex)
        {
            try
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SmartMepRouter");
                Directory.CreateDirectory(dir);
                File.AppendAllText(Path.Combine(dir, "startup-errors.log"), $"{DateTime.Now:u} {ex}\n\n");
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
