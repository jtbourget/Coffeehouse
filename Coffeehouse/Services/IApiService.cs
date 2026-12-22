using Coffeehouse.Models;

namespace Coffeehouse.Services;

/// <summary>
/// Defines the API client contract for retrieving and managing civic data, candidate information, and address suggestions.
/// </summary>
public interface IApiService
{
    Task<UserAddress?> GetAddressAsync();
    Task<bool> SaveAddressAsync(UserAddress address);
    Task<List<Election>> GetElectionsAsync();
    Task<Election?> GetElectionAsync(int id);
    Task<List<Candidate>> GetCandidatesAsync(int contestId);
    Task<Candidate?> GetCandidateAsync(int id, string? name = null);
    Task<List<FavoriteCandidate>> GetFavoritesAsync(int electionId);
    Task<bool> SetFavoriteAsync(int contestId, int candidateId);
    Task<bool> RemoveFavoriteAsync(int contestId);
    /// <summary>Returns address suggestions, or a message saying why there are none. Doesn't throw.</summary>
    Task<AddressSuggestionsResult> GetAddressSuggestionsAsync(string query);
    Task<UserAddress?> GetPlaceDetailsAsync(string placeId);
}
