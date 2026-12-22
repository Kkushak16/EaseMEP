using System;
using SmartMepRouter.Core.Geometry;

namespace SmartMepRouter.Core.Search
{
    /// <summary>
    /// A soft routing constraint: a region the router may pass through, at an extra cost per foot
    /// travelled inside it. Use it for space that is allowed but undesirable, such as the area above
    /// an electrical room, a future-expansion zone, a congested riser, or a band reserved for another trade.
    /// Hard obstacles still block; a cost zone only steers the search.
    /// </summary>
    public sealed class CostZone
    {
        /// <summary>Region in decimal feet. A grid cell is inside the zone when its centre is.</summary>
        public Aabb Bounds { get; }

        /// <summary>
        /// Extra cost per foot travelled inside the zone, on the same scale as
        /// <see cref="CostModel.WeightLength"/> (1.0 doubles the length cost there). Never negative,
        /// so the A* heuristic stays admissible and routes stay optimal.
        /// </summary>
        public double PenaltyPerFoot { get; }

        /// <summary>Optional label for reports.</summary>
        public string? Name { get; }

        public CostZone(Aabb bounds, double penaltyPerFoot, string? name = null)
        {
            if (double.IsNaN(penaltyPerFoot) || penaltyPerFoot < 0.0)
                throw new ArgumentOutOfRangeException(nameof(penaltyPerFoot), "Zone penalty must be zero or positive.");
            Bounds = bounds;
            PenaltyPerFoot = penaltyPerFoot;
            Name = name;
        }
    }
}
