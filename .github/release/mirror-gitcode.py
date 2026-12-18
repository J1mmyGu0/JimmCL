"""Mirror verified public JimmCL releases without browser cookies or local settings."""
import base64
import hashlib
import json
import os
import re
import subprocess
import sys
import tempfile
import time
import urllib.error
import urllib.parse
import urllib.request

REPOSITORY_ID = 1495679693
DESTINATION = 'J1mmyGu0/JimmCL'
API = 'https://api.gitcode.com/api/v5/repos/' + DESTINATION
MAX_BYTES = 100 * 1024 * 1024


class MirrorError(Exception):
    pass


class SafeRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        if urllib.parse.urlsplit(newurl).scheme != 'https':
            raise MirrorError('Refusing an insecure download redirect')
        redirected = super().redirect_request(req, fp, code, msg, headers, newurl)
        for key in ('Authorization', 'Private-token', 'Cookie'):
            redirected.remove_header(key)
        return redirected


class NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        return None


def request(url, *, method='GET', data=None, headers=None, redirects=False, missing=False):
    req = urllib.request.Request(url, data=data, headers=headers or {}, method=method)
    opener = urllib.request.build_opener(SafeRedirect()) if redirects else urllib.request.build_opener(NoRedirect())
    try:
        with opener.open(req, timeout=90) as response:
            result = response.read(MAX_BYTES + 1)
            if len(result) > MAX_BYTES:
                raise MirrorError('Response exceeds the allowed size')
            return result
    except urllib.error.HTTPError as exc:
        if exc.code == 404 and missing:
            return None
        # Never print request URLs, signed URLs, response bodies or credentials.
        raise MirrorError(f'Remote request failed (HTTP {exc.code})') from None
    except urllib.error.URLError:
        raise MirrorError('Remote connection failed') from None


def api(url, headers, *, method='GET', payload=None, missing=False):
    h = dict(headers)
    data = None
    if payload is not None:
        data = json.dumps(payload, ensure_ascii=False).encode('utf-8')
        h['Content-Type'] = 'application/json'
    raw = request(url, method=method, data=data, headers=h, missing=missing)
    if raw is None:
        return None
    try:
        return json.loads(raw)
    except (ValueError, UnicodeError):
        raise MirrorError('API returned an invalid JSON response') from None


def digest(data):
    return hashlib.sha256(data).hexdigest()


def one_asset(release, name):
    assets = release.get('assets', [])
    if isinstance(assets, dict):
        assets = assets.get('links', [])
    matches = [a for a in assets if a.get('name') == name]
    if len(matches) > 1:
        raise MirrorError('Duplicate release attachment')
    return matches[0] if matches else None


def validate_source(release, exe, checksums):
    tag = release.get('tag_name', '')
    if release.get('draft') or not re.fullmatch(r'v1\.\d+\.\d+(?:-[A-Za-z0-9.-]+)?', tag):
        raise MirrorError('Only published JimmCL product releases can be mirrored')
    if exe['size'] <= 0 or exe['size'] > MAX_BYTES:
        raise MirrorError('Invalid source EXE size')
    expected = exe.get('digest', '')
    if not re.fullmatch(r'sha256:[a-f0-9]{64}', expected):
        raise MirrorError('GitHub did not provide a SHA-256 digest')
    try:
        lines = checksums.decode('utf-8-sig').splitlines()
    except UnicodeError:
        raise MirrorError('Invalid checksum file') from None
    wanted = expected[7:] + '  ' + exe['name']
    if wanted not in lines:
        raise MirrorError('Checksum file does not match the GitHub EXE digest')
    return expected[7:]


def upload_target(result):
    url = result.get('url', '')
    parsed = urllib.parse.urlsplit(url)
    host = parsed.hostname or ''
    allowed = host in ('api.gitcode.com', 'api.atomgit.com', 'file.gitcode.com') or host.endswith('.myhuaweicloud.com')
    if parsed.scheme != 'https' or not allowed or parsed.username or parsed.password:
        raise MirrorError('Unrecognized attachment upload destination')
    headers = result.get('headers')
    if not isinstance(headers, dict) or any(k.lower() in ('authorization', 'private-token', 'cookie') for k in headers):
        raise MirrorError('Invalid attachment upload headers')
    return url, headers


def download_github(asset, repo):
    url = asset['browser_download_url']
    prefix = f'https://github.com/{repo}/releases/download/'
    if not url.startswith(prefix):
        raise MirrorError('Unexpected GitHub attachment URL')
    data = request(url, redirects=True)
    if len(data) != asset['size'] or 'sha256:' + digest(data) != asset.get('digest'):
        raise MirrorError('GitHub attachment size or SHA-256 mismatch')
    return data


def push_source_refs(repo, tag, commit, gc_token, previous_commit=None):
    """Try a normal atomic Git push when the pull mirror is behind."""
    source = f'https://github.com/{repo}.git'
    destination = f'https://gitcode.com/{DESTINATION}.git'
    main_ref, tag_ref = 'refs/heads/main', f'refs/tags/{tag}'
    auth = base64.b64encode(f'{DESTINATION.split("/")[0]}:{gc_token}'.encode()).decode()
    env = {'PATH': os.environ['PATH'], 'GIT_TERMINAL_PROMPT': '0',
           'GIT_CONFIG_NOSYSTEM': '1', 'GIT_CONFIG_GLOBAL': os.devnull}
    push_env = dict(env, GIT_CONFIG_COUNT='2',
                    GIT_CONFIG_KEY_0=f'http.{destination}.extraHeader',
                    GIT_CONFIG_VALUE_0='Authorization: Basic ' + auth,
                    GIT_CONFIG_KEY_1='http.followRedirects', GIT_CONFIG_VALUE_1='false')
    with tempfile.TemporaryDirectory(prefix='jimmcl-mirror-') as path:
        def git(*args, settings=env):
            return subprocess.run(['git', *args], cwd=path, env=settings,
                                  capture_output=True, text=True, timeout=120)
        if git('init', '--bare').returncode or git(
                'fetch', '--no-tags', source, f'{main_ref}:{main_ref}', f'{tag_ref}:{tag_ref}').returncode:
            raise MirrorError('Could not fetch the approved GitHub refs')
        fetched = git('rev-parse', f'{tag_ref}^{{commit}}')
        if fetched.returncode or fetched.stdout.strip() != commit:
            raise MirrorError('Fetched GitHub tag does not match the verified release')
        if git('merge-base', '--is-ancestor', commit, main_ref).returncode:
            raise MirrorError('Release commit is missing from GitHub main')
        lease = [f'--force-with-lease={tag_ref}:{previous_commit}'] if previous_commit else []
        result = git('push', '--atomic', *lease, destination, main_ref, tag_ref, settings=push_env)
        if result.returncode:
            detail = result.stderr.casefold()
            if any(word in detail for word in ('read-only', 'mirror', '只读', '镜像')):
                reason = 'the destination mirror is read-only'
            elif any(word in detail for word in ('authentication', '403', '401', 'denied')):
                reason = 'the release credential was denied Git write access'
            else:
                reason = 'the server rejected the atomic push'
            print(f'::notice::GitCode source push unavailable: {reason}. Waiting for the pull mirror.')
        else:
            print('GitCode accepted the source and release refs.')


def mirror(tag, gh_token, gc_token, replacement=None):
    gh_headers = {'Authorization': 'Bearer ' + gh_token, 'Accept': 'application/vnd.github+json'}
    gc_headers = {'PRIVATE-TOKEN': gc_token, 'Accept': 'application/json'}
    repo_info = api(f'https://api.github.com/repositories/{REPOSITORY_ID}', gh_headers)
    if repo_info.get('id') != REPOSITORY_ID or repo_info.get('private'):
        raise MirrorError('Source repository identity or visibility changed')
    repo = repo_info['full_name']
    escaped = urllib.parse.quote(tag, safe='')
    source = api(f'https://api.github.com/repos/{repo}/releases/tags/{escaped}', gh_headers)
    exe_name = f'JimmCL-{tag}.exe'
    exe = one_asset(source, exe_name)
    sums = one_asset(source, 'SHA256SUMS.txt')
    if not exe or not sums:
        raise MirrorError('Source release lacks EXE or checksum attachment')
    checksums = download_github(sums, repo)
    expected = validate_source(source, exe, checksums)
    content = download_github(exe, repo)
    if digest(content) != expected:
        raise MirrorError('Source EXE checksum mismatch')

    gh_commit = api(f'https://api.github.com/repos/{repo}/commits/{escaped}', gh_headers)['sha']
    previous_commit = None
    if replacement and replacement.get('prerelease') is True and not source.get('prerelease'):
        previous_commit = replacement.get('commit', '')
        if not re.fullmatch(r'[a-f0-9]{40}', previous_commit):
            raise MirrorError('Invalid replacement source commit')
    attempts = 8 if previous_commit else 30
    for attempt in range(attempts):
        tags = api(API + '/tags?per_page=100&page=1', gc_headers)
        tag_info = next((item for item in tags if item.get('name') == tag), None)
        tag_commit = (tag_info or {}).get('commit', {})
        destination_commit = tag_commit.get('id', tag_commit.get('sha'))
        if destination_commit == gh_commit:
            break
        if tag_info and (not previous_commit or destination_commit != previous_commit):
            raise MirrorError('GitCode tag points to a different source commit')
        if attempt == 0 and not source.get('prerelease'):
            latest = api(f'https://api.github.com/repos/{repo}/releases/latest', gh_headers)
            if latest.get('tag_name') != tag:
                raise MirrorError('Refusing to mirror an older stable release over GitHub latest')
            push_source_refs(repo, tag, gh_commit, gc_token, previous_commit if tag_info else None)
        if attempt == attempts - 1:
            raise MirrorError('GitCode tag is not synchronized yet; rerun after source sync')
        time.sleep(10)
    if tag_info.get('commit', {}).get('id', tag_info.get('commit', {}).get('sha')) != gh_commit:
        raise MirrorError('GitCode tag points to a different source commit')

    release_url = API + '/releases/' + escaped
    existing = api(release_url, gc_headers, missing=True)
    prerelease = bool(source.get('prerelease'))
    metadata = {'name': source.get('name') or tag, 'body': source.get('body') or '',
                'release_status': 'pre' if prerelease else 'latest'}
    pending_body = metadata['body'] + '\n\n[Mirror upload pending verification]'
    if not prerelease:
        latest = api(f'https://api.github.com/repos/{repo}/releases/latest', gh_headers)
        if latest.get('tag_name') != tag:
            raise MirrorError('Refusing to promote an older stable release over GitHub latest')
    if existing and existing.get('prerelease') != prerelease:
        if not (existing.get('prerelease') and existing.get('body') == pending_body):
            raise MirrorError('Existing destination release has a different test/stable status')
    if not existing:
        existing = api(API + '/releases', gc_headers, method='POST',
                       payload=dict(metadata, body=pending_body, release_status='pre', tag_name=tag, target_commitish=gh_commit))
    # Upload is idempotent; never overwrite an existing different binary.
    for name, data in ((exe_name, content), ('SHA256SUMS.txt', checksums)):
        found = one_asset(existing, name)
        download_url = release_url + '/attach_files/' + urllib.parse.quote(name, safe='') + '/download'
        if found:
            current = request(download_url, headers=gc_headers, redirects=True)
            if digest(current) != digest(data):
                raise MirrorError('Existing destination attachment differs; refusing replacement')
        else:
            presigned = api(release_url + '/upload_url?' + urllib.parse.urlencode({'file_name': name}), gc_headers)
            target, headers = upload_target(presigned)
            request(target, method='PUT', data=data, headers=headers)
        for attempt in range(12):
            downloaded = request(download_url, headers=gc_headers, redirects=True, missing=True)
            if downloaded is not None:
                if len(downloaded) != len(data) or digest(downloaded) != digest(data):
                    raise MirrorError('Destination download failed size/SHA-256 verification')
                break
            if attempt == 11:
                raise MirrorError('Uploaded attachment is not downloadable yet')
            time.sleep(5)
        print('Verified GitCode attachment:', name, digest(data))
    final = api(release_url, gc_headers, method='PATCH', payload=metadata)
    if final.get('tag_name') != tag or bool(final.get('prerelease')) != prerelease:
        raise MirrorError('Destination release metadata verification failed')
    print('Verified GitCode release:', tag, '(test build)' if prerelease else '(stable)')


def main():
    token = os.environ.get('GITCODE_TOKEN', '')
    if not token:
        print('::notice::GitCode publishing is not configured: add the GITCODE_TOKEN repository secret.')
        return
    with open(os.environ['MANIFEST_PATH'], encoding='utf-8-sig') as f:
        manifest = json.load(f)
    tag = os.environ.get('MIRROR_TAG', '')
    if not tag:
        if manifest.get('withdrawTags'):
            print('No release to mirror for a withdrawal-only manifest.')
            return
        tag = manifest['tag']
    replacement = manifest.get('replaceRelease') if tag == manifest.get('tag') else None
    mirror(tag, os.environ['GH_TOKEN'], token, replacement)


if __name__ == '__main__':
    try:
        main()
    except MirrorError as exc:
        print('::error::' + str(exc))
        sys.exit(1)
    except Exception:
        print('::error::GitCode mirror failed; no credentials or remote response bodies were logged.')
        sys.exit(1)

