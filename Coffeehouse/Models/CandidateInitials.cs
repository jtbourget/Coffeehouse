namespace Coffeehouse.Models;

/// <summary>
/// Builds the initials shown in place of a candidate's photo.
/// </summary>
public static class CandidateInitials
{
    private static readonly HashSet<string> Ignored = new(StringComparer.OrdinalIgnoreCase)
    {
        "Dr", "Mr", "Mrs", "Ms", "Prof", "Hon", "Rev", "Jr", "Sr", "II", "III", "IV"
    };

    /// <summary>
    /// Returns the first and last initials ("Dr. Jill Underly" gives "JU"), or an empty string if there is no name.
    /// For a joint ticket ("A B / C D"), uses the first person.
    /// </summary>
    public static string From(string? name)
    {
        var words = (name ?? string.Empty).Split('/')[0]
            .Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries)
            .Where(w => w.Any(char.IsLetter))
            .ToList();
        // Keep everything if the name is nothing but titles.
        var named = words.Where(w => !Ignored.Contains(w.TrimEnd('.'))).ToList();
        if (named.Count == 0) named = words;
        if (named.Count == 0) return string.Empty;

        var first = named[0].First(char.IsLetter).ToString();
        return (named.Count == 1 ? first : first + named[^1].First(char.IsLetter)).ToUpperInvariant();
    }
}
