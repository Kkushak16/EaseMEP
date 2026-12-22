using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using SmartMepRouter.Core.Connectors;

namespace SmartMepRouter.Revit.Extraction
{
    /// <summary>
    /// Reads MEP connector properties and geometry from Revit elements (FR-03).
    /// All spatial coordinates and dimensions are in decimal feet.
    /// </summary>
    public static class ConnectorReader
    {
        /// <summary>
        /// Retrieves all MEP connectors hosted on the specified element.
        /// </summary>
        public static List<ConnectorInfo> GetConnectors(Element element)
        {
            var results = new List<ConnectorInfo>();
            if (element == null) return results;

            ConnectorSet? connectorSet = GetConnectorSet(element);
            if (connectorSet == null || connectorSet.IsEmpty)
                return results;

            foreach (Connector conn in connectorSet)
            {
                if (conn == null) continue;

                var info = ExtractConnectorInfo(conn, element.Id.ToString());
                if (info != null)
                {
                    results.Add(info);
                }
            }

            return results;
        }

        /// <summary>
        /// Finds the connector on an element closest to a user-picked 3D point.
        /// </summary>
        public static ConnectorInfo? GetNearestConnector(Element element, XYZ pickPoint)
        {
            Connector? best = GetNearestRoutableConnector(element, pickPoint);
            return best == null ? null : ExtractConnectorInfo(best, element!.Id.ToString());
        }

        /// <summary>
        /// Nearest physical (End) connector to <paramref name="pickPoint"/>, preferring unconnected ones.
        /// Logical/curve connectors are ignored. If every end is already connected the nearest one is
        /// returned so the caller can still report it.
        /// </summary>
        public static Connector? GetNearestRoutableConnector(Element? element, XYZ? pickPoint)
        {
            if (element == null) return null;
            ConnectorSet? set = GetConnectorSet(element);
            if (set == null || set.IsEmpty) return null;

            Connector? bestFree = null, bestAny = null;
            double dFree = double.MaxValue, dAny = double.MaxValue;
            foreach (Connector conn in set)
            {
                if (conn == null || conn.ConnectorType != ConnectorType.End) continue;
                double d;
                try { d = pickPoint == null ? 0.0 : conn.Origin.DistanceTo(pickPoint); }
                catch (Autodesk.Revit.Exceptions.InvalidOperationException) { continue; }

                if (d < dAny) { dAny = d; bestAny = conn; }
                if (!conn.IsConnected && d < dFree) { dFree = d; bestFree = conn; }
            }
            return bestFree ?? bestAny;
        }

        /// <summary>All unconnected physical connectors of an element (used by the open-connector audit).</summary>
        public static List<Connector> GetOpenConnectors(Element element)
        {
            var result = new List<Connector>();
            ConnectorSet? set = GetConnectorSet(element);
            if (set == null) return result;
            foreach (Connector c in set)
            {
                if (c != null && c.ConnectorType == ConnectorType.End && !c.IsConnected &&
                    (c.Domain == Domain.DomainHvac || c.Domain == Domain.DomainPiping || c.Domain == Domain.DomainCableTrayConduit))
                {
                    result.Add(c);
                }
            }
            return result;
        }

        internal static ConnectorSet? GetConnectorSet(Element element)
        {
            if (element is FamilyInstance famInst && famInst.MEPModel != null)
            {
                return famInst.MEPModel.ConnectorManager?.Connectors;
            }

            if (element is MEPCurve mepCurve)
            {
                return mepCurve.ConnectorManager?.Connectors;
            }

            // Fallback: check if the element has an MEPModel property via reflection / standard access
            return null;
        }

        /// <summary>Converts a live connector to the Revit-free description used by the router.</summary>
        public static ConnectorInfo? FromConnector(Connector conn, ElementId ownerId) => ExtractConnectorInfo(conn, ownerId.ToString());

        private static ConnectorInfo? ExtractConnectorInfo(Connector conn, string ownerId)
        {
            try
            {
                XYZ origin = conn.Origin;
                XYZ direction = conn.CoordinateSystem?.BasisZ ?? XYZ.BasisZ;

                ConnectorShape shape = ConnectorShape.Rectangular;
                double width = 0.0;
                double height = 0.0;
                double diameter = 0.0;

                switch (conn.Shape)
                {
                    case ConnectorProfileType.Rectangular:
                        shape = ConnectorShape.Rectangular;
                        width = conn.Width;
                        height = conn.Height;
                        break;

                    case ConnectorProfileType.Round:
                        shape = ConnectorShape.Round;
                        diameter = conn.Radius * 2.0;
                        width = diameter;
                        height = diameter;
                        break;

                    case ConnectorProfileType.Oval:
                        shape = ConnectorShape.Oval;
                        width = conn.Width;
                        height = conn.Height;
                        diameter = Math.Max(width, height);
                        break;

                    default:
                        shape = ConnectorShape.Other;
                        break;
                }

                string systemTypeIdStr = string.Empty;
                if (conn.MEPSystem != null)
                {
                    systemTypeIdStr = conn.MEPSystem.GetTypeId()?.ToString() ?? conn.MEPSystem.Id.ToString();
                }

                string classification = string.Empty;
                try
                {
                    if (conn.Domain == Domain.DomainHvac) classification = conn.DuctSystemType.ToString();
                    else if (conn.Domain == Domain.DomainPiping) classification = conn.PipeSystemType.ToString();
                }
                catch (Autodesk.Revit.Exceptions.InvalidOperationException)
                {
                    // Connector does not expose a system type for its domain.
                }

                double flow = 0.0;
                try
                {
                    if (conn.Domain == Domain.DomainHvac || conn.Domain == Domain.DomainPiping) flow = conn.Flow;
                }
                catch (Autodesk.Revit.Exceptions.InvalidOperationException)
                {
                    // Flow is not defined for this connector.
                }

                MepDiscipline discipline = MepDiscipline.Duct;
                switch (conn.Domain)
                {
                    case Domain.DomainPiping:
                        discipline = MepDiscipline.Pipe;
                        break;
                    case Domain.DomainCableTrayConduit:
                        discipline = MepDiscipline.CableTray;
                        break;
                    case Domain.DomainHvac:
                    default:
                        discipline = MepDiscipline.Duct;
                        break;
                }

                return new ConnectorInfo
                {
                    Id = conn.Id.ToString(),
                    Position = origin.ToVec3(),
                    Direction = direction.ToVec3(),
                    Shape = shape,
                    WidthFeet = width,
                    HeightFeet = height,
                    DiameterFeet = diameter,
                    Discipline = discipline,
                    SystemTypeId = systemTypeIdStr,
                    SystemClassification = classification,
                    OwnerElementId = ownerId,
                    FlowCfs = flow
                };
            }
            catch
            {
                return null;
            }
        }
    }
}
