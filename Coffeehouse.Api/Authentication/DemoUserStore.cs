using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Coffeehouse.Api.Authentication;

/// <summary>
/// Thread-safe user store combining configured seed accounts with self-registered Voter and Candidate accounts persisted to JSON.
/// </summary>
public class DemoUserStore
{
    private readonly PasswordHasher<DemoUser> _passwordHasher;
    private readonly Dictionary<string, DemoUser> _users;
    private readonly string? _registeredUsersFilePath;
    private readonly object _sync = new();
    private readonly JsonSerializerOptions _jsonOptions = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };

    /// <summary>
    /// Initializes a new instance of <see cref="DemoUserStore"/>.
    /// </summary>
    /// <param name="passwordHasher">Password hasher used to hash and verify passwords.</param>
    /// <param name="options">Configured seed user entries.</param>
    /// <param name="environment">Optional host environment used to persist registered users under <c>Data/RegisteredUsers.json</c>.</param>
    public DemoUserStore(
        PasswordHasher<DemoUser> passwordHasher,
        IOptions<DemoUserStoreOptions> options,
        IHostEnvironment? environment = null)
    {
        _passwordHasher = passwordHasher;
        _users = options.Value.Users?.ToDictionary(
            u => u.Username,
            u => u.ToUser(),
            StringComparer.OrdinalIgnoreCase)
            ?? new(StringComparer.OrdinalIgnoreCase);

        if (environment != null)
        {
            _registeredUsersFilePath = Path.Combine(environment.ContentRootPath, "Data", "RegisteredUsers.json");
            LoadRegisteredUsers();
        }
    }

    /// <summary>
    /// Looks up a user account by username (case-insensitive).
    /// </summary>
    public bool TryGetUser(string username, out DemoUser user)
    {
        lock (_sync)
        {
            return _users.TryGetValue(username, out user!);
        }
    }

    /// <summary>
    /// Verifies a plaintext password against a user's stored password hash.
    /// </summary>
    public PasswordVerificationResult VerifyPassword(DemoUser user, string password)
    {
        return _passwordHasher.VerifyHashedPassword(user, user.PasswordHash, password);
    }

    /// <summary>
    /// Attempts to register a new <c>Voter</c> or <c>Candidate</c> account, rejecting duplicate usernames and elevated roles.
    /// </summary>
    public bool TryRegisterUser(string username, string password, string role, out DemoUser? createdUser, out string? error)
    {
        createdUser = null;
        error = null;

        var normalizedUsername = username.Trim();
        var normalizedRole = role.Trim();

        if (string.IsNullOrWhiteSpace(normalizedUsername) || normalizedUsername.Length < 3)
        {
            error = "Username must be at least 3 characters.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(password) || password.Length < 6)
        {
            error = "Password must be at least 6 characters.";
            return false;
        }

        string canonicalRole;
        if (normalizedRole.Equals("Voter", StringComparison.OrdinalIgnoreCase))
        {
            canonicalRole = "Voter";
        }
        else if (normalizedRole.Equals("Candidate", StringComparison.OrdinalIgnoreCase))
        {
            canonicalRole = "Candidate";
        }
        else
        {
            error = "Account type must be Voter or Candidate.";
            return false;
        }

        lock (_sync)
        {
            if (_users.ContainsKey(normalizedUsername))
            {
                error = $"Username '{normalizedUsername}' is already taken.";
                return false;
            }

            var temp = new DemoUser
            {
                Id = Guid.NewGuid(),
                Username = normalizedUsername,
                PasswordHash = string.Empty,
                Role = canonicalRole
            };

            createdUser = new DemoUser
            {
                Id = temp.Id,
                Username = temp.Username,
                Role = temp.Role,
                PasswordHash = _passwordHasher.HashPassword(temp, password)
            };

            _users[normalizedUsername] = createdUser;
            PersistRegisteredUser(createdUser);
            return true;
        }
    }

    private void LoadRegisteredUsers()
    {
        if (string.IsNullOrEmpty(_registeredUsersFilePath) || !File.Exists(_registeredUsersFilePath))
        {
            return;
        }

        try
        {
            var json = File.ReadAllText(_registeredUsersFilePath);
            var entries = JsonSerializer.Deserialize<List<DemoUserEntry>>(json, _jsonOptions);
            if (entries == null) return;

            foreach (var entry in entries)
            {
                if (!string.IsNullOrWhiteSpace(entry.Username) && !_users.ContainsKey(entry.Username))
                {
                    _users[entry.Username] = entry.ToUser();
                }
            }
        }
        catch
        {
            // Ignore malformed local user file
        }
    }

    private void PersistRegisteredUser(DemoUser user)
    {
        if (string.IsNullOrEmpty(_registeredUsersFilePath)) return;

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_registeredUsersFilePath)!);
            var entries = new List<DemoUserEntry>();
            if (File.Exists(_registeredUsersFilePath))
            {
                var existingJson = File.ReadAllText(_registeredUsersFilePath);
                entries = JsonSerializer.Deserialize<List<DemoUserEntry>>(existingJson, _jsonOptions) ?? new();
            }

            entries.Add(new DemoUserEntry
            {
                Id = user.Id,
                Username = user.Username,
                PasswordHash = user.PasswordHash,
                Role = user.Role
            });

            File.WriteAllText(_registeredUsersFilePath, JsonSerializer.Serialize(entries, _jsonOptions));
        }
        catch
        {
            // Best-effort persistence
        }
    }
}

public class DemoUserStoreOptions
{
    public List<DemoUserEntry>? Users { get; set; }
}

public class DemoUserEntry
{
    public required Guid Id { get; set; }
    public required string Username { get; set; }
    public required string PasswordHash { get; set; }
    public string? Role { get; set; }

    public DemoUser ToUser() => new()
    {
        Id = Id,
        Username = Username,
        PasswordHash = PasswordHash,
        Role = !string.IsNullOrWhiteSpace(Role)
            ? Role
            : (Username.Equals("instructor", StringComparison.OrdinalIgnoreCase)
                ? "Reviewer"
                : (Username.Equals("voter", StringComparison.OrdinalIgnoreCase) ? "Voter" : "Candidate")),
    };
}
