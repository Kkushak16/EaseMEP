using System.Runtime.Serialization;

namespace SmartMepRouter.UI.Settings
{
    /// <summary>Dialog settings persisted between sessions (FR-15). Distances are millimetres (UI boundary).</summary>
    [DataContract]
    public class UserSettings
    {
        [DataMember] public bool IncludeColumns { get; set; } = true;
        [DataMember] public bool IncludeFraming { get; set; } = true;
        [DataMember] public bool IncludeWalls { get; set; } = true;
        [DataMember] public bool IncludeCeilings { get; set; }
        [DataMember] public double ClearanceMarginMm { get; set; } = 100.0;
        [DataMember] public string Optimization { get; set; } = "Low Fitting Count (Fewer Bends)";
        /// <summary>"Dark" or "Light".</summary>
        [DataMember] public string Theme { get; set; } = "Dark";
        [DataMember] public bool IsRectangular { get; set; } = true;
        [DataMember] public string Discipline { get; set; } = "Duct";
        [DataMember] public bool Allow45DegreeBends { get; set; }
        [DataMember] public double InsulationMm { get; set; } = 25.0;
        /// <summary>Gravity-drain slope for pipes in percent; 0 = level pipes.</summary>
        [DataMember] public double PipeSlopePercent { get; set; } = 0.0;
        /// <summary>Existing MEP fittings, accessories, trays, conduits and equipment are obstacles.</summary>
        [DataMember] public bool IncludeExistingMep { get; set; } = true;
        /// <summary>Generic models (incl. EaseMEP keep-out zones) are obstacles.</summary>
        [DataMember] public bool IncludeKeepOutZones { get; set; } = true;
        [DataMember] public bool IncludeLinks { get; set; } = true;
        /// <summary>Keep-out zones only steer the route (extra cost inside) instead of blocking it.</summary>
        [DataMember] public bool SoftKeepOutZones { get; set; }
        /// <summary>Extra cost per foot inside a soft zone, as a multiple of the length cost.</summary>
        [DataMember] public double ZonePenalty { get; set; } = 5.0;
        /// <summary>Design flow for the pressure-drop estimate in L/s; 0 = read it from the start connector.</summary>
        [DataMember] public double DesignFlowLps { get; set; }
        /// <summary>Select the created elements after Generate.</summary>
        [DataMember] public bool SelectAfterGenerate { get; set; } = true;

        /// <summary>
        /// DataContract serializers skip constructors and initialisers, so fields missing from an older
        /// settings file would come back as false/0/null. Re-apply the defaults before reading.
        /// </summary>
        [OnDeserializing]
        private void OnDeserializing(StreamingContext context)
        {
            IncludeColumns = true;
            IncludeFraming = true;
            IncludeWalls = true;
            ClearanceMarginMm = 100.0;
            Optimization = "Low Fitting Count (Fewer Bends)";
            Theme = "Dark";
            IsRectangular = true;
            Discipline = "Duct";
            InsulationMm = 25.0;
            PipeSlopePercent = 0.0;
            IncludeExistingMep = true;
            IncludeKeepOutZones = true;
            IncludeLinks = true;
            SelectAfterGenerate = true;
            ZonePenalty = 5.0;
        }
    }
}
