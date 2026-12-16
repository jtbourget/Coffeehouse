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

GOOGLE = "Google Civic Information API"
GOOGLE_URL = "https://developers.google.com/civic-information/docs/v2/elections/voterInfoQuery"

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
    ("County, city, school board, judicial and special district races", "Local", GOOGLE, "Connected",
     "Looked up by address for each upcoming election.",
     "Added when published. Small local elections are often missing.", GOOGLE_URL, CHECKED),
    ("State and local referendums", "State and Local", GOOGLE, "Connected",
     "Looked up by address for each upcoming election.",
     "Added when published. Not every local measure is included.", GOOGLE_URL, CHECKED),
    ("Statewide races and referendums far in advance", "State", "Hand-checked list (VerifiedBallots.json)", "Connected",
     "Entered by hand from the source listed on the Verified Ballot Items sheet.",
     "Only the items on that sheet. It must be updated by hand.", "See the Verified Ballot Items sheet", CHECKED),
    ("Voter's districts", "All", "Geocodio API", "Connected",
     "Turns an address into congressional and state legislative districts.",
     "All states, DC and territories.", "https://www.geocod.io/docs/", CHECKED),
    ("Photos of members of Congress", "Federal", "unitedstates/images (official portraits)", "Connected",
     "Matched by FEC candidate ID. Refresh with DataSourcesScripts/update_congress_photos.py.",
     "Current members with a portrait.", "https://github.com/unitedstates/images", CHECKED),
    ("Photos of other candidates", "Federal", "Wikimedia Commons", "Connected",
     "Freely licensed photos, each checked against the person's FEC filing and shown with a credit.",
     "Only the people on the Candidate Photos sheet. Most new candidates have no free photo.", "https://commons.wikimedia.org/", CHECKED),
    ("Complete local races and referendums", "Local", "BallotReady (CivicEngine) API", "Not connected: paid",
     "Would fill in local races that Google does not list.",
     "Federal, state and local. Price must be confirmed with the company.", "https://organizations.ballotready.org/data-products", CHECKED),
    ("Complete local races and referendums", "Local", "Ballotpedia data", "Not connected: paid",
     "Would fill in candidates and measures that Google does not list.",
     "Data packages start at $500, according to Ballotpedia.", "https://ballotpedia.org/Ballotpedia:Buy_Political_Data", CHECKED),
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
    "Local – County": f"{GOOGLE} (when published)",
    "Local – Municipal": f"{GOOGLE} (when published)",
    "Local – Township": f"{GOOGLE} (when published)",
    "Local – School District": f"{GOOGLE} (when published)",
}

# Outdated text on the guide sheet, as {source: {column: text}}.
GUIDE = "Data Sources & Geocodio Guide"
GUIDE_FIXES = {
    GOOGLE: {
        "Key Capabilities & Endpoints": "Endpoints:\n  - /v2/elections: Returns active election dates/IDs\n  - /v2/voterinfo: Returns candidate ballot lines and referenda for a specific voter address & election\n  - /v2/representatives: Shut down by Google in 2025; no longer used",
        "Coffeehouse App Integration Strategy": "CONNECTED in Coffeehouse.Api (GoogleBallotService).\nSupplies state and local races and referenda for the voter's address once they are published, often a few weeks before Election Day.\nSee the Ballot Data Sources sheet.",
    },
    "Federal Election Commission (FEC) API": {
        "Coffeehouse App Integration Strategy": "CONNECTED in Coffeehouse.Api (FederalRaceService).\nSupplies the 2028 candidates for President, U.S. Senate and U.S. House.",
    },
    "Ballotpedia API & Editorial Data": {
        "Coffeehouse App Integration Strategy": "NOT CONNECTED: requires a paid agreement.\nWould fill in school boards, county commissioners, municipal ballot measures and judicial elections that Google does not list.",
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
                ws.cell(row, column).value = ROW_SOURCES[level]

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
