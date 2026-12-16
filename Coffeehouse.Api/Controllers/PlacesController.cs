using Microsoft.AspNetCore.HttpLogging;
using Microsoft.AspNetCore.Mvc;
using System.Text.Json;
using Coffeehouse.Api.Services;
using Microsoft.Extensions.Logging;

namespace Coffeehouse.Api.Controllers;

/// <summary>
/// Controller for managing address autocomplete suggestions and place details.
/// </summary>
[ApiController]
[Route("api/[controller]")]
public class PlacesController : ControllerBase
{
    private readonly GooglePlacesService _placesService;
    private readonly ILogger<PlacesController> _logger;

    public PlacesController(GooglePlacesService placesService, ILogger<PlacesController> logger)
    {
        _placesService = placesService;
        _logger = logger;
    }

    [HttpGet("autocomplete")]
    public async Task<IActionResult> Autocomplete([FromQuery] string query)
    {
        _logger.LogInformation("Handling GET /api/places/autocomplete request.");
        if (string.IsNullOrWhiteSpace(query))
            return BadRequest("Query is required.");

        var rawJson = await _placesService.AutocompleteAsync(query);
        
        using var document = JsonDocument.Parse(rawJson);
        if (!document.RootElement.TryGetProperty("suggestions", out var suggestions))
            return Ok(new List<object>());
            
        var results = new List<object>();
        foreach (var s in suggestions.EnumerateArray())
        {
            if (s.TryGetProperty("placePrediction", out var p))
            {
                var placeId = p.TryGetProperty("placeId", out var pidElem) ? pidElem.GetString() ?? string.Empty : string.Empty;
                var description = p.TryGetProperty("text", out var tElem) && tElem.TryGetProperty("text", out var tTextElem)
                    ? tTextElem.GetString() ?? string.Empty
                    : string.Empty;

                var mainText = string.Empty;
                var secondaryText = string.Empty;

                if (p.TryGetProperty("structuredFormat", out var sfElem))
                {
                    if (sfElem.TryGetProperty("mainText", out var mtElem) && mtElem.TryGetProperty("text", out var mtTextElem))
                    {
                        mainText = mtTextElem.GetString() ?? string.Empty;
                    }
                    if (sfElem.TryGetProperty("secondaryText", out var stElem) && stElem.TryGetProperty("text", out var stTextElem))
                    {
                        secondaryText = stTextElem.GetString() ?? string.Empty;
                    }
                }

                if (string.IsNullOrEmpty(mainText))
                {
                    mainText = description;
                }

                results.Add(new
                {
                    PlaceId = placeId,
                    Description = description,
                    MainText = mainText,
                    SecondaryText = secondaryText
                });
            }
        }
        
        return Ok(results);
    }

    // A place ID can identify someone's exact address, so the path is left out of the request log.
    [HttpLogging(HttpLoggingFields.RequestMethod | HttpLoggingFields.ResponseStatusCode | HttpLoggingFields.Duration)]
    [HttpGet("details/{*placeId}")]
    public async Task<IActionResult> GetDetails(string placeId)
    {
        _logger.LogInformation("Handling GET /api/places/details request.");
        if (string.IsNullOrWhiteSpace(placeId))
            return BadRequest("PlaceId is required.");

        placeId = Uri.UnescapeDataString(placeId);
        var rawJson = await _placesService.GetPlaceDetailsAsync(placeId);
        
        using var document = JsonDocument.Parse(rawJson);
        if (!document.RootElement.TryGetProperty("addressComponents", out var components))
            return NotFound();

        var streetNumber = "";
        var route = "";
        var city = "";
        var state = "";
        var zip = "";

        foreach (var component in components.EnumerateArray())
        {
            var types = component.TryGetProperty("types", out var typesElem)
                ? typesElem.EnumerateArray().Select(t => t.GetString()).ToList()
                : new List<string?>();
            var shortName = component.TryGetProperty("shortText", out var st) ? st.GetString() ?? "" : "";
            var longName = component.TryGetProperty("longText", out var lt) ? lt.GetString() ?? "" : "";

            if (types.Contains("street_number")) streetNumber = shortName;
            if (types.Contains("route")) route = shortName;
            if (types.Contains("locality") || (string.IsNullOrEmpty(city) && (types.Contains("sublocality") || types.Contains("postal_town"))))
                city = longName;
            if (types.Contains("administrative_area_level_1")) state = shortName;
            if (types.Contains("postal_code")) zip = shortName;
        }

        return Ok(new
        {
            Street = $"{streetNumber} {route}".Trim(),
            City = city,
            State = state,
            ZipCode = zip
        });
    }
}
