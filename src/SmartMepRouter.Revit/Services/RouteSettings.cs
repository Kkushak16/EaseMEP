using SmartMepRouter.Core.Connectors;
using SmartMepRouter.UI.Settings;
using SmartMepRouter.UI.ViewModels;

namespace SmartMepRouter.Revit.Services
{
    /// <summary>Snapshot of every user choice that affects a route. Distances in millimetres (UI units).</summary>
    public sealed class RouteSettings
    {
        public MepDiscipline Discipline { get; set; } = MepDiscipline.Duct;
        public bool IsRectangular { get; set; } = true;
        public bool Allow45DegreeBends { get; set; }
        public bool PreferShortest { get; set; }
        public double ClearanceMm { get; set; } = 100.0;
        public double InsulationMm { get; set; } = 25.0;
        /// <summary>Gravity-drain slope for pipes in percent; 0 = level.</summary>
        public double PipeSlopePercent { get; set; }
        public bool IncludeColumns { get; set; } = true;
        public bool IncludeFraming { get; set; } = true;
        public bool IncludeWalls { get; set; } = true;
        public bool IncludeCeilings { get; set; }
        public bool IncludeExistingMep { get; set; } = true;
        public bool IncludeKeepOutZones { get; set; } = true;
        public bool IncludeLinks { get; set; } = true;
        public bool SoftKeepOutZones { get; set; }
        public double ZonePenalty { get; set; } = 5.0;
        /// <summary>Design flow in L/s; 0 = use the start connector's flow.</summary>
        public double DesignFlowLps { get; set; }

        public static RouteSettings From(UserSettings s) => new RouteSettings
        {
            Discipline = System.Enum.TryParse(s.Discipline, out MepDiscipline d) ? d : MepDiscipline.Duct,
            IsRectangular = s.IsRectangular,
            Allow45DegreeBends = s.Allow45DegreeBends,
            PreferShortest = s.Optimization == MainViewModel.OptimizationShortest,
            ClearanceMm = s.ClearanceMarginMm > 0 ? s.ClearanceMarginMm : 100.0,
            InsulationMm = s.InsulationMm >= 0 ? s.InsulationMm : 25.0,
            PipeSlopePercent = s.PipeSlopePercent > 0 ? System.Math.Min(s.PipeSlopePercent, 10.0) : 0.0,
            IncludeColumns = s.IncludeColumns,
            IncludeFraming = s.IncludeFraming,
            IncludeWalls = s.IncludeWalls,
            IncludeCeilings = s.IncludeCeilings,
            IncludeExistingMep = s.IncludeExistingMep,
            IncludeKeepOutZones = s.IncludeKeepOutZones,
            IncludeLinks = s.IncludeLinks,
            SoftKeepOutZones = s.SoftKeepOutZones,
            ZonePenalty = s.ZonePenalty > 0 ? System.Math.Min(s.ZonePenalty, 100.0) : 5.0,
            DesignFlowLps = s.DesignFlowLps > 0 ? s.DesignFlowLps : 0.0
        };

        public static RouteSettings From(MainViewModel vm) => From(vm.ToSettings());

        public RouteSettings Clone() => (RouteSettings)MemberwiseClone();

        /// <summary>Copy whose discipline and profile follow the given start connector.</summary>
        public RouteSettings ForConnector(ConnectorInfo start)
        {
            RouteSettings s = Clone();
            s.Discipline = start.Discipline;
            if (start.Shape == ConnectorShape.Round) s.IsRectangular = false;
            else if (start.Shape == ConnectorShape.Rectangular) s.IsRectangular = true;
            return s;
        }
    }
}
