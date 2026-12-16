namespace Coffeehouse.Api.Models;

/// <summary>Values stored in <see cref="Contest.Source"/> and <see cref="Referendum.Source"/>.</summary>
public static class BallotSources
{
    /// <summary>Google Civic Information API, which carries the ballots election officials publish.</summary>
    public const string Google = "Google";

    /// <summary>BallotData/VerifiedBallots.json, checked by hand against the source listed there.</summary>
    public const string Verified = "Verified";
}
