import urllib.request, json

# Search GitHub API for congress-legislators repo tree
url = 'https://api.github.com/repos/unitedstates/congress-legislators/contents'
req = urllib.request.Request(url, headers={'User-Agent': 'Mozilla/5.0'})
try:
    with urllib.request.urlopen(req, timeout=10) as resp:
        data = json.loads(resp.read().decode('utf-8'))
        print('Files in unitedstates/congress-legislators:')
        for item in data[:15]:
            print('  •', item['name'], '->', item['download_url'])
except Exception as e:
    print('GitHub API error:', e)
