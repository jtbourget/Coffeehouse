using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Coffeehouse.Api.Models;
using Microsoft.Extensions.Caching.Memory;

namespace Coffeehouse.Api.Services;

/// <summary>
/// Reads school referendums from the Wisconsin Department of Public Instruction. Districts must report them within
/// 10 days of calling one. The whole state is read at once, so nothing about the voter is sent.
/// </summary>
public class WisconsinSchoolReferendums : ILocalElectionSource
{
    private const string ReportUrl = "https://sfs.dpi.wi.gov/wisfpr/SchoolDistrictReferendaReport";
    private const string CacheKey = "wisconsin_school_referendums";

    private record Report(List<Row>? Data, int Total);
    private record Row(int ReferendumId, string AgencyCode, string AgencyName, DateTime VoteDate, string? ReferendumTypeCode,
        decimal Amount, string? BriefDescription, string? FullDescription, string? ReferendumStatusCode);

    private readonly HttpClient _httpClient;
    private readonly IMemoryCache _cache;
    private readonly ILogger<WisconsinSchoolReferendums> _logger;

    public WisconsinSchoolReferendums(HttpClient httpClient, IMemoryCache cache, ILogger<WisconsinSchoolReferendums> logger)
    {
        _httpClient = httpClient;
        _cache = cache;
        _logger = logger;
    }

    public string State => "WI";

    public string Source => BallotSources.Wisconsin;

    public async Task<List<LocalElection>> GetUpcomingAsync(DateTime today)
    {
        if (!_cache.TryGetValue(CacheKey, out List<Row>? rows) || rows == null)
        {
            var read = await ReadAsync(today);
            rows = read ?? [];
            // After a failure, wait a little so every ballot isn't slowed down.
            _cache.Set(CacheKey, rows, read == null ? TimeSpan.FromMinutes(5) : TimeSpan.FromHours(6));
        }

        return rows
            .Where(r => r.VoteDate.Date >= today)
            .GroupBy(r => r.VoteDate.Date)
            .OrderBy(g => g.Key)
            .Select(g => new LocalElection(ElectionName(g.Key), g.Key, [], ToQuestions(g)))
            .ToList();
    }

    /// <summary>Returns the referendums in the coming year, or null if they could not be read.</summary>
    private async Task<List<Row>?> ReadAsync(DateTime today)
    {
        try
        {
            // The same request the search button on the report's page sends.
            using var search = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["page"] = "1",
                ["pageSize"] = "1000",
                ["ReferendaFromDate"] = today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                ["ReferendaToDate"] = today.AddYears(1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                ["ByDistrictOrByCESA"] = "True"
            });
            using var response = await _httpClient.PostAsync($"{ReportUrl}/ReadReport", search);
            response.EnsureSuccessStatusCode();

            var report = JsonSerializer.Deserialize<Report>(await response.Content.ReadAsStringAsync(), JsonSerializerOptions.Web);
            if (report?.Data != null && report.Data.Count == report.Total) return report.Data;
            _logger.LogWarning("Wisconsin's school referendum report was incomplete.");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            _logger.LogWarning(ex, "Could not read Wisconsin's school referendums.");
        }
        return null;
    }

    private static List<LocalQuestion> ToQuestions(IEnumerable<Row> rows)
    {
        var questions = new List<LocalQuestion>();
        // "EC" means the election was cancelled.
        foreach (var row in rows.Where(r => r.ReferendumStatusCode != "EC").OrderBy(r => r.ReferendumId))
        {
            // "Arrowhead UHS School District (2450)"
            var district = Regex.Replace(row.AgencyName, @"\s*\(\d+\)$", "");
            var purpose = row.ReferendumTypeCode switch
            {
                "ID" => $"Borrow {row.Amount.ToString("C0", CultureInfo.GetCultureInfo("en-US"))}",
                "NR" => "Exceed the revenue limit temporarily",
                "R1" or "R2" or "RR" => "Exceed the revenue limit permanently",
                _ => "Referendum"
            };
            var title = $"{district}: {purpose}";
            var area = LocalAreas.WisconsinSchool(row.AgencyCode);
            var same = questions.Count(q => q.AreaId == area && q.Title.StartsWith(title, StringComparison.Ordinal));
            if (same > 0) title += $" ({same + 1})";

            var text = string.IsNullOrWhiteSpace(row.FullDescription) ? row.BriefDescription : row.FullDescription;
            // Some districts paste text with a line break in the middle of sentences.
            text = Regex.Replace(text?.Trim() ?? "", @"(?<!\n)[ \t]*\r?\n[ \t]*(?!\r?\n)", " ");
            questions.Add(new LocalQuestion(title, text, area, $"{ReportUrl}?moduleId=11"));
        }
        return questions;
    }

    internal static string ElectionName(DateTime date) => date.Month switch
    {
        2 => $"{date.Year} Wisconsin Spring Primary",
        4 => $"{date.Year} Wisconsin Spring Election",
        8 => $"{date.Year} Wisconsin Partisan Primary",
        11 => $"{date.Year} Wisconsin General Election",
        _ => $"{date.Year} Wisconsin Special Election"
    };
}
