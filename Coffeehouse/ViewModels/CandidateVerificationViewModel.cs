using System.Windows.Input;
using Coffeehouse.Models;
using Coffeehouse.Services;

namespace Coffeehouse.ViewModels;

/// <summary>
/// View model allowing a candidate to submit official campaign email and filing credentials for reviewer approval.
/// </summary>
[QueryProperty(nameof(ProfileId), "id")]
public class CandidateVerificationViewModel : ViewModelBase
{
    private readonly ICandidateProfileApiClient _apiClient;
    private int _profileId;
    private CandidateProfileDisplay? _profile;
    private string _verificationEmail = string.Empty;
    private string _verificationFilingId = string.Empty;
    private string? _verificationNotes;
    private string? _emailError;
    private string? _filingIdError;
    private string? _generalError;

    public int ProfileId
    {
        get => _profileId;
        set
        {
            _profileId = value;
            OnPropertyChanged();
            if (value > 0)
            {
                _ = LoadProfileAsync(value);
            }
        }
    }

    public CandidateProfileDisplay? Profile
    {
        get => _profile;
        set { if (_profile != value) { _profile = value; OnPropertyChanged(); } }
    }

    public string VerificationEmail
    {
        get => _verificationEmail;
        set { if (_verificationEmail != value) { _verificationEmail = value; OnPropertyChanged(); EmailError = null; } }
    }

    public string VerificationFilingId
    {
        get => _verificationFilingId;
        set { if (_verificationFilingId != value) { _verificationFilingId = value; OnPropertyChanged(); FilingIdError = null; } }
    }

    public string? VerificationNotes
    {
        get => _verificationNotes;
        set { if (_verificationNotes != value) { _verificationNotes = value; OnPropertyChanged(); } }
    }

    public string? EmailError
    {
        get => _emailError;
        set { if (_emailError != value) { _emailError = value; OnPropertyChanged(); OnPropertyChanged(nameof(HasEmailError)); } }
    }
    public bool HasEmailError => !string.IsNullOrEmpty(_emailError);

    public string? FilingIdError
    {
        get => _filingIdError;
        set { if (_filingIdError != value) { _filingIdError = value; OnPropertyChanged(); OnPropertyChanged(nameof(HasFilingIdError)); } }
    }
    public bool HasFilingIdError => !string.IsNullOrEmpty(_filingIdError);

    public string? GeneralError
    {
        get => _generalError;
        set { if (_generalError != value) { _generalError = value; OnPropertyChanged(); OnPropertyChanged(nameof(HasGeneralError)); } }
    }
    public bool HasGeneralError => !string.IsNullOrEmpty(_generalError);

    public ICommand SubmitCommand { get; }

    public CandidateVerificationViewModel(ICandidateProfileApiClient apiClient)
    {
        _apiClient = apiClient;
        SubmitCommand = new Command(async () => await SubmitAsync(), () => IsNotBusy);
    }

    private async Task LoadProfileAsync(int id)
    {
        IsBusy = true;
        GeneralError = null;

        try
        {
            var result = await _apiClient.GetProfileAsync(id);
            if (result.IsSuccess && result.Value != null)
            {
                Profile = result.Value;
                if (!string.IsNullOrWhiteSpace(result.Value.VerificationEmail))
                {
                    VerificationEmail = result.Value.VerificationEmail;
                }
                if (!string.IsNullOrWhiteSpace(result.Value.VerificationFilingId))
                {
                    VerificationFilingId = result.Value.VerificationFilingId;
                }
            }
            else
            {
                GeneralError = result.ErrorMessage;
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task SubmitAsync()
    {
        if (IsBusy || ProfileId <= 0) return;

        EmailError = null;
        FilingIdError = null;
        GeneralError = null;

        bool hasClientErrors = false;
        if (string.IsNullOrWhiteSpace(VerificationEmail) || !VerificationEmail.Contains('@'))
        {
            EmailError = "Please enter a valid official or campaign email.";
            hasClientErrors = true;
        }

        if (string.IsNullOrWhiteSpace(VerificationFilingId) || VerificationFilingId.Trim().Length < 3)
        {
            FilingIdError = "Filing or candidate ID must be at least 3 characters.";
            hasClientErrors = true;
        }

        if (hasClientErrors) return;

        IsBusy = true;
        ((Command)SubmitCommand).ChangeCanExecute();

        try
        {
            var dto = new RequestVerificationDto
            {
                VerificationEmail = VerificationEmail.Trim(),
                VerificationFilingId = VerificationFilingId.Trim(),
                VerificationNotes = string.IsNullOrWhiteSpace(VerificationNotes) ? null : VerificationNotes.Trim()
            };

            var result = await _apiClient.RequestVerificationAsync(ProfileId, dto);
            if (result.IsSuccess)
            {
                if (Shell.Current != null)
                {
                    await Shell.Current.DisplayAlertAsync(
                        "Verification Submitted",
                        "Your verification request has been submitted and is now pending reviewer approval.",
                        "OK");
                    await Shell.Current.GoToAsync("..");
                }
                return;
            }

            if (result.IsUnauthorized)
            {
                await SendToLoginAsync("Please log in to submit verification.");
                return;
            }

            if (result.Problem?.Errors != null && result.Problem.Errors.Count > 0)
            {
                MapValidationErrors(result.Problem.Errors);
            }
            else
            {
                GeneralError = result.ErrorMessage;
            }
        }
        finally
        {
            IsBusy = false;
            ((Command)SubmitCommand).ChangeCanExecute();
        }
    }

    private void MapValidationErrors(Dictionary<string, string[]> errors)
    {
        var unhandled = new List<string>();
        foreach (var (key, messages) in errors)
        {
            var text = string.Join(" ", messages);
            if (key.Contains("Email", StringComparison.OrdinalIgnoreCase))
            {
                EmailError = text;
            }
            else if (key.Contains("FilingId", StringComparison.OrdinalIgnoreCase))
            {
                FilingIdError = text;
            }
            else
            {
                unhandled.Add($"{key}: {text}");
            }
        }

        if (unhandled.Count > 0)
        {
            GeneralError = string.Join("\n", unhandled);
        }
    }
}
