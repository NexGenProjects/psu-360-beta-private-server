"""PUT a file to a signed upload URL. usage: python -I put.py file url [content-type]"""
import sys, urllib.request
f, url = sys.argv[1], sys.argv[2]
ct = sys.argv[3] if len(sys.argv) > 3 else 'application/octet-stream'
data = open(f, 'rb').read()
req = urllib.request.Request(url, data=data, method='PUT', headers={'content-type': ct})
with urllib.request.urlopen(req) as r:
    print(r.status, r.read()[:300])
