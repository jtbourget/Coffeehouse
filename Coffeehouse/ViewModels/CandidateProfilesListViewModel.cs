using System.Collections.ObjectModel;
using System.Windows.Input;
using Coffeehouse.Models;
using Coffeehouse.Services;

namespace Coffeehouse.ViewModels;

/// <summary>
/// View model for browsing and searching candidate campaign profiles and verification statuses.
/// </summary>
public class CandidateProfilesListViewModel : ViewModelBase
{
    private readonly ICandidateProfileApiClient _apiClient;
    private readonly IAuthService _authService;
    private string _searchText = string.Empty;
    private bool _isLoggedIn;
    private bool _isReviewer;
    private bool _showPendingOnly;

    public ObservableCollection<CandidateProfileDisplay> Profiles { get; } = new();

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (_searchText != value)
            {
                _searchText = value;
                OnPropertyChanged();
                _ = LoadProfilesAsync();
            }
        }
    }

    public bool IsLoggedIn
    {
        get => _isLoggedIn;
        set
        {
            if (_isLoggedIn != value)
            {
                _isLoggedIn = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(AuthButtonText));
            }
        }
    }

    public string AuthButtonText => IsLoggedIn ? "Log out" : "Log in";

    /// <summary>Reviewers can list only the verification requests waiting for them.</summary>
    public bool IsReviewer
    {
        get => _isReviewer;
        set { if (_isReviewer != value) { _isReviewer = value; OnPropertyChanged(); } }
    }

    /// <summary>Shows the requests waiting for review, the longest-waiting first, in place of every profile.</summary>
    public bool ShowPendingOnly
    {
        get => _showPendingOnly;
        set
        {
            if (_showPendingOnly != value)
            {
                _showPendingOnly = value;
                OnPropertyChanged();
                _ = LoadProfilesAsync();
            }
        }
    }

    public ICommand LoadProfilesCommand { get; }
    public ICommand AuthActionCommand { get; }
    public ICommand AddProfileCommand { get; }
    public ICommand SelectProfileCommand { get; }

    public CandidateProfilesListViewModel(ICandidateProfileApiClient apiClient, IAuthService authService)
    {
        _apiClient = apiClient;
        _authService = authService;

        LoadProfilesCommand = new Command(async () => await LoadProfilesAsync());
        AuthActionCommand = new Command(async () => await HandleAuthActionAsync());
        AddProfileCommand = new Command(async () => await NavigateToAddProfileAsync());
        SelectProfileCommand = new Command<CandidateProfileDisplay>(async (p) => await NavigateToDetailAsync(p));
    }

    public async Task RefreshStateAsync()
    {
        IsLoggedIn = await _authService.IsLoggedInAsync();
        IsReviewer = IsLoggedIn && await _authService.IsReviewerAsync();
        if (!IsReviewer) _showPendingOnly = false;
        await LoadProfilesAsync();
    }

    public async Task LoadProfilesAsync()
    {
        if (IsBusy) return;

        IsBusy = true;
        ErrorMessage = null;

        try
        {
            var result = ShowPendingOnly && IsReviewer
                ? await _apiClient.GetPendingProfilesAsync()
                : await _apiClient.GetProfilesAsync(search: SearchText);
            if (result.IsSuccess && result.Value != null)
            {
                Profiles.Clear();
                foreach (var profile in result.Value)
                {
                    Profiles.Add(profile);
                }
            }
            else
            {
                ErrorMessage = result.ErrorMessage;
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task HandleAuthActionAsync()
    {
        if (IsLoggedIn)
        {
            await _authService.LogoutAsync();
            IsLoggedIn = false;
            IsReviewer = false;
            ShowPendingOnly = false;
        }
        else
        {
            if (Shell.Current != null)
            {
                await Shell.Current.GoToAsync("LoginPage");
            }
        }
    }

    private async Task NavigateToAddProfileAsync()
    {
        if (Shell.Current != null)
        {
            await Shell.Current.GoToAsync("CandidateProfileEditPage");
        }
    }

    private async Task NavigateToDetailAsync(CandidateProfileDisplay? profile)
    {
        if (profile == null) return;
        if (Shell.Current != null)
        {
            await Shell.Current.GoToAsync($"CandidateProfileDetailPage?id={profile.Id}");
        }
    }
}
