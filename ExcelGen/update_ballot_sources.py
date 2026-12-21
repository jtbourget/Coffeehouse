"""
Records where the app's ballot data comes from in US_Districts_Comprehensive.xlsx.

Rebuilds the "Ballot Data Sources", "Primary Dates", "Verified Ballot Items" and "Candidate Photos" sheets and updates the source columns on the others.
Run it after editing VerifiedBallots.json or Primaries.json in Coffeehouse.Api/BallotData, or running build_full_districts_catalog.py:

    python ExcelGen/update_ballot_sources.py
"""

import json
import os
from copy import copy
from datetime import date

import openpyxl
from openpyxl.styles import Alignment

ROOT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..")
WORKBOOK = os.path.join(ROOT, "US_Districts_Comprehensive.xlsx")
PHOTOS = os.path.join(ROOT, "Coffeehouse.Api", "BallotData", "CandidatePhotos.json")
PRIMARIES = os.path.join(ROOT, "Coffeehouse.Api", "BallotData", "Primaries.json")
VERIFIED = os.path.join(ROOT, "Coffeehouse.Api", "BallotData", "VerifiedBallots.json")
CHECKED = date(2026, 12, 15)
PRIMARIES_CHECKED = date(2026, 12, 16)
PROVIDERS_CHECKED = date(2026, 12, 16)
MINNESOTA_CHECKED = date(2026, 12, 17)
WISCONSIN_CHECKED = date(2026, 12, 17)
NORTH_CAROLINA_CHECKED = date(2026, 12, 17)
WASHINGTON_CHECKED = date(2026, 12, 17)
VIRGINIA_CHECKED = date(2026, 12, 19)
CONNECTICUT_CHECKED = date(2026, 12, 20)

GOOGLE = "Google Civic Information API"
GOOGLE_URL = "https://developers.google.com/civic-information/docs/v2/elections/voterInfoQuery"

MINNESOTA = "Minnesota Secretary of State election files"
MINNESOTA_FILES = "https://electionresultsfiles.sos.mn.gov/20261103/"

WISCONSIN = "Wisconsin Department of Public Instruction (DPI)"

NORTH_CAROLINA = "North Carolina State Board of Elections"
NORTH_CAROLINA_FILES = "https://www.ncsbe.gov/results-data/candidate-lists"

WASHINGTON = "Washington Secretary of State (VoteWA)"

VIRGINIA = "Virginia Department of Elections"
VIRGINIA_LISTS = "https://www.elections.virginia.gov/casting-a-ballot/candidate-list/"

CONNECTICUT = "Connecticut Secretary of the State (Election Center)"
CONNECTICUT_SITE = "https://ctemspublic.pcctg.net/"

SOURCES = [
    ("Ballot Item", "Level", "Source", "Status in the App", "How the App Gets It", "Coverage and Limits", "Official URL", "Last Checked"),
    ("President", "Federal", "Federal Election Commission (FEC) API", "Connected",
     "The 15 candidates for 2028 who have raised the most money. Replaced by the official ballot once Google publishes it.",
     "All 50 states and DC. Puerto Rico, Guam and the other territories do not vote for President.", "https://api.open.fec.gov/developers/", CHECKED),
    ("U.S. Senate", "Federal", "Federal Election Commission (FEC) API", "Connected",
     "Everyone who has filed for 2028. Replaced by the official ballot once Google publishes it.",
     "The 34 states with a seat up in 2028.", "https://api.open.fec.gov/developers/", CHECKED),
    ("U.S. House and delegates", "Federal", "Federal Election Commission (FEC) API", "Connected",
     "Everyone who has filed for 2028 in the voter's district. The FEC lists at-large districts as district 00.",
     "All districts, DC and territories. Most have no 2028 filings yet.", "https://api.open.fec.gov/developers/", CHECKED),
    ("2028 federal primaries: dates", "Federal", "State election laws, NCSL and Frontloading HQ (Primaries.json)", "Connected",
     "Entered by hand from the source listed on the Primary Dates sheet. Dates are calculated from each state's law.",
     "Dates can change if a state changes its law. Unsettled and party-run contests are left out.", "See the Primary Dates sheet", PRIMARIES_CHECKED),
    ("2028 federal primaries: candidates", "Federal", "Federal Election Commission (FEC) API", "Connected",
     "FEC filers grouped by party (up to 15 per party for President). Alaska, California and Washington list all parties together, except for President.",
     "Filing with the FEC does not guarantee a place on a state's ballot. Replaced by the official ballot once Google publishes it.", "https://api.open.fec.gov/developers/", PRIMARIES_CHECKED),
    ("2027 state primaries", "State", "Hand-checked list (VerifiedBallots.json)", "Connected",
     "Declared candidates entered by hand from the source listed on the Verified Ballot Items sheet.",
     "Kentucky, Louisiana, Minnesota (U.S. Senate special), Mississippi and Wisconsin. Recheck after each filing deadline.", "See the Verified Ballot Items sheet", PRIMARIES_CHECKED),
    ("Governor, state offices and legislature", "State", GOOGLE, "Connected",
     "Looked up by address for each upcoming election (elections and voterinfo requests).",
     "Added when published, often a few weeks before Election Day. Not every state or race is included.", GOOGLE_URL, CHECKED),
    ("Statewide referendums", "State", GOOGLE, "Connected",
     "Looked up by address for each upcoming election.",
     "Added when published. Not every measure is included.", GOOGLE_URL, PROVIDERS_CHECKED),
    ("Minnesota: city, township, school and hospital board races", "Local", MINNESOTA, "Connected",
     "Read from localcandtbl.txt in the folder for each election day (MinnesotaElectionFiles). Matched to the voter by the state's own area codes.",
     "Includes city wards. Left out: school board districts, a few combined wards and hospital districts that can't be matched, and townships that vote in March. No 2027 files are posted yet; the link is the November 2026 file.",
     MINNESOTA_FILES + "localcandtbl.txt", MINNESOTA_CHECKED),
    ("Minnesota: county offices", "Local", MINNESOTA, "Connected",
     "Read from cand.txt in the same folder: countywide offices, county commissioners, park commissioners, and soil and water supervisors.",
     "All 87 counties. The link is the November 2026 file.",
     MINNESOTA_FILES + "cand.txt", MINNESOTA_CHECKED),
    ("Minnesota: city, township, school and county referendums", "Local", MINNESOTA, "Connected",
     "Read from BallotQuestions.txt in the same folder, with the official wording.",
     "The app shows the first 2,000 characters and links to the full file. The link is the November 2026 file.",
     MINNESOTA_FILES + "BallotQuestions.txt", MINNESOTA_CHECKED),
    ("Minnesota: ward and district boundaries", "Local", "Voting Districts, Minnesota (Secretary of State, Minnesota Geospatial Commons)", "Connected",
     "Precinct map included with the app (MinnesotaPrecincts.json.gz). Gives the voter's ward and their commissioner, park, hospital, and soil and water districts. Refresh with DataSourcesScripts/update_minnesota_areas.py.",
     "4,105 precincts as of September 18, 2026. Near a boundary, the race is left out if the address can't be placed exactly.",
     "https://enterprise.gisdata.mn.gov/aghost/rest/services/us_mn_state_sos/bdry_votingdistricts/FeatureServer", MINNESOTA_CHECKED),
    ("Minnesota: school district codes", "Local", "NCES Common Core of Data 2023, through the Urban Institute Education Data API", "Connected",
     "Links the federal district code from Geocodio to the state's district number (MinnesotaSchoolDistricts.json).",
     "329 districts. Districts 2913 and 2918 are missing from the 2023 data, so their races are not shown.",
     "https://educationdata.urban.org/api/v1/school-districts/ccd/directory/2023/?fips=27", MINNESOTA_CHECKED),
    ("Wisconsin: school referendums", "Local", WISCONSIN, "Connected",
     "Read from the School District Referenda Report (WisconsinSchoolReferendums), with the wording each district reported.",
     "Every school district. Five are scheduled for February 16 and April 6, 2027 so far. Districts must report a new one within 10 days.",
     "https://sfs.dpi.wi.gov/wisfpr/SchoolDistrictReferendaReport?moduleId=11", WISCONSIN_CHECKED),
    ("Wisconsin: school district codes", "Local", "NCES Common Core of Data 2023, through the Urban Institute Education Data API", "Connected",
     "Links the federal district code from Geocodio to the state's district number (WisconsinSchoolDistricts.json).",
     "420 districts. Refresh with DataSourcesScripts/update_wisconsin_areas.py.",
     "https://educationdata.urban.org/api/v1/school-districts/ccd/directory/2023/?fips=55", WISCONSIN_CHECKED),
    ("Wisconsin: county, city, village, town and school board candidates; other local referendums", "Local", "None yet", "Not connected",
     "Candidates file with about 1,900 county and local clerks, and no statewide list was found. The state election sites and the Dane and Milwaukee clerk sites block automated requests.",
     "Filing for April 6, 2027 closes January 5, 2027. Some counties, such as Brown, post their own candidate lists.",
     "https://www.browncountywi.gov/departments/county-clerk/elections/spring-2027-brown-county-candidate-tracking/", WISCONSIN_CHECKED),
    ("North Carolina: city, county and school board races", "Local", NORTH_CAROLINA, "Connected",
     "Read from Candidate_Listing_YYYY.csv for this year and next (NorthCarolinaElectionFiles).",
     "All 100 counties. The list loaded 922 of the 932 local races on the November 2026 ballot. Left out: sanitary, water and hospital boards, and seats whose voters are unclear. The 2027 list is still empty; filing for city elections is usually in July.",
     NORTH_CAROLINA_FILES, NORTH_CAROLINA_CHECKED),
    ("North Carolina: city and county referendums", "Local", NORTH_CAROLINA, "Connected",
     "Read from the referendum list PDF for each election (referendums_YYYYMMDD.pdf), with the wording in the list.",
     "Posted about two months before Election Day in 2026. Fire districts and votes in only part of a town are left out.",
     NORTH_CAROLINA_FILES, NORTH_CAROLINA_CHECKED),
    ("North Carolina: ward and district boundaries", "Local", "North Carolina State Board of Elections: precinct map and Voting Information Project (VIP) files", "Connected",
     "Map and district list included with the app (NorthCarolinaPrecincts.json.gz, NorthCarolinaContests.json). Past ballots show who votes on each seat. Refresh with DataSourcesScripts/update_north_carolina_areas.py after each primary and general election.",
     "2,625 precincts as of August 24, 2026, and ballots from May 2022 to November 2026. If a precinct is split between districts, the race is left out.",
     "https://dl.ncsbe.gov/?prefix=ShapeFiles/Precinct/", NORTH_CAROLINA_CHECKED),
    ("North Carolina: city and school district codes", "Local", "U.S. Census Bureau 2025 Gazetteer; NCES Common Core of Data 2023, through the Urban Institute Education Data API", "Connected",
     "Links city and school board names in the state's lists to the codes Geocodio returns (NorthCarolinaContests.json).",
     "552 cities, towns and villages and 115 school districts.",
     "https://www2.census.gov/geo/docs/maps-data/data/gazetteer/2025_Gazetteer/2025_gaz_place_37.txt", NORTH_CAROLINA_CHECKED),
    ("Washington: county, city, school board and special district races", "Local", WASHINGTON, "Connected",
     "Read from the statewide candidate list with its Export to CSV button, one county at a time (WashingtonElections).",
     "All 39 counties, including fire, hospital, port, water, park and cemetery districts. Loaded 2,934 local races for November 2025. Left out: court of appeals and superior court judges, party precinct officers, and a few races listed without a district. No 2027 candidates are listed yet.",
     "https://voter.votewa.gov/CandidateList.aspx", WASHINGTON_CHECKED),
    ("Washington: local measures", "Local", WASHINGTON, "Connected",
     "Read from the state's online voters' guide for each election, with the ballot title.",
     "Added when counties enter them. In November 2025 the guide left out some counties, including King and Clark; in November 2026 both were included. No February 9, 2027 measures are posted yet.",
     "https://voter.votewa.gov/genericvoterguide.aspx?e=903", WASHINGTON_CHECKED),
    ("Washington: district boundaries", "Local", "Washington Secretary of State: Districts with Precinct Associations, and Statewide Splits map", "Connected",
     "Map and district list included with the app (WashingtonPrecincts.json.gz, WashingtonDistricts.json). Refresh with DataSourcesScripts/update_washington_areas.py after each primary and general election.",
     "13,774 precinct pieces from the 2026 general election map, with districts as of August 3, 2026. 71 pieces have no district list, so no local races are shown there.",
     "https://www.sos.wa.gov/elections/data-research/election-data-and-maps/precinct-shapefiles", WASHINGTON_CHECKED),
    ("Virginia: county, city, town and school board races", "Local", VIRGINIA, "Connected",
     "Read from the local offices candidate list for each election, as shown on the state's web page (VirginiaElections). The site asks automated programs not to download its spreadsheets, so lists posted only as spreadsheets are skipped.",
     "All 133 counties and cities, and 189 towns. Checked against the official results of November 2023 to 2026: every race loaded was matched to exactly the precincts that voted on it. Loaded 456 races for November 2026. Left out: 29 races for wards of towns, which aren't on the map. The August 2026 primary and most special elections were posted only as spreadsheets. The November 2, 2027 lists are posted after filing closes in the summer.",
     VIRGINIA_LISTS, VIRGINIA_CHECKED),
    ("Virginia: local referendums", "Local", VIRGINIA, "Connected",
     "Read from the referendum list for each election, as shown on the state's web page, with the ballot wording.",
     "Questions for a whole county or city, or for a town named in the question. Loaded 64 for November 2026. Questions for part of a county are left out. The April 6, 2027 referendum is posted only as a spreadsheet, so it is skipped.",
     VIRGINIA_LISTS, VIRGINIA_CHECKED),
    ("Virginia: election district boundaries", "Local", "Virginia Department of Elections: GIS files of election districts and precincts; official election results", "Connected",
     "Map and district list included with the app (VirginiaPrecincts.json.gz, VirginiaAreas.json). Which districts each precinct votes in comes from the official results of past elections. Refresh with DataSourcesScripts/update_virginia_areas.py after each November election.",
     "2,532 precincts and 597 districts, with results from November 2023 to November 2026. 9 new precincts take the districts of the others with the same district number.",
     "https://www.elections.virginia.gov/casting-a-ballot/redistricting/gis/", VIRGINIA_CHECKED),
    ("Virginia: town codes", "Local", "U.S. Census Bureau 2025 Gazetteer", "Connected",
     "Links town names in the state's lists to the census place code Geocodio returns (VirginiaAreas.json).",
     "189 towns.",
     "https://www2.census.gov/geo/docs/maps-data/data/gazetteer/2025_Gazetteer/2025_gaz_place_51.txt", VIRGINIA_CHECKED),
    ("Connecticut: town races", "Local", CONNECTICUT, "Connected",
     "Read from the JSON files behind the state's Election Center site, where each town enters its own ballot (ConnecticutElections). Covers municipal elections, primaries, town special elections and, in state elections, Registrar of Voters. Someone nominated by several parties is listed once, with each party. Write-in candidates are left out.",
     "All 169 towns. In the November 2025 municipal election: 1,575 town-wide races with 4,765 candidates in 168 towns, each of which got votes from the whole town in the official results. Left out: 252 races for wards, council districts and areas in 31 cities and towns, which aren't on any current map. Borough and fire district elections aren't on the site. November 2, 2027 candidates appear once towns enter them, usually in September.",
     CONNECTICUT_SITE, CONNECTICUT_CHECKED),
    ("Connecticut: town ballot questions", "Local", CONNECTICUT, "Connected",
     "Read from the same site, with the ballot wording.",
     "Questions for a whole town. 92 in 32 towns in November 2025. Questions listed under most towns are state questions and are left out. Town meetings and referendums held on other days aren't on the site.",
     CONNECTICUT_SITE, CONNECTICUT_CHECKED),
    ("Connecticut: town codes", "Local", "U.S. Census Bureau 2025 Gazetteer", "Connected",
     "Links town names on the state's site to the census county subdivision code Geocodio returns (ConnecticutTowns.json). Refresh with DataSourcesScripts/update_connecticut_towns.py.",
     "169 towns.",
     "https://www2.census.gov/geo/docs/maps-data/data/gazetteer/2025_Gazetteer/2025_gaz_cousubs_09.txt", CONNECTICUT_CHECKED),
    ("Other states: county, city, school board, judicial and special district races and referendums", "Local", "None yet", "Not connected",
     "Google is not used for local races because its coverage is incomplete. Each state needs its own importer, or a paid provider below.",
     "No local races are shown outside Connecticut, Minnesota, North Carolina, Virginia, Washington and Wisconsin.", "See the provider rows below", PROVIDERS_CHECKED),
    ("Statewide races and referendums far in advance", "State", "Hand-checked list (VerifiedBallots.json)", "Connected",
     "Entered by hand from the source listed on the Verified Ballot Items sheet.",
     "Only the items on that sheet. It must be updated by hand.", "See the Verified Ballot Items sheet", CHECKED),
    ("Voter's districts", "All", "Geocodio API", "Connected",
     "Turns an address into congressional and state legislative districts. In Minnesota and North Carolina, also the county, city or township, school district, and map location. In Connecticut, also the town. In Virginia, also the town and map location. In Washington, also the map location. In Wisconsin, also the school districts.",
     "All states, DC and territories. Minnesota and North Carolina addresses use two extra lookups each, and Connecticut, Virginia and Wisconsin addresses one.", "https://www.geocod.io/docs/", MINNESOTA_CHECKED),
    ("Photos of members of Congress", "Federal", "unitedstates/images (official portraits)", "Connected",
     "Matched by FEC candidate ID. Refresh with DataSourcesScripts/update_congress_photos.py.",
     "Current members with a portrait.", "https://github.com/unitedstates/images", CHECKED),
    ("Photos of other candidates", "Federal", "Wikimedia Commons", "Connected",
     "Freely licensed photos, each checked against the person's FEC filing and shown with a credit.",
     "Only the people on the Candidate Photos sheet. Most new candidates have no free photo.", "https://commons.wikimedia.org/", CHECKED),
    ("Local races and referendums", "Local", "BallotReady (CivicEngine) API", "Not connected: paid",
     "Would supply local races, candidates and measures by address.",
     "BallotReady says it covers all levels of government. Price and test key on request.", "https://organizations.ballotready.org/data-products", PROVIDERS_CHECKED),
    ("Local races and referendums", "Local", "Ballotpedia API", "Not connected: paid",
     "Would supply local races, candidates and measures by map location (elections_by_point).",
     "For 2027: the 100 largest cities, plus 38 states with all county-run elections and elections run by cities of at least 5,000 people. Lists are typically ready about 4 weeks before each election. Packages start at $500.",
     "https://ballotpedia.org/Ballotpedia:Buy_Political_Data", PROVIDERS_CHECKED),
    ("Larger cities and school districts", "Local", "Democracy Works Elections API", "Not connected: pricing on request",
     "Would add races and measures, which it gets from Ballotpedia.",
     "Local coverage focuses on the 100 largest cities and about 475 school districts.", "https://data.democracy.works/api-ballot-info", CHECKED),
]

# Source column on each catalog sheet, by the value in its Level column.
ROW_SOURCES = {
    "Federal": f"FEC API; {GOOGLE} (final ballot)",
    "State – Executive": f"{GOOGLE} (when published); hand-checked list",
    "State – Upper Chamber": f"{GOOGLE} (when published); Geocodio (districts)",
    "State – Lower Chamber": f"{GOOGLE} (when published); Geocodio (districts)",
    "Local – County": "Not connected yet",
    "Local – Municipal": "Not connected yet",
    "Local – Township": "Not connected yet",
    "Local – School District": "Not connected yet",
}

# The same for local rows in states with a local source, by state and level.
STATE_SOURCES = {
    # Connecticut has no county governments, and boards of education are elected by the whole town.
    **{("Connecticut", level): f"{CONNECTICUT} (when published): town-wide races only" for level in ROW_SOURCES if level.startswith("Local") and level != "Local – County"},
    **{("Minnesota", level): f"{MINNESOTA} (when published)" for level in ROW_SOURCES if level.startswith("Local")},
    **{("North Carolina", level): f"{NORTH_CAROLINA} (when published)" for level in ROW_SOURCES if level.startswith("Local") and level != "Local – Township"},
    **{("Virginia", level): f"{VIRGINIA} (when published)" for level in ROW_SOURCES if level.startswith("Local") and level != "Local – Township"},
    **{("Washington", level): f"{WASHINGTON} (when published)" for level in ROW_SOURCES if level.startswith("Local") and level != "Local – Township"},
    ("Wisconsin", "Local – School District"): f"{WISCONSIN}: referendums only",
}

# Outdated text on the guide sheet, as {source: {column: text}}.
GUIDE = "Data Sources & Geocodio Guide"
GUIDE_FIXES = {
    GOOGLE: {
        "Key Capabilities & Endpoints": "Endpoints:\n  - /v2/elections: Returns active election dates/IDs\n  - /v2/voterinfo: Returns candidate ballot lines and referenda for a specific voter address & election\n  - /v2/representatives: Shut down by Google in 2025; no longer used",
        "Coffeehouse App Integration Strategy": "CONNECTED in Coffeehouse.Api (GoogleBallotService).\nSupplies federal and state races and referenda for the voter's address once they are published, often a few weeks before Election Day. Not used for local races.\nSee the Ballot Data Sources sheet.",
    },
    "Federal Election Commission (FEC) API": {
        "Coffeehouse App Integration Strategy": "CONNECTED in Coffeehouse.Api (FederalRaceService).\nSupplies the 2028 candidates for President, U.S. Senate and U.S. House.",
    },
    "State Secretary of State & County Clerks": {
        "Coffeehouse App Integration Strategy": "CONNECTED for Connecticut (ConnecticutElections), Minnesota (MinnesotaElectionFiles), North Carolina (NorthCarolinaElectionFiles), Virginia (VirginiaElections) and Washington (WashingtonElections) in Coffeehouse.Api.\nSupplies local races and referenda from each state's election files. Other states are not connected yet.\nSee the Ballot Data Sources sheet.",
    },
    "Ballotpedia API & Editorial Data": {
        "Coffeehouse App Integration Strategy": "NOT CONNECTED: requires a paid agreement.\nWould fill in school boards, county commissioners, municipal ballot measures and judicial elections.",
    },
}


def primary_rows():
    yield ("State", "Election", "Election Date", "President", "Congress", "Ballot Type", "Date Rule", "Source", "Last Checked")
    with open(PRIMARIES, encoding="utf-8") as f:
        for p in json.load(f):
            yield (p["state"], p["name"], date.fromisoformat(p["date"]), "Yes" if p["presidential"] else "No",
                   "Yes" if p["congressional"] else "No",
                   "All parties together (except President)" if p.get("allPartiesTogether") else "Separate by party",
                   p["rule"], p["sourceUrl"], date.fromisoformat(p["checkedOn"]))


def verified_rows():
    yield ("State", "Election", "Election Date", "Type", "Race or Measure", "Candidates", "Source", "Last Checked")
    with open(VERIFIED, encoding="utf-8") as f:
        for election in json.load(f):
            day = date.fromisoformat(election["date"])
            for kind, items in (("Race", election.get("contests", [])), ("Referendum", election.get("referendums", []))):
                for item in items:
                    candidates = ", ".join(c["name"] for c in item.get("candidates", []))
                    yield (election["state"], election["name"], day, kind, item.get("office") or item["title"],
                           candidates or ("None listed yet" if kind == "Race" else "Not applicable"),
                           item["sourceUrl"], date.fromisoformat(item["checkedOn"]))


def photo_rows():
    yield ("Candidate", "FEC Candidate ID", "Photo", "Credit and License", "Source", "Last Checked")
    with open(PHOTOS, encoding="utf-8") as f:
        for photo in json.load(f)["checked"]:
            yield (photo["name"], ", ".join(photo["fecIds"]), photo["url"], photo["credit"], photo["sourceUrl"], CHECKED)
    people = {}
    with open(VERIFIED, encoding="utf-8") as f:
        for election in json.load(f):
            for contest in election.get("contests", []):
                for person in contest.get("candidates", []):
                    if person.get("photoUrl"):
                        people[person["name"]] = (person, contest["checkedOn"])
    for name, (person, checked) in sorted(people.items()):
        yield (name, "Not applicable", person["photoUrl"], person["photoCredit"], person["photoSourceUrl"], date.fromisoformat(checked))


def write_sheet(wb, title, rows, widths, position):
    """Creates a sheet that looks like the guide sheet."""
    guide = wb[GUIDE]
    if title in wb.sheetnames:
        del wb[title]
    ws = wb.create_sheet(title, position)
    for r, row in enumerate(rows, start=1):
        for c, value in enumerate(row, start=1):
            cell = ws.cell(r, c, value)
            model = guide.cell(1 if r == 1 else 2, 1 if r == 1 else 2)
            cell.font, cell.fill, cell.border = copy(model.font), copy(model.fill), copy(model.border)
            cell.alignment = copy(model.alignment) if r == 1 else Alignment(wrap_text=True, vertical="top")
            if isinstance(value, date):
                cell.number_format = "mmm d, yyyy"
            if r > 1 and isinstance(value, str) and value.startswith("https://"):
                cell.hyperlink = value
                cell.font = copy(guide.cell(2, 3).font)
    for letter, width in zip("ABCDEFGHI", widths):
        ws.column_dimensions[letter].width = width
    ws.freeze_panes = "A2"
    ws.auto_filter.ref = ws.dimensions


def main():
    wb = openpyxl.load_workbook(WORKBOOK)

    for ws in wb:
        header = [cell.value for cell in ws[1]]
        if "Primary Data Source" not in header:
            continue
        column = header.index("Primary Data Source") + 1
        for row in range(2, ws.max_row + 1):
            level = ws.cell(row, 1).value
            if level:
                ws.cell(row, column).value = STATE_SOURCES.get((ws.cell(row, 2).value, level), ROW_SOURCES[level])

    guide = wb[GUIDE]
    header = [cell.value for cell in guide[1]]
    fixed = set()
    for row in range(2, guide.max_row + 1):
        name = guide.cell(row, 1).value
        for title, text in GUIDE_FIXES.get(name, {}).items():
            guide.cell(row, header.index(title) + 1).value = text
            fixed.add(name)
    assert fixed == set(GUIDE_FIXES), f"Guide rows not found: {set(GUIDE_FIXES) - fixed}"

    write_sheet(wb, "Ballot Data Sources", SOURCES, (34, 16, 34, 22, 48, 48, 48, 15), 0)
    write_sheet(wb, "Primary Dates", primary_rows(), (9, 42, 16, 12, 12, 24, 44, 60, 15), 1)
    write_sheet(wb, "Verified Ballot Items", verified_rows(), (9, 42, 16, 13, 52, 28, 60, 15), 2)
    write_sheet(wb, "Candidate Photos", photo_rows(), (28, 20, 48, 36, 70, 15), 3)
    for ws in wb:
        ws.sheet_view.tabSelected = ws.title == wb.worksheets[0].title
    wb.active = 0
    wb.save(WORKBOOK)
    print(f"Updated {os.path.basename(WORKBOOK)}")


if __name__ == "__main__":
    main()
