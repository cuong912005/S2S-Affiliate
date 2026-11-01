"""Prove a failed migration rolls back DDL/history on the restored R1 clone."""
import base64
import json
import re
from r1_common import OUT, NS, guard, kube, sql, save

def main():
    guard()
    preflight=json.loads((OUT/'preflight.json').read_text())
    clone=preflight['core']['clone']
    assert re.fullmatch(r's2s_r1_core_\d+',clone)
    current=json.loads(kube('-n',NS,'get','secret','s2s-core-migration','-o','json').stdout)
    connection=base64.b64decode(current['data']['MIGRATOR_CONNECTION_STRING']).decode().replace('Database=s2s_core','Database='+clone)
    name='r1-migration-failure'
    secret={'apiVersion':'v1','kind':'Secret','metadata':{'name':name,'namespace':NS},'stringData':{'connection':connection}}
    config={'apiVersion':'v1','kind':'ConfigMap','metadata':{'name':name,'namespace':NS},'data':{'9000__controlled_failure.sql':'create table public.r1_failure_probe(id integer); select 1/0;'}}
    job={'apiVersion':'batch/v1','kind':'Job','metadata':{'name':name,'namespace':NS},'spec':{'backoffLimit':0,'activeDeadlineSeconds':90,'template':{'spec':{'restartPolicy':'Never','containers':[{'name':'migrator','image':'local/s2s/business-migration:r1-preflight','env':[{'name':'MIGRATOR_CONNECTION_STRING','valueFrom':{'secretKeyRef':{'name':name,'key':'connection'}}},{'name':'MIGRATIONS_PATH','value':'/failure'}],'volumeMounts':[{'name':'failure','mountPath':'/failure','readOnly':True}]}],'volumes':[{'name':'failure','configMap':{'name':name}}]}}}}
    try:
        kube('-n',NS,'delete','job',name,'--ignore-not-found','--wait=true')
        for value in [secret,config,job]: kube('apply','--server-side','--field-manager=r1-failure-test','-f','-',data=json.dumps(value))
        kube('-n',NS,'wait','--for=condition=failed','job/'+name,'--timeout=90s',timeout=110)
        logs=kube('-n',NS,'logs','job/'+name).stdout
        (OUT/'failed-migration.log').write_text(logs,encoding='utf-8')
        assert sql(clone,"select to_regclass('public.r1_failure_probe') is null;")=='t'
        assert sql(clone,'select count(*) from "schema".migration_history where version like \'9000%\';')=='0'
        save('migration-failure.json',{'result':'passed','database':'restored clone','ddlRolledBack':True,'historyRolledBack':True})
        print('Controlled migration failure: DDL/history rolled back; source DB untouched')
    finally:
        for resource in ['job','secret','configmap']: kube('-n',NS,'delete',resource,name,'--ignore-not-found',check=False)

if __name__=='__main__': main()
