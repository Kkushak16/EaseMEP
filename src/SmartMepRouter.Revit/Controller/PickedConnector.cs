using Autodesk.Revit.DB;
using SmartMepRouter.Core.Connectors;

namespace SmartMepRouter.Revit.Controller
{
    /// <summary>
    /// A routing endpoint: either a real connector (owner element + connector id) or a free point picked
    /// on a face (<see cref="IsFreePoint"/>), in which case the run is left open-ended there.
    /// </summary>
    public sealed class PickedConnector
    {
        public ElementId OwnerId { get; }
        public int ConnectorId { get; }
        public ConnectorInfo Info { get; }
        public string Label { get; }
        public bool IsFreePoint => ConnectorId < 0;

        public PickedConnector(ElementId ownerId, int connectorId, ConnectorInfo info, string label)
        {
            OwnerId = ownerId;
            ConnectorId = connectorId;
            Info = info;
            Label = label;
        }

        public static PickedConnector FreePoint(XYZ point, ElementId hostId)
        {
            var info = new ConnectorInfo
            {
                Id = "-1",
                Position = new Core.Geometry.Vec3(point.X, point.Y, point.Z),
                Direction = new Core.Geometry.Vec3(0, 0, 0),
                Shape = ConnectorShape.Other
            };
            string label = $"Point ({point.X * 0.3048:F2}, {point.Y * 0.3048:F2}, {point.Z * 0.3048:F2}) m";
            return new PickedConnector(hostId, -1, info, label);
        }
    }
}
