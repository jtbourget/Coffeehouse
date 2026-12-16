using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using Coffeehouse.Models;
using Coffeehouse.Services;
using Microsoft.Extensions.Logging;

namespace Coffeehouse.ViewModels
{
    /// <summary>
    /// ViewModel for displaying candidate details.
    /// </summary>
    [QueryProperty(nameof(CandidateId), "candidateId")]
    [QueryProperty(nameof(ContestId), "contestId")]
    [QueryProperty(nameof(CandidateName), "name")]
    public class CandidateDetailViewModel : INotifyPropertyChanged
    {
        private readonly IApiService _apiService;
        private readonly ICandidateProfileApiClient _profileApiClient;
        private readonly IAuthService _authService;
        private readonly Microsoft.Extensions.Logging.ILogger<CandidateDetailViewModel> _logger;
        private Candidate? _currentCandidate;
        private CandidateProfileDisplay? _matchedProfile;
        private string? _signedInUsername;
        private bool _isCandidateOrReviewer;
        private bool _isReviewer;
        private bool _isFavorited;
        private bool _isBusy;
        private int _contestId;
        private int _candidateId;
        private string _candidateName = string.Empty;

        public int CandidateId
        {
            get => _candidateId;
            set { _candidateId = value; }
        }

        public int ContestId
        {
            get => _contestId;
            set { _contestId = value; }
        }

        public string CandidateName
        {
            get => _candidateName;
            set { _candidateName = Uri.UnescapeDataString(value ?? string.Empty); }
        }

        /// <summary>
        /// Gets or sets the current candidate being detailed.
        /// </summary>
        public Candidate? CurrentCandidate
        {
            get => _currentCandidate;
            set
            {
                if (_currentCandidate != value)
                {
                    _currentCandidate = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(IsVerified));
                    OnPropertyChanged(nameof(HasVideos));
                    OnPropertyChanged(nameof(HasNoVideos));
                    OnPropertyChanged(nameof(HasWebsite));
                    OnPropertyChanged(nameof(CandidateHandle));
                    OnPropertyChanged(nameof(VideoCount));
                    OnPropertyChanged(nameof(StatusLabel));
                    OnPropertyChanged(nameof(IsSignedInCandidateVerified));
                    OnPropertyChanged(nameof(ProfileActionText));
                }
            }
        }

        public ObservableCollection<Video> Videos { get; } = new();

        public bool IsVerified => (CurrentCandidate?.IsVerified ?? false) || (_matchedProfile?.IsVerified ?? false);
        public bool HasVideos => Videos.Count > 0;
        public bool HasNoVideos => Videos.Count == 0;
        public bool HasWebsite => !string.IsNullOrWhiteSpace(CurrentCandidate?.CampaignWebsite);
        public int VideoCount => Videos.Count;
        public string StatusLabel => IsVerified ? "Verified" : "Candidate";

        /// <summary>
        /// True when the signed-in user is a Reviewer or the verified owner of this candidate's profile.
        /// </summary>
        public bool IsSignedInCandidateVerified =>
            _isCandidateOrReviewer
            && _matchedProfile != null
            && _matchedProfile.IsVerified
            && (_isReviewer || string.Equals(_matchedProfile.OwnerUsername, _signedInUsername, StringComparison.OrdinalIgnoreCase));

        /// <summary>
        /// Dynamic action button text: "Edit Profile" for already-verified signed-in candidates; otherwise "Claim / Verify".
        /// </summary>
        public string ProfileActionText => IsSignedInCandidateVerified ? "Edit Profile" : "Claim / Verify";

        public string CandidateHandle
        {
            get
            {
                var compact = new string((CurrentCandidate?.Name ?? "candidate")
                    .Where(char.IsLetterOrDigit)
                    .ToArray())
                    .ToLowerInvariant();
                return string.IsNullOrEmpty(compact) ? "@candidate" : $"@{compact}";
            }
        }

        public bool IsBusy
        {
            get => _isBusy;
            set { if (_isBusy != value) { _isBusy = value; OnPropertyChanged(); } }
        }

        /// <summary>
        /// Gets or sets a value indicating whether the current candidate is favorited.
        /// </summary>
        public bool IsFavorited
        {
            get => _isFavorited;
            set
            {
                if (_isFavorited != value)
                {
                    _isFavorited = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(FavoriteIcon));
                }
            }
        }

        /// <summary>
        /// Gets the text to display for the favorite icon, depending on favorited state.
        /// </summary>
        public string FavoriteIcon => IsFavorited ? "★ Remove Favorite" : "☆ Mark as Favorite";

        /// <summary>
        /// Gets the command used to toggle the favorite state for the candidate.
        /// </summary>
        public ICommand ToggleFavoriteCommand { get; }

        /// <summary>
        /// Gets the command used to open the candidate's campaign website.
        /// </summary>
        public ICommand OpenWebsiteCommand { get; }

        /// <summary>Opens the page the candidate's photo came from.</summary>
        public ICommand OpenPhotoSourceCommand { get; }

        /// <summary>
        /// Gets the command used to play a campaign video.
        /// </summary>
        public ICommand PlayVideoCommand { get; }

        /// <summary>
        /// Gets the command used by a candidate to claim or verify their profile.
        /// </summary>
        public ICommand ClaimProfileCommand { get; }

        /// <summary>
        /// Initializes a new instance of the <see cref="CandidateDetailViewModel"/> class.
        /// </summary>
        public CandidateDetailViewModel(
            IApiService apiService,
            ICandidateProfileApiClient profileApiClient,
            IAuthService authService,
            Microsoft.Extensions.Logging.ILogger<CandidateDetailViewModel> logger)
        {
            _apiService = apiService;
            _profileApiClient = profileApiClient;
            _authService = authService;
            _logger = logger;
            ToggleFavoriteCommand = new Command(async () => await ToggleFavoriteAsync());
            OpenWebsiteCommand = new Command(async () => await OpenWebsiteAsync());
            OpenPhotoSourceCommand = new Command(async () => await OpenPhotoSourceAsync());
            PlayVideoCommand = new Command<Video>(async (v) => await PlayVideoAsync(v));
            ClaimProfileCommand = new Command(async () => await ClaimOrVerifyProfileAsync());
        }

        /// <summary>
        /// Loads the details for the specified candidate and contest.
        /// </summary>
        /// <param name="candidateId">The candidate's unique identifier.</param>
        /// <param name="contestId">The contest's unique identifier.</param>
        /// <param name="candidateName">Optional candidate name for lookup if ID is synthetic/zero.</param>
        public async Task LoadCandidateAsync(int candidateId, int contestId, string? candidateName = null)
        {
            _contestId = contestId;
            var nameToSearch = !string.IsNullOrEmpty(candidateName) ? candidateName : _candidateName;
            _logger.LogInformation("Loading candidate details for candidate ID {CandidateId}, name '{Name}', contest ID {ContestId}.", candidateId, nameToSearch, contestId);
            try
            {
                CurrentCandidate = await _apiService.GetCandidateAsync(candidateId, nameToSearch);
                SyncVideos();
                await LoadProfileStatusAsync();
                _logger.LogInformation("Successfully loaded details for candidate '{CandidateName}' (ID {CandidateId}).", CurrentCandidate?.Name, candidateId);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to load candidate details for ID {CandidateId}.", candidateId);
            }
        }

        private void SyncVideos()
        {
            Videos.Clear();
            var source = (CurrentCandidate?.Videos != null && CurrentCandidate.Videos.Count > 0)
                ? CurrentCandidate.Videos
                : _matchedProfile?.Videos;
            if (source != null)
            {
                foreach (var v in source)
                {
                    if (v != null) Videos.Add(v);
                }
            }
        }

        private async Task LoadProfileStatusAsync()
        {
            try
            {
                var isLoggedIn = await _authService.IsLoggedInAsync();
                _isCandidateOrReviewer = isLoggedIn && await _authService.IsCandidateOrReviewerAsync();
                _isReviewer = isLoggedIn && await _authService.IsReviewerAsync();
                _signedInUsername = isLoggedIn ? await _authService.GetUsernameAsync() : null;

                _matchedProfile = null;
                var candidateName = CurrentCandidate?.Name;
                if (!string.IsNullOrWhiteSpace(candidateName))
                {
                    var profilesResult = await _profileApiClient.GetProfilesAsync();
                    if (profilesResult.IsSuccess && profilesResult.Value != null)
                    {
                        _matchedProfile = profilesResult.Value.FirstOrDefault(p =>
                            p != null && string.Equals((p.Name ?? string.Empty).Trim(), candidateName.Trim(), StringComparison.OrdinalIgnoreCase));
                    }
                }

                if (_matchedProfile != null && CurrentCandidate != null)
                {
                    if (_matchedProfile.IsVerified)
                    {
                        CurrentCandidate.IsVerified = true;
                    }
                    if ((CurrentCandidate.Videos == null || CurrentCandidate.Videos.Count == 0)
                        && _matchedProfile.Videos != null && _matchedProfile.Videos.Count > 0)
                    {
                        CurrentCandidate.Videos = _matchedProfile.Videos;
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to check linked candidate profile status.");
            }
            finally
            {
                SyncVideos();
                OnPropertyChanged(nameof(CurrentCandidate));
                OnPropertyChanged(nameof(IsVerified));
                OnPropertyChanged(nameof(HasVideos));
                OnPropertyChanged(nameof(HasNoVideos));
                OnPropertyChanged(nameof(VideoCount));
                OnPropertyChanged(nameof(StatusLabel));
                OnPropertyChanged(nameof(IsSignedInCandidateVerified));
                OnPropertyChanged(nameof(ProfileActionText));
            }
        }

        private async Task ToggleFavoriteAsync()
        {
            if (CurrentCandidate == null) return;

            _logger.LogInformation("Toggling favorite for candidate ID {CandidateId} (contest ID {ContestId}). Currently favorited: {IsFavorited}", CurrentCandidate.Id, _contestId, IsFavorited);
            try
            {
                if (IsFavorited)
                {
                    var success = await _apiService.RemoveFavoriteAsync(_contestId);
                    if (success)
                    {
                        IsFavorited = false;
                        _logger.LogInformation("Removed candidate {CandidateId} from favorites.", CurrentCandidate.Id);
                    }
                }
                else
                {
                    var success = await _apiService.SetFavoriteAsync(_contestId, CurrentCandidate.Id);
                    if (success)
                    {
                        IsFavorited = true;
                        _logger.LogInformation("Added candidate {CandidateId} to favorites.", CurrentCandidate.Id);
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
                _logger.LogError(ex, "Failed to toggle favorite for candidate ID {CandidateId}.", CurrentCandidate.Id);
            }
        }

        private async Task OpenPhotoSourceAsync()
        {
            if (string.IsNullOrEmpty(CurrentCandidate?.PhotoSourceUrl)) return;
            try
            {
                await Launcher.Default.OpenAsync(new Uri(CurrentCandidate.PhotoSourceUrl));
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to open the photo source for candidate {Id}.", CurrentCandidate.Id);
            }
        }

        private async Task OpenWebsiteAsync()
        {
            if (!string.IsNullOrEmpty(CurrentCandidate?.CampaignWebsite))
            {
                _logger.LogInformation("Opening campaign website: {Website}", CurrentCandidate.CampaignWebsite);
                try
                {
                    await Launcher.Default.OpenAsync(new Uri(CurrentCandidate.CampaignWebsite));
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed to open campaign website URL: {Website}", CurrentCandidate.CampaignWebsite);
                }
            }
        }

        private async Task PlayVideoAsync(Video? video)
        {
            if (video == null || string.IsNullOrWhiteSpace(video.VideoUrl) || Shell.Current == null) return;

            var playlist = CurrentCandidate?.Videos ?? new List<Video> { video };
            var index = playlist.IndexOf(video);
            if (index < 0) index = 0;

            await Shell.Current.GoToAsync(nameof(Views.VideoPlayerPage), new Dictionary<string, object>
            {
                ["playlist"] = playlist,
                ["index"] = index,
                ["candidateName"] = CurrentCandidate?.Name ?? "Candidate",
                ["isVerified"] = IsVerified,
                ["photoUrl"] = CurrentCandidate?.PhotoUrl ?? string.Empty
            });
        }

        private async Task ClaimOrVerifyProfileAsync()
        {
            if (CurrentCandidate == null || IsBusy || Shell.Current == null) return;

            if (!await _authService.IsLoggedInAsync())
            {
                if (Shell.Current != null)
                {
                    await Shell.Current.GoToAsync("LoginPage?message=Please+sign+in+with+a+Candidate+account+to+claim+or+verify+this+profile.");
                }
                return;
            }

            if (!await _authService.IsCandidateOrReviewerAsync())
            {
                if (Shell.Current == null) return;
                var switchAccount = await Shell.Current.DisplayAlertAsync(
                    "Candidate Account Required",
                    "You are currently signed in as a Voter. Switch to a Candidate account to claim or verify this profile?",
                    "Switch Account",
                    "Cancel");
                if (switchAccount && Shell.Current != null)
                {
                    await Shell.Current.GoToAsync("LoginPage?message=Sign+in+with+a+Candidate+account+to+claim+or+verify+this+profile.");
                }
                return;
            }

            if (IsSignedInCandidateVerified && _matchedProfile != null)
            {
                if (Shell.Current != null)
                {
                    await Shell.Current.GoToAsync($"CandidateProfileDetailPage?id={_matchedProfile.Id}");
                }
                return;
            }

            if (string.IsNullOrWhiteSpace(CurrentCandidate.Name))
            {
                if (Shell.Current != null)
                {
                    await Shell.Current.DisplayAlertAsync("Error", "Candidate name is unavailable for this entry.", "OK");
                }
                return;
            }

            IsBusy = true;
            try
            {
                var result = await _profileApiClient.FindOrCreateProfileAsync(
                    CurrentCandidate.Name,
                    "ocd-division/country:us",
                    CurrentCandidate.Bio,
                    CurrentCandidate.CampaignWebsite);

                if (Shell.Current == null) return;

                if (result.IsSuccess && result.Value != null)
                {
                    await Shell.Current.GoToAsync($"CandidateProfileDetailPage?id={result.Value.Id}");
                }
                else if (result.IsUnauthorized)
                {
                    await Shell.Current.GoToAsync("LoginPage?message=Please+log+in+to+claim+or+verify+this+candidate+profile.");
                }
                else
                {
                    await Shell.Current.DisplayAlertAsync("Error", result.ErrorMessage, "OK");
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error while opening candidate profile for '{CandidateName}'.", CurrentCandidate?.Name);
                if (Shell.Current != null)
                {
                    await Shell.Current.DisplayAlertAsync("Error", "Could not open candidate profile. Please try again.", "OK");
                }
            }
            finally
            {
                IsBusy = false;
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        protected void OnPropertyChanged([CallerMemberName] string? name = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }
}
