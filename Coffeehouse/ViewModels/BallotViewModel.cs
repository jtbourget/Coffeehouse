using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using Coffeehouse.Models;
using Coffeehouse.Services;
using Coffeehouse.Views;
using Microsoft.Extensions.Logging;

namespace Coffeehouse.ViewModels
{
    /// <summary>
    /// ViewModel for displaying an election ballot.
    /// </summary>
    [QueryProperty(nameof(ElectionId), "electionId")]
    public class BallotViewModel : INotifyPropertyChanged
    {
        private int _electionId;
        private Election? _currentElection;
        private bool _hasReferendums;
        private bool _hasContests = true;

        /// <summary>
        /// Gets or sets the ID of the current election.
        /// </summary>
        public int ElectionId
        {
            get => _electionId;
            set { if (_electionId != value) { _electionId = value; OnPropertyChanged(); } }
        }

        /// <summary>
        /// Gets or sets the current election details.
        /// </summary>
        public Election? CurrentElection
        {
            get => _currentElection;
            set { if (_currentElection != value) { _currentElection = value; OnPropertyChanged(); } }
        }

        /// <summary>
        /// Gets a value indicating whether this ballot has candidate contests.
        /// </summary>
        public bool HasContests
        {
            get => _hasContests;
            set { if (_hasContests != value) { _hasContests = value; OnPropertyChanged(); OnPropertyChanged(nameof(IsEmpty)); } }
        }

        /// <summary>
        /// Gets a value indicating whether this ballot has referendums/ballot measures.
        /// </summary>
        public bool HasReferendums
        {
            get => _hasReferendums;
            set { if (_hasReferendums != value) { _hasReferendums = value; OnPropertyChanged(); OnPropertyChanged(nameof(IsEmpty)); } }
        }

        /// <summary>
        /// Gets a value indicating whether the ballot has neither contests nor referendums.
        /// </summary>
        public bool IsEmpty => !HasContests && !HasReferendums;

        /// <summary>
        /// Gets the collection of contests to display on the ballot.
        /// </summary>
        public ObservableCollection<ContestDisplay> Contests { get; } = new();

        /// <summary>
        /// Gets the collection of referendums to display on the ballot.
        /// </summary>
        public ObservableCollection<ReferendumDisplay> Referendums { get; } = new();

        /// <summary>
        /// Gets the command used to load the ballot data.
        /// </summary>
        public ICommand LoadBallotCommand { get; }

        /// <summary>
        /// Gets the command used to toggle a candidate's favorite status.
        /// </summary>
        public ICommand ToggleFavoriteCommand { get; }

        /// <summary>
        /// Gets the command used to view candidate details.
        /// </summary>
        public ICommand ViewCandidateCommand { get; }

        /// <summary>
        /// Gets the command used to vote YES on a referendum.
        /// </summary>
        public ICommand VoteYesCommand { get; }

        /// <summary>
        /// Gets the command used to vote NO on a referendum.
        /// </summary>
        public ICommand VoteNoCommand { get; }
        public ICommand OpenSourceCommand { get; }

        private readonly IApiService _apiService;
        private readonly Microsoft.Extensions.Logging.ILogger<BallotViewModel> _logger;

        /// <summary>
        /// Initializes a new instance of the <see cref="BallotViewModel"/> class.
        /// </summary>
        public BallotViewModel(IApiService apiService, Microsoft.Extensions.Logging.ILogger<BallotViewModel> logger)
        {
            _apiService = apiService;
            _logger = logger;
            LoadBallotCommand = new Command(async () => await LoadBallotAsync());
            ToggleFavoriteCommand = new Command<CandidateDisplay>(async (c) => await ToggleFavoriteAsync(c));
            ViewCandidateCommand = new Command<CandidateDisplay>(async (c) => await ViewCandidateAsync(c));
            VoteYesCommand = new Command<ReferendumDisplay>((r) => VoteYes(r));
            VoteNoCommand = new Command<ReferendumDisplay>((r) => VoteNo(r));
            OpenSourceCommand = new Command<ReferendumDisplay>(async (r) => await OpenSourceAsync(r));
        }

        public async Task LoadBallotAsync()
        {
            _logger.LogInformation("Loading ballot for election ID {ElectionId}.", ElectionId);
            try
            {
                // The election includes its contests, candidates, and referendums
                CurrentElection = await _apiService.GetElectionAsync(ElectionId);
                var apiContests = CurrentElection?.Contests ?? new();
                var favorites = await _apiService.GetFavoritesAsync(ElectionId) ?? new();

                // Create a lookup dictionary mapping contest IDs to favorited candidate IDs
                var favoriteDict = favorites.ToDictionary(f => f.ContestId, f => f.CandidateId);

                Contests.Clear();
                foreach (var contest in apiContests)
                {
                    if (contest == null) continue;
                    var contestDisplay = new ContestDisplay
                    {
                        ContestId = contest.Id,
                        OfficeName = contest.OfficeName
                    };

                    if (contest.Candidates != null)
                    {
                        foreach (var candidate in contest.Candidates)
                        {
                            var isFavorited = favoriteDict.TryGetValue(contest.Id, out int favId) && favId == candidate.Id;
                            contestDisplay.Add(new CandidateDisplay
                            {
                                Candidate = candidate,
                                IsFavorited = isFavorited
                            });
                        }
                    }
                    Contests.Add(contestDisplay);
                }
                _logger.LogInformation("Loaded {Count} contests for election ID {ElectionId}.", Contests.Count, ElectionId);

                // Load Referendums / Ballot Measures
                Referendums.Clear();
                var apiReferendums = CurrentElection?.Referendums;
                if (apiReferendums != null)
                {
                    foreach (var r in apiReferendums)
                    {
                        var key = $"ref_vote_{ElectionId}_{r.Id}";
                        var savedStance = Preferences.Default.Get<string?>(key, null);
                        Referendums.Add(new ReferendumDisplay
                        {
                            Referendum = r,
                            SelectedStance = savedStance
                        });
                    }
                }

                HasReferendums = Referendums.Count > 0;
                HasContests = Contests.Count > 0;
                _logger.LogInformation("Loaded {Count} referendums for election ID {ElectionId}.", Referendums.Count, ElectionId);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error loading ballot for election ID {ElectionId}.", ElectionId);
            }
        }

        private async Task OpenSourceAsync(ReferendumDisplay? r)
        {
            if (r == null || !r.HasSource) return;
            try
            {
                await Browser.Default.OpenAsync(r.Referendum.SourceUrl, BrowserLaunchMode.SystemPreferred);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not open the source for referendum {Id}.", r.Id);
            }
        }

        private void VoteYes(ReferendumDisplay? r)
        {
            if (r == null) return;
            r.SelectedStance = r.IsYesSelected ? null : "YES";
            SaveReferendumStance(r);
        }

        private void VoteNo(ReferendumDisplay? r)
        {
            if (r == null) return;
            r.SelectedStance = r.IsNoSelected ? null : "NO";
            SaveReferendumStance(r);
        }

        private void SaveReferendumStance(ReferendumDisplay r)
        {
            var key = $"ref_vote_{ElectionId}_{r.Id}";
            if (string.IsNullOrEmpty(r.SelectedStance))
            {
                Preferences.Default.Remove(key);
                _logger.LogInformation("Cleared vote stance for referendum {Id} in election {ElectionId}.", r.Id, ElectionId);
            }
            else
            {
                Preferences.Default.Set(key, r.SelectedStance);
                _logger.LogInformation("Saved stance '{Stance}' for referendum {Id} in election {ElectionId}.", r.SelectedStance, r.Id, ElectionId);
            }
        }

        private async Task ToggleFavoriteAsync(CandidateDisplay? candidateDisplay)
        {
            if (candidateDisplay == null) return;

            var contestId = candidateDisplay.Candidate.ContestId;
            var candidateId = candidateDisplay.Candidate.Id;
            _logger.LogInformation("Toggling favorite for candidate ID {CandidateId} (currently favorited: {IsFavorited}) in contest {ContestId}.", candidateId, candidateDisplay.IsFavorited, contestId);

            try
            {
                if (candidateDisplay.IsFavorited)
                {
                    // Remove favorite
                    var success = await _apiService.RemoveFavoriteAsync(contestId);
                    if (success)
                    {
                        candidateDisplay.IsFavorited = false;
                        _logger.LogInformation("Favorite removed for candidate {CandidateId}.", candidateId);
                    }
                }
                else
                {
                    // Set favorite
                    var success = await _apiService.SetFavoriteAsync(contestId, candidateId);
                    if (success)
                    {
                        // Update UI state
                        foreach (var contest in Contests)
                        {
                            if (contest.ContestId == contestId)
                            {
                                foreach (var c in contest)
                                {
                                    c.IsFavorited = (c.Candidate.Id == candidateId);
                                }
                                break;
                            }
                        }
                        _logger.LogInformation("Candidate {CandidateId} set as favorite for contest {ContestId}.", candidateId, contestId);
                    }
                }
            }
            catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.Unauthorized)
            {
                _logger.LogInformation("Saving favorites requires sign-in. Redirecting to login.");
                if (Shell.Current != null)
                {
                    await Shell.Current.GoToAsync("LoginPage?message=Please+sign+in+to+save+your+voting+list.");
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error toggling favorite for candidate {CandidateId}.", candidateId);
            }
        }

        private async Task ViewCandidateAsync(CandidateDisplay? candidateDisplay)
        {
            if (candidateDisplay?.Candidate == null) return;

            _logger.LogInformation("Navigating to candidate details for ID {CandidateId} ({Name}).", candidateDisplay.Candidate.Id, candidateDisplay.Candidate.Name);
            if (Shell.Current != null)
            {
                var encodedName = Uri.EscapeDataString(candidateDisplay.Candidate.Name ?? string.Empty);
                await Shell.Current.GoToAsync($"{nameof(Views.CandidateDetailPage)}?candidateId={candidateDisplay.Candidate.Id}&contestId={candidateDisplay.Candidate.ContestId}&name={encodedName}");
            }
        }



        public event PropertyChangedEventHandler? PropertyChanged;

        protected void OnPropertyChanged([CallerMemberName] string? name = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }
}
