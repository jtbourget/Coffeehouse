# Coffeehouse

A civic engagement mobile/desktop app (**.NET MAUI**) paired with an **ASP.NET Core Web API** (`Coffeehouse.Api`) that helps voters discover upcoming elections and ballots by address, manage a saved voter profile and voting list, verify campaign candidates, and watch or record TikTok-style campaign videos.

> Looking for system diagrams, authorization policies, state machines, and MAUI navigation details? See [ARCHITECTURE.md](ARCHITECTURE.md).

---

## Key Features

- **Unified Voter & Candidate Sign-In / Registration (`LoginPage`, `AuthController`)**
  - Sign in or self-register as a **Voter** or **Candidate** directly in the app.
  - Seeded accounts (`student` / `instructor`) support Candidate and Reviewer flows; self-registration rejects elevated roles (`Reviewer`).
  - JWT Bearer authentication stored via MAUI `SecureStorage`, rate-limited per IP.
- **Voter Profile & Per-User Addresses (`VoterProfilePage`, `AddressPage`)**
  - Profile icon on the Address screen opens your **Voter Profile** when signed in (or prompts sign-in when logged out).
  - Save and update your registered address with place autocomplete; signed-in addresses are scoped per username in SQL Server (`UserAddress.Username`).
  - Suggestions come from Google Places (`GooglePlacesApiKey`). If Google can't answer, for example because billing is off on the key's Cloud project, the API finds a fully typed address with Geocodio instead, and the app asks for the full address.
- **Elections, Ballots & Voting List (`ElectionsPage`, `BallotPage`, `VotingListPage`)**
  - Works for addresses in all 50 states, DC and the territories: Geocodio finds the districts and the FEC supplies 2028 federal candidates. State and local races come only from official state sources and a hand-checked list; the app doesn't use the Google Civic Information API.
  - Local races and referendums are added one state at a time. In **Wisconsin**, statewide, legislative, county, city, town, village, judicial and school board races and state and local referendums come from the sample ballot MyVote Wisconsin shows for the voter's address, once clerks post it a few weeks before each election; the voter's street, city and ZIP code are sent to MyVote for this. School referendums come from the Department of Public Instruction. In every state with an importer, statewide offices, state legislative races and statewide amendments come from the same official source as local ones where it lists them. In **Minnesota**, state and local races and referendums come from the Secretary of State's election files, once the state posts them for an election. Minnesota's wards and districts come from a precinct map included with the API; a race is left out when an address is too close to a boundary to be sure. Run `python DataSourcesScripts/update_minnesota_areas.py` before each election to refresh the map. In **North Carolina**, state, city, county and school board races and state and local referendums come from the State Board of Elections' candidate and referendum lists. Wards and districts come from its precinct map and past ballots, and unclear ones are left out. Run `python DataSourcesScripts/update_north_carolina_areas.py` after each primary and general election, because districts and voting rules change often. In **Washington**, statewide, Supreme Court and legislative races, races for counties, cities, school boards and special districts such as fire, hospital and port, plus state and local measures, come from the Secretary of State's candidate list and voters' guide. The state's own list of districts in each precinct shows who votes on what. After each primary and general election, download the two files named in `DataSourcesScripts/update_washington_areas.py` and run it. In **Virginia**, statewide and General Assembly races, county, city, town and school board races and referendums come from the Department of Elections' local candidate and referendum lists. Districts come from its precinct map, and past official results show which districts each precinct votes in. Wards of towns aren't on the map, so those races are left out. Run `python DataSourcesScripts/update_virginia_areas.py` after each November election. In **Connecticut**, statewide and General Assembly races, town races, special elections, and state and town ballot questions come from the Secretary of the State's election site, where each town enters its own ballot. Voters are matched to their town by its census code. Wards and council districts aren't on any map, so those races are left out. Run `python DataSourcesScripts/update_connecticut_towns.py` if the Census Bureau changes the town codes. In **Delaware**, statewide and General Assembly races, county races, City of Wilmington races, school board elections and school referendums come from the Department of Elections' candidate lists and referendum pages. Counties, council districts, school districts and Wilmington's council districts come from the state's FirstMap boundary maps, checked against past results by election district. School referendum questions are only posted as images of the sample ballot, so the app links to it. Run `python DataSourcesScripts/update_delaware_areas.py` after each redistricting and each primary and general election. In **Hawaii**, Governor, Lieutenant Governor, Legislature, Office of Hawaiian Affairs, and county mayor, prosecuting attorney and council races come from the Office of Elections' candidate report. Voters are matched to their county by Geocodio, and in Honolulu and Hawaii County to their council district by the state GIS program's maps; Maui and Kauai elect their councils county-wide. Run `python DataSourcesScripts/update_hawaii_areas.py` after the counties redraw their districts. In **South Carolina**, statewide offices such as Governor, state House and Senate, county offices, county council, solicitor, school board, and town mayor and council races, plus statewide amendments and county, town and school district questions, come from the Election Commission's candidate tracking site. Council districts, towns, school districts and school board seats come from the state's statewide boundary maps, and an address near a boundary gets no district race. Fire, water and other special purpose districts have no map, so those races are left out. Run `python DataSourcesScripts/update_south_carolina_areas.py` after redistricting and before each November's town elections. In **Oklahoma**, school board, city and town races and school, city, town and county propositions come from the State Election Board's list of elections, which names every contested race and its candidates. Wards and school board zones come from the University of Oklahoma's maps, made with the Election Board; propositions link to the OK Voter Portal for their wording. Run `python DataSourcesScripts/update_oklahoma_areas.py` after cities and school districts redraw their wards. In **West Virginia**, statewide, appeals court and Legislature races, county commission, board of education, magistrate, conservation district supervisor and other county races come from the Secretary of State's candidate listing. County races are all elected county-wide, so voters are matched by the county Geocodio gives with every address. City races are left out, because the listing doesn't say which town or ward they are for. Each other state needs its own importer or a paid provider.
  - Candidate photos are matched by FEC candidate ID in `Coffeehouse.Api/BallotData/CandidatePhotos.json`, with credits. Run `python DataSourcesScripts/update_congress_photos.py` after members of Congress change.
  - Statewide races and referendums known further ahead are listed, with sources, in `Coffeehouse.Api/BallotData/VerifiedBallots.json`. After editing it, run `python ExcelGen/update_ballot_sources.py` to update the source list in `US_Districts_Comprehensive.xlsx`.
  - Primaries: 2028 presidential and congressional primary dates are listed, with sources, in `Coffeehouse.Api/BallotData/Primaries.json`, and filled with FEC filers by party. 2027 state primaries and their declared candidates are in `VerifiedBallots.json`. Recheck both when a state changes its date or a filing deadline passes, then run the Excel script above.
  - Select favorite candidates per contest to build a personal voting list (requires sign-in; each account has its own list).
- **Candidate Verification Workflow (`CandidateVerificationPage`, `CandidateProfilesController`)**
  - Candidate accounts claim a candidate from a ballot (`Unverified`), submit an official campaign email & filing ID (`Pending`), and wait for a `Reviewer` approval (`Verified`) or rejection (`Rejected`).
  - The filing ID is checked against official records when it is submitted: FEC IDs with the FEC, others against the official ballots stored for the candidate's race. Reviewers see what was found, and have a list of requests waiting for review. A reviewer still confirms the campaign email.
  - Only verified profiles show on ballots, and only for the candidate in that race (same name and district, or the FEC ID they were verified with), so a candidate with the same name elsewhere never gets someone else's badge, bio or videos.
  - Only the **profile owner** on a **verified** profile (or a `Reviewer`) can edit profile details or upload campaign videos. Once verified, only a reviewer can change the profile's name or district.
  - The submitted email, filing ID and notes are only shown to the profile's owner and reviewers.
- **TikTok-Style Campaign Videos (`CandidateProfileDetailPage`, `CandidateDetailPage`, `VideoPlayerPage`)**
  - Record videos directly from device camera, pick existing clips from the gallery, or link video URLs.
  - Videos upload to `Coffeehouse.Api/wwwroot/videos/` and stream cleanly into a 9:16 vertical feed and full-screen HTML5 `WebView` player with swipe/next/previous controls and double-tap/button likes.
- **Election & Ballot Notifications (`NotificationsPage`, `NotificationsController`, `NotificationCenterService`)**
  - Alerts users for upcoming elections in their saved state, candidates on their localized ballot (and favorited candidates) who become verified, and verification decisions for signed-in candidates.
  - Provides an **Alerts** bell badge and banner on the Address page, in-app Notifications Center with read/mark-all-read tracking and one-tap deep links, plus native Android system tray notifications (`POST_NOTIFICATIONS`).

---

## Quick Start

### 1. Start the API (`Coffeehouse.Api`)

The API runs on **`http://localhost:5032`** and automatically manages Docker SQL Server in `Development` (`AutoStartDocker: true` in `appsettings.Development.json`).

**First-time setup (if secrets or SQL aren't initialized yet):**
```powershell
dotnet run --project Coffeehouse.Api/Coffeehouse.Api.csproj -- --setup-sql
dotnet run --project Coffeehouse.Api/Coffeehouse.Api.csproj -- --setup-auth
```

**Run the API:**
```powershell
dotnet run --project Coffeehouse.Api/Coffeehouse.Api.csproj --launch-profile http
```

OpenAPI specification (Development): `http://localhost:5032/openapi/v1.json`

### 2. Run the .NET MAUI App (`Coffeehouse`)

**Windows:**
```powershell
dotnet build Coffeehouse/Coffeehouse.csproj -f net10.0-windows10.0.19041.0
dotnet run --project Coffeehouse/Coffeehouse.csproj -f net10.0-windows10.0.19041.0
```

**Android Emulator:**
`ApiSettings` automatically routes emulator traffic to `http://10.0.2.2:5032/`:
```powershell
dotnet build Coffeehouse/Coffeehouse.csproj -t:Run -f net10.0-android
```

**Android Physical Device (USB or wireless debugging):**
While the API runs in `Development`, it forwards port `5032` to connected devices automatically, including after a reconnect. No `adb reverse` is needed (set `AndroidTunnel:Enabled` to `false` to turn this off):
```powershell
dotnet build Coffeehouse/Coffeehouse.csproj -t:Run -f net10.0-android
```

---

## Automated Tests (`Coffeehouse.Api.Tests`)

The xUnit test project contains both **unit tests** (services, JWT & rate limiter, user store, mappers, JSON store, bootstrap helpers) and **`WebApplicationFactory<Program>` integration tests** (end-to-end auth, per-user voter profile, candidate verification gating, multipart video upload, and static `/videos/` serving):

```powershell
dotnet test Coffeehouse.Api.Tests/Coffeehouse.Api.Tests.csproj -c Release
```

The integration tests run isolated against a temporary JSON store and in-memory repository doubles, so they require **no Docker or SQL Server connection** and leave repository data files untouched.

GitHub runs these tests and builds the Android app on every pull request and every update to `main` ([checks.yml](.github/workflows/checks.yml)). No API keys or secrets are needed.

---

## CLI Maintenance Commands (`Coffeehouse.Api`)

| Command Flag | Purpose |
|---|---|
| `--setup-sql` | Generates a random SQL SA password into `.env` + user secrets, starts Docker SQL Server, and verifies connectivity. |
| `--setup-auth` | Prompts for a local username/password and saves its PBKDF2 password hash plus a random JWT signing key into `dotnet user-secrets`. |
| `--reset-data` | Resets local JSON stores or recreates/re-seeds the SQL Server database. |
| `--hash-password` | Interactive utility to generate an ASP.NET Core Identity password hash. |

---

## Configuration Overview (`Coffeehouse.Api/appsettings.Development.json`)

- **`DataSource:Provider`**: `"SqlServer"` (default) or `"Json"` (`Data/CandidateProfiles.json`).
- **`DataSource:AutoStartDocker`**: When `true`, starts `compose.yaml` (`coffeehouse-sqlserver` on `127.0.0.1:14333`) automatically on Development startup.
- **`DataSource:MigrateOnStartup`**: Applies pending EF Core migrations and invokes `SeedData.Initialize` on startup.
- **`Authentication:Enabled`**: Enforces JWT Bearer authentication and role policies (`CandidateProfileWrite`, `CandidateProfileReview`).
- **User Secrets ID**: `d5fec6e5-142e-4b3d-b0b3-e833d11ce073` (stores `ConnectionStrings:DefaultConnection`, `Authentication:SigningKey`, and optional `GooglePlacesApiKey` / `GeocodioApiKey` / `FecApiKey`).

---

## Security & Secret Hygiene

- Never commit `.env`, `appsettings.*.Local.json`, or API keys to source control.
- Use `dotnet user-secrets --project Coffeehouse.Api/Coffeehouse.Api.csproj` for local connection strings, signing keys, and third-party API keys.
- In production (`ASPNETCORE_ENVIRONMENT != Development`), supply `Authentication__SigningKey` and `ConnectionStrings__DefaultConnection` via environment variables or a secret manager.

---

## Account Setup & Testing Without Plaintext Passwords

Plaintext passwords are intentionally excluded from source control, the README, and the Postman files. To test authenticated flows locally or in Postman ([CandidateProfiles_API.postman_collection.json](postman/CandidateProfiles_API.postman_collection.json) + [Coffeehouse.postman_environment.json](postman/Coffeehouse.postman_environment.json)):

1. **Voter or Candidate accounts:** Self-register directly in the app (`Sign In` → `Create Account`) or via `POST /api/auth/register` with `"role": "Voter"` or `"role": "Candidate"`.
2. **Local credentials via user secrets:** Run `dotnet run --project Coffeehouse.Api/Coffeehouse.Api.csproj -- --setup-auth` to interactively hash and store your own local test account and JWT signing key in `dotnet user-secrets`. (Using the username `instructor` in local config assigns the `Reviewer` role for testing verification approvals.)
3. **Postman testing:** Import the collection and environment under `postman/`, leave credentials out of Git, and supply your registered or `--setup-auth` `username`/`password` in your active Postman environment at runtime.

---

## AI Use Note

AI coding assistance (Google Antigravity / Gemini) was used during development to help design, scaffold, refine, and document features across the ASP.NET Core API (`Coffeehouse.Api`), the .NET MAUI client (`Coffeehouse`), and the xUnit unit/integration test suite (`Coffeehouse.Api.Tests`)—including authentication/registration, per-voter address scoping, candidate verification gating, TikTok-style campaign video capture/playback, localized election & verification notifications, `ARCHITECTURE.md` / `README.md` documentation, XML doc comments, and bug fixes. All AI-assisted code, configurations, and tests were reviewed, compiled across Windows and Android targets, and verified against automated tests before inclusion.
