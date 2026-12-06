using System;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using SmartMepRouter.Core.Connectors;

namespace SmartMepRouter.Revit.Creation
{
    /// <summary>
    /// Resolves required Revit system types, duct family types, and reference levels
    /// from existing connectors or document defaults.
    /// </summary>
    public static class DuctSystemResolver
    {
        /// <summary>Resolves the reference Level for placement (shared by all disciplines).</summary>
        public static ElementId ResolveLevel(Document doc, Connector? connector, double zElevation)
        {
            if (doc == null) throw new ArgumentNullException(nameof(doc));

            ElementId ownerLevel = GetOwnerLevel(connector);
            if (ownerLevel != ElementId.InvalidElementId) return ownerLevel;

            var levels = new FilteredElementCollector(doc)
                .OfClass(typeof(Level))
                .Cast<Level>()
                .OrderBy(lvl => lvl.ProjectElevation)
                .ToList();

            if (levels.Count == 0)
                return ElementId.InvalidElementId;

            // Closest level at or below the run elevation, else the lowest level.
            Level bestLevel = levels.LastOrDefault(lvl => lvl.ProjectElevation <= zElevation + 0.1) ?? levels.First();
            return bestLevel.Id;
        }

        /// <summary>
        /// Level of the connector owner. MEP curves report it through their reference level; family
        /// instances usually through <see cref="Element.LevelId"/> but some hosted families only through
        /// the schedule-level parameter.
        /// </summary>
        internal static ElementId GetOwnerLevel(Connector? connector)
        {
            Element? owner = connector?.Owner;
            if (owner == null) return ElementId.InvalidElementId;
            if (owner is MEPCurve curve && curve.ReferenceLevel != null) return curve.ReferenceLevel.Id;
            if (owner.LevelId != ElementId.InvalidElementId) return owner.LevelId;
            ElementId? scheduleLevel = owner.get_Parameter(BuiltInParameter.INSTANCE_SCHEDULE_ONLY_LEVEL_PARAM)?.AsElementId();
            return scheduleLevel ?? ElementId.InvalidElementId;
        }

        /// <summary>
        /// Resolves a duct <see cref="MechanicalSystemType"/>. Priority: the connector's existing system,
        /// then a type whose classification matches the connector (Supply/Return/Exhaust), then "Supply".
        /// Only mechanical (duct) system types are considered — previously piping types such as
        /// "Hydronic Supply" could be picked and made <c>Duct.Create</c> throw.
        /// </summary>
        public static ElementId ResolveSystemType(Document doc, Connector? connector)
        {
            if (doc == null) throw new ArgumentNullException(nameof(doc));

            if (connector?.MEPSystem != null)
            {
                ElementId typeId = connector.MEPSystem.GetTypeId();
                if (typeId != ElementId.InvalidElementId && doc.GetElement(typeId) is MechanicalSystemType)
                    return typeId;
            }

            var systemTypes = new FilteredElementCollector(doc)
                .OfClass(typeof(MechanicalSystemType))
                .Cast<MechanicalSystemType>()
                .ToList();

            if (systemTypes.Count == 0)
                return ElementId.InvalidElementId;

            MEPSystemClassification? wanted = TryGetClassification(connector);
            if (wanted.HasValue)
            {
                MechanicalSystemType? match = systemTypes.FirstOrDefault(st => st.SystemClassification == wanted.Value);
                if (match != null) return match.Id;
            }

            MechanicalSystemType preferred = systemTypes.FirstOrDefault(st => st.SystemClassification == MEPSystemClassification.SupplyAir)
                ?? systemTypes.FirstOrDefault(st => st.Name.IndexOf("Supply", StringComparison.OrdinalIgnoreCase) >= 0)
                ?? systemTypes.First();
            return preferred.Id;
        }

        private static MEPSystemClassification? TryGetClassification(Connector? connector)
        {
            if (connector == null || connector.Domain != Domain.DomainHvac) return null;
            try
            {
                switch (connector.DuctSystemType)
                {
                    case DuctSystemType.SupplyAir: return MEPSystemClassification.SupplyAir;
                    case DuctSystemType.ReturnAir: return MEPSystemClassification.ReturnAir;
                    case DuctSystemType.ExhaustAir: return MEPSystemClassification.ExhaustAir;
                    default: return null;
                }
            }
            catch (Autodesk.Revit.Exceptions.InvalidOperationException)
            {
                return null;
            }
        }

        /// <summary>Resolves a DuctType whose profile matches the desired shape.</summary>
        public static ElementId ResolveDuctType(Document doc, ConnectorShape shape)
        {
            if (doc == null) throw new ArgumentNullException(nameof(doc));

            var ductTypes = new FilteredElementCollector(doc)
                .OfClass(typeof(DuctType))
                .Cast<DuctType>()
                .ToList();

            if (ductTypes.Count == 0)
                return ElementId.InvalidElementId;

            ConnectorProfileType wanted = shape switch
            {
                ConnectorShape.Round => ConnectorProfileType.Round,
                ConnectorShape.Oval => ConnectorProfileType.Oval,
                _ => ConnectorProfileType.Rectangular
            };

            // Prefer the document default when it already has the right profile, then any type of that profile.
            ElementId defaultId = doc.GetDefaultElementTypeId(ElementTypeGroup.DuctType);
            if (doc.GetElement(defaultId) is DuctType def && def.Shape == wanted)
                return def.Id;

            DuctType? byShape = ductTypes.FirstOrDefault(dt => dt.Shape == wanted);
            if (byShape != null) return byShape.Id;

            // No type of the wanted profile: refuse rather than silently building the wrong shape.
            return ElementId.InvalidElementId;
        }
    }
}
