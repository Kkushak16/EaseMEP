using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Electrical;
using SmartMepRouter.Core.Geometry;

namespace SmartMepRouter.Revit.Creation
{
    /// <summary>
    /// Generates native, connected Revit cable trays and elbow fittings from Core route waypoints (Phase 12).
    /// Enforces single-operation TransactionGroup commit with full rollback on any failure (Rule R-A5).
    /// </summary>
    public static class CableTrayBuilder
    {
        /// <summary>Creates connected cable trays and elbow fittings inside a TransactionGroup.</summary>
        public static DuctCreationResult CreateCableTrayRoute(
            Document doc,
            IReadOnlyList<Vec3> routePoints,
            CableTrayCreationOptions options)
        {
            if (doc == null) throw new ArgumentNullException(nameof(doc));
            if (options == null) throw new ArgumentNullException(nameof(options));
            if (routePoints == null || routePoints.Count < 2)
                return DuctCreationResult.Failed("Route requires at least 2 distinct waypoints to construct cable trays.");

            ElementId levelId = options.LevelId != ElementId.InvalidElementId
                ? options.LevelId
                : CableTraySystemResolver.ResolveLevel(doc, options.StartTerminalConnector, routePoints[0].Z);
            if (levelId == ElementId.InvalidElementId)
                return DuctCreationResult.Failed("Could not resolve a valid Level for cable tray placement.");

            ElementId trayTypeId = options.CableTrayTypeId != ElementId.InvalidElementId
                ? options.CableTrayTypeId
                : CableTraySystemResolver.ResolveCableTrayType(doc);
            if (trayTypeId == ElementId.InvalidElementId)
                return DuctCreationResult.Failed("No cable tray type exists in the document. Load one from the template.");

            return MepRouteAssembler.Assemble(
                doc,
                routePoints,
                "Generate Cable Trays",
                (d, p1, p2) =>
                {
                    CableTray tray = CableTray.Create(d, trayTypeId, p1, p2, levelId);
                    DuctBuilder.SetIfWritable(tray, BuiltInParameter.RBS_CABLETRAY_WIDTH_PARAM, options.WidthFeet);
                    DuctBuilder.SetIfWritable(tray, BuiltInParameter.RBS_CABLETRAY_HEIGHT_PARAM, options.HeightFeet);
                    return tray;
                },
                options.StartTerminalConnector,
                options.EndTerminalConnector);
        }
    }
}
