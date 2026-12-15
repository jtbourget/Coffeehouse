using System.Collections.Generic;
using System.Threading.Tasks;
using Coffeehouse.Api.DTOs;

namespace Coffeehouse.Api.Services;

/// <summary>
/// Service interface for favorite candidates operations.
/// </summary>
public interface IFavoritesService
{
    Task<IEnumerable<FavoriteCandidateResponseDto>> GetFavoritesForElectionAsync(int electionId, string username);
    /// <summary>Sets the user's pick. Returns false if the candidate is not running in the contest.</summary>
    Task<bool> SetFavoriteAsync(int contestId, int candidateId, string username);
    Task RemoveFavoriteAsync(int contestId, string username);
}
