using Coffeehouse.Services;

namespace Coffeehouse.Models
{
    /// <summary>
    /// Represents a candidate running for office.
    /// Contains their personal info, photo, campaign website, and biography.
    /// </summary>
    public class Candidate
    {
        /// <summary>
        /// Unique identifier for the candidate.
        /// </summary>
        public int Id { get; set; }

        /// <summary>
        /// Foreign key to the contest this candidate is running in.
        /// </summary>
        public int ContestId { get; set; }

        /// <summary>
        /// Full name of the candidate.
        /// </summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>
        /// Political party (e.g., "Democratic", "Republican").
        /// </summary>
        public string Party { get; set; } = string.Empty;

        /// <summary>
        /// URL to the candidate's photo, or null if there is none.
        /// </summary>
        public string? PhotoUrl
        {
            get;
            // Android throws when asked to load an image from a blank address.
            set => field = string.IsNullOrWhiteSpace(value) ? null : ApiSettings.ResolveUrl(value);
        }

        /// <summary>
        /// Photographer and license for the photo, or empty if none is needed.
        /// </summary>
        public string PhotoCredit { get; set; } = string.Empty;

        /// <summary>
        /// Page the photo came from.
        /// </summary>
        public string PhotoSourceUrl { get; set; } = string.Empty;

        public bool HasPhotoCredit => PhotoUrl != null && !string.IsNullOrWhiteSpace(PhotoCredit);

        /// <summary>
        /// Initials shown in place of a photo.
        /// </summary>
        public string Initials => CandidateInitials.From(Name);

        /// <summary>
        /// URL to the candidate's campaign website.
        /// </summary>
        public string CampaignWebsite { get; set; } = string.Empty;

        /// <summary>
        /// Biographical info and platform summary.
        /// </summary>
        public string Bio { get; set; } = string.Empty;

        /// <summary>
        /// User-uploaded videos.
        /// </summary>
        public List<Video> Videos { get; set; } = new();

        /// <summary>
        /// Indicates whether the candidate has completed profile verification.
        /// </summary>
        public bool IsVerified { get; set; }

        /// <summary>
        /// The verified candidate profile for this candidate, if there is one. The API only links a profile with the same
        /// name in the same race, so another candidate with the same name never gets it.
        /// </summary>
        public int? ProfileId { get; set; }
    }
}
