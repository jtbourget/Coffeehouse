using Microsoft.Maui.Graphics;

namespace Coffeehouse.Models
{
    /// <summary>
    /// Represents one row in the user's voting list — an office/candidate choice or a ballot measure/referendum stance.
    /// </summary>
    public class VotingListItem
    {
        /// <summary>
        /// The office or category name (e.g., "Mayor", "BALLOT MEASURE").
        /// </summary>
        public string OfficeName { get; set; } = string.Empty;

        /// <summary>
        /// The chosen candidate's name or the referendum title.
        /// </summary>
        public string CandidateName { get; set; } = "No selection";

        /// <summary>
        /// The chosen candidate's party, or the referendum vote stance text.
        /// </summary>
        public string Party { get; set; } = string.Empty;

        /// <summary>
        /// The chosen candidate's photo URL.
        /// </summary>
        public string? PhotoUrl
        {
            get;
            // Android throws when asked to load an image from a blank address.
            set => field = string.IsNullOrWhiteSpace(value) ? null : value;
        }

        /// <summary>
        /// Initials shown in place of a photo, or blank if no candidate is chosen.
        /// </summary>
        public string Initials => HasSelection ? CandidateInitials.From(CandidateName) : string.Empty;

        /// <summary>
        /// Whether a candidate has been selected or a referendum vote has been recorded.
        /// </summary>
        public bool HasSelection { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether this item is a referendum/ballot measure.
        /// </summary>
        public bool IsReferendum { get; set; }

        /// <summary>
        /// Gets a value indicating whether this item is a candidate contest.
        /// </summary>
        public bool IsCandidate => !IsReferendum;

        /// <summary>
        /// If a referendum, the user's recorded stance: "YES", "NO", or null.
        /// </summary>
        public string? ReferendumStance { get; set; }

        /// <summary>
        /// Display color for the status text.
        /// </summary>
        public Color StanceColor => IsReferendum
            ? (ReferendumStance switch
            {
                "YES" => Color.FromArgb("#2E7D32"),
                "NO" => Color.FromArgb("#C62828"),
                _ => Colors.Gray
            })
            : Color.FromArgb("#AA824E");
    }
}
