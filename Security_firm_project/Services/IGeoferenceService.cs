namespace Security_firm_project.Services;

public interface IGeofenceService
{
    double CalculateDistanceMeters(double startLat, double startLon, double endLat, double endLon);
    bool IsWithinGeofence(double propertyLat, double propertyLon, double guardLat, double guardLon, double maxDistanceMeters);
    GeofenceZone ClassifyZone(double propertyLat, double propertyLon, double guardLat, double guardLon, double baseRadiusMeters, double bufferMeters);
}