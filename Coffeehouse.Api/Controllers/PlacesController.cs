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
    /// <summary>Shown when Google can't suggest addresses and the text typed so far isn't a full address yet.</summary>
    internal const string SuggestionsLimited =
        "Address suggestions are limited right now. Type your full street address with the city and state, such as 123 Main St, Madison, WI.";

    private readonly GooglePlacesService _placesService;
    private readonly GeocodioService _geocodio;
    private readonly ILogger<PlacesController> _logger;

    public PlacesController(GooglePlacesService placesService, GeocodioService geocodio, ILogger<PlacesController> logger)
    {
        _placesService = placesService;
        _geocodio = geocodio;
        _logger = logger;
    }

    [HttpGet("autocomplete")]
    public async Task<IActionResult> Autocomplete([FromQuery] string query)
    {
        _logger.LogInformation("Handling GET /api/places/autocomplete request.");
        if (string.IsNullOrWhiteSpace(query))
            return BadRequest("Query is required.");

        var rawJson = await _placesService.AutocompleteAsync(query);
        if (rawJson == null)
        {
            // Google can't answer: look the address up with Geocodio instead, which needs it typed out in full.
            var found = await _geocodio.LookUpAddressAsync(query);
            if (found.Count == 0)
            {
                return Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "Address suggestions are unavailable", detail: SuggestionsLimited);
            }
            return Ok(found.Select(a => new
            {
                PlaceId = AddressSuggestionIds.For(a),
                a.Description,
                MainText = a.Street,
                SecondaryText = $"{a.City}, {a.State} {a.ZipCode}"
            }));
        }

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
        var typed = AddressSuggestionIds.Read(placeId, out var isAddressId);
        if (isAddressId)
        {
            // A suggestion found without Google already holds its address.
            return typed == null ? BadRequest("That address suggestion is damaged. Search for the address again.") : Ok(typed);
        }

        var rawJson = await _placesService.GetPlaceDetailsAsync(placeId);
        if (rawJson == null)
        {
            return Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "Address details are unavailable",
                detail: "That address couldn't be looked up right now. Search for it again by typing it in full.");
        }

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
