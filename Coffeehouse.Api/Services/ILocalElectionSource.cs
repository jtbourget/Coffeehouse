namespace Coffeehouse.Api.Services;

public record LocalRace(string Office, string AreaId, List<LocalCandidate> Candidates);
public record LocalCandidate(string Name, string Party);
public record LocalQuestion(string Title, string Text, string AreaId, string SourceUrl);

/// <summary>The local races and ballot questions a state has published for one election day.</summary>
/// <param name="Name">Used if the app doesn't have an election on that day yet.</param>
public record LocalElection(string Name, DateTime Date, List<LocalRace> Races, List<LocalQuestion> Questions);

/// <summary>A state's official list of local races or ballot questions. Add one per state.</summary>
public interface ILocalElectionSource
{
    /// <summary>Two-letter code of the state.</summary>
    string State { get; }

    /// <summary>Value stored with each item (see <see cref="Models.BallotSources"/>).</summary>
    string Source { get; }

    /// <summary>
    /// Returns the upcoming elections the state has published. An election that is returned replaces what was stored from
    /// this source, so leave out any that could not be read.
    /// </summary>
    Task<List<LocalElection>> GetUpcomingAsync(DateTime today);
}
