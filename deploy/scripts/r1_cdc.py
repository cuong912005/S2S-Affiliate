"""Enable the Core outbox CDC in the guarded local staging namespace."""
import base64
import json
import secrets
from r1_common import ROOT, NS, guard, kube, sql

def main():
    guard()
    name = 's2s-core-cdc'
    existing = kube('-n', NS, 'get', 'secret', name, '--ignore-not-found', '-o', 'json').stdout.strip()
    if not existing:
        password = secrets.token_hex(32)
        sql('s2s_core', f"CREATE ROLE core_cdc LOGIN REPLICATION PASSWORD '{password}'; GRANT CONNECT ON DATABASE s2s_core TO core_cdc; GRANT USAGE ON SCHEMA public TO core_cdc; GRANT SELECT ON public.outbox_messages TO core_cdc;")
        secret = {'apiVersion':'v1','kind':'Secret','metadata':{'name':name,'namespace':NS},'stringData':{'CORE_DATABASE_HOST':'postgres','CORE_DATABASE_PORT':'5432','CORE_DATABASE_NAME':'s2s_core','CORE_DATABASE_USER':'core_cdc','CORE_DATABASE_PASSWORD':password}}
        kube('apply','--server-side','--field-manager=r1-cdc','-f','-',data=json.dumps(secret))
    sql('s2s_core', "DO $$ BEGIN IF NOT EXISTS(SELECT 1 FROM pg_publication WHERE pubname='s2s_core_outbox_publication') THEN CREATE PUBLICATION s2s_core_outbox_publication FOR TABLE public.outbox_messages; END IF; END $$;")
    if sql('s2s_core','show wal_level;') != 'logical':
        raise RuntimeError('Apply staging dependencies and wait for PostgreSQL restart with wal_level=logical first')
    kube('apply','-f','deploy/staging/debezium.yaml')
    kube('-n',NS,'rollout','status','deployment/debezium-connect','--timeout=180s',timeout=200)
    config = json.loads((ROOT/'deploy/docker/debezium/core-outbox-connector.json').read_text())
    config['publication.autocreate.mode'] = 'disabled'
    code = "import json,urllib.request\nconfig=" + repr(config) + "\nr=urllib.request.Request('http://debezium-connect:8083/connectors/core-outbox/config',data=json.dumps(config).encode(),headers={'Content-Type':'application/json'},method='PUT')\nwith urllib.request.urlopen(r,timeout=20) as response: print('Core outbox connector configured:',response.status)\n"
    result = kube('-n',NS,'exec','-i','deployment/fraud-worker','--','python','-',data=code)
    print(result.stdout.strip())

if __name__ == '__main__': main()
