using System.Collections.ObjectModel;

namespace Coffeehouse.Models
{
    /// <summary>
    /// Wraps a Contest with its candidates as CandidateDisplay items for the ballot view.
    /// Used for grouped display in the BallotPage CollectionView.
    /// </summary>
    public class ContestDisplay : ObservableCollection<CandidateDisplay>
    {
        /// <summary>
        /// The office name for this contest.
        /// </summary>
        public string OfficeName { get; set; } = string.Empty;

        /// <summary>
        /// The contest ID.
        /// </summary>
        public int ContestId { get; set; }

        /// <summary>
        /// Whether any candidates are known for this contest. Candidates are added before the contest is displayed.
        /// </summary>
        public bool HasCandidates => Count > 0;

        /// <summary>
        /// Whether to show the "no candidates" message instead of the candidate list.
        /// </summary>
        public bool HasNoCandidates => Count == 0;
    }
}
