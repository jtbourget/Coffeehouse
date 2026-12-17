using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Coffeehouse.Api.Data;
using Coffeehouse.Api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace Coffeehouse.Api.Services;

/// <summary>The stored contests and referendums that are on one voter's ballot.</summary>
public record BallotItems(IReadOnlySet<int> ContestIds, IReadOnlySet<int> ReferendumIds)
{
    public static readonly BallotItems None = new(new HashSet<int>(), new HashSet<int>());
}

/// <summary>
/// Stores the federal and state races and referendums that Google lists for an address, so they have permanent IDs.
/// Local ones are skipped because Google's local coverage is incomplete.
/// Races are shared by every voter in their area. The address itself is never stored.
/// </summary>
public class GoogleBallotService
{
    private readonly AppDbContext _context;
    private readonly GoogleCivicService _google;
    private readonly IMemoryCache _cache;

    public GoogleBallotService(AppDbContext context, GoogleCivicService google, IMemoryCache cache)
    {
        _context = context;
        _google = google;
        _cache = cache;
    }

    /// <summary>Stores the published ballots for an address and returns which stored items are on them.</summary>
    /// <param name="address">Full address of the voter.</param>
    /// <param name="state">Two-letter code of the voter's state, district or territory.</param>
    public async Task<BallotItems> EnsureBallotAsync(string address, string state)
    {
        state = state.ToUpperInvariant();
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(address.Trim().ToUpperInvariant()));
        var cacheKey = $"google_ballot_{Convert.ToHexString(hash)}";
        if (_cache.TryGetValue(cacheKey, out BallotItems? cached) && cached != null) return cached;

        var elections = await _google.GetElectionsAsync();
        if (elections == null) return BallotItems.None;

        var upcoming = elections
            .Select(e => (Election: e, Date: ParseDate(e.ElectionDay)))
            .Where(e => e.Date >= DateTime.Today && (StateHelper.FromOcdId(e.Election.OcdDivisionId) ?? state) == state)
            .ToList();
        var ballots = await Task.WhenAll(upcoming.Select(e => _google.GetContestsAsync(e.Election.Id, address)));

        var contests = new List<Contest>();
        var referendums = new List<Referendum>();
        await BallotMatching.WriteGate.WaitAsync();
        try
        {
            for (var i = 0; i < upcoming.Count; i++)
            {
                var items = (ballots[i] ?? new()).Where(item => IsFederalOrState(item.District, state)).ToList();
                if (items.Count == 0) continue;

                var election = await FindOrAddElectionAsync(upcoming[i].Election, upcoming[i].Date!.Value, state);
                foreach (var item in items)
                {
                    if (string.Equals(item.Type, "Referendum", StringComparison.OrdinalIgnoreCase) || !string.IsNullOrWhiteSpace(item.ReferendumTitle))
                    {
                        if (StoreReferendum(election, item, state) is { } referendum) referendums.Add(referendum);
                    }
                    else if (await StoreContestAsync(election, item, state) is { } contest)
                    {
                        contests.Add(contest);
                    }
                }
                await _context.SaveChangesAsync();
            }
        }
        finally
        {
            BallotMatching.WriteGate.Release();
        }

        var result = new BallotItems(contests.Select(c => c.Id).ToHashSet(), referendums.Select(r => r.Id).ToHashSet());
        if (ballots.All(b => b != null)) _cache.Set(cacheKey, result, TimeSpan.FromMinutes(30));
        return result;
    }

    private async Task<Election> FindOrAddElectionAsync(GoogleElection source, DateTime date, string state)
    {
        var externalId = $"google:{source.Id}:{state}";
        var division = StateHelper.DivisionId(state);
        var sameDay = await _context.Elections
            .Include(e => e.Contests).ThenInclude(c => c.Candidates)
            .Include(e => e.Referendums)
            .Where(e => e.ElectionDate == date && (e.ExternalId == externalId || e.OcdId == null || e.OcdId == division))
            .OrderBy(e => e.Id)
            .AsSplitQuery()
            .ToListAsync();

        // Use the entry already stored for this state and day, so federal and local races share one ballot.
        var election = sameDay.FirstOrDefault(e => e.ExternalId == externalId)
            ?? sameDay.FirstOrDefault(e => e.ExternalId == null && StateHelper.GetElectionState(e) == state);
        if (election == null)
        {
            var stateName = StateHelper.StateNameToCode.First(s => s.Value == state).Key;
            var name = string.IsNullOrWhiteSpace(source.Name) ? $"{date.Year} {stateName} Election" : source.Name.Trim();
            election = new Election
            {
                Name = Limit(name.Contains(stateName, StringComparison.OrdinalIgnoreCase) ? name : $"{stateName}: {name}", 200),
                ElectionDate = date
            };
            _context.Elections.Add(election);
        }

        election.ExternalId = externalId;
        // A nationwide election is stored once per state.
        election.OcdId = StateHelper.FromOcdId(source.OcdDivisionId) == null ? division : source.OcdDivisionId;
        return election;
    }

    private async Task<Contest?> StoreContestAsync(Election election, GoogleContest item, string state)
    {
        var office = FirstFilled(item.Office, item.BallotTitle);
        if (office == null) return null;

        var incoming = new Contest
        {
            OcdId = DivisionId(item.District, state),
            Source = BallotSources.Google,
            Candidates = (item.Candidates ?? new())
                .Where(c => !string.IsNullOrWhiteSpace(c.Name))
                .Select(c => new Candidate
                {
                    Name = Limit(c.Name!.Trim(), 200),
                    Party = Limit(c.Party?.Trim() ?? string.Empty, 100),
                    PhotoUrl = WebLink(c.PhotoUrl),
                    CampaignWebsite = WebLink(c.CandidateUrl)
                })
                .ToList()
        };
        var party = FirstFilled(item.PrimaryParty, string.Join(", ", item.PrimaryParties ?? new()));
        var name = FederalOffice(office, incoming.OcdId, state) ?? WithArea(office, item.District);
        var isPrimary = party != null || item.Type?.Contains("primary", StringComparison.OrdinalIgnoreCase) == true;
        incoming.OfficeName = Limit(isPrimary ? PrimaryCalendar.OfficeName(name, party) : name, 200);

        var stored = election.Contests.FirstOrDefault(c => c.OfficeName == incoming.OfficeName && c.OcdId == incoming.OcdId)
            ?? election.Contests.FirstOrDefault(c => BallotMatching.SameContest(c, incoming));
        if (stored == null)
        {
            election.Contests.Add(incoming);
            return incoming;
        }

        // An entry without candidates means they aren't published yet, so keep what is stored.
        if (incoming.Candidates.Count > 0)
        {
            stored.OfficeName = incoming.OfficeName;
            stored.Source = BallotSources.Google;
            await BallotMatching.SyncCandidatesAsync(_context, stored, incoming.Candidates, removePicked: false);
        }
        return stored;
    }

    private Referendum? StoreReferendum(Election election, GoogleContest item, string state)
    {
        var title = FirstFilled(item.ReferendumTitle, item.BallotTitle, item.Office);
        if (title == null) return null;

        title = Limit(title, 200);
        var ocdId = DivisionId(item.District, state);
        var stored = election.Referendums.FirstOrDefault(r =>
            r.Source == BallotSources.Google && r.OcdId == ocdId && string.Equals(r.Title, title, StringComparison.OrdinalIgnoreCase));
        if (stored == null)
        {
            // The published ballot replaces measures entered by hand for the same area.
            var replaced = election.Referendums.Where(r => r.Source != BallotSources.Google && r.OcdId == ocdId).ToList();
            foreach (var old in replaced) election.Referendums.Remove(old);
            _context.Referendums.RemoveRange(replaced);

            stored = new Referendum { Title = title, OcdId = ocdId, Source = BallotSources.Google };
            election.Referendums.Add(stored);
        }

        var details = new[] { item.ReferendumSubtitle, item.ReferendumBrief }
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s!.Trim())
            .Distinct()
            .ToList();
        stored.Description = Limit(details.Count > 0 ? string.Join("\n\n", details) : item.ReferendumText?.Trim() ?? string.Empty, 2000);
        stored.SourceUrl = WebLink(item.ReferendumUrl);
        return stored;
    }

    /// <summary>Returns the name the FEC races use, so both sources update the same race. Null for other offices.</summary>
    private static string? FederalOffice(string office, string ocdId, string state)
    {
        const RegexOptions ignoreCase = RegexOptions.IgnoreCase;
        if (ocdId.Contains("/cd:") && Regex.IsMatch(office, @"congress|representative|delegate|resident commissioner|u\.?s\.? house", ignoreCase))
        {
            return FederalRaceService.HouseOffice(state, ocdId[(ocdId.LastIndexOf(':') + 1)..]);
        }
        if (ocdId == StateHelper.DivisionId(state) && Regex.IsMatch(office, @"^(u\.?\s?s\.?|united states) senat", ignoreCase))
        {
            return FederalRaceService.SenateOffice(state);
        }
        // Anchored, so "City Council President" and "President, Public Service Commission" don't match.
        if (Regex.IsMatch(office, @"^(u\.?\s?s\.? |united states )?president( of the (united states|u\.?s\.?))?(\s?(/|&|and)\s?vice.president.*)?$", ignoreCase))
        {
            return FederalRaceService.President;
        }
        return null;
    }

    /// <summary>
    /// Returns true for nationwide, statewide, congressional and state legislative areas.
    /// Anything else, including an unnamed area, is treated as local.
    /// </summary>
    private static bool IsFederalOrState(GoogleDistrict? district, string state)
    {
        if (district == null || FirstFilled(district.Scope, district.OcdId, district.Id) == null) return false;
        if (district.Scope is "congressional" or "stateUpper" or "stateLower") return true;

        var ocdId = DivisionId(district, state);
        return ocdId == "ocd-division/country:us" || ocdId == StateHelper.DivisionId(state) || Regex.IsMatch(ocdId, "/(cd|sldu|sldl):[^/]+$");
    }

    private static string DivisionId(GoogleDistrict? district, string state)
    {
        var ocdId = new[] { district?.OcdId, district?.Id }
            .FirstOrDefault(id => id?.StartsWith("ocd-division/", StringComparison.OrdinalIgnoreCase) == true);
        if (ocdId != null) return Limit(ocdId.ToLowerInvariant(), 200);
        if (district?.Scope == "national") return "ocd-division/country:us";
        if (district?.Scope is null or "statewide") return StateHelper.DivisionId(state);

        // Not a real OCD ID, so it can't match another voter's districts by accident.
        return Limit($"google:{state}:{district.Scope}:{FirstFilled(district.Id, district.Name)}".ToLowerInvariant(), 200);
    }

    private static string WithArea(string office, GoogleDistrict? district)
    {
        var area = district?.Name?.Trim();
        return string.IsNullOrEmpty(area) || district!.Scope is ("statewide" or "national") || office.Contains(area, StringComparison.OrdinalIgnoreCase)
            ? office
            : $"{office} – {area}";
    }

    private static DateTime? ParseDate(string? day) =>
        DateTime.TryParseExact(day, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;

    private static string? FirstFilled(params string?[] values) => values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))?.Trim();

    private static string Limit(string value, int length) => value.Length <= length ? value : value[..(length - 1)] + "…";

    private static string WebLink(string? url)
    {
        var value = url?.Trim() ?? string.Empty;
        if (value.Length > 0 && !value.Contains("://")) value = "https://" + value;
        return value.Length <= 500 && Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme is ("http" or "https") ? value : string.Empty;
    }
}
