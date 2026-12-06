using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using SmartMepRouter.Core.Geometry;

namespace SmartMepRouter.Revit.Creation
{
    /// <summary>
    /// Generates native, connected Revit pipes and elbow fittings from Core route waypoints (Phase 12).
    /// Enforces single-operation TransactionGroup commit with full rollback on any failure (Rule R-A5).
    /// </summary>
    public static class PipeBuilder
    {
        /// <summary>Creates connected pipes and elbow fittings inside a TransactionGroup.</summary>
        public static DuctCreationResult CreatePipeRoute(
            Document doc,
            IReadOnlyList<Vec3> routePoints,
            PipeCreationOptions options)
        {
            if (doc == null) throw new ArgumentNullException(nameof(doc));
            if (options == null) throw new ArgumentNullException(nameof(options));
            if (routePoints == null || routePoints.Count < 2)
                return DuctCreationResult.Failed("Route requires at least 2 distinct waypoints to construct piping.");

            ElementId levelId = options.LevelId != ElementId.InvalidElementId
                ? options.LevelId
                : PipeSystemResolver.ResolveLevel(doc, options.StartTerminalConnector, routePoints[0].Z);
            if (levelId == ElementId.InvalidElementId)
                return DuctCreationResult.Failed("Could not resolve a valid Level for pipe placement.");

            ElementId systemTypeId = options.SystemTypeId != ElementId.InvalidElementId
                ? options.SystemTypeId
                : PipeSystemResolver.ResolvePipingSystemType(doc, options.StartTerminalConnector ?? options.EndTerminalConnector);
            if (systemTypeId == ElementId.InvalidElementId)
                return DuctCreationResult.Failed("Could not resolve a valid Piping System Type in the document.");

            ElementId pipeTypeId = options.PipeTypeId != ElementId.InvalidElementId
                ? options.PipeTypeId
                : PipeSystemResolver.ResolvePipeType(doc);
            if (pipeTypeId == ElementId.InvalidElementId)
                return DuctCreationResult.Failed("No pipe type exists in the document. Load one from the template.");

            return MepRouteAssembler.Assemble(
                doc,
                routePoints,
                "Generate Piping",
                (d, p1, p2) =>
                {
                    Pipe pipe = Pipe.Create(d, systemTypeId, pipeTypeId, levelId, p1, p2);
                    DuctBuilder.SetIfWritable(pipe, BuiltInParameter.RBS_PIPE_DIAMETER_PARAM, options.DiameterFeet);
                    return pipe;
                },
                options.StartTerminalConnector,
                options.EndTerminalConnector);
        }
    }
}
