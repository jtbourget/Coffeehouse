using System.IO.Compression;
using System.Text.Json;

namespace Coffeehouse.Api.Services;

/// <summary>A voting precinct with the numbers of the ward and districts it belongs to. Values the state leaves blank are null.</summary>
/// <param name="Soil">Name of the soil and water district.</param>
/// <param name="Hospital">Name of the hospital district.</param>
/// <param name="Park">Number of the park board district.</param>
/// <param name="Rings">Boundary lines in 1/100,000 degrees: the first point, then the steps between points.</param>
public record MinnesotaPrecinct(string County, string City, string? Ward, string? Commissioner, string? Soil, string? Hospital,
    string? Park, string? ParkName, int[][] Rings);

/// <summary>
/// Finds the precincts at a location. The boundaries are included with the app, so the location isn't sent anywhere.
/// </summary>
public static class MinnesotaPrecincts
{
    private const double Scale = 100_000;
    private const double MetersPerDegree = 111_320;

    private record Shape(MinnesotaPrecinct Precinct, int MinX, int MinY, int MaxX, int MaxY);

    private static readonly Lazy<List<Shape>> Shapes = new(Load);

    /// <summary>Returns every precinct that is at a location or within a distance of it.</summary>
    public static List<MinnesotaPrecinct> Near(double latitude, double longitude, double meters)
    {
        var x = longitude * Scale;
        var y = latitude * Scale;
        var yMeters = MetersPerDegree / Scale;
        var xMeters = yMeters * Math.Cos(latitude * Math.PI / 180);

        return Shapes.Value
            .Where(s => x >= s.MinX - meters / xMeters && x <= s.MaxX + meters / xMeters
                && y >= s.MinY - meters / yMeters && y <= s.MaxY + meters / yMeters
                && IsNear(s.Precinct.Rings, x, y, xMeters, yMeters, meters))
            .Select(s => s.Precinct)
            .ToList();
    }

    private static bool IsNear(int[][] rings, double x, double y, double xMeters, double yMeters, double meters)
    {
        var inside = false;
        foreach (var ring in rings)
        {
            double ax = ring[0], ay = ring[1];
            for (var i = 2; i < ring.Length; i += 2)
            {
                double bx = ax + ring[i], by = ay + ring[i + 1];
                // A location is inside if a line from it crosses the boundary an odd number of times.
                if (ay > y != by > y && x < (bx - ax) * (y - ay) / (by - ay) + ax) inside = !inside;
                if (Distance((ax - x) * xMeters, (ay - y) * yMeters, (bx - x) * xMeters, (by - y) * yMeters) <= meters) return true;
                (ax, ay) = (bx, by);
            }
        }
        return inside;
    }

    /// <summary>Distance from (0, 0) to the line between two points.</summary>
    private static double Distance(double ax, double ay, double bx, double by)
    {
        double dx = bx - ax, dy = by - ay;
        var length = dx * dx + dy * dy;
        var along = length == 0 ? 0 : Math.Clamp(-(ax * dx + ay * dy) / length, 0, 1);
        return Math.Sqrt(Math.Pow(ax + along * dx, 2) + Math.Pow(ay + along * dy, 2));
    }

    private static List<Shape> Load()
    {
        using var file = typeof(MinnesotaPrecincts).Assembly.GetManifestResourceStream("MinnesotaPrecincts.json.gz")!;
        using var stream = new GZipStream(file, CompressionMode.Decompress);
        return JsonSerializer.Deserialize<List<MinnesotaPrecinct>>(stream, JsonSerializerOptions.Web)!.Select(Measure).ToList();
    }

    private static Shape Measure(MinnesotaPrecinct precinct)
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
