using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using Coffeehouse.Models;
using Coffeehouse.Services;
using Microsoft.Extensions.Logging;
using Microsoft.Maui.Storage;

namespace Coffeehouse.ViewModels
{
    /// <summary>
    /// ViewModel for the user's voting list.
    /// </summary>
    [QueryProperty(nameof(ElectionId), "ElectionId")]
    public class VotingListViewModel : INotifyPropertyChanged
    {
        private int _electionId;
        private Election? _currentElection;
        private bool _hasUserAddress;

        public int ElectionId
        {
            get => _electionId;
            set { if (_electionId != value) { _electionId = value; OnPropertyChanged(); } }
        }

        public Election? CurrentElection
        {
            get => _currentElection;
            set { if (_currentElection != value) { _currentElection = value; OnPropertyChanged(); } }
        }

        public bool HasUserAddress
        {
            get => _hasUserAddress;
            set
            {
                if (_hasUserAddress != value)
                {
                    _hasUserAddress = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(IsAddressMissing));
                }
            }
        }

        public bool IsAddressMissing => !HasUserAddress;

        private readonly IApiService _apiService;
        private readonly Microsoft.Extensions.Logging.ILogger<VotingListViewModel> _logger;
        public ObservableCollection<Election> Elections { get; } = new();
        public ObservableCollection<VotingListItem> VotingList { get; } = new();

        public System.Windows.Input.ICommand SelectElectionCommand { get; }
        public System.Windows.Input.ICommand GoToAddressCommand { get; }

        public VotingListViewModel(IApiService apiService, Microsoft.Extensions.Logging.ILogger<VotingListViewModel> logger)
        {
            _apiService = apiService;
            _logger = logger;
            SelectElectionCommand = new Command<Election>(async (e) => await SelectElectionAsync(e));
            GoToAddressCommand = new Command(async () =>
            {
                if (Shell.Current != null)
                {
                    await Shell.Current.GoToAsync("//AddressPage");
                }
            });
        }

        public async Task LoadElectionsAsync()
        {
            _logger.LogInformation("Loading upcoming elections for voting list.");
            try
            {
                var address = await _apiService.GetAddressAsync();
                HasUserAddress = address != null && !string.IsNullOrWhiteSpace(address.Street);
                if (!HasUserAddress)
                {
                    Elections.Clear();
                    _logger.LogInformation("No user address saved. Prompting user to enter address.");
                    return;
                }

                var elections = await _apiService.GetElectionsAsync();
                Elections.Clear();
                var today = DateTime.Today;
                var upcoming = elections
                    .Where(e => e.ElectionDate.Date >= today)
                    .OrderBy(e => e.ElectionDate);

                foreach (var e in upcoming) Elections.Add(e);
                _logger.LogInformation("Loaded {Count} upcoming elections for voting list.", Elections.Count);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to load upcoming elections for voting list.");
            }
        }

        private async Task SelectElectionAsync(Election? election)
        {
            if (election == null) return;
            try
            {
                var address = await _apiService.GetAddressAsync();
                if (address == null || string.IsNullOrWhiteSpace(address.Street))
                {
                    if (Shell.Current != null)
                    {
                        await Shell.Current.DisplayAlert("Address Required", "Please enter your address first to load your localized voting list.", "OK");
                        await Shell.Current.GoToAsync("//AddressPage");
                    }
                    return;
                }

                _logger.LogInformation("Selected election ID {Id} ('{Name}') for voting list details.", election.Id, election.Name);
                if (Shell.Current != null)
                {
                    await Shell.Current.GoToAsync($"{nameof(Views.VotingListDetailsPage)}?ElectionId={election.Id}");
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to select election for voting list.");
            }
        }

        public async Task LoadVotingListAsync()
        {
            if (ElectionId == 0) return;

            _logger.LogInformation("Loading voting list for election ID {ElectionId}.", ElectionId);
            try
            {
                var address = await _apiService.GetAddressAsync();
                if (address == null || string.IsNullOrWhiteSpace(address.Street))
                {
                    if (Shell.Current != null)
                    {
                        await Shell.Current.DisplayAlert("Address Required", "Please enter your address first to view your voting list.", "OK");
                        await Shell.Current.GoToAsync("//AddressPage");
                    }
                    return;
                }

                CurrentElection = await _apiService.GetElectionAsync(ElectionId);
                var contests = await _apiService.GetContestsAsync(ElectionId) ?? new();
                var favorites = await _apiService.GetFavoritesAsync(ElectionId) ?? new();

                var favoriteDict = favorites
                    .GroupBy(f => f.ContestId)
                    .ToDictionary(g => g.Key, g => g.Last().CandidateId);

                VotingList.Clear();
                foreach (var contest in contests)
                {
                    if (contest == null) continue;
                    var item = new VotingListItem
                    {
                        OfficeName = contest.OfficeName ?? string.Empty
                    };

                    if (favoriteDict.TryGetValue(contest.Id, out int candidateId))
                    {
                        var candidate = contest.Candidates?.FirstOrDefault(c => c.Id == candidateId);
                        if (candidate != null)
                        {
                            item.CandidateName = candidate.Name ?? "No selection";
                            item.Party = candidate.Party ?? string.Empty;
                            item.PhotoUrl = candidate.PhotoUrl ?? string.Empty;
                            item.HasSelection = true;
                        }
                    }

                    VotingList.Add(item);
                }

                // Load Referendums / Ballot Measures
                var referendums = CurrentElection?.Referendums;
                if (referendums == null || referendums.Count == 0)
                {
                    referendums = await _apiService.GetReferendumsAsync(ElectionId);
                }

                if (referendums != null)
                {
                    foreach (var referendum in referendums)
                    {
                        var key = $"ref_vote_{ElectionId}_{referendum.Id}";
                        var savedStance = Preferences.Default.Get<string?>(key, null);
                        var hasVote = !string.IsNullOrEmpty(savedStance);

                        var item = new VotingListItem
                        {
                            OfficeName = "BALLOT MEASURE",
                            CandidateName = referendum.Title,
                            IsReferendum = true,
                            ReferendumStance = savedStance,
                            HasSelection = hasVote,
                            Party = hasVote
                                ? (savedStance == "YES" ? "✓ Voted YES / FOR" : "✕ Voted NO / AGAINST")
                                : "No stance recorded"
                        };

                        VotingList.Add(item);
                    }
                }

                _logger.LogInformation("Loaded {Count} voting list items for election ID {ElectionId}.", VotingList.Count, ElectionId);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to load voting list for election ID {ElectionId}.", ElectionId);
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        protected void OnPropertyChanged([CallerMemberName] string? name = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }
}
