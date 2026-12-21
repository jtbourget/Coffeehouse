namespace Coffeehouse.Models;

/// <summary>
/// Represents an address autocomplete suggestion returned from a places search.
/// </summary>
public class AddressSuggestion
{
    public string PlaceId { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string MainText { get; set; } = string.Empty;
    public string SecondaryText { get; set; } = string.Empty;
}

/// <summary>
/// The address suggestions for what was typed, or why there are none: for example, when suggestions are limited and
/// the address has to be typed in full.
/// </summary>
public class AddressSuggestionsResult
{
    public List<AddressSuggestion> Suggestions { get; init; } = new();
    public string? Message { get; init; }
}
