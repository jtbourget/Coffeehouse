using Coffeehouse.Api.Setup;

namespace Coffeehouse.Api.Tests.Unit;

public class DevelopmentBootstrapTests
{
    [Fact]
    public void ParseEnvFile_ParsesQuotedAndUnquotedEntries_IgnoringComments()
    {
        const string content = """
            # Comment line
            MSSQL_SA_PASSWORD="MyStrong!Password1"
            OTHER_KEY='single_quoted'
            PLAIN=abc123
            """;

        var parsed = DevelopmentBootstrap.ParseEnvFile(content);

        Assert.Equal("MyStrong!Password1", parsed["MSSQL_SA_PASSWORD"]);
        Assert.Equal("single_quoted", parsed["OTHER_KEY"]);
        Assert.Equal("abc123", parsed["PLAIN"]);
        Assert.Equal(3, parsed.Count);
    }

    [Fact]
    public void GenerateSaPassword_MeetsLengthAndCharacterVariety()
    {
        var password = DevelopmentBootstrap.GenerateSaPassword();

        Assert.Equal(24, password.Length);
        Assert.Contains(password, char.IsUpper);
        Assert.Contains(password, char.IsLower);
        Assert.Contains(password, char.IsDigit);
        Assert.Contains(password, c => "!*-_+".Contains(c));
    }

    [Fact]
    public void BuildSaConnectionString_TargetsLocalDockerPort14333()
    {
        var connStr = DevelopmentBootstrap.BuildSaConnectionString("Secret!123");

        Assert.Contains("127.0.0.1,14333", connStr);
        Assert.Contains("Coffeehouse", connStr);
        Assert.Contains("Trust Server Certificate=True", connStr, StringComparison.OrdinalIgnoreCase);
    }
}
