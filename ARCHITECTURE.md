# Coffeehouse Architecture

Coffeehouse is a cross-platform **.NET MAUI** civic engagement application paired with an **ASP.NET Core Web API** (`Coffeehouse.Api`) and an automated **xUnit** unit/integration test suite (`Coffeehouse.Api.Tests`).

---

## 1. Solution Structure

```text
Coffeehouse.slnx
├── Coffeehouse/                 # .NET 10 MAUI client (Android & Windows)
│   ├── Models/                  # Client DTOs, election/ballot models, ApiResult wrappers
│   ├── Services/                # HttpClient wrappers, AuthTokenHandler, SecureTokenStore
│   ├── ViewModels/              # MVVM ViewModels (INotifyPropertyChanged + ICommand)
│   ├── Views/                   # XAML pages (Address, Voter Profile, Ballot, TikTok Videos)
│   ├── Converters/              # XAML value converters
│   └── Platforms/               # Android (network security/manifests) & Windows hosts
├── Coffeehouse.Api/             # .NET 10 ASP.NET Core Web API
│   ├── Authentication/          # DemoUserStore, JwtTokenService, LoginRateLimiter
│   ├── Configuration/           # AuthenticationOptions, DataSourceOptions
│   ├── Controllers/             # REST endpoints (Auth, VoterProfile, Address, Civic, CandidateProfiles, Favorites)
│   ├── Data/                    # AppDbContext, EF Migrations, SeedData, State Seeders, JsonStoreState
│   ├── DTOs/                    # Request/Response payloads with DataAnnotations validation
│   ├── Infrastructure/          # GlobalExceptionHandler (RFC 7807 ProblemDetails)
│   ├── Models/                  # EF Core & domain entities
│   ├── Repositories/            # SQL Server & JSON storage implementations
│   ├── Services/                # Business logic, ownership/verification rules, mappers
│   ├── Setup/                   # DevelopmentBootstrap, Docker/SQL/Auth/Reset CLI helpers
│   └── wwwroot/videos/          # Static-hosted campaign video uploads (.mp4/.mov/.m4v/.webm)
└── Coffeehouse.Api.Tests/       # .NET 10 xUnit test suite
    ├── Unit/                    # Service, Auth/JWT, RateLimiter, Mapper, JsonStore & Bootstrap tests
    └── Integration/             # WebApplicationFactory<Program> end-to-end API tests
```

---

## 2. System Component Diagram

```mermaid
flowchart LR
    subgraph MAUI["Coffeehouse (.NET MAUI Client)"]
        Views["Views (XAML Pages)"]
        VMs["ViewModels (MVVM)"]
        ApiClients["ApiService / AuthService / CandidateProfileApiClient"]
        Handlers["AuthTokenHandler + DevCertificateHandler"]
        TokenStore["SecureTokenStore"]
    end

    subgraph API["Coffeehouse.Api (ASP.NET Core :5032)"]
        AuthCtrl["AuthController"]
        VoterCtrl["VoterProfileController & AddressController"]
        CivicCtrl["CivicController / Elections / Contests / Favorites"]
        CandCtrl["CandidateProfilesController"]
        StaticFiles["StaticFiles (/videos)"]
        Services["Business Services & Auth Policies"]
        SqlRepos["SQL Repositories (EF Core)"]
        JsonRepo["JsonCandidateProfileRepository"]
    end

    subgraph Storage["Persistence & External APIs"]
        SQL["SQL Server 2022 (Docker 127.0.0.1:14333)"]
        JSON["Local JSON Stores (CandidateProfiles.json / RegisteredUsers.json)"]
        VideoDisk["wwwroot/videos/*.mp4"]
        ExtApis["Geocodio + FEC APIs"]
    end

    Views --> VMs --> ApiClients --> Handlers
    Handlers <--> TokenStore
    Handlers -->|HTTP + Bearer JWT| API

    AuthCtrl --> Services
    VoterCtrl --> Services --> SqlRepos
    CivicCtrl --> SqlRepos
    CivicCtrl --> ExtApis
    CandCtrl --> Services
    Services --> SqlRepos
    Services --> JsonRepo
    CandCtrl -->|Multipart Upload| VideoDisk
    StaticFiles --> VideoDisk
    SqlRepos --> SQL
    JsonRepo --> JSON
```

---

## 3. Authentication & Authorization Model

### Roles & Registration
- **Roles:** `Voter`, `Candidate`, `Reviewer`
- **Self-Registration (`POST /api/auth/register`):** Users may register only as `Voter` or `Candidate`. Attempts to self-register as `Reviewer` or reuse an existing username (case-insensitive) return `400 Bad Request`.
- **Registered Users Persistence:** Self-registered accounts are salted/hashed with `PasswordHasher<DemoUser>` and stored by `DemoUserStore` in `Data/RegisteredUsers.json`.
- **Rate Limiting:** `LoginRateLimiter` limits `/api/auth/login` and `/api/auth/register` to **5 attempts per 1-minute sliding window** per remote IP, returning `429 Too Many Requests` with `Retry-After: 60`.
- **JWT Claims (`JwtTokenService`):** Tokens carry `sub`, `name`, `ClaimTypes.Name`, `ClaimTypes.Role`, `jti`, and `iat`, signed with HMAC-SHA256 (`Authentication:SigningKey`).

### Authorization Policies
| Policy | Required Role(s) | Applied Endpoints |
|---|---|---|
| `[Authorize]` | Any signed-in role (`Voter`, `Candidate`, `Reviewer`) | `/api/auth/me`, `/api/voterprofile`, `/api/voterprofile/address` |
| `CandidateProfileWrite` | `Candidate`, `Reviewer` | `POST/PUT/DELETE /api/candidateprofiles`, verification requests, video URL & video uploads |
| `CandidateProfileReview` | `Reviewer` | `POST /api/candidateprofiles/{id}/verify` |

---

## 4. Candidate Verification & Campaign Video Lifecycle

To protect voters from impersonation, candidate profile editing and campaign video publishing are strictly gated behind **both** ownership and verification status (`VerificationStatuses`: `Unverified`, `Pending`, `Verified`, `Rejected`).

```mermaid
stateDiagram-v2
    [*] --> Unverified: Candidate creates profile (POST /api/candidateprofiles)
    Unverified --> Pending: Owner/Reviewer submits email + filing ID (/verification-request)
    Pending --> Verified: Reviewer approves (/verify, Approve=true)
    Pending --> Rejected: Reviewer rejects (/verify, Approve=false)
    Rejected --> Pending: Owner resubmits credentials
    Verified --> Verified: Verified owner or Reviewer can PUT profile & upload videos
```

### Server Enforcement Rules (`CandidateProfileService`)
1. **Owner Assignment:** Creating a profile sets `OwnerUsername` from the JWT `ClaimTypes.Name`, sets `IsVerified = false`, and `VerificationStatus = "Unverified"`.
2. **Duplicate Claim Guard:** Creating a duplicate `(Name, OcdId)` profile returns `409 Conflict` if it is already verified or owned by another user.
3. **Edit & Media Guard:** `UpdateAsync`, `AddVideoAsync`, and multipart `/videos/upload` check:
   - Caller is `Reviewer` **OR** `profile.OwnerUsername == callerUsername` (else `403 Forbidden`).
   - `profile.IsVerified == true` (unless caller is `Reviewer`; else `403 Forbidden`).
4. **Media Serving:** Uploaded clips (`.mp4`, `.mov`, `.m4v`, `.webm`, `.mkv`, up to 100 MB) are written to `wwwroot/videos/{guid}{ext}` and served via ASP.NET Core `StaticFileMiddleware` with explicit video MIME mappings. `ApiSettings.ResolveUrl()` expands `/videos/...` against the active platform base URL for playback in `VideoPlayerPage`.

---

## 5. Voter Profile & Per-User Address Scoping

```mermaid
sequenceDiagram
    participant App as MAUI Client
    participant AddrCtrl as AddressController / VoterProfileController
    participant Svc as AddressService
    participant DB as SqlAddressRepository (UserAddress)

    App->>AddrCtrl: GET /api/voterprofile (Bearer alice)
    AddrCtrl->>Svc: GetAddressAsync("alice")
    Svc->>DB: Query UserAddresses WHERE Username == "alice"
    DB-->>App: VoterProfileDto { Username, Role, Address }

    App->>AddrCtrl: PUT /api/voterprofile/address (Bearer alice)
    AddrCtrl->>Svc: SaveAddressAsync(dto, "alice")
    Svc->>DB: Upsert UserAddress row scoped to "alice"
    DB-->>App: AddressResponseDto
```

- Authenticated requests scope `UserAddress.Username` to the caller's `ClaimTypes.Name`.
- Anonymous requests to `/api/address` scope to `Username == null`, preserving quick guest lookups without overwriting signed-in voter records.

---

## 6. MAUI Client Navigation & Platform Behavior

### Top-Level Tabs (`AppShell.xaml`)
1. **Address (`AddressPage`)**: Address entry with autocomplete, persistent profile icon button (navigates to `VoterProfilePage` when signed in or `LoginPage` when logged out), and saved ballot lookup.
2. **Elections (`ElectionsPage`)**: Browse upcoming statewide elections and jump to local/state ballots.
3. **Ballot (`BallotPage`)**: Contests and candidates matched to the active address. Clicking a candidate opens `CandidateDetailPage` (including TikTok-style campaign videos).
4. **Favorites (`VotingListPage`)**: User's saved voting list across contests with details navigation (`VotingListDetailsPage`).

### Registered Push Routes (`AppShell.xaml.cs`)
- `LoginPage` — Combined Login / Registration mode with Voter/Candidate selector
- `VoterProfilePage` — Signed-in account overview, saved address editor, candidate portal button (for `Candidate`/`Reviewer`), and sign out
- `CandidateProfilesListPage`, `CandidateProfileDetailPage`, `CandidateProfileEditPage`, `CandidateVerificationPage`
- `CandidateDetailPage`, `VotingListDetailsPage`, `VideoPlayerPage`, `NotificationsPage`

### Platform Networking Notes (`ApiSettings.cs`)
- **Windows:** `http://localhost:5032/`
- **Android Emulator:** `http://10.0.2.2:5032/`
- **Android Physical Device:** `http://localhost:5032/` (used alongside `adb reverse tcp:5032 tcp:5032`)
- **Android Cleartext Traffic:** Enabled via `Platforms/Android/Resources/xml/network_security_config.xml` for local development HTTP (`5032`).

---

## 7. Automated Testing (`Coffeehouse.Api.Tests`)

- **Unit Tests (`Unit/`):**
  - `CandidateProfileServiceTests` — Owner assignment, duplicate protection, unverified/non-owner `403`, verification request/review workflow, video gating, and deletion disabled (`Forbidden`)
  - `NotificationServiceTests` — State-scoped upcoming election alerts, favorited/ballot verified candidate alerts, verification decision alerts, and read tracking
  - `DemoUserStoreTests` — Voter/Candidate registration, Reviewer self-registration block, duplicate username check, role mapping
  - `JwtTokenServiceAndRateLimiterTests` — Token claims/signing and sliding-window IP throttling
  - `AddressAndFavoritesServiceTests` — Per-user address persistence and favorites mapping
  - `JsonStoreStateTests` — File-locked JSON CRUD, verification transitions, video attachment
  - `DevelopmentBootstrapTests` — `.env` parsing, SA password complexity, Docker SQL connection string formatting
- **Integration Tests (`Integration/`):**
  - `CoffeehouseWebApplicationFactory` hosts `Program` in-memory with `DataSource:Provider=Json`, isolated temporary JSON/user files, automatic test video cleanup, and in-memory doubles for `IAddressRepository` & `IFavoritesRepository`.
  - `AuthAndVoterProfileIntegrationTests` covers registration, duplicate/Reviewer rejection, `[Authorize]` checks, anonymous `/api/address`, and per-user `/api/voterprofile`.
  - `CandidateVerificationAndVideoIntegrationTests` exercises the full cross-role flow: Voter create block (`403`) → Candidate create (`201`) → unverified edit/video block (`403`) → verification request (`Pending`) → self-approve block (`403`) → Reviewer approval (`Verified`) → verified owner edit (`204`) → cross-candidate block (`403`) → multipart `.mp4` upload (`200`) → static `/videos/` streaming (`200 video/mp4`).
