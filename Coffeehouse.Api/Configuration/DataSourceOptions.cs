using System.ComponentModel.DataAnnotations;

namespace Coffeehouse.Api.Configuration;

/// <summary>
/// Configuration options controlling whether candidate profiles use SQL Server or the local JSON file store.
/// </summary>
public class DataSourceOptions
{
    /// <summary>
    /// Configuration section key.
    /// </summary>
    public const string SectionName = "DataSource";

    /// <summary>
    /// Storage provider name (<c>Json</c> or <c>SqlServer</c>).
    /// </summary>
    [Required]
    [AllowedValues("Json", "SqlServer")]
    public string Provider { get; set; } = "Json";

    /// <summary>
    /// Relative or absolute file path for the JSON candidate profile store.
    /// </summary>
    [Required]
    public string JsonFilePath { get; set; } = "Data/CandidateProfiles.json";

    /// <summary>
    /// Gets or sets whether Development startup should launch the SQL Server Docker container automatically.
    /// </summary>
    public bool AutoStartDocker { get; set; } = true;

    /// <summary>
    /// Gets or sets whether EF Core migrations run automatically during startup when using <c>SqlServer</c>.
    /// </summary>
    public bool MigrateOnStartup { get; set; } = true;
}
