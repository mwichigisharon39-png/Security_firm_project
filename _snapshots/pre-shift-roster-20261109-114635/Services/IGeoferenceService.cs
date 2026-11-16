namespace Security_firm_project.Services;

public interface IGeofenceService
{
    double CalculateDistanceMeters(double startLat, double startLon, double endLat, double endLon);
    bool IsWithinGeofence(double siteLat, double siteLon, double guardLat, double guardLon, double maxDistanceMeters);
    GeofenceZone ClassifyZone(double siteLat, double siteLon, double guardLat, double guardLon, double baseRadiusMeters, double bufferMeters);
}