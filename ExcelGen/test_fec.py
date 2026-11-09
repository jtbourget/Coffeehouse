import urllib.request
import json

# Test FEC API with DEMO_KEY for upcoming candidates (2026 cycle)
url = 'https://api.open.fec.gov/v1/candidates/?api_key=DEMO_KEY&election_year=2026&office=H&state=WI&district=01&is_active_candidate=true'
req = urllib.request.Request(url, headers={'User-Agent': 'Mozilla/5.0'})
try:
    with urllib.request.urlopen(req, timeout=10) as resp:
        data = json.loads(resp.read().decode('utf-8'))
        count = data.get('pagination', {}).get('count', 0)
        print(f'Total candidates found for WI-01 in 2026: {count}')
        for c in data.get('results', []):
            name = c.get('name')
            party = c.get('party_full')
            cid = c.get('candidate_id')
            inc = c.get('incumbent_challenge_full')
            print(f'  • {name} | Party: {party} | ID: {cid} | Status: {inc}')
except Exception as e:
    print('FEC API Error:', e)
