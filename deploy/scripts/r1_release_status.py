"""Read one R1 CI run and stage identity without emitting credentials."""
import argparse
from datetime import datetime, timezone
import json
import os
import subprocess
import urllib.request
from r1_common import OUT, guard, save

def github(path, data=None, method=None):
    credential=subprocess.run(['git','credential','fill'],input='protocol=https\nhost=github.com\n\n',text=True,capture_output=True,env={**os.environ,'GIT_TERMINAL_PROMPT':'0','GCM_INTERACTIVE':'never'})
    fields=dict(line.split('=',1) for line in credential.stdout.splitlines() if '=' in line)
    token=fields.get('password')
    if not token: raise RuntimeError('GitHub credential unavailable')
    request=urllib.request.Request('https://api.github.com/repos/cuong912005/S2S-Affiliate/'+path,data=json.dumps(data).encode() if data is not None else None,method=method,headers={'Authorization':'Bearer '+token,'Accept':'application/vnd.github+json','Content-Type':'application/json','User-Agent':'s2s-r1-release'})
    with urllib.request.urlopen(request,timeout=30) as response:
        raw=response.read(); return json.loads(raw) if raw else None

def main():
    parser=argparse.ArgumentParser(); parser.add_argument('--sha',required=True); args=parser.parse_args()
    runs=github('actions/runs?branch=ci%2Ftrial-r1-1.0.0&per_page=10')['workflow_runs']
    run=next((r for r in runs if r['head_sha']==args.sha),None)
    if run is None: print(json.dumps({'status':'not-started'})); return
    jobs=github(f"actions/runs/{run['id']}/jobs?per_page=100")['jobs']
    result={'time':datetime.now(timezone.utc).isoformat(),'sha':args.sha,'runId':run['id'],'status':run['status'],'conclusion':run['conclusion'],'url':run['html_url'],'jobs':[{'id':j['id'],'name':j['name'],'status':j['status'],'conclusion':j['conclusion']} for j in jobs]}
    save('ci.json',result)
    print(json.dumps(result))

if __name__=='__main__': main()
