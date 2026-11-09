import urllib.request
import json

url = 'https://api.open.fec.gov/v1/candidates/?api_key=DEMO_KEY&election_year=2028&office=H&state=WI&district=01&is_active_candidate=true'
req = urllib.request.Request(url, headers={'User-Agent': 'Mozilla/5.0'})
try:
    with urllib.request.urlopen(req, timeout=10) as resp:
        data = json.loads(resp.read().decode('utf-8'))
        count = data.get('pagination', {}).get('count', 0)
        print(f'Total 2028 House candidates filed with FEC for WI-01: {count}')
        for c in data.get('results', []):
            print(f"  • {c.get('name')} | Party: {c.get('party_full')}")
except Exception as e:
    print('Error:', e)
