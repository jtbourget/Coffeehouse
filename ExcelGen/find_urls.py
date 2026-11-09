import urllib.request, re

# SAIPE has school district data - check for usable files
print('--- SAIPE school district files ---')
for year in ['2023', '2022', '2021']:
    url = f'https://www2.census.gov/programs-surveys/saipe/datasets/{year}/{year}-school-districts/'
    try:
        req = urllib.request.Request(url, headers={'User-Agent': 'Mozilla/5.0'})
        resp = urllib.request.urlopen(req, timeout=10)
        html = resp.read().decode('utf-8', errors='replace')
        files = re.findall(r'href="([^"]+)"', html)
        print(f'{year}: {[f for f in files if f.endswith((".xls", ".xlsx", ".csv", ".txt", ".dat"))]}')
        if year == '2022':
            # Also show all files
            for f in files:
                if not f.startswith('?') and not f.startswith('/'):
                    print(f'  {f}')
        break
    except Exception as e:
        print(f'{year}: {e}')

# Try direct NCES CCD flat file URLs
print('\n--- NCES CCD flat files ---')
# The CCD typically publishes at URLs like:
ccd_urls = [
    'https://nces.ed.gov/ccd/data/txt/ccd_lea_029_2223_w_1a_080624.csv',
    'https://nces.ed.gov/ccd/data/txt/',
    'https://nces.ed.gov/ccd/ccddata/CCD_LEA_Membership_2223_v1a.zip',
    'https://educationdata.urban.org/api/v1/schools/ccd/directory/2022/?limit=5',
]
for url in ccd_urls:
    try:
        req = urllib.request.Request(url, headers={'User-Agent': 'Mozilla/5.0'})
        resp = urllib.request.urlopen(req, timeout=15)
        data = resp.read(2000).decode('utf-8', errors='replace')
        print(f'OK {url}')
        print(f'  First 300 chars: {data[:300]}')
    except Exception as e:
        print(f'FAIL {url}: {e}')
    print()

# Urban Institute Education Data API - has school district data
print('\n--- Urban Institute API ---')
try:
    url = 'https://educationdata.urban.org/api/v1/school-districts/ccd/directory/2022/?limit=3'
    req = urllib.request.Request(url, headers={'User-Agent': 'Mozilla/5.0'})
    resp = urllib.request.urlopen(req, timeout=15)
    data = resp.read(3000).decode('utf-8', errors='replace')
    print(f'OK - {data[:500]}')
except Exception as e:
    print(f'Error: {e}')
