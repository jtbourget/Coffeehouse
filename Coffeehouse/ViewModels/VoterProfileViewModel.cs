using System.Collections.ObjectModel;
using System.Windows.Input;
using Coffeehouse.Models;
using Coffeehouse.Services;
using Coffeehouse.Views;

namespace Coffeehouse.ViewModels;

/// <summary>
/// View model for displaying an authenticated user's profile, managing their saved address, and jumping to candidate tools.
/// </summary>
public class VoterProfileViewModel : ViewModelBase
{
    private readonly IApiService _apiService;
    private readonly IAuthService _authService;
    private readonly INotificationCenterService _notificationCenter;
    private string _username = string.Empty;
    private int _unreadNotificationCount;
    private string _role = "Voter";
    private string _street = string.Empty;
    private string _city = string.Empty;
    private string _state = string.Empty;
    private string _zipCode = string.Empty;
    private string _searchText = string.Empty;
    private string? _statusMessage;
    private bool _isEditingAddress;
    private bool _isCandidateOrReviewer;
    private CancellationTokenSource? _searchCts;

    public string Username
    {
        get => _username;
        set { if (_username != value) { _username = value; OnPropertyChanged(); } }
    }

    public string Role
    {
        get => _role;
        set { if (_role != value) { _role = value; OnPropertyChanged(); } }
    }

    public bool IsCandidateOrReviewer
    {
        get => _isCandidateOrReviewer;
        set { if (_isCandidateOrReviewer != value) { _isCandidateOrReviewer = value; OnPropertyChanged(); } }
    }

    public string Street
    {
        get => _street;
        set
        {
            if (_street != value)
            {
                _street = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasAddress));
                OnPropertyChanged(nameof(HasNoAddress));
                OnPropertyChanged(nameof(FormattedAddress));
            }
        }
    }

    public string City
    {
        get => _city;
        set { if (_city != value) { _city = value; OnPropertyChanged(); OnPropertyChanged(nameof(FormattedAddress)); } }
    }

    public string State
    {
        get => _state;
        set { if (_state != value) { _state = value; OnPropertyChanged(); OnPropertyChanged(nameof(FormattedAddress)); } }
    }

    public string ZipCode
    {
        get => _zipCode;
        set { if (_zipCode != value) { _zipCode = value; OnPropertyChanged(); OnPropertyChanged(nameof(FormattedAddress)); } }
    }

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (_searchText != value)
            {
                _searchText = value;
                OnPropertyChanged();
                _ = PerformSearchAsync(value);
            }
        }
    }

    public bool IsEditingAddress
    {
        get => _isEditingAddress;
        set
        {
            if (_isEditingAddress != value)
            {
                _isEditingAddress = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsViewingAddress));
                OnPropertyChanged(nameof(ToggleEditText));
            }
        }
    }

    public bool IsViewingAddress => !IsEditingAddress;
    public string ToggleEditText => IsEditingAddress ? "Cancel Change" : (HasAddress ? "Change Address" : "Add Address");

    public bool HasAddress => !string.IsNullOrWhiteSpace(Street);
    public bool HasNoAddress => !HasAddress;
    public string FormattedAddress => HasAddress
        ? $"{Street}\n{City}, {State} {ZipCode}"
        : "No address saved to your voter profile yet.";

    public string? StatusMessage
    {
        get => _statusMessage;
        set { if (_statusMessage != value) { _statusMessage = value; OnPropertyChanged(); OnPropertyChanged(nameof(HasStatusMessage)); } }
    }
    public bool HasStatusMessage => !string.IsNullOrWhiteSpace(_statusMessage);

    public ObservableCollection<AddressSuggestion> Suggestions { get; } = new();
    public bool HasSuggestions => Suggestions.Count > 0;

    private string? _suggestionMessage;

    /// <summary>Why there are no suggestions, such as that the address must be typed in full right now.</summary>
    public string? SuggestionMessage
    {
        get => _suggestionMessage;
        set { if (_suggestionMessage != value) { _suggestionMessage = value; OnPropertyChanged(); OnPropertyChanged(nameof(HasSuggestionMessage)); } }
    }

    public bool HasSuggestionMessage => !string.IsNullOrWhiteSpace(_suggestionMessage);

    public int UnreadNotificationCount
    {
        get => _unreadNotificationCount;
        set
        {
            if (_unreadNotificationCount != value)
            {
                _unreadNotificationCount = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(NotificationsButtonText));
            }
        }
    }

    public string NotificationsButtonText => UnreadNotificationCount > 0
        ? $"🔔 Alerts & Notifications ({UnreadNotificationCount} new)"
        : "🔔 Alerts & Notifications";

    public ICommand ToggleEditAddressCommand { get; }
    public ICommand SaveAddressCommand { get; }
    public ICommand SelectSuggestionCommand { get; }
    public ICommand ViewBallotCommand { get; }
    public ICommand OpenNotificationsCommand { get; }
    public ICommand OpenCandidatePortalCommand { get; }
    public ICommand SwitchAccountCommand { get; }
    public ICommand LogoutCommand { get; }

    public VoterProfileViewModel(IApiService apiService, IAuthService authService, INotificationCenterService notificationCenter)
    {
        _apiService = apiService;
        _authService = authService;
        _notificationCenter = notificationCenter;

        ToggleEditAddressCommand = new Command(() =>
        {
            StatusMessage = null;
            ErrorMessage = null;
            IsEditingAddress = !IsEditingAddress;
        });
        SaveAddressCommand = new Command(async () => await SaveAddressAsync(), () => IsNotBusy);
        SelectSuggestionCommand = new Command<AddressSuggestion>(async (s) => await SelectSuggestionAsync(s));
        ViewBallotCommand = new Command(async () => await ViewBallotAsync());
        OpenNotificationsCommand = new Command(async () =>
        {
            if (Shell.Current != null) await Shell.Current.GoToAsync(nameof(NotificationsPage));
        });
        OpenCandidatePortalCommand = new Command(async () => await OpenCandidatePortalAsync());
        SwitchAccountCommand = new Command(async () => await SwitchAccountAsync());
        LogoutCommand = new Command(async () => await LogoutAsync());
    }

    public async Task InitializeAsync()
    {
        if (!await _authService.IsLoggedInAsync())
        {
            if (Shell.Current != null)
            {
                await Shell.Current.GoToAsync("LoginPage");
            }
            return;
        }

        IsBusy = true;
        ErrorMessage = null;

        try
        {
            Username = await _authService.GetUsernameAsync() ?? "Voter";
            Role = await _authService.GetRoleAsync() ?? "Voter";
            IsCandidateOrReviewer = await _authService.IsCandidateOrReviewerAsync();

            var address = await _apiService.GetAddressAsync();
            if (address != null)
            {
                Street = address.Street;
                City = address.City;
                State = address.State;
                ZipCode = address.ZipCode;
            }
            else
            {
                Street = string.Empty;
                City = string.Empty;
                State = string.Empty;
                ZipCode = string.Empty;
            }

            var feed = await _notificationCenter.RefreshAsync(notifyNewOnDevice: true);
            UnreadNotificationCount = feed.UnreadCount;
        }
        catch (Exception ex) when (ex is HttpRequestException || ex.Message.Contains("unexpected end of stream", StringComparison.OrdinalIgnoreCase))
        {
            ErrorMessage = "Can't reach the Coffeehouse API. Make sure Coffeehouse.Api is running. On an Android phone, also check that it is connected for debugging, then wait a few seconds and try again.";
        }
        catch (Exception ex)
        {
            ErrorMessage = $"Could not load voter profile: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task PerformSearchAsync(string query)
    {
        _searchCts?.Cancel();
        _searchCts?.Dispose();
        _searchCts = new CancellationTokenSource();
        var token = _searchCts.Token;

        if (string.IsNullOrWhiteSpace(query) || query.Trim().Length < 3)
        {
            MainThread.BeginInvokeOnMainThread(() =>
            {
                Suggestions.Clear();
                SuggestionMessage = null;
                OnPropertyChanged(nameof(HasSuggestions));
            });
            return;
        }

        try
        {
            await Task.Delay(300, token);
            if (token.IsCancellationRequested) return;

            var result = await _apiService.GetAddressSuggestionsAsync(query);
            if (token.IsCancellationRequested) return;

            MainThread.BeginInvokeOnMainThread(() =>
            {
                Suggestions.Clear();
                foreach (var r in result.Suggestions) Suggestions.Add(r);
                SuggestionMessage = result.Message;
                OnPropertyChanged(nameof(HasSuggestions));
            });
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
        }
    }

    private async Task SelectSuggestionAsync(AddressSuggestion? suggestion)
    {
        if (suggestion == null) return;

        try
        {
            var details = await _apiService.GetPlaceDetailsAsync(suggestion.PlaceId);
            if (details != null)
            {
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    Street = details.Street;
                    City = details.City;
                    State = details.State;
                    ZipCode = details.ZipCode;
                    _searchText = string.Empty;
                    OnPropertyChanged(nameof(SearchText));
                    Suggestions.Clear();
                    SuggestionMessage = null;
                    OnPropertyChanged(nameof(HasSuggestions));
                });
            }
        }
        catch (Exception ex)
        {
            ErrorMessage = $"Could not retrieve address details: {ex.Message}";
        }
    }

    private async Task SaveAddressAsync()
    {
        if (IsBusy) return;

        ErrorMessage = null;
        StatusMessage = null;

        if (string.IsNullOrWhiteSpace(Street) || string.IsNullOrWhiteSpace(City) ||
            string.IsNullOrWhiteSpace(State) || string.IsNullOrWhiteSpace(ZipCode))
        {
            ErrorMessage = "Street, city, state, and ZIP code are all required.";
            return;
        }

        IsBusy = true;
        ((Command)SaveAddressCommand).ChangeCanExecute();

        try
        {
            var saved = await _apiService.SaveAddressAsync(new UserAddress
            {
                Street = Street.Trim(),
                City = City.Trim(),
                State = State.Trim(),
                ZipCode = ZipCode.Trim()
            });

            if (saved)
            {
                IsEditingAddress = false;
                StatusMessage = $"Saved address to {Username}'s profile.";
                var feed = await _notificationCenter.RefreshAsync(notifyNewOnDevice: true);
                UnreadNotificationCount = feed.UnreadCount;
            }
            else
            {
                ErrorMessage = "Failed to save address.";
            }
        }
        catch (Exception ex)
        {
            ErrorMessage = $"Failed to save address: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
            ((Command)SaveAddressCommand).ChangeCanExecute();
        }
    }

    private async Task ViewBallotAsync()
    {
        if (!HasAddress || Shell.Current == null) return;
        await Shell.Current.GoToAsync(nameof(ElectionsPage));
    }

    private async Task OpenCandidatePortalAsync()
    {
        if (Shell.Current == null) return;
        await Shell.Current.GoToAsync(nameof(CandidateProfilesListPage));
    }

    private async Task SwitchAccountAsync()
    {
        if (Shell.Current == null) return;
        await Shell.Current.GoToAsync(nameof(LoginPage));
    }

    private async Task LogoutAsync()
    {
        await _authService.LogoutAsync();
        if (Shell.Current != null)
        {
            await Shell.Current.GoToAsync("..");
        }
    }
}
