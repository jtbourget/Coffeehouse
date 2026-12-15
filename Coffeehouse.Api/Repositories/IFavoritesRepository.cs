using Coffeehouse.Api.Models;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Coffeehouse.Api.Repositories;

/// <summary>
/// Defines repository operations for managing user favorite candidates for election contests.
/// </summary>
public interface IFavoritesRepository
{
    Task<IEnumerable<FavoriteCandidate>> GetFavoritesForElectionAsync(int electionId, string username);
    /// <summary>Sets the user's pick. Returns false if the candidate is not running in the contest.</summary>
    Task<bool> SetFavoriteAsync(int contestId, int candidateId, string username);
    Task RemoveFavoriteAsync(int contestId, string username);
}
