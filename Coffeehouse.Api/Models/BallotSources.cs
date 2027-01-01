namespace Coffeehouse.Api.Models;

/// <summary>Values stored in <see cref="Contest.Source"/> and <see cref="Referendum.Source"/>.</summary>
public static class BallotSources
{
    /// <summary>
    /// The Google Civic Information API, which the app no longer uses. Only kept so startup can remove what it stored.
    /// </summary>
    public const string RetiredGoogle = "Google";

    /// <summary>Town ballots from the Connecticut Secretary of the State's election site.</summary>
    public const string Connecticut = "Connecticut";

    /// <summary>Candidate lists and school referendums from the Delaware Department of Elections.</summary>
    public const string Delaware = "Delaware";

    /// <summary>County candidates from the Hawaii Office of Elections' candidate report.</summary>
    public const string Hawaii = "Hawaii";

    /// <summary>Election files from the Minnesota Secretary of State.</summary>
    public const string Minnesota = "Minnesota";

    /// <summary>Candidate and referendum lists from the North Carolina State Board of Elections.</summary>
    public const string NorthCarolina = "North Carolina";

    /// <summary>Races and propositions on the Oklahoma State Election Board's list of elections.</summary>
    public const string Oklahoma = "Oklahoma";

    /// <summary>Candidate and referendum lists from the Virginia Department of Elections.</summary>
    public const string Virginia = "Virginia";

    /// <summary>Candidate lists and voters' guides from the Washington Secretary of State.</summary>
    public const string Washington = "Washington";

    /// <summary>County candidates from the West Virginia Secretary of State's candidate listing.</summary>
    public const string WestVirginia = "West Virginia";

    /// <summary>County, town, school board and state legislative candidates, and local questions, from the South Carolina Election Commission.</summary>
    public const string SouthCarolina = "South Carolina";

    /// <summary>School referendums from the Wisconsin Department of Public Instruction.</summary>
    public const string Wisconsin = "Wisconsin";

    /// <summary>Sample ballots, looked up by address, from the Wisconsin Elections Commission's MyVote Wisconsin.</summary>
    public const string WisconsinMyVote = "Wisconsin MyVote";

    /// <summary>Sources that update their own items, so startup cleanup must leave them alone.</summary>
    public static readonly string[] Published = [Connecticut, Delaware, Hawaii, Minnesota, NorthCarolina, Oklahoma, SouthCarolina, Virginia, Washington, WestVirginia, Wisconsin, WisconsinMyVote];

    /// <summary>BallotData/VerifiedBallots.json, checked by hand against the source listed there.</summary>
    public const string Verified = "Verified";
}
