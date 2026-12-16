using Coffeehouse.Api.Data;
using Coffeehouse.Api.Models;
using Coffeehouse.Api.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Coffeehouse.Api.Tests.Unit;

public sealed class SqlFavoritesRepositoryTests : IDisposable
{
    private readonly SqliteDatabase _database = new();
    private readonly ServiceProvider _provider;
    private readonly SqlFavoritesRepository _repository;

    public SqlFavoritesRepositoryTests()
    {
        _provider = new ServiceCollection().AddDbContext<AppDbContext>(_database.Configure).BuildServiceProvider();
        _repository = new SqlFavoritesRepository(_provider.GetRequiredService<IServiceScopeFactory>());

        using var context = _database.CreateContext();
        context.Elections.Add(new Election
        {
            Id = 1,
            Name = "Test Election",
            Contests =
            {
                new Contest
                {
                    Id = 10,
                    OfficeName = "Governor",
                    Candidates = { new Candidate { Id = 100, Name = "A" }, new Candidate { Id = 101, Name = "B" } }
                }
            }
        });
        context.SaveChanges();
    }

    [Fact]
    public async Task EachUserHasTheirOwnPick()
    {
        await _repository.SetFavoriteAsync(10, 100, "alice");
        await _repository.SetFavoriteAsync(10, 101, "bob");

        Assert.Equal(100, Assert.Single(await _repository.GetFavoritesForElectionAsync(1, "ALICE")).CandidateId);
        Assert.Equal(101, Assert.Single(await _repository.GetFavoritesForElectionAsync(1, "bob")).CandidateId);

        await _repository.RemoveFavoriteAsync(10, "alice");

        Assert.Empty(await _repository.GetFavoritesForElectionAsync(1, "alice"));
        Assert.Single(await _repository.GetFavoritesForElectionAsync(1, "bob"));
    }

    [Fact]
    public async Task ChangingAPick_ReplacesIt()
    {
        await _repository.SetFavoriteAsync(10, 100, "alice");
        await _repository.SetFavoriteAsync(10, 101, "Alice");

        Assert.Equal(101, Assert.Single(await _repository.GetFavoritesForElectionAsync(1, "alice")).CandidateId);
    }

    [Theory]
    [InlineData(10, 999)]
    [InlineData(999, 100)]
    public async Task UnknownCandidateOrContest_IsRejected(int contestId, int candidateId)
    {
        Assert.False(await _repository.SetFavoriteAsync(contestId, candidateId, "alice"));
        Assert.Empty(await _repository.GetFavoritesForElectionAsync(1, "alice"));
    }

    [Fact]
    public async Task LegacyPickWithoutAnOwner_IsNotReturned()
    {
        using var context = _database.CreateContext();
        context.FavoriteCandidates.Add(new FavoriteCandidate { ContestId = 10, CandidateId = 100 });
        context.SaveChanges();

        Assert.Empty(await _repository.GetFavoritesForElectionAsync(1, "alice"));
    }

    [Fact]
    public void Database_RejectsTwoPicksByOneUserForAContest()
    {
        using var context = _database.CreateContext();
        context.FavoriteCandidates.AddRange(
            new FavoriteCandidate { Username = "alice", ContestId = 10, CandidateId = 100 },
            new FavoriteCandidate { Username = "alice", ContestId = 10, CandidateId = 101 });

        Assert.Throws<DbUpdateException>(() => context.SaveChanges());
    }

    public void Dispose()
    {
        _provider.Dispose();
        _database.Dispose();
    }
}
