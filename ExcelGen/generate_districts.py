"""
Generate a comprehensive U.S. Districts spreadsheet for the Coffeehouse app.
Downloads Census Bureau data to enumerate every individual district:
  - Federal: President, 100 Senate seats, 435+ House districts
  - State: Every individual state legislative district
  - Local: Every county, municipality, township, school district
"""

import csv
import io
import os
import sys
import urllib.request
import urllib.error
import traceback

import openpyxl
from openpyxl.styles import Font, PatternFill, Alignment, Border, Side
from openpyxl.utils import get_column_letter

OUTPUT_PATH = os.path.join(os.path.dirname(__file__), "..", "US_Districts_Reference.xlsx")
DOWNLOAD_DIR = os.path.join(os.path.dirname(__file__), "census_data")
os.makedirs(DOWNLOAD_DIR, exist_ok=True)

# ── Styling ──────────────────────────────────────────────────────────────────
HEADER_FONT = Font(name="Calibri", bold=True, color="FFFFFF", size=11)
HEADER_FILL = PatternFill(start_color="261E1B", end_color="261E1B", fill_type="solid")
WRAP = Alignment(wrap_text=True, vertical="top")
THIN_BORDER = Border(
    left=Side(style="thin"), right=Side(style="thin"),
    top=Side(style="thin"), bottom=Side(style="thin"),
)


def style_header(ws, cols):
    for col in range(1, cols + 1):
        cell = ws.cell(row=1, column=col)
        cell.font = HEADER_FONT
        cell.fill = HEADER_FILL
        cell.alignment = Alignment(wrap_text=True, vertical="center", horizontal="center")
        cell.border = THIN_BORDER
    ws.freeze_panes = "A2"
    ws.auto_filter.ref = ws.dimensions


def style_rows(ws):
    for row in ws.iter_rows(min_row=2, max_row=ws.max_row, max_col=ws.max_column):
        for cell in row:
            cell.alignment = WRAP
            cell.border = THIN_BORDER


def auto_width(ws, max_w=45):
    for col in ws.columns:
        letter = get_column_letter(col[0].column)
        lengths = []
        for cell in col:
            if cell.value:
                lines = str(cell.value).split("\n")
                lengths.append(max(len(l) for l in lines))
        best = min(max(lengths) + 3, max_w) if lengths else 12
        ws.column_dimensions[letter].width = best


# ── Download helper ──────────────────────────────────────────────────────────
def download_file(url, filename):
    """Download a file from Census Bureau, cache locally."""
    filepath = os.path.join(DOWNLOAD_DIR, filename)
    if os.path.exists(filepath):
        print(f"  [cached] {filename}")
        with open(filepath, "r", encoding="utf-8", errors="replace") as f:
            return f.read()
    print(f"  [downloading] {url}")
    try:
        req = urllib.request.Request(url, headers={"User-Agent": "CoffeehouseApp/1.0"})
        with urllib.request.urlopen(req, timeout=60) as resp:
            data = resp.read().decode("utf-8", errors="replace")
        with open(filepath, "w", encoding="utf-8") as f:
            f.write(data)
        print(f"  [saved] {filename} ({len(data):,} bytes)")
        return data
    except Exception as e:
        print(f"  [ERROR] Failed to download {url}: {e}")
        return None


# ═══════════════════════════════════════════════════════════════════════════════
# STATE REFERENCE DATA
# ═══════════════════════════════════════════════════════════════════════════════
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

# House districts per state (2020 Census apportionment)
HOUSE_DISTRICTS = {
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

# State legislature: (upper_name, upper_seats, upper_term, lower_name, lower_seats, lower_term)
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
    "Wyoming": ("Senate", 30, 4, "House of Representatives", 62, 2),
}

# Statewide elected offices: (gov_term, has_lt_gov, has_ag, has_sos, has_treasurer)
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

# Senate classes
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


# ═══════════════════════════════════════════════════════════════════════════════
# CENSUS DATA DOWNLOADS
# ═══════════════════════════════════════════════════════════════════════════════

# Census Gazetteer files (tab-delimited)
CENSUS_URLS = {
    # Counties
    "counties": [
        "https://www2.census.gov/geo/docs/maps-data/data/gazetteer/2023_Gazetteer/2023_Gaz_counties_national.txt",
        "https://www2.census.gov/geo/docs/maps-data/data/gazetteer/2022_Gazetteer/2022_Gaz_counties_national.txt",
    ],
    # Places (cities, towns, CDPs, villages)
    "places": [
        "https://www2.census.gov/geo/docs/maps-data/data/gazetteer/2023_Gazetteer/2023_Gaz_place_national.txt",
        "https://www2.census.gov/geo/docs/maps-data/data/gazetteer/2022_Gazetteer/2022_Gaz_place_national.txt",
    ],
    # County subdivisions (townships, towns in New England, etc.)
    "cousubs": [
        "https://www2.census.gov/geo/docs/maps-data/data/gazetteer/2023_Gazetteer/2023_Gaz_cousubs_national.txt",
        "https://www2.census.gov/geo/docs/maps-data/data/gazetteer/2022_Gazetteer/2022_Gaz_cousubs_national.txt",
    ],
    # School districts - unified
    "school_unified": [
        "https://www2.census.gov/geo/docs/maps-data/data/gazetteer/2023_Gazetteer/2023_Gaz_sduni_national.txt",
        "https://www2.census.gov/geo/docs/maps-data/data/gazetteer/2022_Gazetteer/2022_Gaz_sduni_national.txt",
    ],
    # School districts - elementary
    "school_elementary": [
        "https://www2.census.gov/geo/docs/maps-data/data/gazetteer/2023_Gazetteer/2023_Gaz_sdelm_national.txt",
        "https://www2.census.gov/geo/docs/maps-data/data/gazetteer/2022_Gazetteer/2022_Gaz_sdelm_national.txt",
    ],
    # School districts - secondary
    "school_secondary": [
        "https://www2.census.gov/geo/docs/maps-data/data/gazetteer/2023_Gazetteer/2023_Gaz_sdsec_national.txt",
        "https://www2.census.gov/geo/docs/maps-data/data/gazetteer/2022_Gazetteer/2022_Gaz_sdsec_national.txt",
    ],
}


def download_census_data(key):
    """Try multiple URLs for a given Census dataset."""
    urls = CENSUS_URLS[key]
    for url in urls:
        filename = url.split("/")[-1]
        data = download_file(url, filename)
        if data:
            return data
    return None


def parse_gazetteer(data):
    """Parse a Census Gazetteer tab-delimited file. Returns list of dicts."""
    if not data:
        return []
    lines = data.strip().split("\n")
    if not lines:
        return []
    # Header line has tab-separated column names (may have leading/trailing whitespace)
    headers = [h.strip() for h in lines[0].split("\t")]
    rows = []
    for line in lines[1:]:
        fields = line.split("\t")
        row = {}
        for i, h in enumerate(headers):
            row[h] = fields[i].strip() if i < len(fields) else ""
        rows.append(row)
    return rows


# ═══════════════════════════════════════════════════════════════════════════════
# SHEET BUILDERS
# ═══════════════════════════════════════════════════════════════════════════════

def build_federal_sheet(ws):
    """Federal districts: President, Senate, House (individual districts)."""
    headers = [
        "Level", "Office", "State / Territory", "District ID",
        "District Number", "Seats", "Term (Years)", "Election Cycle",
        "Data Source", "Notes"
    ]
    ws.append(headers)

    # President
    ws.append([
        "Federal", "President", "Nationwide", "US-PRES-00",
        "N/A", 1, 4, "Every 4 years (next: 2028)",
        "Google Civic Info API, Geocodio, FEC",
        "Electoral College; 538 electors"
    ])

    # Senate - 2 per state
    for state in STATES_50:
        abbr = STATE_TO_ABBR[state]
        classes = SENATE_CLASSES[abbr]
        for seat in [1, 2]:
            ws.append([
                "Federal", "U.S. Senate", state,
                f"US-SEN-{abbr}-{seat}",
                f"Seat {seat} (Class {classes[seat-1]})",
                1, 6,
                f"Class {classes[seat-1]} (staggered 1/3 every 2 yrs)",
                "Google Civic Info API, Geocodio, FEC, OpenSecrets",
                f"Senior/Junior senator; Class {classes[seat-1]}"
            ])

    # House - individual districts
    for state in sorted(HOUSE_DISTRICTS.keys()):
        abbr = STATE_TO_ABBR[state]
        num = HOUSE_DISTRICTS[state]
        if num == 1:
            ws.append([
                "Federal", "U.S. House of Representatives", state,
                f"US-HR-{abbr}-AL",
                "At-Large", 1, 2, "Every 2 years",
                "Google Civic Info API, Geocodio, FEC",
                "At-large (single district)"
            ])
        else:
            for d in range(1, num + 1):
                ws.append([
                    "Federal", "U.S. House of Representatives", state,
                    f"US-HR-{abbr}-{d:02d}",
                    d, 1, 2, "Every 2 years",
                    "Google Civic Info API, Geocodio, FEC",
                    f"District {d} of {num}"
                ])

    # Territorial delegates
    territories = [
        ("District of Columbia", "DC", "Delegate", 2),
        ("Puerto Rico", "PR", "Resident Commissioner", 4),
        ("Guam", "GU", "Delegate", 2),
        ("U.S. Virgin Islands", "VI", "Delegate", 2),
        ("American Samoa", "AS", "Delegate", 2),
        ("Northern Mariana Islands", "MP", "Delegate", 2),
    ]
    for terr, abbr, title, term in territories:
        ws.append([
            "Federal", f"U.S. House – {title}", terr,
            f"US-HR-{abbr}-AL",
            "At-Large", 1, term, f"Every {term} years",
            "Google Civic Info API",
            f"Non-voting {title.lower()}"
        ])

    return ws.max_row - 1


def build_state_sheet(ws):
    """State districts: every individual legislative district + statewide offices."""
    headers = [
        "Level", "State", "Chamber / Office", "District ID",
        "District Number", "Seats", "Term (Years)", "Election Cycle",
        "Data Source", "Notes"
    ]
    ws.append(headers)

    for state in STATES_50:
        abbr = STATE_TO_ABBR[state]
        gov = STATEWIDE_OFFICES[state]
        leg = STATE_LEGISLATURES[state]

        # -- Statewide offices --
        ws.append([
            "State – Statewide", state, "Governor", f"{abbr}-GOV",
            "Statewide", 1, gov[0], f"Every {gov[0]} years",
            "Google Civic Info API, Ballotpedia",
            ""
        ])
        if gov[1]:
            ws.append([
                "State – Statewide", state, "Lieutenant Governor", f"{abbr}-LTGOV",
                "Statewide", 1, gov[0], f"Every {gov[0]} years",
                "Google Civic Info API, Ballotpedia", ""
            ])
        if gov[2]:
            ws.append([
                "State – Statewide", state, "Attorney General", f"{abbr}-AG",
                "Statewide", 1, gov[0], f"Every {gov[0]} years",
                "Google Civic Info API, Ballotpedia", ""
            ])
        if gov[3]:
            ws.append([
                "State – Statewide", state, "Secretary of State", f"{abbr}-SOS",
                "Statewide", 1, gov[0], f"Every {gov[0]} years",
                "Google Civic Info API, Ballotpedia", ""
            ])
        if gov[4]:
            ws.append([
                "State – Statewide", state, "Treasurer", f"{abbr}-TREAS",
                "Statewide", 1, gov[0], f"Every {gov[0]} years",
                "Google Civic Info API, Ballotpedia", ""
            ])

        # -- Upper chamber: individual districts --
        upper_name = leg[0]
        upper_seats = leg[1]
        upper_term = leg[2]
        for d in range(1, upper_seats + 1):
            ws.append([
                "State – Upper Chamber", state, f"State {upper_name}",
                f"{abbr}-SU-{d:03d}",
                d, 1, upper_term,
                f"Every {upper_term} years" + (" (staggered)" if upper_term == 4 else ""),
                "Geocodio (stateleg), Open States, Google Civic Info API, Ballotpedia",
                f"District {d} of {upper_seats}"
            ])

        # -- Lower chamber: individual districts --
        lower_name = leg[3]
        lower_seats = leg[4]
        lower_term = leg[5]
        if lower_name:
            for d in range(1, lower_seats + 1):
                ws.append([
                    "State – Lower Chamber", state, f"State {lower_name}",
                    f"{abbr}-SL-{d:03d}",
                    d, 1, lower_term, f"Every {lower_term} years",
                    "Geocodio (stateleg), Open States, Google Civic Info API, Ballotpedia",
                    f"District {d} of {lower_seats}"
                ])

    return ws.max_row - 1


def build_county_sheet(ws, census_data):
    """Every U.S. county/parish/borough from Census Gazetteer data."""
    headers = [
        "Level", "State", "County / Parish / Borough", "FIPS Code (GEOID)",
        "Land Area (sq mi)", "Population Center Lat", "Population Center Lng",
        "Data Source", "Notes"
    ]
    ws.append(headers)

    rows = parse_gazetteer(census_data)
    count = 0
    for r in rows:
        usps = r.get("USPS", "")
        geoid = r.get("GEOID", "")
        name = r.get("NAME", "")
        aland_sqmi = r.get("ALAND_SQMI", "")
        lat = r.get("INTPTLAT", "")
        lng = r.get("INTPTLONG", "")

        state_name = ABBR_TO_STATE.get(usps, usps)

        ws.append([
            "Local – County", state_name, name, geoid,
            aland_sqmi, lat, lng,
            "Census Bureau TIGER/Line, Google Civic Info API, Ballotpedia",
            ""
        ])
        count += 1

    return count


def build_municipality_sheet(ws, census_data):
    """Every U.S. incorporated place / CDP from Census Gazetteer data."""
    headers = [
        "Level", "State", "Place Name", "Place Type", "FIPS Code (GEOID)",
        "Land Area (sq mi)", "Population Center Lat", "Population Center Lng",
        "Data Source", "Notes"
    ]
    ws.append(headers)

    rows = parse_gazetteer(census_data)
    count = 0

    # CLASSFP codes for place type
    place_types = {
        "C1": "Active incorporated place (city, town, village)",
        "C2": "Active incorporated place (borough – AK)",
        "C5": "Active incorporated place (consolidated city-county)",
        "C6": "Active incorporated place (independent city)",
        "C7": "Active incorporated place (balance of consolidated city)",
        "C8": "Active incorporated place (other)",
        "C9": "Active incorporated place (other)",
        "U1": "Census Designated Place (CDP)",
        "U2": "Census Designated Place (CDP)",
        "U9": "Census Designated Place (CDP)",
        "M2": "Military installation",
    }

    for r in rows:
        usps = r.get("USPS", "")
        geoid = r.get("GEOID", "")
        name = r.get("NAME", "")
        classfp = r.get("CLASSFP", "")
        aland_sqmi = r.get("ALAND_SQMI", "")
        lat = r.get("INTPTLAT", "")
        lng = r.get("INTPTLONG", "")

        state_name = ABBR_TO_STATE.get(usps, usps)
        ptype = place_types.get(classfp, classfp)

        ws.append([
            "Local – Municipality", state_name, name, ptype, geoid,
            aland_sqmi, lat, lng,
            "Census Bureau, Google Civic Info API, Ballotpedia",
            ""
        ])
        count += 1

    return count


def build_township_sheet(ws, census_data):
    """Every county subdivision (townships, towns in NE states) from Census."""
    headers = [
        "Level", "State", "Township / County Subdivision", "County",
        "FIPS Code (GEOID)", "Land Area (sq mi)",
        "Population Center Lat", "Population Center Lng",
        "Data Source", "Notes"
    ]
    ws.append(headers)

    rows = parse_gazetteer(census_data)
    count = 0
    for r in rows:
        usps = r.get("USPS", "")
        geoid = r.get("GEOID", "")
        name = r.get("NAME", "")
        # FUNCSTAT - functional status (A = active, etc.)
        funcstat = r.get("FUNCSTAT", "")
        aland_sqmi = r.get("ALAND_SQMI", "")
        lat = r.get("INTPTLAT", "")
        lng = r.get("INTPTLONG", "")

        state_name = ABBR_TO_STATE.get(usps, usps)

        # Extract county FIPS from GEOID (state 2 + county 3 + cousub 5)
        county_fips = geoid[:5] if len(geoid) >= 5 else ""

        note = ""
        if funcstat:
            status_map = {
                "A": "Active government",
                "B": "Active government (borough – CT)",
                "C": "Active government incorporated place also a MCD",
                "F": "Fictitious entity for Census",
                "G": "Active government consolidated city-county",
                "I": "Inactive governmental unit",
                "N": "Non-functioning legal entity",
                "S": "Statistical entity",
                "T": "Active government – town in NE states",
            }
            note = status_map.get(funcstat, f"Status: {funcstat}")

        ws.append([
            "Local – Township/Subdivision", state_name, name, county_fips,
            geoid, aland_sqmi, lat, lng,
            "Census Bureau, Ballotpedia",
            note
        ])
        count += 1

    return count


def build_school_district_sheet(ws, unified_data, elementary_data, secondary_data):
    """Every school district from Census Gazetteer data."""
    headers = [
        "Level", "State", "School District Name", "District Type",
        "FIPS Code (GEOID)", "Land Area (sq mi)",
        "Population Center Lat", "Population Center Lng",
        "Data Source", "Notes"
    ]
    ws.append(headers)

    count = 0

    def add_rows(data, dtype):
        nonlocal count
        rows = parse_gazetteer(data)
        for r in rows:
            usps = r.get("USPS", "")
            geoid = r.get("GEOID", "")
            name = r.get("NAME", "")
            aland_sqmi = r.get("ALAND_SQMI", "")
            lat = r.get("INTPTLAT", "")
            lng = r.get("INTPTLONG", "")
            state_name = ABBR_TO_STATE.get(usps, usps)

            ws.append([
                "Local – School District", state_name, name, dtype,
                geoid, aland_sqmi, lat, lng,
                "Geocodio (school field), Census Bureau, NCES, Ballotpedia",
                ""
            ])
            count += 1

    if unified_data:
        add_rows(unified_data, "Unified")
    if elementary_data:
        add_rows(elementary_data, "Elementary")
    if secondary_data:
        add_rows(secondary_data, "Secondary")

    return count


def build_data_sources_sheet(ws):
    """Reference sheet of all data sources."""
    headers = [
        "Data Source", "Type", "URL", "Coverage",
        "Key Features", "Pricing", "Coffeehouse Integration Notes"
    ]
    ws.append(headers)

    rows = [
        ["Geocod.io", "Geocoding + District Lookup API",
         "https://www.geocod.io/",
         "Congressional districts, state legislative districts, school districts, Census tracts, timezones",
         "Address → lat/lng + district fields; batch geocoding; reverse geocoding; CSV upload",
         "Free: 2,500 lookups/day; Paid: from $50/mo",
         "PRIMARY for address-to-district mapping. Use ?fields=cd,stateleg,school for all districts in one call."],

        ["Google Civic Information API", "Elections & Representatives API",
         "https://developers.google.com/civic-information",
         "Federal, state, and some local offices; election dates; polling places; ballot info",
         "representatives: officials by address; voterinfo: ballot for upcoming elections; elections: list",
         "Free (API key, quota limits)",
         "CURRENTLY USED in Coffeehouse.Api. Good for elections list and ballot lookup."],

        ["Ballotpedia API", "Comprehensive Election Data",
         "https://ballotpedia.org/API-documentation",
         "Federal, state, local, judicial, school board; ballot measures; candidate bios",
         "Most comprehensive local election source; candidate info; sample ballot generation",
         "Paid API (contact for pricing); free editorial content on website",
         "BEST for local races, school boards, special districts, judicial races, ballot measures."],

        ["Open States API", "State Legislature Data",
         "https://v3.openstates.org/docs",
         "All 50 state legislatures; legislator profiles; bill tracking; committees and votes",
         "People, bills, committees, votes; geographic search by lat/lng; historical data",
         "Free (open source); API key required",
         "Good for state legislative district info and legislator voting records."],

        ["FEC API", "Federal Campaign Finance",
         "https://api.open.fec.gov/",
         "Federal candidates; campaign finance/donations; PAC and party data",
         "Candidate filings; contribution data; expenditure reports; election results",
         "Free (API key required)",
         "Federal candidate finance data."],

        ["OpenSecrets API", "Money in Politics",
         "https://www.opensecrets.org/api",
         "Federal candidates; PACs; lobbying; personal finances",
         "Top donors/industries; voting record cross-ref; wealth data",
         "Free non-commercial; paid commercial",
         "Follow-the-money features."],

        ["Vote Smart API", "Candidate Positions & Voting Records",
         "https://justfacts.votesmart.org/About/API",
         "Federal and state candidates; voting records; position statements; endorsements",
         "Political Courage Test responses; interest group ratings; bio/contact",
         "Free non-commercial",
         "Candidate comparison features."],

        ["U.S. Census Bureau TIGER/Line", "Geographic Boundaries",
         "https://www.census.gov/geographies/mapping-files/time-series/geo/tiger-line-file.html",
         "Congressional, state legislative, county, place, tract, school district, VTD boundaries",
         "Shapefiles/geodatabases; annual updates; full boundary geometry",
         "Free",
         "District boundary maps. Source for Gazetteer data used in this spreadsheet."],

        ["NCES (National Center for Education Statistics)", "School District Data",
         "https://nces.ed.gov/ccd/schoolsearch/",
         "All public school districts; enrollment; demographics; finances",
         "District boundaries; school-level data; demographics; staffing",
         "Free",
         "Supplement for school district details beyond Census boundaries."],

        ["Democracy Works / TurboVote", "Voter Registration & Election Info",
         "https://www.democracy.works/",
         "Voter registration; polling places; early voting; absentee ballots",
         "Election reminders; registration tools; ballot tracking",
         "Partnership / API access",
         "Voter registration and polling place features."],

        ["State Secretary of State Websites", "Official Election Data",
         "Various (50+ websites)",
         "Certified results; candidate filings; ballot measure text; voter registration",
         "Official/authoritative; candidate filings and deadlines; sample ballots",
         "Free (public records)",
         "Authoritative but fragmented. No unified API."],
    ]

    for row in rows:
        ws.append(row)

    return len(rows)


def build_summary_sheet(ws, counts):
    """Summary statistics."""
    headers = ["Category", "Count", "Notes"]
    ws.append(headers)

    total_upper = sum(v[1] for v in STATE_LEGISLATURES.values())
    total_lower = sum(v[4] for v in STATE_LEGISLATURES.values() if v[3])

    data = [
        ["", "", ""],
        ["── FEDERAL ──", "", ""],
        ["U.S. President", 1, "Nationwide election"],
        ["U.S. Senate Seats", 100, "2 per state × 50 states"],
        ["U.S. House Districts", 435, "Apportioned by 2020 Census"],
        ["U.S. Non-Voting Delegates", 6, "DC, PR, GU, VI, AS, MP"],
        ["Federal Total", 542, ""],
        ["", "", ""],
        ["── STATE ──", "", ""],
        ["Governors", 50, ""],
        ["Other Statewide Elected Offices", "~160", "Lt Gov, AG, SoS, Treasurer"],
        ["State Upper Chamber Districts", total_upper, "Senate (+ NE unicameral)"],
        ["State Lower Chamber Districts", total_lower, "House / Assembly / Delegates"],
        ["State Legislative Districts Total", total_upper + total_lower, ""],
        ["", "", ""],
        ["── LOCAL (from Census Bureau) ──", "", ""],
        ["Counties / Parishes / Boroughs", counts.get("counties", "N/A"), "From Census Gazetteer"],
        ["Municipalities (Cities/Towns/CDPs)", counts.get("places", "N/A"), "From Census Gazetteer"],
        ["Townships / County Subdivisions", counts.get("cousubs", "N/A"), "From Census Gazetteer"],
        ["School Districts (Unified)", counts.get("school_unified", "N/A"), ""],
        ["School Districts (Elementary)", counts.get("school_elem", "N/A"), ""],
        ["School Districts (Secondary)", counts.get("school_sec", "N/A"), ""],
        ["School Districts Total", counts.get("school_total", "N/A"), ""],
        ["", "", ""],
        ["── SPREADSHEET TOTALS ──", "", ""],
        ["Federal Districts Sheet Rows", counts.get("federal", "N/A"), ""],
        ["State Districts Sheet Rows", counts.get("state", "N/A"), ""],
        ["Counties Sheet Rows", counts.get("counties", "N/A"), ""],
        ["Municipalities Sheet Rows", counts.get("places", "N/A"), ""],
        ["Townships Sheet Rows", counts.get("cousubs", "N/A"), ""],
        ["School Districts Sheet Rows", counts.get("school_total", "N/A"), ""],
        ["TOTAL ROWS IN SPREADSHEET", counts.get("grand_total", "N/A"), ""],
        ["", "", ""],
        ["── NOT YET ENUMERATED ──", "", ""],
        ["Special Districts (water, fire, etc.)", "~38,000+", "Per Census of Governments; no single machine-readable source"],
        ["Judicial Districts", "~10,000+", "Varies by state; Ballotpedia best source"],
        ["Estimated Total Elected Positions (U.S.)", "~519,000+", "Across all levels of government"],
    ]

    for row in data:
        ws.append(row)

    # Bold section headers and totals
    for row_obj in ws.iter_rows(min_row=2, max_row=ws.max_row, max_col=3):
        val = str(row_obj[0].value or "")
        if val.startswith("──") or "Total" in val or "TOTAL" in val:
            for cell in row_obj:
                cell.font = Font(bold=True)


# ═══════════════════════════════════════════════════════════════════════════════
# MAIN
# ═══════════════════════════════════════════════════════════════════════════════
def main():
    print("=" * 60)
    print("Coffeehouse U.S. Districts Reference Generator")
    print("=" * 60)

    # Download Census data
    print("\n📥 Downloading Census Bureau Gazetteer data...")
    county_data = download_census_data("counties")
    place_data = download_census_data("places")
    cousub_data = download_census_data("cousubs")
    school_uni_data = download_census_data("school_unified")
    school_elem_data = download_census_data("school_elementary")
    school_sec_data = download_census_data("school_secondary")

    # Create workbook
    print("\n📊 Building spreadsheet...")
    wb = openpyxl.Workbook()

    counts = {}

    # Sheet 1: Federal
    print("  → Federal Districts...")
    ws_fed = wb.active
    ws_fed.title = "Federal Districts"
    counts["federal"] = build_federal_sheet(ws_fed)
    print(f"    {counts['federal']:,} rows")

    # Sheet 2: State
    print("  → State Districts (individual seats)...")
    ws_state = wb.create_sheet("State Districts")
    counts["state"] = build_state_sheet(ws_state)
    print(f"    {counts['state']:,} rows")

    # Sheet 3: Counties
    print("  → Counties...")
    ws_county = wb.create_sheet("Counties")
    if county_data:
        counts["counties"] = build_county_sheet(ws_county, county_data)
    else:
        ws_county.append(["ERROR: Could not download Census county data"])
        counts["counties"] = 0
    print(f"    {counts['counties']:,} rows")

    # Sheet 4: Municipalities
    print("  → Municipalities (cities, towns, CDPs)...")
    ws_muni = wb.create_sheet("Municipalities")
    if place_data:
        counts["places"] = build_municipality_sheet(ws_muni, place_data)
    else:
        ws_muni.append(["ERROR: Could not download Census place data"])
        counts["places"] = 0
    print(f"    {counts['places']:,} rows")

    # Sheet 5: Townships
    print("  → Townships / County Subdivisions...")
    ws_twp = wb.create_sheet("Townships & Subdivisions")
    if cousub_data:
        counts["cousubs"] = build_township_sheet(ws_twp, cousub_data)
    else:
        ws_twp.append(["ERROR: Could not download Census county subdivision data"])
        counts["cousubs"] = 0
    print(f"    {counts['cousubs']:,} rows")

    # Sheet 6: School Districts
    print("  → School Districts...")
    ws_school = wb.create_sheet("School Districts")
    uni_rows = len(parse_gazetteer(school_uni_data)) if school_uni_data else 0
    elem_rows = len(parse_gazetteer(school_elem_data)) if school_elem_data else 0
    sec_rows = len(parse_gazetteer(school_sec_data)) if school_sec_data else 0
    counts["school_unified"] = uni_rows
    counts["school_elem"] = elem_rows
    counts["school_sec"] = sec_rows
    counts["school_total"] = build_school_district_sheet(ws_school, school_uni_data, school_elem_data, school_sec_data)
    print(f"    {counts['school_total']:,} rows ({uni_rows} unified, {elem_rows} elementary, {sec_rows} secondary)")

    # Sheet 7: Data Sources
    print("  → Data Sources...")
    ws_src = wb.create_sheet("Data Sources")
    build_data_sources_sheet(ws_src)

    # Sheet 8: Summary
    counts["grand_total"] = sum([
        counts["federal"], counts["state"], counts["counties"],
        counts["places"], counts["cousubs"], counts["school_total"],
    ])
    print("  → Summary...")
    ws_sum = wb.create_sheet("Summary")
    build_summary_sheet(ws_sum, counts)

    # Apply styling to all sheets
    print("\n🎨 Applying styles...")
    for ws in wb.worksheets:
        ncols = ws.max_column
        style_header(ws, ncols)
        style_rows(ws)
        auto_width(ws)

    # Save
    print(f"\n💾 Saving to {OUTPUT_PATH}...")
    wb.save(OUTPUT_PATH)

    print(f"\n{'=' * 60}")
    print(f"✅ DONE! Saved: {OUTPUT_PATH}")
    print(f"{'=' * 60}")
    print(f"  Federal Districts:     {counts['federal']:>8,} rows")
    print(f"  State Districts:       {counts['state']:>8,} rows")
    print(f"  Counties:              {counts['counties']:>8,} rows")
    print(f"  Municipalities:        {counts['places']:>8,} rows")
    print(f"  Townships/Subdivisions:{counts['cousubs']:>8,} rows")
    print(f"  School Districts:      {counts['school_total']:>8,} rows")
    print(f"  ─────────────────────────────────")
    print(f"  GRAND TOTAL:           {counts['grand_total']:>8,} rows")


if __name__ == "__main__":
    main()
