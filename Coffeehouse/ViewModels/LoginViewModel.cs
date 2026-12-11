using System.Windows.Input;
using Coffeehouse.Services;

namespace Coffeehouse.ViewModels;

/// <summary>
/// View model driving the unified Voter/Candidate Sign-In and Registration page.
/// </summary>
[QueryProperty(nameof(Message), "message")]
public class LoginViewModel : ViewModelBase
{
    private readonly IAuthService _authService;
    private string _username = string.Empty;
    private string _password = string.Empty;
    private string _confirmPassword = string.Empty;
    private string? _message;
    private bool _isRegisterMode;
    private string _selectedRole = "Voter";

    public string Username
    {
        get => _username;
        set { if (_username != value) { _username = value; OnPropertyChanged(); } }
    }

    public string Password
    {
        get => _password;
        set { if (_password != value) { _password = value; OnPropertyChanged(); } }
    }

    public string ConfirmPassword
    {
        get => _confirmPassword;
        set { if (_confirmPassword != value) { _confirmPassword = value; OnPropertyChanged(); } }
    }

    public string? Message
    {
        get => _message;
        set { if (_message != value) { _message = value; OnPropertyChanged(); OnPropertyChanged(nameof(HasMessage)); } }
    }

    public bool HasMessage => !string.IsNullOrWhiteSpace(_message);

    public bool IsRegisterMode
    {
        get => _isRegisterMode;
        set
        {
            if (_isRegisterMode != value)
            {
                _isRegisterMode = value;
                ErrorMessage = null;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsLoginMode));
                OnPropertyChanged(nameof(SubmitButtonText));
                OnPropertyChanged(nameof(HeadingText));
                OnPropertyChanged(nameof(SubtitleText));
            }
        }
    }

    public bool IsLoginMode => !IsRegisterMode;

    public string SelectedRole
    {
        get => _selectedRole;
        set
        {
            if (_selectedRole != value)
            {
                _selectedRole = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsVoterRole));
                OnPropertyChanged(nameof(IsCandidateRole));
            }
        }
    }

    public bool IsVoterRole => string.Equals(SelectedRole, "Voter", StringComparison.OrdinalIgnoreCase);
    public bool IsCandidateRole => string.Equals(SelectedRole, "Candidate", StringComparison.OrdinalIgnoreCase);

    public string HeadingText => IsRegisterMode ? "Create Account" : "Sign In";
    public string SubtitleText => IsRegisterMode
        ? "Create a Voter or Candidate account."
        : "Sign in as a Voter, Candidate, or Reviewer.";
    public string SubmitButtonText => IsRegisterMode ? $"Create {SelectedRole} Account" : "Log In";

    public ICommand SubmitCommand { get; }
    public ICommand SwitchToLoginCommand { get; }
    public ICommand SwitchToRegisterCommand { get; }
    public ICommand SelectVoterRoleCommand { get; }
    public ICommand SelectCandidateRoleCommand { get; }

    public LoginViewModel(IAuthService authService)
    {
        _authService = authService;

        SubmitCommand = new Command(async () => await ExecuteSubmitAsync(), () => IsNotBusy);
        SwitchToLoginCommand = new Command(() => IsRegisterMode = false);
        SwitchToRegisterCommand = new Command(() =>
        {
            IsRegisterMode = true;
            Username = string.Empty;
            Password = string.Empty;
            ConfirmPassword = string.Empty;
        });
        SelectVoterRoleCommand = new Command(() =>
        {
            SelectedRole = "Voter";
            OnPropertyChanged(nameof(SubmitButtonText));
        });
        SelectCandidateRoleCommand = new Command(() =>
        {
            SelectedRole = "Candidate";
            OnPropertyChanged(nameof(SubmitButtonText));
        });
    }

    private async Task ExecuteSubmitAsync()
    {
        if (IsBusy) return;

        if (string.IsNullOrWhiteSpace(Username) || string.IsNullOrWhiteSpace(Password))
        {
            ErrorMessage = "Username and password are required.";
            return;
        }

        if (IsRegisterMode)
        {
            if (Username.Trim().Length < 3)
            {
                ErrorMessage = "Username must be at least 3 characters.";
                return;
            }
            if (Password.Length < 6)
            {
                ErrorMessage = "Password must be at least 6 characters.";
                return;
            }
            if (!string.Equals(Password, ConfirmPassword, StringComparison.Ordinal))
            {
                ErrorMessage = "Passwords do not match.";
                return;
            }
        }

        IsBusy = true;
        ErrorMessage = null;
        ((Command)SubmitCommand).ChangeCanExecute();

        try
        {
            var result = IsRegisterMode
                ? await _authService.RegisterAsync(Username.Trim(), Password, SelectedRole)
                : await _authService.LoginAsync(Username.Trim(), Password);

            if (result.IsSuccess)
            {
                Password = string.Empty;
                ConfirmPassword = string.Empty;
                if (Shell.Current != null)
                {
                    await Shell.Current.GoToAsync("..");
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
            ((Command)SubmitCommand).ChangeCanExecute();
        }
    }
}
