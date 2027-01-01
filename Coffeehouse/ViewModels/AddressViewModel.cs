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
    /// ViewModel for managing user address input.
    /// </summary>
    public class AddressViewModel : INotifyPropertyChanged
    {
        private string _street = string.Empty;
        private string _city = string.Empty;
        private string _state = string.Empty;
        private string _zipCode = string.Empty;

        /// <summary>
        /// Gets or sets the street component of the user's address.
        /// </summary>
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
                } 
            }
        }

        public bool HasAddress => !string.IsNullOrEmpty(Street);

        /// <summary>
        /// Gets or sets the city component of the user's address.
        /// </summary>
        public string City
        {
            get => _city;
            set { if (_city != value) { _city = value; OnPropertyChanged(); } }
        }

        /// <summary>
        /// Gets or sets the state component of the user's address.
        /// </summary>
        public string State
        {
            get => _state;
            set { if (_state != value) { _state = value; OnPropertyChanged(); } }
        }

        /// <summary>
        /// Gets or sets the ZIP code component of the user's address.
        /// </summary>
        public string ZipCode
        {
            get => _zipCode;
            set { if (_zipCode != value) { _zipCode = value; OnPropertyChanged(); } }
        }

        /// <summary>
        /// Gets the command used to find the ballot for the entered address.
        /// </summary>
        public ICommand FindBallotCommand { get; }

        private readonly IApiService _apiService;
        private readonly IAuthService _authService;
        private readonly INotificationCenterService _notificationCenter;
        private readonly Microsoft.Extensions.Logging.ILogger<AddressViewModel> _logger;
        private string _searchText = string.Empty;
        private CancellationTokenSource? _searchCts;
        private AddressSuggestion? _selectedSuggestion;
        private bool _isLoggedIn;
        private string? _currentUsername;
        private string? _currentRole;
        private int _unreadNotificationCount;
        private string? _latestNotificationTitle;
        private string? _latestNotificationMessage;
        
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

        public System.Collections.ObjectModel.ObservableCollection<AddressSuggestion> Suggestions { get; } = new();

        public bool HasSuggestions => Suggestions.Count > 0;

        private string? _suggestionMessage;

        /// <summary>Why there are no suggestions, such as that the address must be typed in full right now.</summary>
        public string? SuggestionMessage
        {
            get => _suggestionMessage;
            set { if (_suggestionMessage != value) { _suggestionMessage = value; OnPropertyChanged(); OnPropertyChanged(nameof(HasSuggestionMessage)); } }
        }

        public bool HasSuggestionMessage => !string.IsNullOrWhiteSpace(_suggestionMessage);

        public AddressSuggestion? SelectedSuggestion
        {
            get => _selectedSuggestion;
            set
            {
                if (_selectedSuggestion != value)
                {
                    _selectedSuggestion = value;
                    OnPropertyChanged();
                    if (value != null)
                    {
                        _ = SelectSuggestionAsync(value);
                        _selectedSuggestion = null;
                        OnPropertyChanged(nameof(SelectedSuggestion));
                    }
                }
            }
        }

        public ICommand SelectSuggestionCommand { get; }
        public ICommand PerformSearchCommand { get; }
        public ICommand OpenProfileCommand { get; }
        public ICommand SaveAddressCommand { get; }
        public ICommand OpenNotificationsCommand { get; }

        public int UnreadNotificationCount
        {
            get => _unreadNotificationCount;
            set
            {
                if (_unreadNotificationCount != value)
                {
                    _unreadNotificationCount = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(HasUnreadNotifications));
                    OnPropertyChanged(nameof(UnreadBadgeText));
                }
            }
        }

        public bool HasUnreadNotifications => UnreadNotificationCount > 0;
        public string UnreadBadgeText => UnreadNotificationCount > 9 ? "9+" : UnreadNotificationCount.ToString();

        public string? LatestNotificationTitle
        {
            get => _latestNotificationTitle;
            set { if (_latestNotificationTitle != value) { _latestNotificationTitle = value; OnPropertyChanged(); } }
        }

        public string? LatestNotificationMessage
        {
            get => _latestNotificationMessage;
            set { if (_latestNotificationMessage != value) { _latestNotificationMessage = value; OnPropertyChanged(); } }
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
                    OnPropertyChanged(nameof(ProfileChipText));
                    OnPropertyChanged(nameof(ProfileLabel));
                }
            }
        }

        public string? CurrentUsername
        {
            get => _currentUsername;
            set
            {
                if (_currentUsername != value)
                {
                    _currentUsername = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(ProfileChipText));
                    OnPropertyChanged(nameof(ProfileLabel));
                }
            }
        }

        public string? CurrentRole
        {
            get => _currentRole;
            set
            {
                if (_currentRole != value)
                {
                    _currentRole = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(ProfileChipText));
                    OnPropertyChanged(nameof(ProfileLabel));
                }
            }
        }

        public string ProfileChipText => IsLoggedIn && !string.IsNullOrWhiteSpace(CurrentUsername)
            ? $"{CurrentUsername} ({CurrentRole ?? "User"})"
            : "Sign In";

        /// <summary>Short text for the profile button in the header: the username, or "Sign in".</summary>
        public string ProfileLabel => IsLoggedIn && !string.IsNullOrWhiteSpace(CurrentUsername)
            ? CurrentUsername!
            : "Sign in";

        /// <summary>
        /// Initializes a new instance of the <see cref="AddressViewModel"/> class.
        /// </summary>
        public AddressViewModel(
            IApiService apiService,
            IAuthService authService,
            INotificationCenterService notificationCenter,
            Microsoft.Extensions.Logging.ILogger<AddressViewModel> logger)
        {
            _apiService = apiService;
            _authService = authService;
            _notificationCenter = notificationCenter;
            _logger = logger;
            FindBallotCommand = new Command(async () => await FindBallotAsync());
            SelectSuggestionCommand = new Command<AddressSuggestion>(async (s) => await SelectSuggestionAsync(s));
            PerformSearchCommand = new Command<string>(async (q) => await PerformSearchAsync(q ?? SearchText));
            OpenProfileCommand = new Command(async () => await OpenProfileAsync());
            SaveAddressCommand = new Command(async () => await SaveAddressOnlyAsync());
            OpenNotificationsCommand = new Command(async () => await OpenNotificationsAsync());
        }

        public async Task InitializeAsync()
        {
            await RefreshAuthStateAsync();
            try
            {
                _logger.LogDebug("Initializing AddressViewModel: loading saved address.");
                var address = await _apiService.GetAddressAsync();
                if (address != null)
                {
                    _logger.LogInformation("Saved address loaded.");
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
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not load saved address on initialization.");
            }

            await RefreshNotificationsAsync();
        }

        private async Task RefreshNotificationsAsync()
        {
            var feed = await _notificationCenter.RefreshAsync(notifyNewOnDevice: true);
            UnreadNotificationCount = feed.UnreadCount;
            var latestUnread = feed.Notifications.FirstOrDefault(n => !n.IsRead);
            LatestNotificationTitle = latestUnread?.Title;
            LatestNotificationMessage = latestUnread?.Message;
        }

        private async Task OpenNotificationsAsync()
        {
            if (Shell.Current != null)
            {
                await Shell.Current.GoToAsync(nameof(NotificationsPage));
            }
        }

        private async Task RefreshAuthStateAsync()
        {
            var loggedIn = await _authService.IsLoggedInAsync();
            IsLoggedIn = loggedIn;
            if (loggedIn)
            {
                CurrentUsername = await _authService.GetUsernameAsync();
                CurrentRole = await _authService.GetRoleAsync();
            }
            else
            {
                CurrentUsername = null;
                CurrentRole = null;
            }
        }

        private async Task OpenProfileAsync()
        {
            if (Shell.Current == null) return;

            if (!await _authService.IsLoggedInAsync())
            {
                await Shell.Current.GoToAsync("LoginPage");
                return;
            }

            await Shell.Current.GoToAsync(nameof(VoterProfilePage));
        }

        private async Task SaveAddressOnlyAsync()
        {
            try
            {
                if (string.IsNullOrWhiteSpace(Street) || string.IsNullOrWhiteSpace(City) ||
                    string.IsNullOrWhiteSpace(State) || string.IsNullOrWhiteSpace(ZipCode))
                {
                    if (Shell.Current != null)
                        await Shell.Current.DisplayAlertAsync("Validation", "Please select or enter a complete address first.", "OK");
                    return;
                }

                var address = new UserAddress
                {
                    Street = Street.Trim(),
                    City = City.Trim(),
                    State = State.Trim(),
                    ZipCode = ZipCode.Trim()
                };

                bool success = await _apiService.SaveAddressAsync(address);
                if (Shell.Current != null)
                {
                    if (success)
                    {
                        var target = IsLoggedIn && !string.IsNullOrWhiteSpace(CurrentUsername)
                            ? $"{CurrentUsername}'s voter profile"
                            : "this device";
                        await Shell.Current.DisplayAlertAsync("Address Saved", $"Address saved to {target}.", "OK");
                        await RefreshNotificationsAsync();
                    }
                    else
                    {
                        await Shell.Current.DisplayAlertAsync("Error", "Failed to save address.", "OK");
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error saving address.");
                if (Shell.Current != null)
                    await Shell.Current.DisplayAlertAsync("Error", ex.Message, "OK");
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

                _logger.LogDebug("Searching address suggestions.");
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
                // Ignored - superseded by newer input
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error performing address search.");
            }
        }

        private async Task SelectSuggestionAsync(AddressSuggestion? suggestion)
        {
            if (suggestion == null) return;

            try
            {
                _logger.LogInformation("Selected an address suggestion.");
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
                _logger.LogError(ex, "Error getting place details.");
                if (Shell.Current != null)
                    await Shell.Current.DisplayAlertAsync("Address Lookup Error",
                        ex is HttpRequestException { StatusCode: not null } ? ex.Message : "Failed to retrieve full address details.", "OK");
            }
        }

        private async Task FindBallotAsync()
        {
            try 
            {
                // Validate that all required address components are provided
                if (string.IsNullOrWhiteSpace(Street) || string.IsNullOrWhiteSpace(City) || 
                    string.IsNullOrWhiteSpace(State) || string.IsNullOrWhiteSpace(ZipCode))
                {
                    _logger.LogWarning("FindBallot validation failed: missing required address fields.");
                    if (Shell.Current != null)
                        await Shell.Current.DisplayAlert("Validation", "Please fill in all address fields.", "OK");
                    return;
                }

                _logger.LogInformation("Finding ballot for the entered address.");

                // Construct a new UserAddress model with the provided details
                var address = new UserAddress
                {
                    Street = Street,
                    City = City,
                    State = State,
                    ZipCode = ZipCode
                };

                bool success = await _apiService.SaveAddressAsync(address);
                if (!success) 
                {
                    _logger.LogError("Failed to save address to API.");
                    if (Shell.Current != null)
                        await Shell.Current.DisplayAlert("Error", "Failed to save address.", "OK");
                    return;
                }
                
                _logger.LogInformation("Address saved successfully. Navigating to ElectionsPage.");
                // Navigate to ElectionsPage using Shell navigation
                if (Shell.Current != null)
                {
                    await Shell.Current.GoToAsync(nameof(ElectionsPage));
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error finding ballot for address.");
                if (Shell.Current != null)
                    await Shell.Current.DisplayAlert("Error", ex.Message, "OK");
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        protected void OnPropertyChanged([CallerMemberName] string? name = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }
}
