using System.IO.Compression;
using System.Text.Json;

namespace Coffeehouse.Api.Services;

/// <summary>A precinct on a <see cref="PrecinctMap{T}"/>.</summary>
public interface IPrecinct
{
    /// <summary>Boundary lines in 1/100,000 degrees: the first point, then the steps between points.</summary>
    int[][] Rings { get; }
}

/// <summary>
/// Finds the precincts at a location. The boundaries are included with the app, so the location isn't sent anywhere.
/// </summary>
/// <param name="file">Name of the embedded file, which is compressed JSON.</param>
public class PrecinctMap<T>(string file) where T : IPrecinct
{
    private const double Scale = 100_000;
    private const double MetersPerDegree = 111_320;

    private record Shape(T Precinct, int MinX, int MinY, int MaxX, int MaxY);

    private readonly Lazy<List<Shape>> _shapes = new(() => Load(file));

    /// <summary>
    /// Returns the areas an address is in. Near a boundary, only those on both sides of it are returned,
    /// because a race for the wrong district is worse than a missing one.
    /// </summary>
    public IEnumerable<string> AreasAt(GeocodioResult address, Func<T, IEnumerable<string>> areas)
    {
        if (address.Location == null || Margin(address) is not { } margin) return [];

        var precincts = Near(address.Location.Latitude, address.Location.Longitude, margin);
        return precincts.Count == 0 ? [] : precincts.Select(areas).Aggregate((a, b) => a.Intersect(b)).ToList();
    }

    /// <summary>
    /// Returns the areas of the shapes an address is well inside. For maps whose shapes overlap or leave gaps, such as
    /// several kinds of district on one map: a shape near the address but not around it says nothing about the others.
    /// </summary>
    public IEnumerable<string> AreasWithin(GeocodioResult address, Func<T, IEnumerable<string>> areas)
    {
        if (address.Location == null || Margin(address) is not { } margin) return [];

        return Locate(address.Location.Latitude, address.Location.Longitude, margin)
            .Where(s => s.Inside && !s.NearEdge)
            .SelectMany(s => areas(s.Precinct))
            .Distinct()
            .ToList();
    }

    /// <summary>How far off an address can be, in meters, or null if it is too vague to use.</summary>
    private static double? Margin(GeocodioResult address) => address.AccuracyType switch
    {
        "rooftop" or "point" => 10,
        // Estimated from the house number, so it can be well off.
        "range_interpolation" => 200,
        _ => null
    };

    /// <summary>Returns every precinct that is at a location or within a distance of it.</summary>
    public List<T> Near(double latitude, double longitude, double meters) =>
        Locate(latitude, longitude, meters).Where(s => s.Inside || s.NearEdge).Select(s => s.Precinct).ToList();

    /// <summary>For each precinct whose box is near a location: whether the location is inside it, and whether it is near its edge.</summary>
    private IEnumerable<(T Precinct, bool Inside, bool NearEdge)> Locate(double latitude, double longitude, double meters)
    {
        var x = longitude * Scale;
        var y = latitude * Scale;
        var yMeters = MetersPerDegree / Scale;
        var xMeters = yMeters * Math.Cos(latitude * Math.PI / 180);

        return _shapes.Value
            .Where(s => x >= s.MinX - meters / xMeters && x <= s.MaxX + meters / xMeters
                && y >= s.MinY - meters / yMeters && y <= s.MaxY + meters / yMeters)
            .Select(s =>
            {
                var (inside, nearEdge) = Position(s.Precinct.Rings, x, y, xMeters, yMeters, meters);
                return (s.Precinct, inside, nearEdge);
            });
    }

    /// <summary>Whether a location is inside the rings, and whether it is within a distance of their boundary.</summary>
    private static (bool Inside, bool NearEdge) Position(int[][] rings, double x, double y, double xMeters, double yMeters, double meters)
    {
        var inside = false;
        foreach (var ring in rings)
        {
            double ax = ring[0], ay = ring[1];
            for (var i = 2; i < ring.Length; i += 2)
            {
                double bx = ax + ring[i], by = ay + ring[i + 1];
                // Near the boundary, which side it is on doesn't matter.
                if (Distance((ax - x) * xMeters, (ay - y) * yMeters, (bx - x) * xMeters, (by - y) * yMeters) <= meters) return (false, true);
                // A location is inside if a line from it crosses the boundary an odd number of times.
                if (ay > y != by > y && x < (bx - ax) * (y - ay) / (by - ay) + ax) inside = !inside;
                (ax, ay) = (bx, by);
            }
        }
        return (inside, false);
    }

    /// <summary>Distance from (0, 0) to the line between two points.</summary>
    private static double Distance(double ax, double ay, double bx, double by)
    {
        double dx = bx - ax, dy = by - ay;
        var length = dx * dx + dy * dy;
        var along = length == 0 ? 0 : Math.Clamp(-(ax * dx + ay * dy) / length, 0, 1);
        return Math.Sqrt(Math.Pow(ax + along * dx, 2) + Math.Pow(ay + along * dy, 2));
    }

    private static List<Shape> Load(string name)
    {
        using var file = typeof(PrecinctMap<T>).Assembly.GetManifestResourceStream(name)!;
        using var stream = new GZipStream(file, CompressionMode.Decompress);
        return JsonSerializer.Deserialize<List<T>>(stream, JsonSerializerOptions.Web)!.Select(Measure).ToList();
    }

    private static Shape Measure(T precinct)
    {
        int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;
        foreach (var ring in precinct.Rings)
        {
            int x = 0, y = 0;
            for (var i = 0; i < ring.Length; i += 2)
            {
                x += ring[i];
                y += ring[i + 1];
                (minX, maxX) = (Math.Min(minX, x), Math.Max(maxX, x));
                (minY, maxY) = (Math.Min(minY, y), Math.Max(maxY, y));
            }
        }
        return new Shape(precinct, minX, minY, maxX, maxY);
    }
}
