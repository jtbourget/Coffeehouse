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
│   ├── Data/                    # AppDbContext, EF Migrations, SeedData, VerifiedBallotSeeder, JsonStoreState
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
        ApiClients["ApiService / AuthService / CandidateProfileApiClient / NotificationCenterService"]
        NativeAlerts["LocalNotificationService (Android NotificationChannel)"]
        Handlers["AuthTokenHandler + DevCertificateHandler"]
        TokenStore["SecureTokenStore"]
    end

    subgraph API["Coffeehouse.Api (ASP.NET Core :5032)"]
        AuthCtrl["AuthController"]
        VoterCtrl["VoterProfileController & AddressController"]
        CivicCtrl["CivicController / Elections / Contests / Favorites"]
        CandCtrl["CandidateProfilesController"]
        NotifCtrl["NotificationsController"]
        StaticFiles["StaticFiles (/videos)"]
        Services["Business Services & Auth Policies"]
        SqlRepos["SQL Repositories (EF Core)"]
        JsonRepo["JsonCandidateProfileRepository"]
    end

    subgraph Storage["Persistence & External APIs"]
        SQL["SQL Server 2022 (Docker 127.0.0.1:14333)"]
        JSON["Local JSON Stores (CandidateProfiles / RegisteredUsers / NotificationReads)"]
        VideoDisk["wwwroot/videos/*.mp4"]
        ExtApis["Geocodio + FEC APIs + state election sites"]
    end

    Views --> VMs --> ApiClients --> Handlers
    VMs --> NativeAlerts
    Handlers <--> TokenStore
    Handlers -->|HTTP + Bearer JWT| API

    AuthCtrl --> Services
    VoterCtrl --> Services --> SqlRepos
    CivicCtrl --> SqlRepos
    CivicCtrl --> ExtApis
    CandCtrl --> Services
    NotifCtrl --> Services
    Services --> SqlRepos
    Services --> JsonRepo
    Services --> JSON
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
| `[Authorize]` | Any signed-in role (`Voter`, `Candidate`, `Reviewer`) | `/api/auth/me`, `/api/voterprofile`, `/api/voterprofile/address`, `/api/address`, `PUT/DELETE /api/favorites` |
| `CandidateProfileWrite` | `Candidate`, `Reviewer` | `POST/PUT/DELETE /api/candidateprofiles`, `POST /api/candidateprofiles/claim`, verification requests, video URL & video uploads |
| `CandidateProfileReview` | `Reviewer` | `GET /api/candidateprofiles/pending`, `POST /api/candidateprofiles/{id}/verify`, `POST /api/candidates/federal/sync` |

---

## 4. Candidate Verification & Campaign Video Lifecycle

To protect voters from impersonation, candidate profile editing and campaign video publishing are strictly gated behind **both** ownership and verification status (`VerificationStatuses`: `Unverified`, `Pending`, `Verified`, `Rejected`).

```mermaid
stateDiagram-v2
    [*] --> Unverified: Candidate claims a ballot candidate (POST /api/candidateprofiles/claim)
    Unverified --> Pending: Owner submits email + filing ID (/verification-request); official records are checked
    Pending --> Verified: Reviewer approves (/verify, Approve=true)
    Pending --> Rejected: Reviewer rejects (/verify, Approve=false)
    Verified --> Rejected: Reviewer takes the badge back (/verify, Approve=false)
    Rejected --> Pending: Owner, or another candidate account, resubmits credentials
    Verified --> Verified: Verified owner or Reviewer can PUT profile & upload videos
```

### Server Enforcement Rules (`CandidateProfileService`)
1. **Claiming:** The app claims a profile with `POST /api/candidateprofiles/claim` and a ballot candidate's ID. The profile takes the ballot's name and the race's area (`OcdId`), and returns the existing profile if there is one. `POST /api/candidateprofiles` still creates one by hand. Either way the owner is the JWT `ClaimTypes.Name`, `IsVerified = false` and `VerificationStatus = "Unverified"`.
2. **Duplicate Claim Guard:** Creating a duplicate `(Name, OcdId)` profile returns `409 Conflict`, regardless of who owns the existing profile or whether it is verified.
3. **Squatting Guard:** Someone else's claim only holds while its request waits for review. Another candidate account may request verification of an `Unverified` or `Rejected` profile, which makes it the owner, so claiming a real candidate's profile first can't keep them out.
4. **Official Record Check (`CandidateRecords`):** A verification request checks the filing ID. An FEC ID (such as `H8WI01234`) is looked up with the FEC API and compared with the profile's name and race; anything else is looked for on the official ballots stored for the profile's area. The result (`OfficialRecordMatched`: true, false, or null if the FEC couldn't be reached, and `OfficialRecordSummary`) is shown to the reviewer. It doesn't approve anything by itself: a record shows the candidate exists, not that the account is theirs, so the reviewer still confirms the campaign email.
5. **Review:** Only a `Pending` request can be approved. A rejection needs a reason, and a `Verified` profile can be rejected to take the badge back. A reviewer can't review a profile they claimed. `GET /api/candidateprofiles/pending` lists the requests waiting, the longest-waiting first.
6. **Edit & Media Guard:** `UpdateAsync`, `AddVideoAsync`, and multipart `/videos/upload` check:
   - Caller is `Reviewer` **OR** `profile.OwnerUsername == callerUsername` (else `403 Forbidden`). A request without a signed-in user owns nothing.
   - `profile.IsVerified == true` (else `403 Forbidden`). Reviewers may edit an unverified profile, but nobody, including reviewers, can add or upload videos to one.
   - The verified owner can't change the profile's name or `OcdId`, which would move the badge to someone else; a reviewer can.
7. **Privacy:** Anyone can read profiles, but the owner's username, submitted email, filing ID and notes, who reviewed it, and the record check are only returned to the profile's owner and to reviewers. Everyone sees `IsClaimed` and the status.
8. **Ballot Linking (`CandidateProfileLinks`):** A profile shows on a ballot (badge, `ProfileId`, bio, website and videos in `CivicController`; verified-candidate alerts in `NotificationService`) only if it is verified and belongs to that candidate: the same name, ignoring case, spacing, accents and punctuation, and the same race area, or the FEC ID it was verified with. A candidate with the same name elsewhere is someone else. The app opens a ballot candidate's profile by `ProfileId`, never by name.
9. **Delete Protection:** Profile deletion (`DELETE /api/candidateprofiles/{id}`) is disabled for all users (`403 Forbidden` in `CandidateProfileService`).
10. **Media Serving:** Uploaded clips (`.mp4`, `.mov`, `.m4v`, `.webm`, `.mkv`, up to 100 MB) are written to `wwwroot/videos/{guid}{ext}` and served via ASP.NET Core `StaticFileMiddleware` with explicit video MIME mappings. `ApiSettings.ResolveUrl()` expands `/videos/...` against the active platform base URL for playback in `VideoPlayerPage`.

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
- `/api/address` requires sign-in. A guest's address is kept on their device (`SecureDeviceAddressStore`) and sent in the `X-Device-Address` header with ballot and notification requests only. The server uses it for that request and never stores or logs it.
- Read alerts are stored per signed-in user on the server (`NotificationReadStore`). A guest's read alerts are kept on their device (`GuestReadAlerts`), so guests never share them.
- Address lookups are logged without the address, city, state or Google place ID.
- Address suggestions come from Google Places. If Google refuses the key (403/401: billing off, the Places API (New) disabled, or key restrictions), `GooglePlacesService` logs why and leaves Google alone for 5 minutes. Meanwhile `PlacesController` looks the typed text up with Geocodio, once it has a house number and a street. It offers only street-level matches with the typed number and street name. Those suggestions carry the address in their place ID (`address:` + Base64Url), so picking one needs no second lookup. If nothing is found, the API answers 503 with a message asking for the full address, which the app shows under the search bar.
- Ballot lookup (`/api/civic/elections`) uses the caller's saved address, then the address sent by the device. It never uses another person's address.
- Ballot lookup also stores the state's 2028 federal races and FEC candidates (`FederalRaceService`), so they have permanent IDs and can be favorited. The presidential race lists the 15 candidates who have raised the most money, and a Senate race is added only in the 34 states with a seat up in 2028. Only 2028 filings are used, so a race can have no candidates yet. Candidates who drop out of the FEC results are removed unless someone has picked them.
- The same service stores each state's 2028 primaries from `BallotData/Primaries.json` (`PrimaryCalendar`), with one race per major party. Alaska, California and Washington get one race for all parties, except for President. Each presidential primary lists up to 15 candidates. Unsettled dates and party-run contests are left out.
- The app doesn't use the Google Civic Information API. On startup, `SeedData.RemoveRetiredGoogleItems` deletes the races and referendums it stored earlier (source "Google"), with voters' picks in them, and the elections only Google listed once they are empty. Federal races come from the FEC. Statewide and legislative races and statewide measures come from the state sources below where the state publishes them, and otherwise from the hand-checked list.
- Local races and referendums come from one `ILocalElectionSource` per state. `LocalBallotService` stores the items for the voter's own areas, and `LocalAreas` finds those areas from Geocodio's answer. To add a state, add a source, its area IDs, and a name in `BallotSources.Published`. A source also gets the voter's state and state House and Senate districts (Geocodio's OCD IDs), for statewide and legislative races in its lists; a race another source already stored, such as the hand-checked list's, is left to it. `StateRaces` names those races the same way in every state ("Virginia House of Delegates, District 12", "Minnesota House of Representatives, District 10A", "Delaware Attorney General") and gives their OCD IDs (`.../sldu:N`, `.../sldl:N`, lower case like Geocodio's). A state whose ballots can only be looked up one address at a time has an `IAddressBallotSource` instead: `LocalBallotService` sends it the voter's address only when Geocodio places the address in that state, stores the ballot it returns, and hands the controller the ballot's area to add to the voter's.
- Wisconsin (`WisconsinSchoolReferendums`): school referendums from the Department of Public Instruction, read for the whole state and kept for 6 hours. Cancelled ones are removed.
- Wisconsin (`WisconsinBallots`, an `IAddressBallotSource`): the Elections Commission's candidate lists are PDFs behind a Cloudflare browser check that turns away programs, so the sample ballot MyVote Wisconsin shows for the voter's address is read instead. The street, unit, city and ZIP code are sent to MyVote (the same request its "What's on my ballot" page sends); the answer is kept for an hour under a hash of the address, and the HTTP client's logs are removed so addresses aren't logged. MyVote gives every address an ID for its set of districts; the voter is given the area `wi:ballot:<that ID>`, so everyone with the same ballot shares the races stored there. Statewide and legislative races go to the state's OCD IDs through `StateRaces`, federal races are left to the FEC, and school referendums are left to DPI. At the partisan primary each party's races are stored apart. Clerks post ballots a few weeks before each election; until then the area is still given and nothing is removed.
- Washington: `WashingtonElections` reads the Secretary of State's candidate list (the page's "Export to CSV" button, once per county because the list doesn't name the county) and the voters' guide, which has local measures. Everything is read for the whole state and kept for 6 hours, and measure texts for a day. A first read can take half a minute, so it runs in the background and a ballot waits at most 8 seconds for it; until then the ballot has what is already stored. If anything for an election day can't be read, what is stored for that day is kept. `WashingtonAreas` finds the state's code for a district by its county and name (`WashingtonDistricts.json`), and allows small differences in how a name is written. Voters are placed with `PrecinctMap`, whose 13,774 precinct pieces list every local district, so no extra Geocodio fields are needed. Statewide offices ("Lt. Governor" becomes "Lieutenant Governor"), Supreme Court justices, and the Legislature (each House district's two numbered positions) are kept for the state and the voter's district, once each although every county lists them. State measures (the voters' guide's jurisdiction 2) go to the whole state. Superior, district and appeals court judges, whose districts aren't mapped, and party precinct officers are left out.
- Virginia: `VirginiaElections` reads the Department of Elections' candidate list page and, for each upcoming election under it, the local offices candidate list and the referendum list, and keeps them for 6 hours. The site's robots.txt asks programs not to download its spreadsheets, CSV and JSON files, so only lists it also shows as web pages are read; spreadsheet-only lists, such as the August 2026 primaries and most special elections, are skipped. If anything for an election day can't be read, what is stored for that day is kept. `VirginiaAreas` matches each race to a county or independent city (by census code), one of its election districts, or a town. Voters are placed with `PrecinctMap`, using the state's map of 2,532 precincts; which districts each precinct votes in comes from the official results of past November elections (`update_virginia_areas.py`), because the map's district names differ from the lists'. Towns come from Geocodio's census place, one extra lookup. Wards of towns, and referendums for part of a county, are left out. A race filling the rest of a term is stored separately, as "(unexpired term)". Its statewide and General Assembly candidate lists (such as "Statewide and VA House of Delegates" or "General Assembly Special Elections") are read too, for Governor, Lieutenant Governor, Attorney General, the House of Delegates and the Senate of Virginia; only qualified candidates are kept. Statewide referendums go to the whole state.
- Connecticut: `ConnecticutElections` reads the Secretary of the State's election site (ctemspublic.pcctg.net), where towns enter their own ballots: the list of elections and, for each upcoming one, its JSON files of offices, candidates and town questions. They are kept for 6 hours. Each party's primary is listed separately, so a day's elections are combined. Offices the town elects (office type "SM") are kept, such as mayor, selectman, boards and, in state elections, Registrar of Voters, along with statewide offices ("SW"), the State Senate ("S") and the House ("A"). A state race is listed under each of its towns, so it is stored once with everyone in it. Federal ("C") and probate ("PD") offices are left out. Someone nominated by several parties is listed once, with each party, and write-in candidates are left out. A question listed under more than half the towns is a state question and goes to the whole state, once. If anything for an election day can't be read, what is stored for that day is kept. `ConnecticutAreas` gives each of the 169 towns an area by census code (`ConnecticutTowns.json`, from `update_connecticut_towns.py`), and the voter's town comes from Geocodio's census county subdivision, one extra lookup. Races for a ward, district or area of a town are left out, because there is no current map of them.
- Delaware: `DelawareElections` reads the Department of Elections' candidate list index (elections.delaware.gov/candidates/candidatelist), then the list for each upcoming general, primary, special and school board election. Presidential primaries and write-in lists are skipped. Only qualified candidates are kept, for statewide offices, the State Senate and House of Representatives, and offices of a county or the City of Wilmington; federal offices come from the FEC. Both table layouts are read: the newer one, which puts each name in a button above the candidate's contact details, and the 2024 one, which makes the name bold. School board seats are nonpartisan. A term shorter than four years is a separate "(unexpired term)" race. After filing closes on the first Friday in March, a seat with no more candidates than open seats is left out, because the Department declares them elected and holds no election (14 Del. C. § 1075(b)). It also reads the school referendum page. Each question is posted only as an image of the sample ballot, so the referendum gives the district and date and links to that ballot. Everything is kept for 6 hours, or 5 minutes after a failure, and a day whose list can't be read keeps what is stored. `DelawareAreas` reads three maps made by `update_delaware_areas.py` from FirstMap's boundary layers. `DelawareCounties.json.gz` has the 531 election districts, each with its county and council or levy court district. The script checks that against past results by election district and lets the results win. `DelawareSchools.json.gz` has the school districts, and `DelawareWilmington.json.gz` has the city's council districts. Every school district votes district-wide on all its seats (nominating districts only say where candidates must live), except Indian River, whose members are elected by their own district's voters (§ 1068(g)). Wilmington's races are given only when Geocodio's census place is the city (place 77580), so Wilmington Manor isn't included.
- Hawaii: `HawaiiElections` reads the Office of Elections' candidate report (olvr.hawaii.gov), which lists every candidate for state and county office with where each stands. The newest report is the highest one linked from elections.hawaii.gov/candidates/candidate-reports/; its page has an export button, so the source sends the page's form back with that button and gets the whole report as CSV. Kept: Governor, Lieutenant Governor, the State Senate and House ("VACANCY" seats as "(unexpired term)"), Office of Hawaiian Affairs trustees, which every voter elects whatever their island, and county mayor, prosecuting attorney and council; federal offices come from the FEC. State offices have a primary for each party, and one for nonpartisan candidates; OHA races are nonpartisan like the counties'. County races are nonpartisan, and a candidate with a majority at the August primary is elected there ("Elected After Primary"), so the primary has everyone who filed and the general only those marked "In General" or "Elected", once the report says so. The election year comes from the report's name; the primary is the second Saturday of August (HRS § 12-2) and the general the first Tuesday after the first Monday in November, as the Office of Elections gives it. Ballot names ("BISSEN, Richard T., Jr.") are put first name first, with the last name out of capitals. The report is kept for 6 hours, or 5 minutes after a failure, when nothing is returned so what is stored stays. `HawaiiAreas` gives each voter their county from Geocodio's address components; each county is its own islands, so even an address placed only by ZIP code or city has the right county. Honolulu and Hawaii County elect council members by district, from the Hawaii Statewide GIS Program's maps in `BallotData/HawaiiCouncils.json.gz` (refreshed by `DataSourcesScripts/update_hawaii_areas.py` after redistricting). Maui County's members must live in their residency area but are elected county-wide, and Kauai's seven are elected at large, so those races go to the whole county. Kalawao County elects no officers of its own and is left out.
- South Carolina: `SouthCarolinaElections` reads the Election Commission's candidate tracking site (vrems.scvotes.sc.gov), where counties and towns enter every candidate who files. It lists the upcoming Local, Special and General elections (only years the site has, because asking for another year is an error), then for each election day makes one search by date, which gives every candidate with their election's name. A town's or county's own primary has its own election, whose candidate list tells who is in the primary that day; until that primary is over, its candidates are left off the election after it. The June state primary has no election of its own: its candidates are listed under November's general, so before the primary (from `PrimaryCalendar`) party candidates for the general are put on the primary, named by party. Candidates who withdrew, were disqualified, not certified or lost a primary are left out. Kept: statewide offices (Governor and Lieutenant Governor, one ticket, and the other executive offices), state House and Senate, county offices and county council, solicitors (by circuit), school boards, and towns and their councils. Statewide and legislative races go to the state's and the voter's district OCD IDs. Federal races come from the FEC; fire, water, sewer, watershed and other special purpose districts, Jasper County's townships, and races whose district can't be told from the free-text office name are left out. Local questions for a county, town or school district come from the referendum search by date and each question's page; statewide constitutional amendments are kept for the whole state, once each, and party advisory questions are left out, and two questions with one title in one place are numbered. Everything is kept for 6 hours, or 5 minutes after a failure, when nothing is returned so what is stored stays. `SouthCarolinaAreas` gives each voter their county from Geocodio's address components (not for addresses placed only by ZIP code or city) and the county's solicitor circuit. County council districts, towns, town council districts, school districts and school board seats come from the Revenue and Fiscal Affairs Office's statewide maps (`SouthCarolinaMap.json.gz`, with names in `SouthCarolinaAreas.json`, both from `update_south_carolina_areas.py`). The layers overlap and don't cover the whole state, so `PrecinctMap.AreasWithin` uses every shape the address is well inside, rather than only the areas all nearby shapes share. Races are matched to towns by the longest town name in the office, or else in the special election's name ("Cheraw Town Council Dist 5 Special"), and to school districts by the names they go by (Clover is York 2), their number, or the only board in the county with that seat.
- West Virginia: `WestVirginiaElections` reads the Secretary of State's candidate listing (candidates.wvsos.gov), the JSON service behind its public search, a thousand candidates a page. It asks only for candidates on the ballot; write-in candidates are listed apart. Kept: statewide offices (listed as "STATEWIDE"), the Supreme Court of Appeals and Intermediate Court of Appeals (nonpartisan), the House of Delegates and State Senate, and county commission, board of education, magistrate, conservation district supervisor, and the rest of a term for county clerk, circuit clerk, prosecuting attorney, assessor or sheriff. Federal offices come from the FEC. Party executive committees are party offices, and city races are left out because their records give the county where the town and ward would be. The race's county comes from the listing's town field, which holds the county for county races. Partisan races in the May primary are named by party; board of education, magistrate and conservation district supervisor are nonpartisan and decided in May, so they keep their plain names. A magistrate's division is part of the office's name. Names in capitals are put in title case. The listing is kept for 6 hours, or 5 minutes after a failure, when nothing is returned so what is stored stays. `WestVirginiaAreas` gives each voter their county from Geocodio's address components, with no extra lookup, unless the address was only placed by ZIP code or city. Every county race is elected by the whole county: magisterial districts only limit where commissioners and board members live (W. Va. Const. art. IX, § 10; W. Va. Code § 18-5-1), and magistrates are "elected by the voters of each county" by division (§ 50-1-1).
- North Carolina: `NorthCarolinaElectionFiles` reads the State Board of Elections' candidate list (CSV) and referendum lists (PDF, by position on the page) for this year and next, and keeps them for 6 hours. If any file for a year can't be read, what is stored for that year is kept. `NorthCarolinaAreas` matches each contest to the county, city, school district or smaller district that votes on it, using `NorthCarolinaContests.json`. `update_north_carolina_areas.py` builds that file from the ballots in the state's Voting Information Project files, because some boards with numbered districts are elected by the whole county or city, and a primary can differ from the general election. A seat is left out if it is new, or if the board's other seats show that the rule has changed. Voters are placed with the same `PrecinctMap` as Minnesota; a precinct split between two districts gets neither. Sanitary, water and hospital boards are left out. Contests starting "NC " are state races: the State Senate and House go to the voter's district, and the rest (the Council of State and the appellate courts) to the whole state. The statewide referendum list (`statewide_referendums_<date>.pdf`) is read like the others and goes to the whole state.
- Oklahoma: `OklahomaElections` reads the State Election Board's list of elections (hosting.okelections.gov/electionlist.html), which lists every contested race with its candidates and every proposition on the next election's ballots, under each county and by the school district, city, town or county holding it. Its title gives the month and year and the next election page gives the day; if they disagree, as while the list is replaced, nothing is read. Kept for 6 hours. Unopposed candidates are elected without an election, so they aren't listed; propositions are listed without their wording, so the app links to the OK Voter Portal. `OklahomaAreas` matches school districts and cities to the census codes Geocodio gives, by name (`OklahomaAreas.json`, from TIGERweb). Wards and school board zones come from the University of Oklahoma Center for Spatial Analysis (`OklahomaWards.json.gz`): the 11 school districts whose zones elect their own members (Oklahoma City, Tulsa, Edmond, Norman and others) and the cities that vote by ward get their shapes; where the whole district or city votes, the race goes to it. Ward races in cities missing from the map, technology centers, fire and EMS districts, and school names two districts share are left out. Refresh the data with `DataSourcesScripts/update_oklahoma_areas.py`.
- Minnesota: `MinnesotaElectionFiles` reads the Secretary of State's text files for each election day in the next 90 days and keeps them for 6 hours. Whole files are downloaded, so nothing about the voter is sent. `MinnesotaAreas` turns the codes Geocodio returns into the county, city or township, and school district IDs used in those files. Wards and commissioner, park, hospital, and soil and water districts come from `PrecinctMap`, a precinct map built into the API, so the voter's location isn't sent anywhere else. Within 10 meters of a boundary (200 if Geocodio only estimated the location), only districts on both sides are used. School board districts aren't in the map, so those races are left out. `cand.txt` also lists state offices under county 88: statewide offices, the Supreme Court and Court of Appeals, and the Legislature are kept, with the party's full name; at the August primary each party's race is separate. District court judges are elected by judicial district, which isn't mapped. Constitutional amendments (county 88 in `BallotQuestions.txt`) go to the whole state. Races the state removes from its files are removed here too, along with any picks for them.
- `VerifiedBallotSeeder` loads `BallotData/VerifiedBallots.json` at startup. Hand-entered races and referendums that are not in that file are removed, along with any picks for them. So are federal primaries stored under a date that is no longer in `Primaries.json`, and elections left with nothing on them.
- Favorites (`FavoriteCandidate`) are scoped by `Username`, with one pick per user per contest. Saving or removing a pick requires sign-in; anonymous callers get an empty list from `GET /api/elections/{id}/favorites`.

---

## 6. MAUI Client Navigation & Platform Behavior

### Top-Level Tabs (`AppShell.xaml`)
1. **Address (`AddressPage`)**: Address entry with autocomplete, persistent Alerts bell badge (`NotificationsPage`), unread alert banner, profile chip (`VoterProfilePage` or `LoginPage`), and localized ballot lookup.
2. **Voting List (`VotingListPage`)**: User's saved voting list across contests with details navigation (`VotingListDetailsPage`).

### Registered Push Routes (`AppShell.xaml.cs`)
- `ElectionsPage`, `BallotPage`, `CandidateDetailPage`, `VotingListDetailsPage`
- `LoginPage` — Combined Login / Registration mode with Voter/Candidate selector
- `VoterProfilePage` — Signed-in account overview, saved address editor, alerts button, candidate portal button (for `Candidate`/`Reviewer`), and sign out
- `CandidateProfilesListPage`, `CandidateProfileDetailPage`, `CandidateProfileEditPage`, `CandidateVerificationPage`
- `VideoPlayerPage`, `NotificationsPage`

### Notifications Data Flow (`NotificationService` & `NotificationCenterService`)
```mermaid
sequenceDiagram
    participant App as Address / VoterProfile / NotificationsPage
    participant Center as NotificationCenterService
    participant Native as LocalNotificationService
    participant Api as NotificationsController & NotificationService

    App->>Center: RefreshAsync(notifyNewOnDevice)
    Center->>Api: GET /api/notifications
    Api-->>Center: NotificationFeedResponseDto (UnreadCount + Items)
    Center->>Native: ShowNotificationAsync(new unread alerts)
    App->>Api: POST /api/notifications/{id}/read
```
- **Triggers:** Upcoming elections matching the user's saved state, candidates on their ballot (and favorites) who become `Verified`, and verification decisions for signed-in candidate owners.
- **Persistence:** Read acknowledgements are stored per user (or anonymous session) in `Data/NotificationReads.json` via `NotificationReadStore`.

### Platform Networking Notes (`ApiSettings.cs`)
- **Windows:** `http://localhost:5032/`
- **Android Emulator:** `http://10.0.2.2:5032/`
- **Android Physical Device:** `http://localhost:5032/` (tunneled to the PC by `AndroidTunnelService`, which the API runs in Development)
- **Android Cleartext Traffic:** Enabled via `Platforms/Android/Resources/xml/network_security_config.xml` for local development HTTP (`5032`).

---

## 7. Automated Testing (`Coffeehouse.Api.Tests`)

- **Unit Tests (`Unit/`):**
  - `CandidateProfileServiceTests` — Owner assignment, claiming from a ballot, duplicate protection, unverified/non-owner `403`, private details, locked name and race, squatting, verification request/review workflow and queue, video gating, and deletion disabled (`Forbidden`)
  - `CandidateRecordsTests` — Checking filing IDs with the FEC (name, race, unknown IDs, FEC down) and against stored ballots
  - `NotificationServiceTests` — State-scoped upcoming election alerts, favorited/ballot verified candidate alerts (only for the candidate's own race), verification decision alerts, and read tracking
  - `DemoUserStoreTests` — Voter/Candidate registration, Reviewer self-registration block, duplicate username check, role mapping
  - `JwtTokenServiceAndRateLimiterTests` — Token claims/signing and sliding-window IP throttling
  - `AddressAndFavoritesServiceTests` — Per-user address persistence and favorites mapping
  - `SqlFavoritesRepositoryTests` — Per-user voting list isolation against SQLite, including the unique index
  - `CivicControllerTests` — Address privacy, state/district filtering, and FEC/profile merging, with stubbed external APIs
  - `FederalRaceServiceTests` — Stored federal races, candidate refresh and removal, concurrent requests, and startup cleanup
  - `PrimaryCalendarTests` — A source and valid date for every primary, and consistent party names
  - `WashingtonElectionTests` — Matching races, measures and addresses to districts, state races and measures, primaries, slow pages, and unreadable pages
  - `ConnecticutElectionTests` — Matching races and addresses to towns, ward races, state offices and questions stored once, combined party primaries, and unreadable files
  - `WestVirginiaElectionTests` — Naming counties from the listing and from Geocodio, county and state offices, party and nonpartisan races at the primary, magistrate divisions, reading every page, elections that are over, an unreadable listing, and vague addresses
  - `DelawareElectionTests` — Matching offices (state ones too), school seats and addresses to areas, both list layouts, withdrawn and non-local candidates, unclosed cells, uncontested school seats after filing closes, Indian River's district seats, school referendums, Wilmington by census place, and unreadable pages
  - `HawaiiElectionTests` — Naming and placing county and state contests, party primaries for state races, leaving out federal and unknown ones, ballot names, election dates, everyone who filed at the primary and only those still running at the general, reading the newest report through its export form, elections that are over, an unreadable report, and matching addresses by county and council district
  - `SouthCarolinaElectionTests` — Matching offices to the state, counties, circuits, council districts, towns, school seats and legislative districts, leaving out federal, special purpose and unclear ones, districts from a special election's name, candidates who left the race, the state primary before June, special primaries, races on the hand-checked list, statewide, county, town and school questions, an unreadable site, and matching addresses to the districts they are well inside
  - `VirginiaElectionTests` — Matching races, referendums and addresses to counties, cities, districts and towns, statewide and General Assembly races, primaries, skipped spreadsheets, and unreadable pages
  - `OklahomaElectionTests` — Reading the list, matching races to school districts, zones, cities and wards, addresses and wards on the map, the election date check, failures, and names
  - `NorthCarolinaElectionTests` — Matching contests and addresses to areas, state races and amendments, primaries, referendum PDFs, and unreadable files
  - `WisconsinSchoolReferendumsTests` — Matching referendums to school districts, cancellations, and failed or incomplete reports
  - `WisconsinBallotsTests` — MyVote ballots by address: where each contest and referendum is stored, partisan primaries, corrections, unposted ballots, unknown addresses and failures, units, and no requests for other states
  - `MinnesotaElectionTests` — Matching races and questions to a voter's areas, wards and districts, state races and amendments, boundary margins, corrections, and missing files
  - `VerifiedBallotSeederTests` — Cleanup of unlisted entries, repeat runs, and a source for every entry
  - `GeocodioServiceTests` / `FecCandidateServiceTests` — State parsing, district resolution, API failure fallback, candidate mapping, and caching
  - `JsonStoreStateTests` — File-locked JSON CRUD, verification transitions, video attachment
  - `DevelopmentBootstrapTests` — `.env` parsing, SA password complexity, Docker SQL connection string formatting
- **Integration Tests (`Integration/`):**
  - `CoffeehouseWebApplicationFactory` hosts `Program` in-memory with `DataSource:Provider=Json`, isolated temporary JSON/user/read-state files, automatic test video cleanup, and in-memory doubles for `IAddressRepository`, `IFavoritesRepository`, and `IElectionRepository`.
  - `AuthAndVoterProfileIntegrationTests` covers registration, duplicate/Reviewer rejection, `[Authorize]` checks (including `/api/address`), and per-user `/api/voterprofile`.
  - `CandidateVerificationAndVideoIntegrationTests` exercises the full cross-role flow: Voter create block (`403`) → Candidate create (`201`) → unverified edit/video block (`403`) → verification request (`Pending`, with the record check) → private details hidden from guests and other candidates → reviewer-only queue → self-approve block (`403`) → Reviewer approval (`Verified`) → verified owner edit (`204`) and rename block (`403`) → cross-candidate block (`403`) → multipart `.mp4` upload (`200`) → static `/videos/` streaming (`200 video/mp4`) → delete blocked (`403`).
  - `FavoritesIntegrationTests` verifies sign-in enforcement and per-user voting lists.
  - `NotificationsIntegrationTests` verifies `GET /api/notifications` (upcoming elections + newly verified ballot candidates), `POST /api/notifications/{id}/read`, and `POST /api/notifications/read-all`.
