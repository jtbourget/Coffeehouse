using Coffeehouse.Models;

namespace Coffeehouse.Api.Tests.Unit;

public class CandidateInitialsTests
{
    [Theory]
    [InlineData("Phyllis Jager", "PJ")]
    [InlineData("Ron Harold Johnson", "RJ")]
    [InlineData("Dr. Jill Underly", "JU")]
    [InlineData("Pedro A. Colón", "PC")]
    [InlineData("Robert Smith Jr", "RS")]
    [InlineData("John \"Jack\" O'Neil III", "JO")]
    [InlineData("David Crowley / Sarah Godlewski", "DC")]
    [InlineData("élodie", "É")]
    [InlineData("Rev", "R")]
    [InlineData("  ", "")]
    [InlineData(null, "")]
    public void From_UsesFirstAndLastName(string? name, string expected) =>
        Assert.Equal(expected, CandidateInitials.From(name));
}
