"""Bootstrap the private GitOps branch and local credentials without logging secrets."""
import base64
import json
import os
from pathlib import Path
import subprocess
import tempfile
import urllib.error
import urllib.request

import yaml

ROOT = Path.cwd()
REPO = 'cuong912005/S2S-Affiliate'
KUBE = ['kubectl', '--kubeconfig', 'artifacts/staging/kubeconfig']
credential = subprocess.run(['git', 'credential', 'fill'], input='protocol=https\nhost=github.com\n\n',
    text=True, capture_output=True, env={**os.environ, 'GIT_TERMINAL_PROMPT': '0', 'GCM_INTERACTIVE': 'never'})
fields = dict(line.split('=', 1) for line in credential.stdout.splitlines() if '=' in line)
token = fields.get('password')
if not token:
    raise SystemExit('GitHub credential unavailable')

def api(path, data=None, method=None):
    request = urllib.request.Request('https://api.github.com/repos/' + REPO + '/' + path,
        data=json.dumps(data).encode() if data is not None else None, method=method,
        headers={'Authorization': 'Bearer ' + token, 'Accept': 'application/vnd.github+json',
                 'Content-Type': 'application/json', 'User-Agent': 's2s-gitops-setup'})
    try:
        with urllib.request.urlopen(request, timeout=30) as response:
            raw = response.read()
            return json.loads(raw) if raw else {}
    except urllib.error.HTTPError as error:
        if error.code == 404 and data is None:
            return None
        raise RuntimeError(f'GitHub {method or "GET"} {path}: HTTP {error.code}') from None

def kube(*arguments, data=None):
    result = subprocess.run([*KUBE, *arguments], input=json.dumps(data) if data is not None else None,
                            capture_output=True, text=True)
    if result.returncode:
        raise RuntimeError('kubectl failed: ' + result.stderr[-400:])
    return result.stdout

def secret(name, namespace, data, secret_type='Opaque', labels=None):
    document = {'apiVersion': 'v1', 'kind': 'Secret', 'metadata': {'name': name, 'namespace': namespace},
                'type': secret_type, 'stringData': data}
    if labels:
        document['metadata']['labels'] = labels
    # Dùng server-side apply để thông tin xác thực không bị sao chép vào chú thích last-applied.
    kube('apply', '--server-side', '--field-manager=s2s-gitops-bootstrap', '-f', '-', data=document)

assert kube('config', 'current-context').strip() == 'kind-s2s-staging'
branch = api('git/ref/heads/gitops')
if branch is None:
    chart = ROOT / 'deploy/helm/s2s-affiliate'
    files = {str(path.relative_to(ROOT)).replace('\\', '/'): path.read_text(encoding='utf-8')
             for path in chart.rglob('*') if path.is_file()}
    files['deploy/staging/values-local.yaml'] = (ROOT/'deploy/staging/values-local.yaml').read_text(encoding='utf-8')
    deployments = json.loads(kube('-n', 's2s-staging', 'get', 'deployments', '-o', 'json'))['items']
    defaults = yaml.safe_load(files['deploy/helm/s2s-affiliate/values.yaml'])
    tags = {item['metadata']['name']: item['spec']['template']['spec']['containers'][0]['image'].rsplit(':', 1)[1]
            for item in deployments if item['metadata']['name'] in defaults['imageTags']}
    overlay = {'imageRegistry': 'local', 'imageTag': 'staging', 'imageTags': tags,
               'migration': {'imageTag': 'staging'}}
    files['deploy/helm/s2s-affiliate/values-gitops.yaml'] = yaml.safe_dump(overlay, sort_keys=False)
    tree = api('git/trees', {'tree': [{'path': name, 'mode': '100644', 'type': 'blob', 'content': content}
                                    for name, content in files.items()]})
    commit = api('git/commits', {'message': 'chore(gitops): bootstrap local staging desired state', 'tree': tree['sha']})
    api('git/refs', {'ref': 'refs/heads/gitops', 'sha': commit['sha']})
    print('Created isolated gitops branch with current staging images')
else:
    print('Existing gitops branch preserved')

for name, value in {'GITOPS_REPO': REPO, 'GITOPS_BRANCH': 'gitops'}.items():
    existing = api('actions/variables/' + name)
    api('actions/variables/' + name if existing else 'actions/variables',
        {'name': name, 'value': value}, 'PATCH' if existing else 'POST')
print('Configured non-secret Actions GitOps variables')

existing = kube('-n', 'argocd', 'get', 'secret', 's2s-gitops-repository', '--ignore-not-found', '-o', 'name').strip()
if not existing:
    with tempfile.TemporaryDirectory(prefix='deploy-key-', dir=ROOT/'artifacts/gitops') as directory:
        key = Path(directory)/'id_ed25519'
        subprocess.run(['ssh-keygen', '-q', '-t', 'ed25519', '-N', '', '-C', 's2s-staging-argocd', '-f', str(key)],
                       check=True, capture_output=True)
        api('keys', {'title': 's2s-staging-argocd', 'key': key.with_suffix('.pub').read_text().strip(), 'read_only': True})
        secret('s2s-gitops-repository', 'argocd', {'type': 'git',
            'url': 'ssh://git@github.com/' + REPO + '.git', 'sshPrivateKey': key.read_text()},
            labels={'argocd.argoproj.io/secret-type': 'repository'})
    print('Installed read-only SSH deploy key for Argo CD')
else:
    print('Existing Argo repository credential preserved')

existing = kube('-n', 's2s-staging', 'get', 'secret', 's2s-ghcr', '--ignore-not-found', '-o', 'name').strip()
if not existing:
    auth = base64.b64encode((fields.get('username', 'cuong912005') + ':' + token).encode()).decode()
    secret('s2s-ghcr', 's2s-staging', {'.dockerconfigjson': json.dumps({'auths': {'ghcr.io': {'auth': auth}}})},
           secret_type='kubernetes.io/dockerconfigjson')
    print('Installed private GHCR pull credential in local cluster')
else:
    print('Existing GHCR pull credential preserved')
