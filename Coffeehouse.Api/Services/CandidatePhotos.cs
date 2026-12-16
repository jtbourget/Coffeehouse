using System.Text.Json;

namespace Coffeehouse.Api.Services;

/// <summary>A candidate's photo, with the credit its license requires and the page it came from.</summary>
public record CandidatePhoto(string Url, string Credit, string SourceUrl);

/// <summary>
/// Finds photos by FEC candidate ID in BallotData/CandidatePhotos.json. Names are never used, because different
/// candidates can share one.
/// </summary>
public static class CandidatePhotos
{
    private record PhotoFile(List<CheckedPhoto> Checked, Dictionary<string, string> Congress);
    private record CheckedPhoto(List<string> FecIds, string Url, string Credit, string SourceUrl);

    private static readonly Lazy<Dictionary<string, CandidatePhoto>> Photos = new(Load);

    /// <summary>Returns the candidate's photo, or null if there isn't a checked one.</summary>
    public static CandidatePhoto? Find(string? fecCandidateId) =>
        fecCandidateId == null ? null : Photos.Value.GetValueOrDefault(fecCandidateId);

    private static Dictionary<string, CandidatePhoto> Load()
    {
        using var stream = typeof(CandidatePhotos).Assembly.GetManifestResourceStream("CandidatePhotos.json")!;
        var file = JsonSerializer.Deserialize<PhotoFile>(stream, JsonSerializerOptions.Web)!;

        var photos = file.Congress.ToDictionary(
            c => c.Key,
            c => new CandidatePhoto(
                $"https://unitedstates.github.io/images/congress/225x275/{c.Value}.jpg",
                "Official congressional portrait",
                $"https://bioguide.congress.gov/search/bio/{c.Value}"),
            StringComparer.OrdinalIgnoreCase);
        foreach (var photo in file.Checked)
        {
            foreach (var id in photo.FecIds) photos[id] = new CandidatePhoto(photo.Url, photo.Credit, photo.SourceUrl);
        }
        return photos;
    }
}
