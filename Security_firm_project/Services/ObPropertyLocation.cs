using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Models;

namespace Security_firm_project.Services
{
    /// <summary>
    /// Name and stored location text for the property on a Digital OB entry or client report.
    /// Uses the existing Property row (address, map pin, region and zone). Does not draw a map.
    /// </summary>
    public static class ObPropertyLocation
    {
        public sealed class PlaceView
        {
            public Property? Property { get; init; }
        }

        public sealed record Place(string Name, string? Summary)
        {
            /// <summary>"Reporting from {address · pin · area}" when any location text is stored.</summary>
            public string? ReportingFrom => string.IsNullOrWhiteSpace(Summary) ? null : "Reporting from " + Summary;
        }

        public static PlaceView For(Property? property) => new() { Property = property };

        public static Place Describe(Property? property)
        {
            if (property == null || (string.IsNullOrWhiteSpace(property.Name) && string.IsNullOrWhiteSpace(property.Address) && Pin(property) == null && Area(property) == null))
                return new("—", null);

            var name = string.IsNullOrWhiteSpace(property.Name) ? "—" : property.Name.Trim();
            var bits = new List<string>();
            if (!string.IsNullOrWhiteSpace(property.Address)) bits.Add(property.Address.Trim());
            var pin = Pin(property);
            if (pin != null) bits.Add(pin);
            var area = Area(property);
            if (area != null) bits.Add(area);
            return new(name, bits.Count == 0 ? null : string.Join(" · ", bits));
        }

        /// <summary>Map pin already stored on the property. 0,0 means not set.</summary>
        public static string? Pin(Property? property)
        {
            if (property == null || (property.Latitude == 0 && property.Longitude == 0)) return null;
            return "Pin " + property.Latitude.ToString("0.#####", CultureInfo.InvariantCulture)
                + ", " + property.Longitude.ToString("0.#####", CultureInfo.InvariantCulture);
        }

        /// <summary>Region and zone names already stored for the property.</summary>
        public static string? Area(Property? property)
        {
            if (property == null) return null;
            var region = property.Region?.Name;
            if (string.IsNullOrWhiteSpace(region)) region = property.Zone?.Region?.Name;
            var zone = property.Zone?.Name;
            var bits = new List<string>();
            if (!string.IsNullOrWhiteSpace(region)) bits.Add(region.Trim());
            if (!string.IsNullOrWhiteSpace(zone)) bits.Add(zone.Trim());
            return bits.Count == 0 ? null : string.Join(" / ", bits);
        }

        public static IQueryable<DigitalOB> WithPlace(IQueryable<DigitalOB> query) =>
            query.Include(d => d.Property).ThenInclude(p => p!.Region)
                 .Include(d => d.Property).ThenInclude(p => p!.Zone!).ThenInclude(z => z.Region);

        public static IQueryable<ClientComplaints> WithPlace(IQueryable<ClientComplaints> query) =>
            query.Include(c => c.Property).ThenInclude(p => p!.Region)
                 .Include(c => c.Property).ThenInclude(p => p!.Zone!).ThenInclude(z => z.Region);
    }
}
