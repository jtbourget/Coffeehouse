using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Coffeehouse.Api.Data;
using Coffeehouse.Api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Coffeehouse.Api.Repositories;

/// <summary>
/// SQL-based implementation of the favorites repository using Entity Framework Core.
/// Injected as a Singleton: uses IServiceScopeFactory for safe scope resolution.
/// </summary>
public class SqlFavoritesRepository : IFavoritesRepository
{
    private readonly IServiceScopeFactory _scopeFactory;

    public SqlFavoritesRepository(IServiceScopeFactory scopeFactory)
    {
        _scopeFactory = scopeFactory;
    }

    public async Task<IEnumerable<FavoriteCandidate>> GetFavoritesForElectionAsync(int electionId, string username)
    {
        var normalized = username.Trim().ToLowerInvariant();
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await context.FavoriteCandidates
            .Include(f => f.Contest)
            .Include(f => f.Candidate)
            .Where(f => f.Username != null && f.Username.ToLower() == normalized)
            .Where(f => f.Contest != null && f.Contest.ElectionId == electionId)
            .ToListAsync();
    }

    public async Task<bool> SetFavoriteAsync(int contestId, int candidateId, string username)
    {
        var normalized = username.Trim().ToLowerInvariant();
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        if (!await context.Candidates.AnyAsync(c => c.Id == candidateId && c.ContestId == contestId))
        {
            return false;
        }

        var favorite = await context.FavoriteCandidates
            .FirstOrDefaultAsync(f => f.ContestId == contestId && f.Username != null && f.Username.ToLower() == normalized);

        if (favorite == null)
        {
            favorite = new FavoriteCandidate
            {
                Username = username.Trim(),
                ContestId = contestId,
                CandidateId = candidateId
            };
            context.FavoriteCandidates.Add(favorite);
        }
        else
        {
            favorite.CandidateId = candidateId;
        }

        await context.SaveChangesAsync();
        return true;
    }

    public async Task RemoveFavoriteAsync(int contestId, string username)
    {
        var normalized = username.Trim().ToLowerInvariant();
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var favorite = await context.FavoriteCandidates
            .FirstOrDefaultAsync(f => f.ContestId == contestId && f.Username != null && f.Username.ToLower() == normalized);

        if (favorite != null)
        {
            context.FavoriteCandidates.Remove(favorite);
            await context.SaveChangesAsync();
        }
    }
}
