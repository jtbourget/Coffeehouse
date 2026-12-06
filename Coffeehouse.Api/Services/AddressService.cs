namespace Coffeehouse.Api.Services;

using System.Threading.Tasks;
using Coffeehouse.Api.DTOs;
using Coffeehouse.Api.Repositories;
using Microsoft.Extensions.Logging;

/// <summary>
/// Scoped service for user address operations.
/// Depends on the IAddressRepository interface.
/// </summary>
public class AddressService : IAddressService
{
    private readonly IAddressRepository _repository;
    private readonly IAddressMapper _mapper;
    private readonly ILogger<AddressService> _logger;

    public AddressService(IAddressRepository repository, IAddressMapper mapper, ILogger<AddressService> logger)
    {
        _repository = repository;
        _mapper = mapper;
        _logger = logger;
    }

    public async Task<AddressResponseDto?> GetAddressAsync(string? username = null)
    {
        _logger.LogDebug("Retrieving saved user address for user: {Username}", username ?? "(anonymous)");
        var address = await _repository.GetAddressAsync(username);
        if (address == null)
        {
            _logger.LogInformation("No saved address found for user: {Username}", username ?? "(anonymous)");
            return null;
        }

        return _mapper.ToAddressDto(address);
    }

    public async Task<AddressResponseDto> SaveAddressAsync(SaveAddressRequestDto request, string? username = null)
    {
        _logger.LogInformation("Saving user address for {Username}: {Street}, {City}, {State} {ZipCode}",
            username ?? "(anonymous)", request.Street, request.City, request.State, request.ZipCode);
        var entity = _mapper.ToEntity(request);
        var savedAddress = await _repository.SaveAddressAsync(entity, username);
        _logger.LogInformation("User address saved successfully with ID {Id}.", savedAddress.Id);
        return _mapper.ToAddressDto(savedAddress);
    }
}
