using Coffeehouse.Api.DTOs;
using Coffeehouse.Api.Models;
using Coffeehouse.Api.Repositories;
using Coffeehouse.Api.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace Coffeehouse.Api.Tests.Unit;

public class AddressAndFavoritesServiceTests
{
    [Fact]
    public async Task AddressService_PassesUsernameToRepository_AndMapsDto()
    {
        var repoMock = new Mock<IAddressRepository>();
        var mapper = new AddressMapper();
        var service = new AddressService(repoMock.Object, mapper, NullLogger<AddressService>.Instance);

        repoMock
            .Setup(r => r.SaveAddressAsync(It.IsAny<UserAddress>(), "alice"))
            .ReturnsAsync((UserAddress addr, string? user) =>
            {
                addr.Id = 7;
                addr.Username = user;
                return addr;
            });

        var saved = await service.SaveAddressAsync(new SaveAddressRequestDto
        {
            Street = "100 State St",
            City = "Madison",
            State = "WI",
            ZipCode = "53703"
        }, "alice");

        Assert.Equal(7, saved.Id);
        Assert.Equal("alice", saved.Username);
        Assert.Equal("Madison", saved.City);

        repoMock.Setup(r => r.GetAddressAsync("alice")).ReturnsAsync(new UserAddress
        {
            Id = 7,
            Street = "100 State St",
            City = "Madison",
            State = "WI",
            ZipCode = "53703",
            Username = "alice"
        });

        var fetched = await service.GetAddressAsync("alice");
        Assert.NotNull(fetched);
        Assert.Equal("53703", fetched.ZipCode);
    }

    [Fact]
    public async Task FavoritesService_DelegatesToRepositoryAndMapsResults()
    {
        var repoMock = new Mock<IFavoritesRepository>();
        var mapper = new FavoritesMapper();
        var service = new FavoritesService(repoMock.Object, mapper, NullLogger<FavoritesService>.Instance);

        repoMock.Setup(r => r.GetFavoritesForElectionAsync(5, "alice")).ReturnsAsync(new[]
        {
            new FavoriteCandidate
            {
                Id = 1,
                ContestId = 12,
                CandidateId = 34,
                Contest = new Contest { Id = 12, OfficeName = "Governor" },
                Candidate = new Candidate { Id = 34, Name = "Jane Doe", Party = "Independent" }
            }
        });

        var results = (await service.GetFavoritesForElectionAsync(5, "alice")).ToList();
        Assert.Single(results);
        Assert.Equal(12, results[0].ContestId);
        Assert.Equal(34, results[0].CandidateId);
        Assert.Equal("Jane Doe", results[0].CandidateName);

        await service.SetFavoriteAsync(12, 34, "alice");
        repoMock.Verify(r => r.SetFavoriteAsync(12, 34, "alice"), Times.Once);

        await service.RemoveFavoriteAsync(12, "alice");
        repoMock.Verify(r => r.RemoveFavoriteAsync(12, "alice"), Times.Once);
    }
}
