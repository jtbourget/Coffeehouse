using Coffeehouse.Api.Models;

namespace Coffeehouse.Api.Services;

/// <summary>The ballot a state gives for one address.</summary>
/// <param name="AreaId">
/// The area every address with the same ballot shares, such as "wi:ballot:…". The voter is given it, so the races stored
/// in it are found again.
/// </param>
/// <param name="Elections">Empty if the state has not posted the ballot yet.</param>
public record AddressBallot(string AreaId, List<LocalElection> Elections);

/// <summary>
/// A state's official sample ballot, looked up by address. For states that don't publish their candidate lists in a form
/// that can be read for the whole state at once.
/// </summary>
public interface IAddressBallotSource
{
    /// <summary>Two-letter code of the state.</summary>
    string State { get; }

    /// <summary>Value stored with each item (see <see cref="Models.BallotSources"/>).</summary>
    string Source { get; }

    /// <summary>Returns the address's ballot, or null if the state could not find the address or could not be reached.</summary>
    Task<AddressBallot?> GetForAddressAsync(UserAddress address, DateTime today);
}
