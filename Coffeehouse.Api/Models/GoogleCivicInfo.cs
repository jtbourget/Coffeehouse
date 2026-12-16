namespace Coffeehouse.Api.Models;

// The parts of the Google Civic Information API responses that the app uses.

public record GoogleElectionsResponse(List<GoogleElection>? Elections);

public record GoogleElection(string Id, string? Name, string? ElectionDay, string? OcdDivisionId, string? VoterInfoStatus);

public record GoogleVoterInfoResponse(List<GoogleContest>? Contests);

public record GoogleContest
{
    public string? Type { get; init; }
    public string? Office { get; init; }
    public string? BallotTitle { get; init; }
    public string? PrimaryParty { get; init; }
    public List<string>? PrimaryParties { get; init; }
    public GoogleDistrict? District { get; init; }
    public List<GoogleCandidate>? Candidates { get; init; }
    public string? ReferendumTitle { get; init; }
    public string? ReferendumSubtitle { get; init; }
    public string? ReferendumBrief { get; init; }
    public string? ReferendumText { get; init; }
    public string? ReferendumUrl { get; init; }
}

public record GoogleDistrict(string? Name, string? Scope, string? Id, string? OcdId);

public record GoogleCandidate(string? Name, string? Party, string? CandidateUrl, string? PhotoUrl);
