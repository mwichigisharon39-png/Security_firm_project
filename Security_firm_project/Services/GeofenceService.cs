namespace Security_firm_project.Services;

/// <summary>Result of a geofence check against a property with two zones.</summary>
public enum GeofenceZone
{
    /// <summary>Within the base radius — fully compliant.</summary>
    WithinBase,

    /// <summary>Outside the base radius but within the buffer — marginal / tolerance zone.</summary>
    WithinBuffer,

    /// <summary>Outside both the base and buffer radii — non-compliant.</summary>
    Outside
}

public class GeofenceService : IGeofenceService
{
    private const double EarthRadiusMeters = 6371000.0;

    public double CalculateDistanceMeters(double startLat, double startLon, double endLat, double endLon)
    {
        double dLat = ToRadians(endLat - startLat);
        double dLon = ToRadians(endLon - startLon);

        double a = Math.Sin(dLat / 2.0) * Math.Sin(dLat / 2.0) +
                   Math.Cos(ToRadians(startLat)) * Math.Cos(ToRadians(endLat)) *
                   Math.Sin(dLon / 2.0) * Math.Sin(dLon / 2.0);

        double c = 2.0 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1.0 - a));

        return EarthRadiusMeters * c;
    }

    public bool IsWithinGeofence(double propertyLat, double propertyLon, double guardLat, double guardLon, double maxDistanceMeters)
    {
        double distance = CalculateDistanceMeters(propertyLat, propertyLon, guardLat, guardLon);
        return distance <= maxDistanceMeters;
    }

    /// <summary>
    /// Classifies a guard's position against a two-zone geofence.
    /// </summary>
    public GeofenceZone ClassifyZone(
        double propertyLat, double propertyLon,
        double guardLat, double guardLon,
        double baseRadiusMeters, double bufferMeters)
    {
        double distance = CalculateDistanceMeters(propertyLat, propertyLon, guardLat, guardLon);
        if (distance <= baseRadiusMeters) return GeofenceZone.WithinBase;
        if (distance <= baseRadiusMeters + bufferMeters) return GeofenceZone.WithinBuffer;
        return GeofenceZone.Outside;
    }

    private static double ToRadians(double degrees) => degrees * (Math.PI / 180.0);
}