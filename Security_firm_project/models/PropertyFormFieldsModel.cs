using Security_firm_project.Controllers;

namespace Security_firm_project.Models
{
    /// <summary>
    /// Typed model for Views\Admin\_PropertyFormFields.cshtml (property name/address/zone/supervisor/GPS/buffer fields).
    /// All element ids are derived from <see cref="Prefix"/> using the "{prefix}-lat" convention that the
    /// Zones page JS expects: switchGpsMode(prefix), autoPickGPS(latId, lngId, badgeId), updateEffPreview(bufId, msId, tsId).
    /// Use a unique prefix per form instance ("zm-{zoneId}" for Add Property, "es-{propertyId}" for Edit Property).
    /// </summary>
    public sealed record PropertyFormFieldsModel(
        string Prefix,
        string Accent,
        IReadOnlyList<AdminController.SupervisorInfo> AllSupervisors,
        double DefaultBufferMeters = 50)
    {
        // ---- Edit mode (all optional; Add Property leaves them unset) ----

        /// <summary>True for the Edit Property form: "none" options post 0 (clear) instead of "" (leave unchanged).</summary>
        public bool IsEdit { get; init; }
        public string? PropertyName { get; init; }
        public string? Address { get; init; }
        /// <summary>Existing coordinates; when set (non-zero) the form opens in Manual mode with editable inputs.</summary>
        public double? Latitude { get; init; }
        public double? Longitude { get; init; }
        public int? SelectedSupervisorId { get; init; }

        /// <summary>Guards required on site per shift (dayGuardsRequired / nightGuardsRequired fields).</summary>
        public int DayGuards { get; init; } = 1;
        public int NightGuards { get; init; } = 1;

        /// <summary>When non-null, a Zone dropdown is rendered (name="zoneId"). Add Property under a zone passes null (zone is a hidden field).</summary>
        public IReadOnlyList<Zone>? ZoneOptions { get; init; }
        public int? SelectedZoneId { get; init; }

        /// <summary>Optional region filter for the Zone dropdown (Region → Zone cascade).</summary>
        public IReadOnlyList<Region>? RegionOptions { get; init; }
        public int? SelectedRegionId { get; init; }

        public bool HasCoordinates => Latitude.HasValue && Longitude.HasValue && (Latitude.Value != 0 || Longitude.Value != 0);
        public double BufferMeters => DefaultBufferMeters;
        /// <summary>Value posted by the "none" options: "0" clears in EditProperty; "" means unchanged/none for create.</summary>
        public string NoneValue => IsEdit ? "0" : "";

        public string LatId => $"{Prefix}-lat";
        public string LngId => $"{Prefix}-lng";
        public string BadgeId => $"{Prefix}-gps-badge";
        public string AutoControlsId => $"{Prefix}-auto-controls";
        public string ManualHintId => $"{Prefix}-manual-hint";
        public string TabAutoId => $"{Prefix}-tab-auto";
        public string TabManualId => $"{Prefix}-tab-manual";
        public string BufId => $"{Prefix}-buf";
        public string MsId => $"{Prefix}-ms";
        public string TsId => $"{Prefix}-ts";
    }
}