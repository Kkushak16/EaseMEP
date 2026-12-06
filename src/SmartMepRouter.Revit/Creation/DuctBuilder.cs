using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using SmartMepRouter.Core.Connectors;
using SmartMepRouter.Core.Geometry;

namespace SmartMepRouter.Revit.Creation
{
    /// <summary>
    /// Generates native, connected Revit ducts and elbow fittings from Core route waypoints (Approach A).
    /// Enforces single-operation TransactionGroup commit with full rollback on any failure (Rule R-A5).
    /// </summary>
    public static class DuctBuilder
    {
        /// <summary>Creates connected ducts and elbow fittings inside a TransactionGroup.</summary>
        public static DuctCreationResult CreateDuctRoute(
            Document doc,
            IReadOnlyList<Vec3> routePoints,
            DuctCreationOptions options)
        {
            if (doc == null) throw new ArgumentNullException(nameof(doc));
            if (options == null) throw new ArgumentNullException(nameof(options));
            if (routePoints == null || routePoints.Count < 2)
                return DuctCreationResult.Failed("Route requires at least 2 distinct waypoints to construct ductwork.");

            ElementId levelId = options.LevelId != ElementId.InvalidElementId
                ? options.LevelId
                : DuctSystemResolver.ResolveLevel(doc, options.StartTerminalConnector, routePoints[0].Z);
            if (levelId == ElementId.InvalidElementId)
                return DuctCreationResult.Failed("Could not resolve a valid Level for duct placement.");

            ElementId systemTypeId = options.SystemTypeId != ElementId.InvalidElementId
                ? options.SystemTypeId
                : DuctSystemResolver.ResolveSystemType(doc, options.StartTerminalConnector ?? options.EndTerminalConnector);
            if (systemTypeId == ElementId.InvalidElementId)
                return DuctCreationResult.Failed("Could not resolve a duct system type (Mechanical System Type) in the document.");

            ElementId ductTypeId = options.DuctTypeId != ElementId.InvalidElementId
                ? options.DuctTypeId
                : DuctSystemResolver.ResolveDuctType(doc, options.Shape);
            if (ductTypeId == ElementId.InvalidElementId)
                return DuctCreationResult.Failed($"No {options.Shape} duct type exists in the document. Load one from the template.");

            return MepRouteAssembler.Assemble(
                doc,
                routePoints,
                "Generate Ductwork",
                (d, p1, p2) =>
                {
                    Duct duct = Duct.Create(d, systemTypeId, ductTypeId, levelId, p1, p2);
                    if (options.Shape == ConnectorShape.Round)
                    {
                        SetIfWritable(duct, BuiltInParameter.RBS_CURVE_DIAMETER_PARAM, options.DiameterFeet);
                    }
                    else
                    {
                        SetIfWritable(duct, BuiltInParameter.RBS_CURVE_WIDTH_PARAM, options.WidthFeet);
                        SetIfWritable(duct, BuiltInParameter.RBS_CURVE_HEIGHT_PARAM, options.HeightFeet);
                    }
                    return duct;
                },
                options.StartTerminalConnector,
                options.EndTerminalConnector);
        }

        internal static void SetIfWritable(Element e, BuiltInParameter bip, double value)
        {
            Parameter? p = e.get_Parameter(bip);
            if (p != null && !p.IsReadOnly && value > 0) p.Set(value);
        }
    }
}
