"""Refresh only the local staging GHCR pull credential from Git credential manager."""
import base64
import json
import os
import subprocess
from r1_common import NS, guard, kube

def main():
    guard()
    result=subprocess.run(['git','credential','fill'],input='protocol=https\nhost=github.com\n\n',text=True,capture_output=True,env={**os.environ,'GIT_TERMINAL_PROMPT':'0','GCM_INTERACTIVE':'never'},check=True)
    fields=dict(line.split('=',1) for line in result.stdout.splitlines() if '=' in line)
    token=fields.get('password')
    if not token: raise RuntimeError('GitHub credential unavailable')
    auth=base64.b64encode((fields.get('username','cuong912005')+':'+token).encode()).decode()
    secret={'apiVersion':'v1','kind':'Secret','metadata':{'name':'s2s-ghcr','namespace':NS},'type':'kubernetes.io/dockerconfigjson','stringData':{'.dockerconfigjson':json.dumps({'auths':{'ghcr.io':{'auth':auth}}})}}
    kube('apply','--server-side','--force-conflicts','--field-manager=s2s-gitops-bootstrap','-f','-',data=json.dumps(secret))
    print('Local staging GHCR credential refreshed without emitting credentials')

if __name__=='__main__': main()
