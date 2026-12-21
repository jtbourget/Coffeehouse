using System.Text.RegularExpressions;
using Coffeehouse.Api.Repositories;

namespace Coffeehouse.Api.Services;

/// <summary>A candidate on a stored ballot: their name, the area their race is for, and their FEC ID if they have one.</summary>
public record BallotCandidate(string Name, string OcdId, string OfficeName, string? FecCandidateId);

/// <summary>
/// What official records say about a candidate who asked to be verified, for the reviewer.
/// </summary>
/// <param name="Matched">True if a record lists this candidate in this race, false if none does, null if the records couldn't be checked.</param>
/// <param name="Summary">What was found, in a sentence or two.</param>
public record RecordCheck(bool? Matched, string Summary);

/// <summary>Official records of candidates: the ballots the app has stored, and the FEC.</summary>
public interface ICandidateRecords
{
    /// <summary>Returns a candidate on a stored ballot, or null if there is none with that ID.</summary>
    Task<BallotCandidate?> FindBallotCandidateAsync(int candidateId);

    /// <summary>
    /// Checks the filing ID a candidate gave against official records: an FEC ID with the FEC, anything else against the
    /// official ballots stored for the profile's area. A match shows the candidate is real, not that the account is theirs.
    /// </summary>
    Task<RecordCheck> CheckAsync(string name, string ocdId, string filingId);
}

public class CandidateRecords : ICandidateRecords
{
    /// <summary>H8WI01234 (House), S6MN00123 (Senate) or P80001571 (President).</summary>
    private static readonly Regex FecId = new(@"^[HSP]\d[A-Z0-9]{2}\d{5}$", RegexOptions.IgnoreCase);

    private readonly IElectionRepository _elections;
    private readonly FecCandidateService _fec;
    private readonly ILogger<CandidateRecords> _logger;

    // Stored ballots are read through the election repository, like the ballot and alert code, so the check sees the
    // same ballots whichever data store is in use.
    public CandidateRecords(IElectionRepository elections, FecCandidateService fec, ILogger<CandidateRecords> logger)
    {
        _elections = elections;
        _fec = fec;
        _logger = logger;
    }

    public async Task<BallotCandidate?> FindBallotCandidateAsync(int candidateId)
    {
        if (candidateId <= 0) return null;
        foreach (var contest in (await _elections.GetAllAsync()).SelectMany(e => e.Contests))
        {
            var candidate = contest.Candidates.FirstOrDefault(c => c.Id == candidateId);
            if (candidate != null) return new BallotCandidate(candidate.Name.Trim(), contest.OcdId, contest.OfficeName, candidate.FecCandidateId);
        }
        return null;
    }

    public async Task<RecordCheck> CheckAsync(string name, string ocdId, string filingId)
    {
        var id = filingId.Trim().ToUpperInvariant();
        return FecId.IsMatch(id) ? await CheckFecAsync(name, ocdId, id) : await CheckBallotsAsync(name, ocdId);
    }

    private async Task<RecordCheck> CheckFecAsync(string name, string ocdId, string id)
    {
        FecCandidateResult? record;
        try
        {
            record = await _fec.GetCandidateByIdAsync(id);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            _logger.LogWarning(ex, "Could not reach the FEC to check a candidate ID.");
            return new RecordCheck(null, $"The FEC couldn't be reached to check {id}. Check it at fec.gov.");
        }
        if (record == null) return new RecordCheck(false, $"The FEC has no candidate {id}.");

        var seat = Seat(record);
        var found = $"FEC record {id}: {record.Name}, {SeatName(record)}.";
        var sameName = FecNameMatches(record.Name, name);
        var sameRace = seat != null && string.Equals(seat, ocdId.Trim(), StringComparison.OrdinalIgnoreCase);
        return (sameName, sameRace) switch
        {
            (true, true) => new RecordCheck(true, found),
            (false, true) => new RecordCheck(false, $"{found} The name doesn't match the profile's."),
            (true, false) => new RecordCheck(false, $"{found} That is a different race than the profile's."),
            _ => new RecordCheck(false, $"{found} Neither the name nor the race matches the profile's.")
        };
    }

    private async Task<RecordCheck> CheckBallotsAsync(string name, string ocdId)
    {
        var area = ocdId.Trim();
        var wanted = CandidateProfileLinks.NormalizeName(name);
        var listed = (await _elections.GetAllAsync())
            .SelectMany(e => e.Contests, (election, contest) => (Election: election, Contest: contest))
            .Where(x => string.Equals(x.Contest.OcdId?.Trim(), area, StringComparison.OrdinalIgnoreCase)
                && x.Contest.Candidates.Any(candidate => CandidateProfileLinks.NormalizeName(candidate.Name) == wanted))
            .OrderByDescending(x => x.Election.ElectionDate)
            .FirstOrDefault();
        if (listed.Contest == null)
        {
            return new RecordCheck(false, "Not on any official ballot stored for this area. Check the filing ID with the election office.");
        }
        var source = string.IsNullOrWhiteSpace(listed.Contest.Source) ? "" : $" (from {listed.Contest.Source})";
        return new RecordCheck(true, $"On the official ballot for {listed.Election.Name}: {listed.Contest.OfficeName}{source}. The filing ID still needs checking with the election office.");
    }

    /// <summary>The area of the FEC record's race, in the form the ballots use.</summary>
    private static string? Seat(FecCandidateResult record)
    {
        var state = StateHelper.NormalizeStateCode(record.State);
        return record.Office?.ToUpperInvariant() switch
        {
            "P" => "ocd-division/country:us",
            "S" when state != null => StateHelper.DivisionId(state),
            "H" when state != null && int.TryParse(record.District, out var district) => $"{StateHelper.DivisionId(state)}/cd:{district}",
            _ => null
        };
    }

    private static string SeatName(FecCandidateResult record) => record.Office?.ToUpperInvariant() switch
    {
        "P" => "President",
        "S" => $"Senate {record.State}",
        "H" => $"House {record.State}-{record.District}",
        _ => record.OfficeFull ?? "unknown office"
    };

    /// <summary>The FEC writes "SMITH, JANE A. MRS."; the profile "Jane A. Smith". The last and first names must match.</summary>
    private static bool FecNameMatches(string? fecName, string name)
    {
        var parts = (fecName ?? "").Split(',', 2);
        if (parts.Length < 2) return false;
        var last = CandidateProfileLinks.NormalizeName(parts[0]);
        var first = CandidateProfileLinks.NormalizeName(parts[1]).Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault(w => w is not ("mr" or "mrs" or "ms" or "dr" or "hon"));
        var words = CandidateProfileLinks.NormalizeName(name);
        return last != "" && first != null && $" {words} ".Contains($" {last} ") && words.StartsWith(first + " ");
    }
}
