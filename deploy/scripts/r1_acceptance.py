"""R1 T23 acceptance against real staged APIs/workers/CDC. Demo data only."""
import argparse
from datetime import datetime, timezone
from decimal import Decimal
import hashlib
import hmac
import io
import json
import os
import secrets
import socket
import subprocess
import time
from urllib.parse import parse_qs, urlsplit
from uuid import uuid4
import zipfile
from xml.sax.saxutils import escape
import httpx
from r1_common import ROOT, OUT, KUBE, NS, guard, kube, sql, save
from captcha_login import captcha_fields

class Acceptance:
    def __init__(self, base):
        self.base = base.rstrip('/')
        self.client = httpx.Client(base_url=self.base, timeout=20, follow_redirects=False)
        self.tokens = {}
        self.checks = {}
        self.prefix = 'r1-'+uuid4().hex[:10]
        self.today = datetime.now(timezone.utc).date().isoformat()
        self.procs = []

    def call(self, method, path, body=None, actor='admin', expected=(200,201,202), **kwargs):
        headers = kwargs.pop('headers', {})
        if actor in self.tokens: headers['Authorization'] = 'Bearer '+self.tokens[actor]
        response = self.client.request(method,path,json=body,headers=headers,**kwargs)
        if response.status_code not in expected:
            try: code=response.json().get('errorCode',response.json().get('detail','error'))
            except Exception: code='non-json-error'
            raise AssertionError(f'{method} {path.split("?")[0]}: HTTP {response.status_code} ({str(code)[:100]})')
        if response.status_code==204: return None
        if 'application/json' in response.headers.get('content-type',''):
            value=response.json()
            return value.get('data') if isinstance(value,dict) and 'success' in value else value
        return response

    def wait(self, get, done, label, seconds=90):
        deadline=time.monotonic()+seconds
        while time.monotonic()<deadline:
            value=get()
            if done(value): return value
            time.sleep(.5)
        raise AssertionError(label+' timed out')

    def login(self, name, email, password):
        captcha = captcha_fields(lambda: self.call('GET', '/management/api/v1/auth/captcha', actor=None))
        self.tokens[name]=self.call('POST','/management/api/v1/auth/login',{'email':email,'password':password, **captcha},actor=None)['accessToken']

    def user(self, name, role):
        email=f'{self.prefix}-{name}@acceptance.invalid'; password=secrets.token_urlsafe(22)+'Aa1!'
        ident=self.call('POST','/management/api/v1/users',{'email':email,'password':password,'role':role,'displayName':'R1 acceptance '+name})['id']
        self.login(name,email,password)
        return ident

    def conversion(self, ident): return self.call('GET',f'/management/api/v1/conversions/{ident}')

    def postback(self, suffix, amount=100):
        # Tuân theo giao thức cũ hiện hành và giữ nguyên chính sách T02.
        request={'clickId':self.click,'orderId':self.prefix+'-'+suffix,'orderAmount':amount,'currency':'VND','status':'success','convertedAt':datetime.now(timezone.utc).isoformat(),'timestamp':int(time.time()),'metadataJson':None}
        canonical=f"{self.click}|{request['orderId']}|{amount}|VND|success|{request['timestamp']}"
        request['signature']=hmac.new(self.credentials['secret'].encode(),canonical.encode(),hashlib.sha256).hexdigest()
        result=self.call('POST',f"/postback/api/v1/postbacks/{self.credentials['campaignCode']}",request,actor=None,headers={'X-Api-Key':self.credentials['apiKey']})
        assert result['accepted']
        return result['conversionId']

    def workbook(self, conversion):
        rows=[['order_id','status','order_amount','currency','converted_at'],[conversion['orderId'],conversion['status'],str(conversion['orderAmount']),conversion['currency'],conversion['convertedAt']]]
        sheet='<worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><sheetData>'
        for n,row in enumerate(rows,1):
            sheet+=f'<row r="{n}">'+''.join(f'<c r="{chr(65+i)}{n}" t="inlineStr"><is><t>{escape(str(v))}</t></is></c>' for i,v in enumerate(row))+'</row>'
        sheet+='</sheetData></worksheet>'
        data=io.BytesIO()
        with zipfile.ZipFile(data,'w',zipfile.ZIP_DEFLATED) as z:
            z.writestr('[Content_Types].xml','<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/><Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/></Types>')
            z.writestr('xl/workbook.xml','<workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><sheets><sheet name="Orders" sheetId="1" r:id="rId1"/></sheets></workbook>')
            z.writestr('xl/_rels/workbook.xml.rels','<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/></Relationships>')
            z.writestr('xl/worksheets/sheet1.xml',sheet)
        return data.getvalue()

    def export(self):
        return self.call('POST','/dashboard/api/v1/reports/export',{'reportType':'publisher:earnings','format':'csv','range':{'fromDate':self.today,'toDate':self.today,'campaignId':self.campaign}},actor='publisher')['taskId']

    def export_state(self, task): return self.call('GET',f'/dashboard/api/v1/reports/export-tasks/{task}',actor='publisher')
    def download(self, task): return self.call('GET',f'/dashboard/api/v1/reports/export-tasks/{task}/download',actor='publisher').content

    def main_flow(self):
        self.login('admin',os.getenv('STAGING_SMOKE_EMAIL','admin@example.com'),os.getenv('STAGING_SMOKE_PASSWORD','123456'))
        self.publisher=self.user('publisher',3); self.other=self.user('other',3); self.advertiser=self.user('advertiser',2)
        self.campaign=self.call('POST','/management/api/v1/campaigns',{'name':self.prefix,'landingUrl':'https://merchant.acceptance.invalid/landing','startDate':self.today,'endDate':None,'commissionType':1,'commissionValue':10},actor='advertiser')['id']
        campaign=self.call('GET',f'/management/api/v1/campaigns/{self.campaign}',actor='advertiser')
        self.call('POST',f'/management/api/v1/campaigns/{self.campaign}/activate',{'rowVersion':campaign['rowVersion']},actor='advertiser')
        settings=self.call('GET',f'/management/api/v1/campaigns/{self.campaign}/participation',actor='advertiser')
        settings=self.call('PUT',f'/management/api/v1/campaigns/{self.campaign}/participation',{'rowVersion':settings['rowVersion'],'participationMode':'ApprovalRequired','termsContent':'R1 acceptance terms','idempotencyKey':uuid4().hex},actor='advertiser')
        applied=self.call('POST',f'/management/api/v1/campaigns/{self.campaign}/applications',{'termsVersion':settings['termsVersion'],'channelUrl':'https://publisher.acceptance.invalid','trafficType':'Website','idempotencyKey':uuid4().hex},actor='publisher')['application']
        approved=self.call('POST',f"/management/api/v1/campaign-applications/{applied['id']}/approve",{'rowVersion':applied['rowVersion'],'idempotencyKey':uuid4().hex},actor='advertiser')
        self.membership=approved['membership']
        link_id=self.call('POST','/management/api/v1/tracking-links',{'campaignId':self.campaign,'source':'R1','subId':self.prefix},actor='publisher')['id']
        self.link=self.call('GET',f'/management/api/v1/tracking-links/{link_id}',actor='publisher')
        redirect=self.call('GET',f"/tracking/click/{self.link['trackingCode']}",actor=None,expected=(302,))
        self.click=parse_qs(urlsplit(redirect.headers['location']).query)['click_id'][0]
        campaign=self.call('GET',f'/management/api/v1/campaigns/{self.campaign}',actor='advertiser')
        self.credentials=self.call('POST',f'/management/api/v1/campaigns/{self.campaign}/postback-credential/rotate',{'rowVersion':campaign['rowVersion']},actor='advertiser')
        conversion_id=self.postback('paid')
        self.paid_conversion=conversion_id
        detail=self.call('GET',f'/management/api/v1/publisher/conversions/{conversion_id}',actor='publisher')
        assert detail['status']=='Pending' and detail['earningsStage']=='Pending'
        self.checks['adminUsersMembershipLinkClickPostbackPublisherPending']=True
        # Các bước tải lên, đọc, so sánh và xử lý chênh lệch đều đi qua các worker và luồng CDC thực tế.
        file=self.workbook(self.conversion(conversion_id))
        prepared=self.call('POST','/management/api/v1/reconciliations',{'campaignId':self.campaign,'fromDate':self.today,'toDate':self.today,'fileName':'r1-orders.xlsx','fileSize':len(file),'profileId':None},actor='advertiser')
        session=prepared['reconciliationId']
        self.call('PUT',f'/management/api/v1/reconciliations/{session}/file',actor='advertiser',content=file,headers={'Content-Type':'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet'})
        self.call('POST',f'/management/api/v1/reconciliations/{session}/upload-complete',{},actor='advertiser')
        self.call('POST',f'/management/api/v1/reconciliations/{session}/read',actor='advertiser')
        self.wait(lambda:self.call('GET',f'/management/api/v1/reconciliations/{session}/status',actor='advertiser'),lambda s:s['stage']=='Validated','read/validate')
        self.call('POST',f'/management/api/v1/reconciliations/{session}/compare',actor='advertiser')
        self.wait(lambda:self.call('GET',f'/management/api/v1/reconciliations/{session}/status',actor='advertiser'),lambda s:s['stage']=='Completed','compare')
        row=self.call('POST',f'/management/api/v1/reconciliations/{session}/items/search',{'pageIndex':1,'pageSize':100},actor='advertiser')['items'][0]
        assert row['outcome']=='Matched' and row['systemRowVersion']
        decision={'lines':[{'itemId':row['id'],'action':'ApproveMatched','idempotencyKey':uuid4().hex,'expectedConversionVersion':row['systemRowVersion']}]}
        result=self.call('POST',f'/management/api/v1/reconciliations/{session}/resolutions',decision,actor='advertiser')
        assert result[0]['status']=='Applied'
        assert self.call('POST',f'/management/api/v1/reconciliations/{session}/resolutions',decision,actor='advertiser')[0]['replayed']
        self.invoice=self.call('POST','/management/api/v1/invoices/generate',{'publisherId':self.publisher,'periodFrom':self.today,'periodTo':self.today,'currency':'VND'})['id']
        self.call('POST',f'/management/api/v1/invoices/{self.invoice}/issue')
        self.call('POST',f'/management/api/v1/invoices/{self.invoice}/mark-paid',{'paidAt':datetime.now(timezone.utc).isoformat(),'paymentReference':self.prefix+'-manual-proof'})
        detail=self.call('GET',f'/management/api/v1/publisher/conversions/{conversion_id}',actor='publisher')
        assert detail['earningsStage']=='Paid' and detail['invoiceId']==self.invoice
        task=self.export(); self.wait(lambda:self.export_state(task),lambda s:s['status']=='Completed','CSV worker')
        self.csv_task=task; self.csv_bytes=self.download(task)
        assert b'VND' in self.csv_bytes and b'UTC' in self.csv_bytes
        self.checks['realXlsxCompareResolutionInvoicePaidAndPrivateCsv']=True
        self.call('GET',f'/dashboard/api/v1/reports/export-tasks/{task}/download',actor='other',expected=(404,))
        self.call('GET',f'/management/api/v1/publisher/conversions/{conversion_id}',actor='other',expected=(404,))
        self.call('POST','/dashboard/api/v1/reports/export',{'reportType':'admin:overview','format':'csv','range':{'fromDate':self.today,'toDate':self.today}},actor='publisher',expected=(403,))
        self.checks['publisherOwnerAndReportPermissionBoundaries']=True
        self.call('POST',f"/management/api/v1/campaign-memberships/{self.membership['id']}/suspend",{'rowVersion':self.membership['rowVersion'],'reason':'R1 suspend test','idempotencyKey':uuid4().hex},actor='advertiser')
        self.call('GET',f"/tracking/click/{self.link['trackingCode']}",actor=None,expected=(403,))
        old_click=self.postback('old-click')
        assert self.conversion(old_click)['status']=='Pending'
        self.checks['suspensionBlocksNewClickAndHonorsOldClick']=True
        rejected=self.postback('dispute')
        c=self.conversion(rejected)
        self.call('POST',f'/management/api/v1/conversions/{rejected}/reject',{'rowVersion':c['rowVersion'],'reason':'R1 disputed decision'},actor='advertiser')
        c=self.conversion(rejected)
        case=self.call('POST','/management/api/v1/disputes',{'campaignId':self.campaign,'conversionId':rejected,'reason':'R1Review','message':'Please review evidence','idempotencyKey':uuid4().hex},actor='publisher')
        assert case['holdActive']
        case=self.call('POST',f"/management/api/v1/disputes/{case['id']}/messages",{'rowVersion':case['rowVersion'],'idempotencyKey':uuid4().hex,'body':'R1 internal fraud evidence','visibility':'Internal'})
        public=self.call('GET',f"/management/api/v1/disputes/{case['id']}",actor='publisher')
        assert 'R1 internal fraud evidence' not in json.dumps(public)
        resolved=self.call('POST',f"/management/api/v1/disputes/{case['id']}/resolve",{'rowVersion':case['rowVersion'],'idempotencyKey':uuid4().hex,'resolution':'Reopen','message':'Valid evidence','expectedConversionVersion':c['rowVersion']})
        assert resolved['resolutionApplicationStatus']=='Applied' and self.conversion(rejected)['status']=='Pending'
        c=self.conversion(rejected)
        self.call('POST',f'/management/api/v1/conversions/{rejected}/approve',{'rowVersion':c['rowVersion'],'note':'Reviewed again'},actor='advertiser')
        self.checks['rejectDisputePrivateEvidenceReopenPendingAndApprove']=True
        for suffix, expected in [('fraud-applied','Applied'),('fraud-conflict','Conflict')]:
            ident=self.postback(suffix,60000000)
            old=self.conversion(ident)['rowVersion']
            self.call('POST',f'/management/api/v1/conversions/{ident}/mark-fraud',{'rowVersion':old,'reason':'Review required'})
            version=self.conversion(ident)['rowVersion'] if expected=='Applied' else old
            reviews=self.wait(lambda:self.call('GET','/fraud/api/v1/fraud/reviews'),lambda rows:any(r['objectId']==ident and r['status']!='Resolved' for r in rows),'fraud review from CDC')
            review=next(r for r in reviews if r['objectId']==ident and r['status']!='Resolved')
            self.call('POST',f"/fraud/api/v1/fraud/reviews/{review['reviewId']}/resolve",{'resolution':'Valid','action':'Reopen','expectedUpdatedAt':review['updatedAt'] or review['createdAt'],'expectedConversionVersion':version,'idempotencyKey':uuid4().hex,'note':'R1 review decision'})
            application=self.wait(lambda:self.call('GET',f"/fraud/api/v1/fraud/reviews/{review['reviewId']}/application"),lambda a:a['applicationStatus']!='Pending','Fraud/Core command ack')
            assert application['applicationStatus']==expected
            assert self.conversion(ident)['status']==('Pending' if expected=='Applied' else 'Fraud')
        self.checks['fraudDurableCommandActualAppliedAndConflict']=True
        self.wait(lambda:sql('s2s_core',f"select count(*) from report_conversion_facts where conversion_id='{conversion_id}' and conversion_status=5;"),lambda n:n=='1','Paid projection through CDC')
        self.checks['paidOutboxCdcProjection']=True
        print('R1 main acceptance journey passed',flush=True)

    def close(self):
        self.client.close()
        for process in self.procs: process.terminate()

def main():
    parser=argparse.ArgumentParser(); parser.add_argument('--base-url',default='http://127.0.0.1:18000'); parser.add_argument('--drills',action='store_true'); args=parser.parse_args()
    guard(); test=Acceptance(args.base_url)
    try:
        test.main_flow()
        if args.drills:
            from r1_drills import drills
            drills(test)
        assert all(test.checks.values())
        result={'result':'passed','time':datetime.now(timezone.utc).isoformat(),'checks':test.checks,'testCampaign':test.campaign,'testInvoice':test.invoice,'csvSha256':hashlib.sha256(test.csv_bytes).hexdigest()}
        save('acceptance.json',result); print(json.dumps({'result':'passed','checks':len(test.checks)}))
    except Exception:
        save('acceptance.json',{'result':'failed','checks':test.checks}); raise
    finally: test.close()

if __name__=='__main__': main()
