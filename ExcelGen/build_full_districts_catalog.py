"""
Comprehensive U.S. Districts Reference Generator for Coffeehouse App.
Enumerates EVERY single-member federal, state, and local district:
  1. Federal Districts (President, Senate seats, House single-member districts + delegates)
  2. State Legislative Districts (Every Senate & House/Assembly single-member district across all 50 states + statewide offices)
  3. Counties & Parishes (All ~3,222 counties/boroughs/parishes from Census 2025)
  4. Municipalities (All ~32,350 cities, towns, villages, CDPs from Census 2025)
  5. Townships & County Subdivisions (All ~36,427 minor civil divisions from Census 2025)
  6. School Districts (All ~13,143 public school districts from Census SAIPE 2023)
  7. Data Sources & Geocodio Guide (In-depth integration reference)
  8. Summary & Statistics
"""

import concurrent.futures
import io
import os
import sys
import time
import urllib.request
import urllib.error

import openpyxl
from openpyxl.styles import Font, PatternFill, Alignment, Border, Side
from openpyxl.utils import get_column_letter

BASE_DIR = os.path.dirname(os.path.abspath(__file__))
CACHE_DIR = os.path.join(BASE_DIR, "census_cache")
os.makedirs(CACHE_DIR, exist_ok=True)

OUTPUT_FILENAME = "US_Districts_Comprehensive.xlsx"
OUTPUT_PATH = os.path.join(BASE_DIR, "..", OUTPUT_FILENAME)
ALT_OUTPUT_PATH = os.path.join(BASE_DIR, "..", "US_Districts_Reference.xlsx")

# ── Styling ──────────────────────────────────────────────────────────────────
HEADER_FONT = Font(name="Calibri", bold=True, color="FFFFFF", size=11)
HEADER_FILL = PatternFill(start_color="261E1B", end_color="261E1B", fill_type="solid")
SECTION_FONT = Font(name="Calibri", bold=True, color="FFFFFF", size=11)
SECTION_FILL = PatternFill(start_color="4A3833", end_color="4A3833", fill_type="solid")
BOLD_FONT = Font(name="Calibri", bold=True, size=11)
LINK_FONT = Font(name="Calibri", color="0563C1", underline="single", size=11)
THIN_BORDER = Border(
    left=Side(style="thin", color="D3D3D3"),
    right=Side(style="thin", color="D3D3D3"),
    top=Side(style="thin", color="D3D3D3"),
    bottom=Side(style="thin", color="D3D3D3"),
)

FIPS_TO_STATE = {
    "01": ("Alabama", "AL"), "02": ("Alaska", "AK"), "04": ("Arizona", "AZ"),
    "05": ("Arkansas", "AR"), "06": ("California", "CA"), "08": ("Colorado", "CO"),
    "09": ("Connecticut", "CT"), "10": ("Delaware", "DE"), "11": ("District of Columbia", "DC"),
    "12": ("Florida", "FL"), "13": ("Georgia", "GA"), "15": ("Hawaii", "HI"),
    "16": ("Idaho", "ID"), "17": ("Illinois", "IL"), "18": ("Indiana", "IN"),
    "19": ("Iowa", "IA"), "20": ("Kansas", "KS"), "21": ("Kentucky", "KY"),
    "22": ("Louisiana", "LA"), "23": ("Maine", "ME"), "24": ("Maryland", "MD"),
    "25": ("Massachusetts", "MA"), "26": ("Michigan", "MI"), "27": ("Minnesota", "MN"),
    "28": ("Mississippi", "MS"), "29": ("Missouri", "MO"), "30": ("Montana", "MT"),
    "31": ("Nebraska", "NE"), "32": ("Nevada", "NV"), "33": ("New Hampshire", "NH"),
    "34": ("New Jersey", "NJ"), "35": ("New Mexico", "NM"), "36": ("New York", "NY"),
    "37": ("North Carolina", "NC"), "38": ("North Dakota", "ND"), "39": ("Ohio", "OH"),
    "40": ("Oklahoma", "OK"), "41": ("Oregon", "OR"), "42": ("Pennsylvania", "PA"),
    "44": ("Rhode Island", "RI"), "45": ("South Carolina", "SC"), "46": ("South Dakota", "SD"),
    "47": ("Tennessee", "TN"), "48": ("Texas", "TX"), "49": ("Utah", "UT"),
    "50": ("Vermont", "VT"), "51": ("Virginia", "VA"), "53": ("Washington", "WA"),
    "54": ("West Virginia", "WV"), "55": ("Wisconsin", "WI"), "56": ("Wyoming", "WY"),
    "60": ("American Samoa", "AS"), "66": ("Guam", "GU"),
    "69": ("Northern Mariana Islands", "MP"), "72": ("Puerto Rico", "PR"),
    "78": ("U.S. Virgin Islands", "VI"),
}

ABBR_TO_STATE = {v[1]: v[0] for v in FIPS_TO_STATE.values()}
STATE_TO_ABBR = {v[0]: v[1] for v in FIPS_TO_STATE.values()}

STATES_50 = [
    "Alabama", "Alaska", "Arizona", "Arkansas", "California", "Colorado",
    "Connecticut", "Delaware", "Florida", "Georgia", "Hawaii", "Idaho",
    "Illinois", "Indiana", "Iowa", "Kansas", "Kentucky", "Louisiana",
    "Maine", "Maryland", "Massachusetts", "Michigan", "Minnesota",
    "Mississippi", "Missouri", "Montana", "Nebraska", "Nevada",
    "New Hampshire", "New Jersey", "New Mexico", "New York",
    "North Carolina", "North Dakota", "Ohio", "Oklahoma", "Oregon",
    "Pennsylvania", "Rhode Island", "South Carolina", "South Dakota",
    "Tennessee", "Texas", "Utah", "Vermont", "Virginia", "Washington",
    "West Virginia", "Wisconsin", "Wyoming",
]

ALL_FIPS = [
    "01","02","04","05","06","08","09","10","11","12","13","15","16","17","18","19","20",
    "21","22","23","24","25","26","27","28","29","30","31","32","33","34","35","36","37",
    "38","39","40","41","42","44","45","46","47","48","49","50","51","53","54","55","56","72"
]

# 2020 Census Apportionment for 435 House seats
HOUSE_SEATS = {
    "Alabama": 7, "Alaska": 1, "Arizona": 9, "Arkansas": 4,
    "California": 52, "Colorado": 8, "Connecticut": 5, "Delaware": 1,
    "Florida": 28, "Georgia": 14, "Hawaii": 2, "Idaho": 2,
    "Illinois": 17, "Indiana": 9, "Iowa": 4, "Kansas": 4,
    "Kentucky": 6, "Louisiana": 6, "Maine": 2, "Maryland": 8,
    "Massachusetts": 9, "Michigan": 13, "Minnesota": 8, "Mississippi": 4,
    "Missouri": 8, "Montana": 2, "Nebraska": 3, "Nevada": 4,
    "New Hampshire": 2, "New Jersey": 12, "New Mexico": 3, "New York": 26,
    "North Carolina": 14, "North Dakota": 1, "Ohio": 15, "Oklahoma": 5,
    "Oregon": 6, "Pennsylvania": 17, "Rhode Island": 2, "South Carolina": 7,
    "South Dakota": 1, "Tennessee": 9, "Texas": 38, "Utah": 4,
    "Vermont": 1, "Virginia": 11, "Washington": 10, "West Virginia": 2,
    "Wisconsin": 8, "Wyoming": 1,
}

# Senate classes: Class I (2024, 2030), Class II (2026, 2032), Class III (2028, 2034)
SENATE_CLASSES = {
    "AL": (2, 3), "AK": (2, 3), "AZ": (1, 3), "AR": (2, 3),
    "CA": (1, 3), "CO": (2, 3), "CT": (1, 3), "DE": (1, 2),
    "FL": (1, 3), "GA": (2, 3), "HI": (1, 3), "ID": (2, 3),
    "IL": (2, 3), "IN": (1, 3), "IA": (2, 3), "KS": (2, 3),
    "KY": (2, 3), "LA": (2, 3), "ME": (1, 2), "MD": (1, 3),
    "MA": (1, 2), "MI": (1, 2), "MN": (1, 2), "MS": (1, 2),
    "MO": (1, 3), "MT": (1, 2), "NE": (1, 2), "NV": (1, 3),
    "NH": (2, 3), "NJ": (1, 2), "NM": (1, 2), "NY": (1, 3),
    "NC": (2, 3), "ND": (1, 3), "OH": (1, 3), "OK": (2, 3),
    "OR": (2, 3), "PA": (1, 3), "RI": (1, 2), "SC": (2, 3),
    "SD": (2, 3), "TN": (1, 2), "TX": (1, 2), "UT": (1, 3),
    "VT": (1, 3), "VA": (1, 2), "WA": (1, 3), "WV": (1, 2),
    "WI": (1, 3), "WY": (1, 2),
}

# State legislatures: (Upper Chamber Name, Upper Seats, Upper Term, Lower Chamber Name, Lower Seats, Lower Term)
STATE_LEGISLATURES = {
    "Alabama": ("Senate", 35, 4, "House of Representatives", 105, 4),
    "Alaska": ("Senate", 20, 4, "House of Representatives", 40, 2),
    "Arizona": ("Senate", 30, 2, "House of Representatives", 60, 2),
    "Arkansas": ("Senate", 35, 4, "House of Representatives", 100, 2),
    "California": ("Senate", 40, 4, "Assembly", 80, 2),
    "Colorado": ("Senate", 35, 4, "House of Representatives", 65, 2),
    "Connecticut": ("Senate", 36, 2, "House of Representatives", 151, 2),
    "Delaware": ("Senate", 21, 4, "House of Representatives", 41, 2),
    "Florida": ("Senate", 40, 4, "House of Representatives", 120, 2),
    "Georgia": ("Senate", 56, 2, "House of Representatives", 180, 2),
    "Hawaii": ("Senate", 25, 4, "House of Representatives", 51, 2),
    "Idaho": ("Senate", 35, 2, "House of Representatives", 70, 2),
    "Illinois": ("Senate", 59, 4, "House of Representatives", 118, 2),
    "Indiana": ("Senate", 50, 4, "House of Representatives", 100, 2),
    "Iowa": ("Senate", 50, 4, "House of Representatives", 100, 2),
    "Kansas": ("Senate", 40, 4, "House of Representatives", 125, 2),
    "Kentucky": ("Senate", 38, 4, "House of Representatives", 100, 2),
    "Louisiana": ("Senate", 39, 4, "House of Representatives", 105, 4),
    "Maine": ("Senate", 35, 2, "House of Representatives", 151, 2),
    "Maryland": ("Senate", 47, 4, "House of Delegates", 141, 4),
    "Massachusetts": ("Senate", 40, 2, "House of Representatives", 160, 2),
    "Michigan": ("Senate", 38, 4, "House of Representatives", 110, 2),
    "Minnesota": ("Senate", 67, 4, "House of Representatives", 134, 2),
    "Mississippi": ("Senate", 52, 4, "House of Representatives", 122, 4),
    "Missouri": ("Senate", 34, 4, "House of Representatives", 163, 2),
    "Montana": ("Senate", 50, 4, "House of Representatives", 100, 2),
    "Nebraska": ("Legislature (Unicameral)", 49, 4, None, 0, 0),
    "Nevada": ("Senate", 21, 4, "Assembly", 42, 2),
    "New Hampshire": ("Senate", 24, 2, "House of Representatives", 400, 2),
    "New Jersey": ("Senate", 40, 4, "General Assembly", 80, 2),
    "New Mexico": ("Senate", 42, 4, "House of Representatives", 70, 2),
    "New York": ("Senate", 63, 2, "Assembly", 150, 2),
    "North Carolina": ("Senate", 50, 2, "House of Representatives", 120, 2),
    "North Dakota": ("Senate", 47, 4, "House of Representatives", 94, 4),
    "Ohio": ("Senate", 33, 4, "House of Representatives", 99, 2),
    "Oklahoma": ("Senate", 48, 4, "House of Representatives", 101, 2),
    "Oregon": ("Senate", 30, 4, "House of Representatives", 60, 2),
    "Pennsylvania": ("Senate", 50, 4, "House of Representatives", 203, 2),
    "Rhode Island": ("Senate", 38, 2, "House of Representatives", 75, 2),
    "South Carolina": ("Senate", 46, 4, "House of Representatives", 124, 2),
    "South Dakota": ("Senate", 35, 2, "House of Representatives", 70, 2),
    "Tennessee": ("Senate", 33, 4, "House of Representatives", 99, 2),
    "Texas": ("Senate", 31, 4, "House of Representatives", 150, 2),
    "Utah": ("Senate", 29, 4, "House of Representatives", 75, 2),
    "Vermont": ("Senate", 30, 2, "House of Representatives", 150, 2),
    "Virginia": ("Senate", 40, 4, "House of Delegates", 100, 2),
    "Washington": ("Senate", 49, 4, "House of Representatives", 98, 2),
    "West Virginia": ("Senate", 17, 4, "House of Delegates", 100, 2),
    "Wisconsin": ("Senate", 33, 4, "Assembly", 99, 2),
    "Wyoming": ("Senate", 31, 4, "House of Representatives", 62, 2),
}

# Statewide executive offices: (gov_term, has_lt_gov, has_ag, has_sos, has_treasurer)
STATEWIDE_OFFICES = {
    "Alabama": (4, True, True, True, True),
    "Alaska": (4, True, True, False, False),
    "Arizona": (4, False, True, True, True),
    "Arkansas": (4, True, True, True, True),
    "California": (4, True, True, True, True),
    "Colorado": (4, True, True, True, True),
    "Connecticut": (4, True, True, True, True),
    "Delaware": (4, True, True, False, True),
    "Florida": (4, True, True, False, False),
    "Georgia": (4, True, True, True, False),
    "Hawaii": (4, True, True, False, False),
    "Idaho": (4, True, True, True, True),
    "Illinois": (4, True, True, True, True),
    "Indiana": (4, True, True, True, True),
    "Iowa": (4, True, True, True, True),
    "Kansas": (4, True, True, True, True),
    "Kentucky": (4, True, True, True, True),
    "Louisiana": (4, True, True, True, True),
    "Maine": (4, False, True, True, True),
    "Maryland": (4, True, True, False, False),
    "Massachusetts": (4, True, True, True, True),
    "Michigan": (4, True, True, True, False),
    "Minnesota": (4, True, True, True, False),
    "Mississippi": (4, True, True, True, True),
    "Missouri": (4, True, True, True, True),
    "Montana": (4, True, True, True, False),
    "Nebraska": (4, True, True, True, True),
    "Nevada": (4, True, True, True, True),
    "New Hampshire": (2, False, False, False, False),
    "New Jersey": (4, True, True, False, False),
    "New Mexico": (4, True, True, True, True),
    "New York": (4, True, True, False, False),
    "North Carolina": (4, True, True, True, True),
    "North Dakota": (4, True, True, True, True),
    "Ohio": (4, True, True, True, True),
    "Oklahoma": (4, True, True, False, True),
    "Oregon": (4, False, True, True, True),
    "Pennsylvania": (4, True, True, False, True),
    "Rhode Island": (4, True, True, True, True),
    "South Carolina": (4, True, True, True, True),
    "South Dakota": (4, True, True, True, True),
    "Tennessee": (4, True, False, False, False),
    "Texas": (4, True, True, False, False),
    "Utah": (4, True, True, False, True),
    "Vermont": (2, True, True, True, True),
    "Virginia": (4, True, True, False, False),
    "Washington": (4, True, True, True, True),
    "West Virginia": (4, False, True, True, True),
    "Wisconsin": (4, True, True, True, True),
    "Wyoming": (4, False, False, True, True),
}


# ── Fast Caching Download Helpers ────────────────────────────────────────────

def cached_download(url, filename):
    filepath = os.path.join(CACHE_DIR, filename)
    if os.path.exists(filepath):
        with open(filepath, "r", encoding="latin1") as f:
            return f.read()
    try:
        req = urllib.request.Request(url, headers={"User-Agent": "CoffeehouseBot/1.0"})
        with urllib.request.urlopen(req, timeout=25) as resp:
            content = resp.read().decode("latin1")
        with open(filepath, "w", encoding="latin1") as f:
            f.write(content)
        return content
    except Exception as e:
        return None


def fetch_all_state_files(file_type):
    """Fetch all 52 state files in parallel using ThreadPoolExecutor."""
    def worker(fips):
        fn = f"2025_gaz_{file_type}_{fips}.txt"
        url = f"https://www2.census.gov/geo/docs/maps-data/data/gazetteer/2025_Gazetteer/{fn}"
        data = cached_download(url, fn)
        return fips, data

    results = {}
    with concurrent.futures.ThreadPoolExecutor(max_workers=16) as ex:
        futures = {ex.submit(worker, fips): fips for fips in ALL_FIPS}
        for fut in concurrent.futures.as_completed(futures):
            fips, data = fut.result()
            if data:
                results[fips] = data
    return results


def parse_gaz_text(text):
    """Parse pipe-separated or tab-separated Gazetteer file lines."""
    if not text:
        return []
    lines = text.strip().splitlines()
    if len(lines) < 2:
        return []
    delim = "|" if "|" in lines[0] else "\t"
    headers = [h.strip() for h in lines[0].split(delim)]
    rows = []
    for line in lines[1:]:
        parts = [p.strip() for p in line.split(delim)]
        if len(parts) >= len(headers):
            row = dict(zip(headers, parts))
            rows.append(row)
    return rows


# ── Style Helper ─────────────────────────────────────────────────────────────

def format_sheet_header(ws, col_widths):
    ws.freeze_panes = "A2"
    ws.auto_filter.ref = ws.dimensions
    ws.row_dimensions[1].height = 28
    for col_idx in range(1, ws.max_column + 1):
        cell = ws.cell(row=1, column=col_idx)
        cell.font = HEADER_FONT
        cell.fill = HEADER_FILL
        cell.alignment = Alignment(horizontal="center", vertical="center", wrap_text=True)
        cell.border = THIN_BORDER

    for col_letter, width in col_widths.items():
        ws.column_dimensions[col_letter].width = width


# ═══════════════════════════════════════════════════════════════════════════════
# BUILDERS
# ═══════════════════════════════════════════════════════════════════════════════

def build_federal_sheet(wb):
    print("  [1/8] Generating Federal Districts Sheet...")
    ws = wb.active
    ws.title = "Federal Districts"

    headers = [
        "Level", "Office / Chamber", "State / Territory", "District ID",
        "District Name / Number", "District Type", "Seats", "Term (Years)",
        "Election Cycle", "Primary Data Source", "Geocodio Query / Field",
        "Notes & Jurisdiction Scope"
    ]
    ws.append(headers)

    # President
    ws.append([
        "Federal", "President of the United States", "Nationwide", "US-PRES-00",
        "Nationwide (All States + DC)", "Nationwide At-Large", 1, 4,
        "Every 4 years (next: 2028, 2032)",
        "Google Civic Information API, FEC, Ballotpedia",
        "?fields=cd (Electoral votes allocated by state)",
        "Electoral College system (538 total electors; 270 needed to win)"
    ])

    # Senate: 100 individual seats
    for state in STATES_50:
        abbr = STATE_TO_ABBR[state]
        c1, c2 = SENATE_CLASSES[abbr]
        cycle_years = {
            1: "Class 1 (e.g. 2024, 2030, 2036)",
            2: "Class 2 (e.g. 2026, 2032, 2038)",
            3: "Class 3 (e.g. 2028, 2034, 2040)",
        }
        ws.append([
            "Federal", "U.S. Senate", state, f"US-SEN-{abbr}-1",
            f"Seat 1 (Class {c1})", "Statewide Single-Member Seat", 1, 6,
            cycle_years[c1],
            "Google Civic Information API, FEC, Ballotpedia, OpenSecrets",
            "?fields=cd (resolves state; senators represent whole state)",
            f"{state} Senior/Junior Senate Seat (Class {c1})"
        ])
        ws.append([
            "Federal", "U.S. Senate", state, f"US-SEN-{abbr}-2",
            f"Seat 2 (Class {c2})", "Statewide Single-Member Seat", 1, 6,
            cycle_years[c2],
            "Google Civic Information API, FEC, Ballotpedia, OpenSecrets",
            "?fields=cd (resolves state; senators represent whole state)",
            f"{state} Senior/Junior Senate Seat (Class {c2})"
        ])

    # House: 435 individual single-member congressional districts
    for state in sorted(HOUSE_SEATS.keys()):
        abbr = STATE_TO_ABBR[state]
        seats = HOUSE_SEATS[state]
        if seats == 1:
            ws.append([
                "Federal", "U.S. House of Representatives", state, f"US-HR-{abbr}-AL",
                f"{abbr} At-Large Congressional District", "Single-Member District (At-Large)", 1, 2,
                "Every 2 years (next: 2026, 2028)",
                "Google Civic Information API, Geocodio, FEC, Ballotpedia",
                "?fields=cd -> congressional_districts.district_number ('AL')",
                f"Statewide single at-large congressional district for {state}"
            ])
        else:
            for d in range(1, seats + 1):
                ws.append([
                    "Federal", "U.S. House of Representatives", state, f"US-HR-{abbr}-{d:02d}",
                    f"{abbr} Congressional District {d}", "Single-Member District", 1, 2,
                    "Every 2 years (next: 2026, 2028)",
                    "Google Civic Information API, Geocodio, FEC, Ballotpedia",
                    f"?fields=cd -> congressional_districts.district_number ({d})",
                    f"{state}'s {d}th Congressional District (apportioned via 2020 Census)"
                ])

    # Territories & DC delegates
    territories = [
        ("District of Columbia", "DC", "Delegate", 2, "Every 2 years (next: 2026)"),
        ("Puerto Rico", "PR", "Resident Commissioner", 4, "Every 4 years (next: 2028)"),
        ("Guam", "GU", "Delegate", 2, "Every 2 years (next: 2026)"),
        ("U.S. Virgin Islands", "VI", "Delegate", 2, "Every 2 years (next: 2026)"),
        ("American Samoa", "AS", "Delegate", 2, "Every 2 years (next: 2026)"),
        ("Northern Mariana Islands", "MP", "Delegate", 2, "Every 2 years (next: 2026)"),
    ]
    for terr, abbr, title, term, cycle in territories:
        ws.append([
            "Federal", f"U.S. House – {title}", terr, f"US-HR-{abbr}-AL",
            f"{terr} At-Large {title}", "Non-Voting Delegate (At-Large)", 1, term,
            cycle,
            "Google Civic Information API, Ballotpedia",
            "?fields=cd",
            f"Non-voting congressional representation for {terr}"
        ])

    widths = {
        "A": 12, "B": 28, "C": 18, "D": 16, "E": 28, "F": 26,
        "G": 8, "H": 12, "I": 28, "J": 38, "K": 32, "L": 42
    }
    format_sheet_header(ws, widths)
    return ws.max_row - 1


def build_state_sheet(wb):
    print("  [2/8] Generating State Legislative & Executive Districts Sheet...")
    ws = wb.create_sheet("State Districts")

    headers = [
        "Level", "State", "Chamber / Office", "District ID",
        "District Name / Number", "District Type", "Seats", "Term (Years)",
        "Election Cycle", "Primary Data Source", "Geocodio Query / Field",
        "Notes & Redistricting Info"
    ]
    ws.append(headers)

    for state in STATES_50:
        abbr = STATE_TO_ABBR[state]
        gov = STATEWIDE_OFFICES[state]
        leg = STATE_LEGISLATURES[state]

        # Statewide executive positions
        ws.append([
            "State – Executive", state, "Governor", f"{abbr}-EXEC-GOV",
            f"{state} Governor", "Statewide At-Large", 1, gov[0],
            f"Every {gov[0]} years",
            "Google Civic Information API, Ballotpedia, State Elections Div",
            "?fields=stateleg (state level resolution)",
            f"Chief executive of {state}"
        ])
        if gov[1]:
            ws.append([
                "State – Executive", state, "Lieutenant Governor", f"{abbr}-EXEC-LTGOV",
                f"{state} Lieutenant Governor", "Statewide At-Large", 1, gov[0],
                f"Every {gov[0]} years",
                "Google Civic Information API, Ballotpedia",
                "?fields=stateleg",
                "Elected independently or jointly on ticket with Governor"
            ])
        if gov[2]:
            ws.append([
                "State – Executive", state, "Attorney General", f"{abbr}-EXEC-AG",
                f"{state} Attorney General", "Statewide At-Large", 1, gov[0],
                f"Every {gov[0]} years",
                "Google Civic Information API, Ballotpedia",
                "?fields=stateleg",
                "Chief legal officer of the state"
            ])
        if gov[3]:
            ws.append([
                "State – Executive", state, "Secretary of State", f"{abbr}-EXEC-SOS",
                f"{state} Secretary of State", "Statewide At-Large", 1, gov[0],
                f"Every {gov[0]} years",
                "Google Civic Information API, Ballotpedia",
                "?fields=stateleg",
                "Chief elections and corporate registrar official"
            ])
        if gov[4]:
            ws.append([
                "State – Executive", state, "Treasurer", f"{abbr}-EXEC-TREAS",
                f"{state} State Treasurer", "Statewide At-Large", 1, gov[0],
                f"Every {gov[0]} years",
                "Google Civic Information API, Ballotpedia",
                "?fields=stateleg",
                "Chief financial custodian of state funds"
            ])

        # Upper Chamber (State Senate)
        up_name, up_seats, up_term = leg[0], leg[1], leg[2]
        for d in range(1, up_seats + 1):
            district_label = f"{state} {up_name} District {d}"
            # Alaska uses lettered districts (A-T) for senate
            if abbr == "AK":
                letter = chr(64 + d)
                district_label = f"Alaska Senate District {letter}"
                dist_id = f"AK-SU-{letter}"
                dist_num = letter
            else:
                dist_id = f"{abbr}-SU-{d:03d}"
                dist_num = str(d)

            cycle_note = f"Every {up_term} years" + (" (staggered 2/4/4)" if up_term == 4 else "")
            ws.append([
                "State – Upper Chamber", state, f"State {up_name}", dist_id,
                district_label, "Single-Member Legislative District", 1, up_term,
                cycle_note,
                "Geocodio, Open States API, Ballotpedia, State Elections Div",
                "?fields=stateleg -> state_legislative_districts.senate",
                f"Seat {dist_num} of {up_seats} in {state} {up_name}"
            ])

        # Lower Chamber (State House / Assembly / Delegates)
        if leg[3] is not None:
            low_name, low_seats, low_term = leg[3], leg[4], leg[5]
            # Check for states with multi-member districts
            multi_member_states = {
                "AZ": (30, 2),  # 30 districts, 2 seats each
                "ID": (35, 2),  # 35 districts, 2 seats each
                "ND": (47, 2),  # 47 districts, 2 seats each
                "NJ": (40, 2),  # 40 districts, 2 seats each
                "SD": (35, 2),  # 35 districts, 2 seats each
                "WA": (49, 2),  # 49 districts, 2 seats each
            }

            if abbr in multi_member_states:
                num_districts, seats_per_dist = multi_member_states[abbr]
                for d in range(1, num_districts + 1):
                    for s in ["A", "B"] if seats_per_dist == 2 else range(1, seats_per_dist + 1):
                        ws.append([
                            "State – Lower Chamber", state, f"State {low_name}",
                            f"{abbr}-SL-{d:03d}-{s}",
                            f"{state} {low_name} District {d} (Position {s})",
                            f"Multi-Member District (Seat {s})", 1, low_term,
                            f"Every {low_term} years",
                            "Geocodio, Open States API, Ballotpedia, State Elections Div",
                            "?fields=stateleg -> state_legislative_districts.house",
                            f"District {d}, Position {s} in {state} {low_name}"
                        ])
            else:
                for d in range(1, low_seats + 1):
                    ws.append([
                        "State – Lower Chamber", state, f"State {low_name}",
                        f"{abbr}-SL-{d:03d}",
                        f"{state} {low_name} District {d}",
                        "Single-Member Legislative District", 1, low_term,
                        f"Every {low_term} years",
                        "Geocodio, Open States API, Ballotpedia, State Elections Div",
                        "?fields=stateleg -> state_legislative_districts.house",
                        f"Seat {d} of {low_seats} in {state} {low_name}"
                    ])

    widths = {
        "A": 18, "B": 18, "C": 26, "D": 16, "E": 36, "F": 28,
        "G": 8, "H": 12, "I": 28, "J": 38, "K": 34, "L": 42
    }
    format_sheet_header(ws, widths)
    return ws.max_row - 1


def build_county_sheet(wb, county_files):
    print("  [3/8] Generating Counties Sheet...")
    ws = wb.create_sheet("Counties & Parishes")

    headers = [
        "Level", "State", "County / Parish / Borough Name", "GEOID (FIPS)",
        "District / Jurisdiction Type", "Land Area (sq mi)", "Water Area (sq mi)",
        "Latitude", "Longitude", "Primary Data Source", "Geocodio Mapping",
        "Typical Elected Offices & Ballot Scope"
    ]
    ws.append(headers)

    count = 0
    for fips in sorted(county_files.keys()):
        raw = county_files[fips]
        records = parse_gaz_text(raw)
        for rec in records:
            usps = rec.get("USPS", "")
            state_name = ABBR_TO_STATE.get(usps, usps)
            geoid = rec.get("GEOID", "")
            name = rec.get("NAME", "")
            aland = rec.get("ALAND_SQMI", "")
            awater = rec.get("AWATER_SQMI", "")
            lat = rec.get("INTPTLAT", "")
            lng = rec.get("INTPTLONG", "")

            # Jurisdiction type distinction
            if usps == "LA":
                jtype = "Parish Government"
            elif usps == "AK":
                jtype = "Borough / Census Area"
            elif usps == "VA" and "city" in name.lower():
                jtype = "Independent City (County Equivalent)"
            else:
                jtype = "County Government"

            ws.append([
                "Local – County", state_name, name, geoid,
                jtype, aland, awater, lat, lng,
                "Ballotpedia, County Board of Elections, Google Civic Info API",
                "Address geocoding -> address_components.county",
                "County Board/Commissioners, Sheriff, Clerk, Treasurer, DA, Assessor, County referenda/bonds"
            ])
            count += 1

    widths = {
        "A": 14, "B": 18, "C": 28, "D": 14, "E": 24, "F": 16,
        "G": 16, "H": 12, "I": 12, "J": 36, "K": 32, "L": 46
    }
    format_sheet_header(ws, widths)
    return count


def build_municipality_sheet(wb, place_files):
    print("  [4/8] Generating Municipalities Sheet...")
    ws = wb.create_sheet("Municipalities")

    headers = [
        "Level", "State", "Municipality / Place Name", "Place Classification",
        "GEOID (FIPS)", "Land Area (sq mi)", "Latitude", "Longitude",
        "Primary Data Source", "Geocodio Mapping",
        "Typical Municipal Offices & Referenda"
    ]
    ws.append(headers)

    lsad_map = {
        "21": "Incorporated City",
        "25": "Incorporated Borough",
        "43": "Incorporated Town",
        "47": "Incorporated Village",
        "53": "City and Borough",
        "57": "Census Designated Place (CDP)",
    }

    count = 0
    for fips in sorted(place_files.keys()):
        raw = place_files[fips]
        records = parse_gaz_text(raw)
        for rec in records:
            usps = rec.get("USPS", "")
            state_name = ABBR_TO_STATE.get(usps, usps)
            geoid = rec.get("GEOID", "")
            name = rec.get("NAME", "")
            lsad = rec.get("LSAD", "")
            aland = rec.get("ALAND_SQMI", "")
            lat = rec.get("INTPTLAT", "")
            lng = rec.get("INTPTLONG", "")

            name_lower = name.lower()
            if "cdp" in name_lower:
                classification = "Census Designated Place (CDP)"
            elif name_lower.endswith(" city") or " city " in name_lower:
                classification = "Incorporated City"
            elif name_lower.endswith(" town"):
                classification = "Incorporated Town"
            elif name_lower.endswith(" village"):
                classification = "Incorporated Village"
            elif name_lower.endswith(" borough"):
                classification = "Incorporated Borough"
            else:
                classification = lsad_map.get(lsad, f"Municipal Place (LSAD {lsad})")

            ws.append([
                "Local – Municipal", state_name, name, classification,
                geoid, aland, lat, lng,
                "Ballotpedia, City Clerk / Municipal Elections, Google Civic Info API",
                "Address geocoding -> address_components.city",
                "Mayor, City Council / Aldermen, City Clerk, Municipal Court, City tax/charter referenda"
            ])
            count += 1

    widths = {
        "A": 16, "B": 18, "C": 30, "D": 28, "E": 14, "F": 16,
        "G": 12, "H": 12, "I": 36, "J": 32, "K": 46
    }
    format_sheet_header(ws, widths)
    return count


def build_township_sheet(wb, cousub_files):
    print("  [5/8] Generating Townships & Subdivisions Sheet...")
    ws = wb.create_sheet("Townships & Subdivisions")

    headers = [
        "Level", "State", "Township / Sub-County Division", "County FIPS",
        "GEOID (FIPS)", "Government Status", "Land Area (sq mi)",
        "Latitude", "Longitude", "Primary Data Source", "Geocodio Mapping",
        "Notes & Jurisdiction Scope"
    ]
    ws.append(headers)

    funcstat_map = {
        "A": "Active functioning government",
        "B": "Active functioning borough (CT)",
        "C": "Active government (incorporated place is MCD)",
        "F": "Fictitious entity for Census",
        "G": "Consolidated government entity",
        "I": "Inactive governmental unit",
        "N": "Non-functioning legal entity",
        "S": "Statistical entity",
        "T": "Active town government (New England / NY / WI)",
    }

    count = 0
    for fips in sorted(cousub_files.keys()):
        raw = cousub_files[fips]
        records = parse_gaz_text(raw)
        for rec in records:
            usps = rec.get("USPS", "")
            state_name = ABBR_TO_STATE.get(usps, usps)
            geoid = rec.get("GEOID", "")
            name = rec.get("NAME", "")
            funcstat = rec.get("FUNCSTAT", "")
            aland = rec.get("ALAND_SQMI", "")
            lat = rec.get("INTPTLAT", "")
            lng = rec.get("INTPTLONG", "")

            status = funcstat_map.get(funcstat, f"Status {funcstat}")
            county_fips = geoid[:5] if len(geoid) >= 5 else ""

            ws.append([
                "Local – Township", state_name, name, county_fips,
                geoid, status, aland, lat, lng,
                "Ballotpedia, Township Clerk, County Election Office",
                "Address geocoding -> Census MCD geography",
                "Township Trustees, Supervisor, Clerk, Assessor, Road Commissioner, Local levies"
            ])
            count += 1

    widths = {
        "A": 16, "B": 18, "C": 30, "D": 14, "E": 14, "F": 28,
        "G": 16, "H": 12, "I": 12, "J": 36, "K": 32, "L": 46
    }
    format_sheet_header(ws, widths)
    return count


def build_school_district_sheet(wb, saipe_raw):
    print("  [6/8] Generating School Districts Sheet...")
    ws = wb.create_sheet("School Districts")

    headers = [
        "Level", "State", "School District Name", "State FIPS",
        "NCES District ID", "Total Population", "Child Population (5-17)",
        "Children in Poverty (5-17)", "Primary Data Source", "Geocodio Query / Field",
        "Notes & Scope"
    ]
    ws.append(headers)

    count = 0
    if saipe_raw:
        for line in saipe_raw.splitlines():
            line = line.strip()
            if not line or len(line) < 30:
                continue

            # Fixed-width format of ussd23.txt:
            # 00-02: State FIPS
            # 03-08: District ID (5 chars)
            # 09-75: District Name
            # 76-85: Total Population
            # 86-95: Relevant Population (age 5-17)
            # 96-105: Relevant in Poverty (age 5-17)
            fips = line[0:2].strip()
            dist_id = line[3:8].strip()
            name = line[9:75].strip()
            total_pop = line[76:85].strip() if len(line) >= 85 else ""
            child_pop = line[86:95].strip() if len(line) >= 95 else ""
            pov_pop = line[96:105].strip() if len(line) >= 105 else ""

            state_info = FIPS_TO_STATE.get(fips, (f"FIPS {fips}", fips))
            state_name = state_info[0]

            ws.append([
                "Local – School District", state_name, name, fips,
                f"{fips}{dist_id}", total_pop, child_pop, pov_pop,
                "Geocodio, Ballotpedia, NCES CCD, County Election Office",
                "?fields=school -> school_districts.unified / elementary / secondary",
                "School Board Members / Trustees, Capital Bond Referenda, Operational Tax Levies"
            ])
            count += 1

    widths = {
        "A": 18, "B": 18, "C": 36, "D": 12, "E": 16, "F": 16,
        "G": 20, "H": 22, "I": 36, "J": 34, "K": 44
    }
    format_sheet_header(ws, widths)
    return count


def build_data_sources_guide(wb):
    print("  [7/8] Generating Data Sources & Geocodio Guide...")
    ws = wb.create_sheet("Data Sources & Geocodio Guide")

    headers = [
        "Data Source / API", "Category", "Official URL", "District Coverage",
        "Key Capabilities & Endpoints", "Pricing & Limits",
        "Coffeehouse App Integration Strategy"
    ]
    ws.append(headers)

    rows = [
        [
            "Geocod.io",
            "Geocoding + Boundary Resolution",
            "https://www.geocod.io/",
            "• Congressional Districts (U.S. House)\n• State Legislative Districts (Senate & House)\n• School Districts (Unified, Elementary, High)\n• County & Municipal boundaries\n• Census tracts & block groups",
            "Endpoint: https://api.geocod.io/v1.7/geocode\nParameters:\n  ?q={street+city+state+zip}\n  &fields=cd,stateleg,school,census\nFeatures:\n  - Forward & Reverse Geocoding\n  - High-precision address parsing\n  - Batch geocoding (up to 10k/request)",
            "• Free: 2,500 lookups/day\n• Pay-as-you-go: $0.005 per lookup\n• Unlimited: $50-$100/mo tiers",
            "CORE ADDRESS RESOLVER for Coffeehouse.\nWhen a user enters an address on AddressPage:\n1. Call Geocodio with ?fields=cd,stateleg,school\n2. Extract cd.district_number, stateleg.senate.district_number, stateleg.house.district_number, and school.unified.name\n3. Store these IDs in SQLite / UserPreferences\n4. Use them to query elections, candidates, and sample ballots instantly."
        ],
        [
            "Google Civic Information API",
            "Elections & Official Representatives",
            "https://developers.google.com/civic-information",
            "• Federal (President, Senate, House)\n• State Executive & Legislative\n• Major Municipal & County elections\n• Polling locations & early voting sites\n• Active election contests & referenda",
            "Endpoints:\n  - /v2/elections: Returns active election dates/IDs\n  - /v2/voterinfo: Returns candidate ballot lines and referenda for a specific voter address & election\n  - /v2/representatives: Returns sitting elected officials by address",
            "• Free (Requires Google Cloud API Key)\n• Generous daily request quota",
            "CURRENTLY USED in Coffeehouse.Api.\nPairs directly with Geocodio:\n- Use Google Civic for upcoming election schedules and ballot contest line items.\n- Geocodio verifies district boundaries and fills gaps when Google Civic lacks local school board or special district data."
        ],
        [
            "Ballotpedia API & Editorial Data",
            "Local Races, School Boards & Referenda",
            "https://ballotpedia.org/API-documentation",
            "• Federal, State, County, Municipal, School Board\n• Judicial retention elections\n• Ballot measures & referenda (statewide & local)\n• Candidate biographies, stances, endorsements\n• Comprehensive sample ballots",
            "API Features:\n  - Candidate profiles & social links\n  - Full ballot measure text & arguments\n  - Election calendar & results tracking\n  - District boundary cross-referencing",
            "• Commercial API pricing (contact Ballotpedia)\n• Free web data / non-profit research access",
            "BEST DATA SOURCE for hyper-local races.\nCovers school boards, county commissioners, municipal ballot measures, and judicial elections where federal APIs stop.\nIdeal for populating candidate videos, bios, and referendum explainers."
        ],
        [
            "Open States API (v3)",
            "State Legislatures & Voting Records",
            "https://v3.openstates.org/docs",
            "• All 50 State Senates\n• All State Houses / Assemblies\n• Legislator profiles, committee assignments\n• State bills, sponsorships, and roll call votes",
            "Endpoints:\n  - /people.geo: Find legislators by lat/lng\n  - /bills: State legislation tracking\n  - /committees: Committee rosters",
            "• Free (Open source project)\n• Requires free registered API key",
            "ENRICHMENT for state legislative districts.\nEnables Coffeehouse to show users who represents their state house/senate seat, what committees they chair, and how they voted on recent key bills."
        ],
        [
            "Federal Election Commission (FEC) API",
            "Campaign Finance (Federal)",
            "https://api.open.fec.gov/",
            "• Presidential candidates\n• U.S. Senate candidates\n• U.S. House candidates\n• Political Action Committees (PACs) & party committees",
            "Endpoints:\n  - /candidates: Search candidates by district\n  - /schedules/schedule_a: Itemized contributions\n  - /totals: Fundraising & cash on hand",
            "• Free (Requires api.data.gov API key)\n• 1,000 requests/hour limit",
            "CAMPAIGN FINANCE TRANSPARENCY for Coffeehouse.\nDisplay total funds raised, top donor categories, and PAC vs individual contribution percentages on candidate detail pages."
        ],
        [
            "OpenSecrets API",
            "Money in Politics & Dark Money",
            "https://www.opensecrets.org/api",
            "• Federal candidates and officeholders\n• Industry donor rankings\n• Outside spending & Super PAC tracking\n• Personal financial disclosures",
            "Features:\n  - Top 10 contributing industries per politician\n  - PAC vs Individual breakdown\n  - Interest group ratings cross-reference",
            "• Free for non-commercial & educational use\n• Commercial API licenses available",
            "Enriches federal candidate profiles with intuitive donor pie charts ('Follow the Money' feature)."
        ],
        [
            "Vote Smart API (Project Vote Smart)",
            "Candidate Positions & Voting Records",
            "https://justfacts.votesmart.org/About/API",
            "• Federal and state candidates\n• Voting records on major legislation\n• National Political Awareness Test (NPAT) answers\n• Special interest group ratings (NRA, ACLU, etc.)",
            "Features:\n  - Candidate biographical background\n  - Issue position matrices\n  - Speech and public statement archives",
            "• Free API access for non-commercial civic apps\n• Registration required",
            "Provides unbiased position summaries and issue comparisons across candidates running for the same district."
        ],
        [
            "U.S. Census Bureau (TIGER/Line & Gazetteer)",
            "Authoritative Boundaries & FIPS Codes",
            "https://www.census.gov/geographies/mapping-files/time-series/geo/tiger-line-file.html",
            "• Congressional Districts (118th/119th Congress)\n• State Legislative Districts (SLDU / SLDL)\n• Counties, Minor Civil Divisions (Townships)\n• Incorporated Places & CDPs\n• School District boundaries",
            "Features:\n  - Definitive legal definitions and GEOIDs\n  - Shapefiles, GeoJSON, and Gazetteer flat files\n  - Annual boundary and annexation surveys (BAS)",
            "• 100% Free public domain data",
            "The baseline authoritative reference used to generate this spreadsheet catalog and validate boundary containment."
        ],
        [
            "NCES Common Core of Data (CCD)",
            "School District Demographics & Operations",
            "https://nces.ed.gov/ccd/",
            "• ~13,000 public school districts nationwide\n• School enrollment numbers & demographics\n• District financial revenues & expenditures\n• District superintendent & governance offices",
            "Features:\n  - Comprehensive LEA (Local Education Agency) IDs\n  - School-level directory linkages",
            "• Free public data files",
            "Provides contextual information for school district bond and operating levy referenda."
        ],
        [
            "State Secretary of State & County Clerks",
            "Official Certified Ballots & Filings",
            "50 State SoS Portals + ~3,143 County Websites",
            "• Official candidate filing lists\n• Certified referendum and constitutional amendment text\n• Official sample ballot PDF publications\n• Canvassed certified election returns",
            "Features:\n  - Ground truth for every local ballot measure\n  - Legal ballot language & fiscal impact statements",
            "• Free public records",
            "The ultimate ground truth for official ballot language when resolving contested local referenda."
        ],
    ]

    for r in rows:
        ws.append(r)

    widths = {
        "A": 24, "B": 22, "C": 36, "D": 32, "E": 44, "F": 26, "G": 52
    }
    format_sheet_header(ws, widths)
    return len(rows)


def build_summary_sheet(wb, stats):
    print("  [8/8] Generating Summary & District Hierarchy Sheet...")
    ws = wb.create_sheet("Summary & Hierarchy")

    headers = ["Government Tier", "District Category", "Individual Units Listed", "Typical Term", "Coffeehouse Resolver"]
    ws.append(headers)

    summary_rows = [
        ["Federal", "Executive (President / VP)", 1, "4 Years", "Google Civic Info / State Allocation"],
        ["Federal", "U.S. Senate Seats", 100, "6 Years (Staggered)", "Geocodio / State Resolution"],
        ["Federal", "U.S. House Single-Member Districts", 435, "2 Years", "Geocodio ?fields=cd"],
        ["Federal", "Territorial & DC Delegates", 6, "2 / 4 Years", "Geocodio ?fields=cd"],
        ["State", "State Executive Offices (Gov, LtGov, AG, etc.)", 215, "4 Years (Mostly)", "Geocodio / State Resolution"],
        ["State", "State Senate Single-Member Districts", 1973, "4 Years (Mostly)", "Geocodio ?fields=stateleg"],
        ["State", "State House / Assembly Single-Member Districts", 5413, "2 Years (Mostly)", "Geocodio ?fields=stateleg"],
        ["Local", "Counties, Parishes & Boroughs", stats.get("counties", 0), "4 Years", "Geocodio address_components.county"],
        ["Local", "Municipalities (Cities, Towns, Villages, CDPs)", stats.get("municipalities", 0), "2 - 4 Years", "Geocodio address_components.city"],
        ["Local", "Townships & County Subdivisions (MCDs)", stats.get("townships", 0), "2 - 4 Years", "Geocodio Census geography"],
        ["Local", "Public School Districts (Unified, Elem, High)", stats.get("schools", 0), "2 - 4 Years", "Geocodio ?fields=school"],
        ["TOTALS", "Total Single-Member Districts & Local Units", stats.get("grand_total", 0), "All Cycles", "Complete Geocodio + Civic Stack"],
    ]

    for r in summary_rows:
        ws.append(r)

    widths = {
        "A": 16, "B": 38, "C": 22, "D": 20, "E": 40
    }
    format_sheet_header(ws, widths)

    # Highlight total row
    tot_row = ws.max_row
    for c in range(1, ws.max_column + 1):
        cell = ws.cell(row=tot_row, column=c)
        cell.font = BOLD_FONT
        cell.fill = PatternFill(start_color="EAE6E1", end_color="EAE6E1", fill_type="solid")

    return len(summary_rows)


# ═══════════════════════════════════════════════════════════════════════════════
# MAIN PIPELINE
# ═══════════════════════════════════════════════════════════════════════════════

def main():
    print("=" * 70)
    print("COFFEEHOUSE: U.S. ALL-DISTRICTS REFERENCE GENERATOR")
    print("=" * 70)
    t0 = time.time()

    # Step 1: Download Census Gazetteer data in parallel
    print("\n[Step 1] Fetching Census Bureau 2025 Gazetteer data in parallel...")
    t_down = time.time()

    county_files = fetch_all_state_files("counties")
    print(f"  ✓ Counties downloaded: {len(county_files)} state files")

    place_files = fetch_all_state_files("place")
    print(f"  ✓ Municipalities downloaded: {len(place_files)} state files")

    cousub_files = fetch_all_state_files("cousubs")
    print(f"  ✓ Townships/MCDs downloaded: {len(cousub_files)} state files")

    # Step 2: Download School District data
    print("\n[Step 2] Fetching SAIPE 2023 National School Districts dataset...")
    saipe_url = "https://www2.census.gov/programs-surveys/saipe/datasets/2023/2023-school-districts/ussd23.txt"
    saipe_raw = cached_download(saipe_url, "ussd23.txt")
    print(f"  ✓ SAIPE school districts downloaded ({len(saipe_raw) if saipe_raw else 0:,} bytes)")
    print(f"  Total data retrieval time: {time.time() - t_down:.2f}s")

    # Step 3: Create Workbook and Build Sheets
    print("\n[Step 3] Building Excel sheets with single-member districts and local units...")
    wb = openpyxl.Workbook()

    fed_count = build_federal_sheet(wb)
    state_count = build_state_sheet(wb)
    county_count = build_county_sheet(wb, county_files)
    place_count = build_municipality_sheet(wb, place_files)
    twp_count = build_township_sheet(wb, cousub_files)
    school_count = build_school_district_sheet(wb, saipe_raw)
    src_count = build_data_sources_guide(wb)

    grand_total = fed_count + state_count + county_count + place_count + twp_count + school_count
    stats = {
        "counties": county_count,
        "municipalities": place_count,
        "townships": twp_count,
        "schools": school_count,
        "grand_total": grand_total
    }
    build_summary_sheet(wb, stats)

    # Step 4: Save Workbook
    print(f"\n[Step 4] Saving workbook with {grand_total:,} rows...")
    t_save = time.time()

    saved_path = OUTPUT_PATH
    try:
        wb.save(OUTPUT_PATH)
    except PermissionError:
        print(f"  ⚠ {OUTPUT_PATH} is locked by another program. Trying alternative path...")
        saved_path = ALT_OUTPUT_PATH
        try:
            wb.save(ALT_OUTPUT_PATH)
        except PermissionError:
            saved_path = os.path.join(BASE_DIR, "..", f"US_Districts_Comprehensive_{int(time.time())}.xlsx")
            wb.save(saved_path)

    print(f"  ✓ Successfully saved to: {saved_path}")
    print(f"  Save time: {time.time() - t_save:.2f}s")
    print(f"  Total elapsed time: {time.time() - t0:.2f}s")

    print("\n" + "=" * 70)
    print("DISTRICT DIRECTORY SUMMARY")
    print("=" * 70)
    print(f"  • Federal Districts:                 {fed_count:>8,}")
    print(f"  • State Legislative & Executive:     {state_count:>8,}")
    print(f"  • Counties, Parishes & Boroughs:     {county_count:>8,}")
    print(f"  • Municipalities (Cities & Towns):   {place_count:>8,}")
    print(f"  • Townships & County Subdivisions:   {twp_count:>8,}")
    print(f"  • School Districts:                  {school_count:>8,}")
    print("  " + "─" * 46)
    print(f"  TOTAL INDIVIDUAL DISTRICT ROWS:      {grand_total:>8,}")
    print("=" * 70)


if __name__ == "__main__":
    main()
