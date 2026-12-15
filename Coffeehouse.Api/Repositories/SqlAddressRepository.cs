using Coffeehouse.Api.Data;
using Coffeehouse.Api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Coffeehouse.Api.Repositories;

/// <summary>
/// SQL-based implementation of the address repository using Entity Framework Core.
/// Uses IServiceScopeFactory so it can safely be registered as a Singleton.
/// </summary>
public class SqlAddressRepository : IAddressRepository
{
    private readonly IServiceScopeFactory _scopeFactory;

    public SqlAddressRepository(IServiceScopeFactory scopeFactory)
    {
        _scopeFactory = scopeFactory;
    }

    public async Task<UserAddress?> GetAddressAsync(string username)
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var normalized = username.Trim().ToLowerInvariant();
        return await context.UserAddresses
            .Where(a => a.Username != null && a.Username.ToLower() == normalized)
            .OrderByDescending(a => a.Id)
            .FirstOrDefaultAsync();
    }

    public async Task<UserAddress> SaveAddressAsync(UserAddress address, string username)
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var normalized = username.Trim();
        var lower = normalized.ToLowerInvariant();
        var existingAddress = await context.UserAddresses
            .FirstOrDefaultAsync(a => a.Username != null && a.Username.ToLower() == lower);

        if (existingAddress == null)
        {
            address.Username = normalized;
            context.UserAddresses.Add(address);
            existingAddress = address;
        }
        else
        {
            existingAddress.Street = address.Street;
            existingAddress.City = address.City;
            existingAddress.State = address.State;
            existingAddress.ZipCode = address.ZipCode;
            existingAddress.Username = normalized;
        }

        await context.SaveChangesAsync();
        return existingAddress;
    }
}
