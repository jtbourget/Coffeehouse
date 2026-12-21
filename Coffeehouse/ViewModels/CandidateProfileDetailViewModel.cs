using System.Windows.Input;
using Coffeehouse.Models;
using Coffeehouse.Services;

namespace Coffeehouse.ViewModels;

/// <summary>
/// View model for viewing a candidate profile, gating owner-only/verified-only editing, reviewing verification, and recording or uploading campaign videos.
/// </summary>
[QueryProperty(nameof(ProfileId), "id")]
public class CandidateProfileDetailViewModel : ViewModelBase
{
    private readonly ICandidateProfileApiClient _apiClient;
    private readonly IAuthService _authService;
    private readonly INotificationCenterService _notificationCenter;
    private int _profileId;
    private CandidateProfileDisplay? _profile;
    private bool _isLoggedIn;
    private bool _isReviewer;
    private string? _currentUsername;
    private string? _reviewNotes;
    private string _videoTitle = string.Empty;
    private string _videoUrl = string.Empty;
    private string? _statusMessage;
    private readonly SemaphoreSlim _refreshLock = new(1, 1);

    public int ProfileId
    {
        get => _profileId;
        set
        {
            _profileId = value;
            OnPropertyChanged();
            _ = RefreshAsync();
        }
    }

    public CandidateProfileDisplay? Profile
    {
        get => _profile;
        set
        {
            if (_profile != value)
            {
                _profile = value;
                NotifyProfileChanged();
            }
        }
    }

    public bool IsLoggedIn
    {
        get => _isLoggedIn;
        set { if (_isLoggedIn != value) { _isLoggedIn = value; OnPropertyChanged(); } }
    }

    public bool IsReviewer
    {
        get => _isReviewer;
        set { if (_isReviewer != value) { _isReviewer = value; OnPropertyChanged(); OnPropertyChanged(nameof(ShowReviewerPanel)); OnPropertyChanged(nameof(CanApprove)); } }
    }

    public string? ReviewNotes
    {
        get => _reviewNotes;
        set { if (_reviewNotes != value) { _reviewNotes = value; OnPropertyChanged(); } }
    }

    public string VideoTitle
    {
        get => _videoTitle;
        set { if (_videoTitle != value) { _videoTitle = value; OnPropertyChanged(); } }
    }

    public string VideoUrl
    {
        get => _videoUrl;
        set { if (_videoUrl != value) { _videoUrl = value; OnPropertyChanged(); } }
    }

    public string? StatusMessage
    {
        get => _statusMessage;
        set { if (_statusMessage != value) { _statusMessage = value; OnPropertyChanged(); OnPropertyChanged(nameof(HasStatusMessage)); } }
    }

    public bool HasStatusMessage => !string.IsNullOrWhiteSpace(_statusMessage);
    public bool IsVerified => Profile?.IsVerified ?? false;
    public bool IsOwner => !string.IsNullOrWhiteSpace(_currentUsername)
        && string.Equals(Profile?.OwnerUsername, _currentUsername, StringComparison.OrdinalIgnoreCase);
    // Who claimed a profile is only sent to its owner and reviewers, so IsClaimed says whether anyone did.
    public bool IsClaimedByOther => Profile != null
        && !IsReviewer
        && Profile.IsClaimed
        && !IsOwner;
    public bool CanEditProfile => Profile != null && (IsReviewer || (Profile.IsVerified && IsOwner));
    public bool CanManageVideos => Profile != null && Profile.IsVerified && (IsReviewer || IsOwner);
    // Another account's claim only holds while it waits for review, so a real candidate can't be kept out.
    public bool CanApplyVerification => Profile != null
        && !Profile.IsVerified
        && (IsReviewer || IsOwner || !Profile.IsClaimed || !Profile.IsPendingVerification);
    public bool ShowEditLockedNotice => Profile != null && !IsReviewer && !Profile.IsVerified && !IsClaimedByOther;
    public bool ShowVideosLockedNotice => Profile != null && !CanManageVideos;
    public string VideosLockedMessage => IsClaimedByOther
        ? "Only the verified candidate who owns this profile can edit or upload videos."
        : "Complete candidate verification above to unlock editing, video recording, and uploads.";
    public bool ShowReviewerPanel => IsReviewer && Profile != null && (Profile.IsPendingVerification || Profile.IsVerified);

    /// <summary>A request is approved once; a verified profile can only be rejected, to take the badge back.</summary>
    public bool CanApprove => IsReviewer && Profile != null && Profile.IsPendingVerification;
    public bool HasWebsite => !string.IsNullOrWhiteSpace(Profile?.WebsiteUrl);
    public bool HasVideos => Profile?.Videos != null && Profile.Videos.Count > 0;
    public bool HasNoVideos => !HasVideos;
    public bool HasVerificationDetails => Profile != null &&
        (!string.IsNullOrWhiteSpace(Profile.VerificationEmail)
         || !string.IsNullOrWhiteSpace(Profile.VerificationFilingId)
         || !string.IsNullOrWhiteSpace(Profile.VerificationNotes));

    public ICommand EditCommand { get; }
    public ICommand OpenWebsiteCommand { get; }
    public ICommand ApplyVerificationCommand { get; }
    public ICommand ApproveVerificationCommand { get; }
    public ICommand RejectVerificationCommand { get; }
    public ICommand RecordVideoCommand { get; }
    public ICommand PickVideoCommand { get; }
    public ICommand AddVideoUrlCommand { get; }
    public ICommand PlayVideoCommand { get; }

    public CandidateProfileDetailViewModel(
        ICandidateProfileApiClient apiClient,
        IAuthService authService,
        INotificationCenterService notificationCenter)
    {
        _apiClient = apiClient;
        _authService = authService;
        _notificationCenter = notificationCenter;

        EditCommand = new Command(async () => await NavigateToEditAsync());
        OpenWebsiteCommand = new Command(async () => await OpenWebsiteAsync());
        ApplyVerificationCommand = new Command(async () => await NavigateToVerificationAsync());
        ApproveVerificationCommand = new Command(async () => await ReviewVerificationAsync(true));
        RejectVerificationCommand = new Command(async () => await ReviewVerificationAsync(false));
        RecordVideoCommand = new Command(async () => await CaptureAndUploadVideoAsync());
        PickVideoCommand = new Command(async () => await PickAndUploadVideoAsync());
        AddVideoUrlCommand = new Command(async () => await AddVideoUrlAsync());
        PlayVideoCommand = new Command<Video>(async (v) => await PlayVideoAsync(v));
    }

    public async Task RefreshAsync()
    {
        await _refreshLock.WaitAsync();
        try
        {
            IsLoggedIn = await _authService.IsLoggedInAsync();
            IsReviewer = await _authService.IsReviewerAsync();
            _currentUsername = IsLoggedIn ? await _authService.GetUsernameAsync() : null;
            if (ProfileId > 0)
            {
                await LoadProfileAsync(ProfileId);
            }
            else
            {
                NotifyProfileChanged();
            }
        }
        finally
        {
            _refreshLock.Release();
        }
    }

    public async Task LoadProfileAsync(int id)
    {
        if (id <= 0) return;

        IsBusy = true;
        ErrorMessage = null;

        try
        {
            var result = await _apiClient.GetProfileAsync(id);
            if (result.IsSuccess && result.Value != null)
            {
                _profile = result.Value;
                NotifyProfileChanged();
            }
            else if (result.IsNotFound)
            {
                ErrorMessage = "That candidate profile no longer exists.";
            }
            else
            {
                ErrorMessage = result.ErrorMessage;
            }
        }
        catch (Exception ex)
        {
            ErrorMessage = $"Could not load candidate profile: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void NotifyProfileChanged()
    {
        OnPropertyChanged(nameof(Profile));
        OnPropertyChanged(nameof(IsVerified));
        OnPropertyChanged(nameof(IsOwner));
        OnPropertyChanged(nameof(IsClaimedByOther));
        OnPropertyChanged(nameof(CanEditProfile));
        OnPropertyChanged(nameof(CanManageVideos));
        OnPropertyChanged(nameof(CanApplyVerification));
        OnPropertyChanged(nameof(ShowEditLockedNotice));
        OnPropertyChanged(nameof(ShowVideosLockedNotice));
        OnPropertyChanged(nameof(VideosLockedMessage));
        OnPropertyChanged(nameof(ShowReviewerPanel));
        OnPropertyChanged(nameof(CanApprove));
        OnPropertyChanged(nameof(HasWebsite));
        OnPropertyChanged(nameof(HasVideos));
        OnPropertyChanged(nameof(HasNoVideos));
        OnPropertyChanged(nameof(HasVerificationDetails));
    }

    private async Task NavigateToEditAsync()
    {
        if (Profile == null || Shell.Current == null) return;
        if (!CanEditProfile)
        {
            ErrorMessage = IsClaimedByOther
                ? "You can only edit the candidate profile you have verified as."
                : "Candidates cannot edit their profile until verification is approved.";
            return;
        }
        await Shell.Current.GoToAsync($"CandidateProfileEditPage?id={Profile.Id}");
    }

    private async Task NavigateToVerificationAsync()
    {
        if (Profile == null || Shell.Current == null) return;

        if (!await _authService.IsLoggedInAsync())
        {
            await SendToLoginAsync("Please log in to submit candidate verification.");
            return;
        }

        await Shell.Current.GoToAsync($"CandidateVerificationPage?id={Profile.Id}");
    }

    private async Task ReviewVerificationAsync(bool approve)
    {
        if (Profile == null || IsBusy) return;

        if (!approve && string.IsNullOrWhiteSpace(ReviewNotes))
        {
            ErrorMessage = "Please enter a rejection reason in Review Notes before rejecting.";
            return;
        }

        IsBusy = true;
        ErrorMessage = null;
        StatusMessage = null;

        try
        {
            var result = await _apiClient.ReviewVerificationAsync(Profile.Id, new ReviewVerificationDto
            {
                Approve = approve,
                Notes = string.IsNullOrWhiteSpace(ReviewNotes) ? null : ReviewNotes.Trim()
            });

            if (result.IsSuccess && result.Value != null)
            {
                _profile = result.Value;
                NotifyProfileChanged();
                ReviewNotes = null;
                StatusMessage = approve
                    ? "Candidate is now verified and unlocked for video uploads."
                    : "Verification request rejected.";
                await _notificationCenter.RefreshAsync(notifyNewOnDevice: true);
            }
            else if (result.IsUnauthorized)
            {
                await SendToLoginAsync("Please log in as a reviewer (instructor) to approve or reject.");
            }
            else
            {
                ErrorMessage = result.ErrorMessage;
            }
        }
        catch (Exception ex)
        {
            ErrorMessage = $"Could not submit verification review: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task CaptureAndUploadVideoAsync()
    {
        if (!await EnsureVerifiedAndAuthenticatedAsync("record a video")) return;

        if (!MediaPicker.Default.IsCaptureSupported)
        {
            if (Shell.Current != null)
            {
                await Shell.Current.DisplayAlertAsync(
                    "Camera Unavailable",
                    "Video capture is not supported on this device. Use 'Choose Video File' or 'Save Video URL' instead.",
                    "OK");
            }
            return;
        }

        var camStatus = await Permissions.CheckStatusAsync<Permissions.Camera>();
        if (camStatus != PermissionStatus.Granted)
        {
            camStatus = await Permissions.RequestAsync<Permissions.Camera>();
        }

        var micStatus = await Permissions.CheckStatusAsync<Permissions.Microphone>();
        if (micStatus != PermissionStatus.Granted)
        {
            micStatus = await Permissions.RequestAsync<Permissions.Microphone>();
        }

        if (camStatus != PermissionStatus.Granted || micStatus != PermissionStatus.Granted)
        {
            ErrorMessage = "Camera and microphone permissions are required to record a video.";
            return;
        }

        FileResult? captured;
        try
        {
            captured = await MediaPicker.Default.CaptureVideoAsync(new MediaPickerOptions
            {
                Title = "Record Campaign Video"
            });
        }
        catch (Exception ex)
        {
            ErrorMessage = $"Could not open camera: {ex.Message}";
            return;
        }

        if (captured == null) return;
        await UploadPickedFileAsync(captured);
    }

    private async Task PickAndUploadVideoAsync()
    {
        if (!await EnsureVerifiedAndAuthenticatedAsync("upload a video")) return;

        FileResult? picked;
        try
        {
            var results = await MediaPicker.Default.PickVideosAsync(new MediaPickerOptions
            {
                Title = "Select Campaign Video",
                SelectionLimit = 1
            });
            picked = results?.FirstOrDefault();
        }
        catch (Exception ex)
        {
            ErrorMessage = $"Could not pick video: {ex.Message}";
            return;
        }

        if (picked == null) return;
        await UploadPickedFileAsync(picked);
    }

    private async Task UploadPickedFileAsync(FileResult fileResult)
    {
        if (Profile == null) return;

        var title = VideoTitle?.Trim();
        if (string.IsNullOrWhiteSpace(title) && Shell.Current != null)
        {
            title = await Shell.Current.DisplayPromptAsync(
                "Video Title",
                "Enter a title for this campaign video:",
                "Upload",
                "Cancel",
                placeholder: "e.g. Campaign Introduction");
            if (title == null) return;
        }

        if (string.IsNullOrWhiteSpace(title))
        {
            title = $"Campaign Video ({DateTime.Now:MMM dd})";
        }

        IsBusy = true;
        ErrorMessage = null;
        StatusMessage = null;
        var tempPath = Path.Combine(FileSystem.CacheDirectory, $"{Guid.NewGuid():N}_{Path.GetFileName(fileResult.FileName)}");

        try
        {
            await using (var src = await fileResult.OpenReadAsync())
            await using (var dst = File.Create(tempPath))
            {
                await src.CopyToAsync(dst);
            }

            var result = await _apiClient.UploadVideoAsync(Profile.Id, title.Trim(), tempPath);
            if (result.IsSuccess)
            {
                VideoTitle = string.Empty;
                StatusMessage = "Video uploaded and published to your profile.";
                await LoadProfileAsync(Profile.Id);
            }
            else if (result.IsUnauthorized)
            {
                await SendToLoginAsync("Please log in to upload videos.");
            }
            else
            {
                ErrorMessage = result.ErrorMessage;
            }
        }
        catch (Exception ex)
        {
            ErrorMessage = $"Failed to upload video: {ex.Message}";
        }
        finally
        {
            try
            {
                if (File.Exists(tempPath)) File.Delete(tempPath);
            }
            catch
            {
                // Ignore temp cleanup failure
            }
            IsBusy = false;
        }
    }

    private async Task AddVideoUrlAsync()
    {
        if (!await EnsureVerifiedAndAuthenticatedAsync("add a video")) return;
        if (Profile == null) return;

        if (string.IsNullOrWhiteSpace(VideoTitle))
        {
            ErrorMessage = "Please enter a video title.";
            return;
        }

        if (string.IsNullOrWhiteSpace(VideoUrl) || !Uri.TryCreate(VideoUrl.Trim(), UriKind.Absolute, out _))
        {
            ErrorMessage = "Please enter a valid absolute video URL (e.g. https://...).";
            return;
        }

        IsBusy = true;
        ErrorMessage = null;
        StatusMessage = null;

        try
        {
            var result = await _apiClient.AddVideoUrlAsync(Profile.Id, new SaveVideoDto
            {
                Title = VideoTitle.Trim(),
                VideoUrl = VideoUrl.Trim()
            });

            if (result.IsSuccess)
            {
                VideoTitle = string.Empty;
                VideoUrl = string.Empty;
                StatusMessage = "Video URL added to your profile.";
                await LoadProfileAsync(Profile.Id);
            }
            else if (result.IsUnauthorized)
            {
                await SendToLoginAsync("Please log in to add videos.");
            }
            else
            {
                ErrorMessage = result.ErrorMessage;
            }
        }
        catch (Exception ex)
        {
            ErrorMessage = $"Could not add video URL: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task<bool> EnsureVerifiedAndAuthenticatedAsync(string actionLabel)
    {
        if (Profile == null) return false;

        if (!await _authService.IsLoggedInAsync())
        {
            await SendToLoginAsync($"Please log in to {actionLabel}.");
            return false;
        }

        if (!Profile.IsVerified)
        {
            ErrorMessage = "Only verified candidates can record or add videos. Complete verification first.";
            return false;
        }

        if (!IsReviewer && !IsOwner)
        {
            ErrorMessage = "You can only record or add videos to the candidate profile you have verified as.";
            return false;
        }

        return true;
    }

    private async Task PlayVideoAsync(Video? video)
    {
        if (video == null || string.IsNullOrWhiteSpace(video.VideoUrl) || Shell.Current == null) return;

        var playlist = Profile?.Videos ?? new List<Video> { video };
        var index = playlist.IndexOf(video);
        if (index < 0) index = 0;

        await Shell.Current.GoToAsync(nameof(Views.VideoPlayerPage), new Dictionary<string, object>
        {
            ["playlist"] = playlist,
            ["index"] = index,
            ["candidateName"] = Profile?.Name ?? "Candidate",
            ["isVerified"] = Profile?.IsVerified ?? false,
            ["photoUrl"] = string.Empty
        });
    }

    private async Task OpenWebsiteAsync()
    {
        if (string.IsNullOrWhiteSpace(Profile?.WebsiteUrl)) return;

        try
        {
            var uri = new Uri(Profile.WebsiteUrl);
            await Browser.Default.OpenAsync(uri, BrowserLaunchMode.SystemPreferred);
        }
        catch
        {
            ErrorMessage = "Could not open website URL.";
        }
    }
}
