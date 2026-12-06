using System;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;

namespace SmartMepRouter.Revit.Creation
{
    /// <summary>
    /// Resolves required Revit piping system types, pipe family types, and reference levels (Phase 12).
    /// </summary>
    public static class PipeSystemResolver
    {
        /// <summary>
        /// Resolves the reference Level for pipe placement.
        /// </summary>
        public static ElementId ResolveLevel(Document doc, Connector? connector, double zElevation)
        {
            if (doc == null) throw new ArgumentNullException(nameof(doc));

            return DuctSystemResolver.ResolveLevel(doc, connector, zElevation);
        }

        /// <summary>
        /// Resolves a valid PipingSystemType (Hydronic Supply, Domestic Cold Water, etc.) for pipe generation.
        /// </summary>
        public static ElementId ResolvePipingSystemType(Document doc, Connector? connector)
        {
            if (doc == null) throw new ArgumentNullException(nameof(doc));

            if (connector?.MEPSystem != null)
            {
                ElementId typeId = connector.MEPSystem.GetTypeId();
                if (typeId != ElementId.InvalidElementId && doc.GetElement(typeId) is PipingSystemType)
                    return typeId;
            }

            var systemTypes = new FilteredElementCollector(doc)
                .OfClass(typeof(PipingSystemType))
                .Cast<PipingSystemType>()
                .ToList();

            if (systemTypes.Count == 0)
                return ElementId.InvalidElementId;

            // Match the connector's classification (e.g. Domestic Cold Water, Sanitary) so the run joins
            // the right system instead of a name-guessed one.
            MEPSystemClassification? wanted = TryGetClassification(connector);
            if (wanted.HasValue)
            {
                PipingSystemType? match = systemTypes.FirstOrDefault(st => st.SystemClassification == wanted.Value);
                if (match != null) return match.Id;
            }

            PipingSystemType? preferred = systemTypes.FirstOrDefault(st =>
                st.Name.IndexOf("Hydronic", StringComparison.OrdinalIgnoreCase) >= 0 ||
                st.Name.IndexOf("Supply", StringComparison.OrdinalIgnoreCase) >= 0 ||
                st.Name.IndexOf("Water", StringComparison.OrdinalIgnoreCase) >= 0) ?? systemTypes.First();

            return preferred.Id;
        }

        private static MEPSystemClassification? TryGetClassification(Connector? connector)
        {
            if (connector == null || connector.Domain != Domain.DomainPiping) return null;
            try
            {
                PipeSystemType pst = connector.PipeSystemType;
                if (pst == PipeSystemType.UndefinedSystemType || pst == PipeSystemType.Global ||
                    pst == PipeSystemType.Fitting || pst == PipeSystemType.OtherPipe)
                    return null;
                // PipeSystemType and MEPSystemClassification share names for the piping classes.
                return Enum.TryParse(pst.ToString(), out MEPSystemClassification c) ? c : (MEPSystemClassification?)null;
            }
            catch (Autodesk.Revit.Exceptions.InvalidOperationException)
            {
                return null;
            }
        }

        /// <summary>
        /// Resolves a valid PipeType symbol in the document (document default first).
        /// </summary>
        public static ElementId ResolvePipeType(Document doc)
        {
            if (doc == null) throw new ArgumentNullException(nameof(doc));

            var pipeTypes = new FilteredElementCollector(doc)
                .OfClass(typeof(PipeType))
                .Cast<PipeType>()
                .ToList();

            if (pipeTypes.Count == 0)
                return ElementId.InvalidElementId;

            ElementId defaultId = doc.GetDefaultElementTypeId(ElementTypeGroup.PipeType);
            if (defaultId != ElementId.InvalidElementId && doc.GetElement(defaultId) is PipeType)
                return defaultId;

            // Prefer Standard or Copper pipe type
            PipeType? preferred = pipeTypes.FirstOrDefault(pt =>
                pt.Name.IndexOf("Standard", StringComparison.OrdinalIgnoreCase) >= 0 ||
                pt.Name.IndexOf("Copper", StringComparison.OrdinalIgnoreCase) >= 0) ?? pipeTypes.First();

            return preferred.Id;
        }
    }
}
