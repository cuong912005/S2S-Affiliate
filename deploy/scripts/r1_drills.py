"""T24 controlled local faults; all destructive-looking operations are reversible."""
import hashlib
import json
import re
import socket
import subprocess
import time
import httpx
from r1_common import KUBE, NS, ROOT, OUT, kube, sql, save

def cdc(method, action):
    code="import urllib.request\nr=urllib.request.Request('http://debezium-connect:8083/connectors/core-outbox/"+action+"',method='"+method+"')\nwith urllib.request.urlopen(r,timeout=10) as response: print(response.status)\n"
    return kube('-n',NS,'exec','-i','deployment/fraud-worker','--','python','-',data=code).stdout.strip()

def drills(test):
    # Tạm dừng tiến trình broker và giữ dữ liệu cục bộ tạm thời của nó.
    try:
        kube('-n',NS,'exec','deployment/kafka','--','sh','-c','kill -STOP 1')
        broker_conversion=test.postback('broker-outage')
        assert sql('s2s_core',f"select count(*) from outbox_messages where topic='conversion.created' and message_key='{broker_conversion}';")=='1'
    finally:
        kube('-n',NS,'exec','deployment/kafka','--','sh','-c','kill -CONT 1')
    test.wait(lambda:sql('s2s_core',f"select count(*) from conversions where id='{broker_conversion}' and fraud_evaluation_id is not null;"),lambda n:n=='1','broker recovery CDC/fraud')
    assert test.postback('broker-outage')==broker_conversion
    test.checks['brokerOutageKeepsCommittedOutboxAndDuplicatePostbackIsStable']=True
    try:
        cdc('PUT','pause')
        time.sleep(2)
        lagged=test.postback('cdc-paused')
        assert sql('s2s_core',f"select count(*) from outbox_messages where topic='conversion.created' and message_key='{lagged}';")=='1'
    finally: cdc('PUT','resume')
    test.wait(lambda:sql('s2s_core',f"select count(*) from conversions where id='{lagged}' and fraud_evaluation_id is not null;"),lambda n:n=='1','CDC lag recovery')
    test.checks['cdcPauseResumeRecoversDurableEvent']=True
    reports='/data/reconciliation-objects/reports'
    mode=kube('-n',NS,'exec','deployment/core-export-worker','--','stat','-c','%a',reports).stdout.strip()
    assert re.fullmatch('[0-7]{3,4}',mode)
    try:
        kube('-n',NS,'exec','deployment/core-export-worker','--','chmod','000',reports)
        task=test.export()
        state=test.wait(lambda:test.export_state(task),lambda s:s['status']=='Failed','bounded storage failure',seconds=100)
        assert state['attempt']==3
    finally: kube('-n',NS,'exec','deployment/core-export-worker','--','chmod',mode,reports)
    test.call('POST',f'/dashboard/api/v1/reports/export-tasks/{task}/retry',{},actor='publisher')
    test.wait(lambda:test.export_state(task),lambda s:s['status']=='Completed','storage recovery explicit retry')
    assert b'VND' in test.download(task)
    test.checks['storageOutageFailsBoundedlyAndRecoversSameTask']=True
    for worker in ['core-report-worker','core-import-worker','core-export-worker','fraud-worker']:
        kube('-n',NS,'rollout','restart','deployment/'+worker)
        kube('-n',NS,'rollout','status','deployment/'+worker,'--timeout=180s',timeout=200)
    assert test.download(test.csv_task)==test.csv_bytes
    assert sql('s2s_core',f"select count(*) from outbox_messages where topic='conversion.paid' and message_key='{test.paid_conversion}';")=='1'
    test.checks['workerRestartKeepsOutputAndSinglePaymentEvent']=True
    # Đọc cùng một đối tượng riêng tư qua hai Pod API khác nhau.
    pods=json.loads(kube('-n',NS,'get','pods','-l','app=core-dashboard-api','-o','json').stdout)['items']
    ready=[p['metadata']['name'] for p in pods if p['status'].get('phase')=='Running' and all(c.get('ready') for c in p['status'].get('containerStatuses',[]))]
    assert len(ready)>=2
    for pod in ready[:2]:
        with socket.socket() as sock: sock.bind(('127.0.0.1',0)); port=sock.getsockname()[1]
        process=subprocess.Popen([*KUBE,'-n',NS,'port-forward','--address','127.0.0.1','pod/'+pod,f'{port}:8080'],cwd=ROOT,stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL,creationflags=getattr(subprocess,'CREATE_NO_WINDOW',0))
        test.procs.append(process)
        def read():
            try: return httpx.get(f'http://127.0.0.1:{port}/api/v1/reports/export-tasks/{test.csv_task}/download',headers={'Authorization':'Bearer '+test.tokens['publisher']},timeout=3)
            except httpx.HTTPError: return None
        response=test.wait(read,lambda r:r is not None and r.status_code==200,'second API replica file')
        assert response.content==test.csv_bytes
        process.terminate()
    test.checks['twoReplicasServeSamePrivateWorkerObject']=True
    # Thu hồi token của tài khoản thử nghiệm dùng một lần qua API Admin thực tế.
    revoked=test.user('revoked',3)
    actor=test.call('GET',f'/management/api/v1/users/{revoked}')
    test.call('POST',f'/management/api/v1/users/{revoked}/lock',{'rowVersion':actor['rowVersion']})
    test.call('GET','/management/api/v1/profile',actor='revoked',expected=(401,))
    test.checks['revokedTokenRejectedAfterAdminLock']=True
    # Cố ý dùng một ảnh frontend không khả dụng. Argo phải khôi phục ảnh đã ghim
    # trong khi Pod cũ ở trạng thái Ready vẫn phục vụ ứng dụng.
    deployment=json.loads(kube('-n',NS,'get','deployment','frontend','-o','json').stdout)
    image=deployment['spec']['template']['spec']['containers'][0]['image']
    name=deployment['spec']['template']['spec']['containers'][0]['name']
    try:
        kube('-n',NS,'set','image','deployment/frontend',name+'=local/s2s/frontend:r1-controlled-missing-image')
        test.wait(lambda:json.loads(kube('-n',NS,'get','deployment','frontend','-o','json').stdout),lambda d:d['spec']['template']['spec']['containers'][0]['image']==image,'Argo desired image self-heal',seconds=150)
        kube('-n',NS,'rollout','status','deployment/frontend','--timeout=120s',timeout=140)
    finally:
        # Giữ đúng ảnh từng chạy tốt, kể cả khi không truy cập được GitOps.
        current=json.loads(kube('-n',NS,'get','deployment','frontend','-o','json').stdout)
        if current['spec']['template']['spec']['containers'][0]['image']!=image:
            kube('-n',NS,'set','image','deployment/frontend',name+'='+image)
    assert test.call('GET','/',actor=None).status_code==200
    assert test.call('GET',f'/management/api/v1/publisher/conversions/{test.paid_conversion}',actor='publisher')['earningsStage']=='Paid'
    test.checks['failedFrontendRolloutSelfHealsWithoutLosingPaidData']=True
    save('operational-state.json',{'coreVersions':sql('s2s_core','select count(*) from "schema".migration_history;'),'fraudVersions':sql('s2s_fraud','select count(*) from "schema".migration_history;'),'pendingCsv':sql('s2s_core',"select count(*) from async_tasks where task_type like 'report-export:%' and status in (1,2);"),'pendingReviewCommands':sql('s2s_fraud',"select count(*) from fraud_review_commands where application_status='Pending';"),'activeDisputes':sql('s2s_core',"select count(*) from disputes where status not in ('Resolved','Withdrawn');")})
    print('R1 fault/recovery/replica/token/rollout drills passed',flush=True)
