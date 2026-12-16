namespace Coffeehouse.Models
{
    /// <summary>
    /// Represents a ballot measure or referendum in an election.
    /// </summary>
    public class Referendum
    {
        public int Id { get; set; }

        public int ElectionId { get; set; }

        public string Title { get; set; } = string.Empty;

        public string Description { get; set; } = string.Empty;

        public string OcdId { get; set; } = string.Empty;

        public string SourceUrl { get; set; } = string.Empty;
    }
}
