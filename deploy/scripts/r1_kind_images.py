"""Import CI-published image archives into local kind when GHCR read scope is absent.

The private Actions artifact is downloaded with repository access. Credentials
are removed before following the signed blob redirect. Never build/retag images.
"""
import argparse
from concurrent.futures import ThreadPoolExecutor
import gzip
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import urllib.error
import urllib.request
import zipfile
from r1_common import ROOT, OUT, guard, run, save
from r1_release_status import github

class NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl): return None

def main():
    parser=argparse.ArgumentParser(); parser.add_argument('--sha',required=True); args=parser.parse_args()
    guard()
    runs=github('actions/runs?branch=ci%2Ftrial-r1-1.0.0&per_page=20')['workflow_runs']
    workflow=next(r for r in runs if r['head_sha']==args.sha)
    artifacts=github(f"actions/runs/{workflow['id']}/artifacts?per_page=100")['artifacts']
    artifacts=[a for a in artifacts if a['name'].startswith('r1-image-')]
    if len(artifacts)!=12: raise RuntimeError(f'Expected 12 published image archives, found {len(artifacts)}')
    credential=subprocess.run(['git','credential','fill'],input='protocol=https\nhost=github.com\n\n',text=True,capture_output=True,env={**os.environ,'GIT_TERMINAL_PROMPT':'0','GCM_INTERACTIVE':'never'},check=True)
    token=dict(line.split('=',1) for line in credential.stdout.splitlines() if '=' in line)['password']
    folder=OUT/'ci-images'/args.sha; folder.mkdir(parents=True,exist_ok=True)
    def download(artifact):
        name=artifact['name'].removeprefix('r1-image-')
        archive=folder/(name+'.zip')
        if not archive.exists():
            request=urllib.request.Request(artifact['archive_download_url'],headers={'Authorization':'Bearer '+token,'User-Agent':'s2s-r1-kind'})
            try: urllib.request.build_opener(NoRedirect).open(request,timeout=30)
            except urllib.error.HTTPError as error:
                if error.code!=302: raise RuntimeError(f'Artifact download HTTP {error.code}') from None
                location=error.headers['Location']
            temporary=archive.with_suffix('.partial')
            with urllib.request.urlopen(location,timeout=180) as response, temporary.open('wb') as output: shutil.copyfileobj(response,output)
            if artifact.get('digest'):
                digest='sha256:'+hashlib.file_digest(temporary.open('rb'),'sha256').hexdigest()
                if digest!=artifact['digest']: raise RuntimeError('CI artifact digest mismatch: '+name)
            temporary.replace(archive)
        with zipfile.ZipFile(archive) as z, z.open(name+'.tar.gz') as compressed, gzip.GzipFile(fileobj=compressed) as source:
            tar=folder/(name+'.tar')
            with tar.open('wb') as output: shutil.copyfileobj(source,output)
        # Manifest Docker giữ nguyên thẻ SHA trên registry và mã băm của cấu hình.
        import tarfile
        with tarfile.open(tar) as saved:
            manifest=json.load(saved.extractfile('manifest.json'))
        image=f'ghcr.io/cuong912005/s2s/{name}:{args.sha}'
        if not any(image in entry.get('RepoTags',[]) for entry in manifest): raise RuntimeError('Unexpected archive image identity')
        return name,tar,artifact
    results=[]
    with ThreadPoolExecutor(max_workers=3) as pool:
        # Nhập từng ảnh tuần tự để tránh chạy nhiều thao tác nhập ảnh containerd cùng lúc.
        for name,tar,artifact in pool.map(download,artifacts):
            run([str(ROOT/'artifacts/deploy-tools/kind.exe'),'load','image-archive',str(tar),'--name','s2s-staging'],timeout=300)
            results.append({'workload':name,'artifactId':artifact['id'],'artifactDigest':artifact.get('digest')})
            print('Imported CI image:',name,flush=True)
            tar.unlink()
    save('ci-image-imports.json',{'sha':args.sha,'runId':workflow['id'],'images':results})

if __name__=='__main__': main()
