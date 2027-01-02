"""Publish verified JimmCL attachments to GitCode."""
import hashlib
import http.client
import json
import os
import re
import subprocess
import sys
import time
import urllib.error
import urllib.parse
import urllib.request

REPOSITORY_ID = 1495679693
DESTINATION = 'J1mmyGu0/JimmCL'
API = 'https://api.gitcode.com/api/v5/repos/' + DESTINATION
MAX_BYTES = 100 * 1024 * 1024

# One-time correction of the published Windows pair. Never infer permission
# to replace an attachment from its name, tag, or a general overwrite flag.
CORRECTION_TAG = 'v2.0.001'
CORRECTION_RELEASE = 503211668
ORIGINAL_WINDOWS = {
    'JimmCL-v2.0.001.exe': (511461, '9a053cd269dae604bda2775bcf94aa2e36b419c898a01ccf85898ca8716c1ebd'),
    'SHA256SUMS.txt': (511463, 'b4a5d88394a46be857557267e5d0e54875b0bc71192e2be047df76801a4c70c2'),
}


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
        detail = ''
        if urllib.parse.urlsplit(url).hostname == 'api.gitcode.com' and method in ('POST', 'PATCH'):
            body = exc.read(8192).decode('utf-8', errors='ignore').casefold()
            for patterns, reason in (
                (('mirror', '镜像'), 'repository mirror restriction'),
                (('read-only', 'read only', '只读'), 'repository is read-only'),
                (('protected', '受保护'), 'protected ref'),
                (('permission', '权限', 'forbidden'), 'permission denied'),
                (('not exist', '不存在', 'not found'), 'required repository object is missing'),
                (('already exist', '已存在'), 'object already exists'),
            ):
                if any(pattern in body for pattern in patterns):
                    detail = ': ' + reason
                    break
        raise MirrorError(f'Remote request failed (HTTP {exc.code}){detail}') from None
    except (OSError, http.client.HTTPException):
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
    desktop_preview = (release.get('prerelease') is True and
                       re.fullmatch(r'v2\.\d+\.\d+-pre\.[1-9]\d*', tag))
    desktop_stable = (release.get('prerelease') is False and re.fullmatch(r'v2\.\d+\.\d+', tag))
    if release.get('draft') or not (desktop_preview or desktop_stable or
                                    re.fullmatch(r'v1\.\d+\.\d+(?:r|-[A-Za-z0-9.-]+)?', tag)):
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


def download_github(asset, repo, tag):
    url = asset['browser_download_url']
    if url != f'https://github.com/{repo}/releases/download/{tag}/{asset["name"]}':
        raise MirrorError('Unexpected GitHub attachment URL')
    if not 0 < asset['size'] <= MAX_BYTES:
        raise MirrorError('Invalid GitHub attachment size')
    data = request(url, redirects=True)
    if len(data) != asset['size'] or 'sha256:' + digest(data) != asset.get('digest'):
        raise MirrorError('GitHub attachment size or SHA-256 mismatch')
    return data


def linux_packages(tag):
    return [
        f'JimmCL-{tag}-linux-arm64.zip',
        *(f'JimmCL-{tag}-linux-{arch}.{ext}' for arch in ('x64', 'arm64')
          for ext in ('AppImage', 'deb', 'rpm')),
        *(f'jimmcl-{tag[1:]}-1-{arch}.pkg.tar.zst' for arch in ('x86_64', 'aarch64')),
    ]


def desktop_attachments(source, repo, tag, *, require_linux_packages=False):
    names = [f'JimmCL-{tag}-osx-{arch}.zip' for arch in ('arm64', 'x64')]
    # v2.0.0 shipped Windows only, v2.0.001 added both Macs. Never mirror
    # a partial stable release, even if both Linux files are absent.
    required = not source.get('prerelease') and tag.startswith('v2.') and tag != 'v2.0.0'
    if required and tag != 'v2.0.001':
        names.append(f'JimmCL-{tag}-linux-x64.zip')
        # The v2.0.003 expansion is mandatory even if the upload never started.
        # Later ZIP-only releases remain valid until the first extra file appears.
        packages = linux_packages(tag)
        if tag == 'v2.0.003' or require_linux_packages or any(
                one_asset(source, n) for name in packages for n in (name, name + '.sha256')):
            names.extend(packages)
    elif require_linux_packages:
        raise MirrorError('Linux packages require a stable Linux desktop release')
    if not required and not any(one_asset(source, n) for name in names
                                for n in (name, name + '.sha256')):
        return {}
    # Check the whole inventory before downloading hundreds of MB.
    pairs = {}
    for name in names:
        sidecar = name + '.sha256'
        archive, checksum = one_asset(source, name), one_asset(source, sidecar)
        if not archive or not checksum or checksum['size'] > 4096:
            raise MirrorError('Incomplete desktop attachment and checksum set')
        pairs[name] = archive, checksum
    checksums, archives = {}, {}
    for name, (archive, checksum) in pairs.items():
        sidecar = name + '.sha256'
        checksums[sidecar] = download_github(checksum, repo, tag)
        archives[name] = download_github(archive, repo, tag)
        expected = (digest(archives[name]) + '  ' + name).encode('ascii')
        if checksums[sidecar].splitlines() != [expected]:
            raise MirrorError('Desktop checksum does not match the GitHub attachment')
    # Sidecars first, so a newly visible package already has its checksum.
    return {**checksums, **archives}


def verify_desktop_metadata(release_url, gc_headers, tag, files):
    # Old updaters require the browser URL, size and ZIP digest in GitCode's
    # public API. A successful download from the separate file API isn't enough.
    for attempt in range(12):
        release = api(release_url, gc_headers)
        if release.get('tag_name') != tag:
            raise MirrorError('Unexpected GitCode release identity')
        for name, data in files.items():
            asset = one_asset(release, name)
            if not asset or not asset.get('digest') or not asset.get('browser_download_url'):
                break
            url = f'https://gitcode.com/{DESTINATION}/releases/download/{tag}/{name}'
            if (asset['browser_download_url'] != url or asset['digest'] != 'sha256:' + digest(data)
                    or str(asset.get('size')) != str(len(data))):
                raise MirrorError('GitCode attachment metadata mismatch')
        else:
            return
        if attempt < 11:
            time.sleep(5)
    raise MirrorError('GitCode update metadata is incomplete')


def correction_requested(path, manifest, override):
    if 'replaceRelease' not in manifest:
        return False
    value = manifest['replaceRelease']
    if (path != '.github/release/gitcode-request.json' or override
            or manifest.get('tag') != CORRECTION_TAG or type(value) is not int
            or value != CORRECTION_RELEASE):
        raise MirrorError('Invalid GitCode correction request')
    return True


def require_latest(release):
    if (not release or release.get('tag_name') != CORRECTION_TAG
            or release.get('release_status') != 'latest' or release.get('prerelease') is not False):
        raise MirrorError('Correction requires the existing latest stable GitCode release')


def matches_original(name, asset, data):
    if not asset or name not in ORIGINAL_WINDOWS:
        return False
    file_id, sha = ORIGINAL_WINDOWS[name]
    return (str(asset.get('id')) == str(file_id) and asset.get('digest') == 'sha256:' + sha
            and str(asset.get('size')) == str(len(data)) and digest(data) == sha)


def upload(release_url, gc_headers, name, data):
    presigned = api(release_url + '/upload_url?' + urllib.parse.urlencode({'file_name': name}), gc_headers)
    target, headers = upload_target(presigned)
    request(target, method='PUT', data=data, headers=headers)


def correct_windows(release_url, gc_headers, name, original, data):
    # Recheck just before deleting by immutable ID. A previous attempt may
    # already have changed the attachment while the Mac files were uploading.
    if release_url != API + '/releases/' + CORRECTION_TAG:
        raise MirrorError('Unexpected GitCode correction target')
    release = api(release_url, gc_headers)
    require_latest(release)
    if not matches_original(name, one_asset(release, name), original):
        raise MirrorError('GitCode original changed during preflight')
    file_id = ORIGINAL_WINDOWS[name][0]
    try:
        request(f'{release_url}/attach_files/{file_id}', method='DELETE', headers=gc_headers)
    except MirrorError:
        # A disconnected DELETE may still have succeeded. Do not repeat it.
        release = api(release_url, gc_headers)
        require_latest(release)
        if one_asset(release, name):
            raise
    for _ in range(3):
        try:
            upload(release_url, gc_headers, name, data)
            return
        except MirrorError:
            # Never overwrite a concurrent upload, even on an ambiguous PUT.
            time.sleep(3)
            release = api(release_url, gc_headers)
            require_latest(release)
            current = one_asset(release, name)
            if current:
                if current.get('digest') == 'sha256:' + digest(data):
                    return  # Caller still checks the public download.
                raise MirrorError('GitCode correction interrupted by a conflicting attachment') from None
    # A failed upload left a confirmed empty slot. Recover the verified
    # original bytes, never deleting a new attachment to roll back.
    try:
        upload(release_url, gc_headers, name, original)
        url = release_url + '/attach_files/' + urllib.parse.quote(name, safe='') + '/download'
        if request(url, redirects=True) != original:
            raise MirrorError('Restored file differs')
    except MirrorError:
        raise MirrorError(f'Correction and recovery could not be verified for {name}. Retry required') from None
    raise MirrorError(f'Correction failed for {name}. Original restored, review its new ID before retry')


def mirror(tag, gh_token, gc_token, *, correction=False, require_linux_packages=False, refresh_existing=False):
    gh_headers = {'Authorization': 'Bearer ' + gh_token, 'Accept': 'application/vnd.github+json'}
    gc_headers = {'PRIVATE-TOKEN': gc_token, 'Accept': 'application/json'}
    repo_info = api(f'https://api.github.com/repositories/{REPOSITORY_ID}', gh_headers)
    if repo_info.get('id') != REPOSITORY_ID or repo_info.get('private'):
        raise MirrorError('Source repository identity or visibility changed')
    repo = repo_info['full_name']
    escaped = urllib.parse.quote(tag, safe='')
    source = api(f'https://api.github.com/repos/{repo}/releases/tags/{escaped}', gh_headers)
    if source.get('tag_name') != tag:
        raise MirrorError('Unexpected GitHub release identity')
    if correction and (tag != CORRECTION_TAG or source.get('id') != CORRECTION_RELEASE
                       or source.get('prerelease') is not False):
        raise MirrorError('Unexpected GitHub correction release')
    exe_name = f'JimmCL-{tag}.exe'
    exe = one_asset(source, exe_name)
    sums = one_asset(source, 'SHA256SUMS.txt')
    if not exe or not sums:
        raise MirrorError('Source release lacks EXE or checksum attachment')
    checksums = download_github(sums, repo, tag)
    expected = validate_source(source, exe, checksums)
    content = download_github(exe, repo, tag)
    if digest(content) != expected:
        raise MirrorError('Source EXE checksum mismatch')
    desktop_files = desktop_attachments(source, repo, tag, require_linux_packages=require_linux_packages)
    files = {**desktop_files, 'SHA256SUMS.txt': checksums, exe_name: content}

    release_url = API + '/releases/' + escaped
    existing = api(release_url, gc_headers, missing=True)
    if refresh_existing and (correction or not existing):
        raise MirrorError('Metadata refresh requires an existing release')
    if correction:
        require_latest(existing)
        require_latest(api(API + '/releases/latest', gc_headers))
    prerelease = bool(source.get('prerelease'))
    metadata = {'name': source.get('name') or tag, 'body': source.get('body') or '',
                'release_status': 'pre' if prerelease else 'latest'}
    pending_body = metadata['body'] + '\n\n[Mirror upload pending verification]'
    if not prerelease and not refresh_existing:
        latest = api(f'https://api.github.com/repos/{repo}/releases/latest', gh_headers)
        if latest.get('tag_name') != tag or (correction and latest.get('id') != CORRECTION_RELEASE):
            raise MirrorError('Refusing to promote an older stable release over GitHub latest')
    if existing and existing.get('prerelease') != prerelease:
        if not (existing.get('prerelease') and existing.get('body') == pending_body):
            raise MirrorError('Existing destination release has a different test/stable status')
    if not existing:
        destination = api(API, gc_headers)
        default_branch = destination.get('default_branch')
        if not default_branch:
            raise MirrorError('GitCode did not provide the default branch for the release tag')
        try:
            page = 1
            while True:
                tags = api(API + f'/tags?per_page=100&page={page}', gc_headers)
                if any(item.get('name') == tag for item in tags):
                    break
                if len(tags) < 100:
                    created = api(API + '/tags', gc_headers, method='POST',
                                  payload={'refs': default_branch, 'tag_name': tag})
                    if created.get('name') != tag:
                        raise MirrorError('GitCode returned an unexpected release tag')
                    break
                page += 1
        except MirrorError as exc:
            try:
                mirror_config = api(API + '/repo_remote_mirror', gc_headers, missing=True)
                enabled = (mirror_config or {}).get('mirroring_enabled')
                if isinstance(enabled, bool):
                    print(f'GitCode Pull mirror enabled: {enabled}')
            except MirrorError as mirror_error:
                print(f'Could not read GitCode Pull mirror status: {mirror_error}')
            raise MirrorError(f'GitCode release tag preparation failed: {exc}') from None
        try:
            existing = api(API + '/releases', gc_headers, method='POST',
                           payload=dict(metadata, body=pending_body, release_status='pre', tag_name=tag,
                                        target_commitish=default_branch))
        except MirrorError as exc:
            raise MirrorError(f'GitCode release creation failed: {exc}') from None
    # Check the entire destination before uploading anything. A partial retry
    # may already have some of the ZIPs, or just the original EXE and sums.
    urls = {name: release_url + '/attach_files/' + urllib.parse.quote(name, safe='') + '/download'
            for name in files}
    missing = set()
    originals = {}
    for name, data in files.items():
        found = one_asset(existing, name)
        if found:
            current = request(urls[name], headers=gc_headers, redirects=True)
            if current != data:
                if not correction or not matches_original(name, found, current):
                    raise MirrorError('Existing destination attachment differs; refusing replacement')
                originals[name] = current
        else:
            missing.add(name)
    if refresh_existing and missing:
        raise MirrorError('Metadata refresh requires all existing attachments to match')
    for name, data in files.items():
        download_url = urls[name]
        if correction and name == 'SHA256SUMS.txt':
            # Check that the new Mac packages are discoverable by updaters
            # before deleting either of the published Windows files.
            verify_desktop_metadata(release_url, gc_headers, tag, desktop_files)
        if name in originals:
            correct_windows(release_url, gc_headers, name, originals[name], data)
        elif name in missing:
            try:
                upload(release_url, gc_headers, name, data)
            except MirrorError as exc:
                raise MirrorError(f'GitCode attachment upload failed for {name}: {exc}') from None
        for attempt in range(12):
            downloaded = request(download_url, redirects=True, missing=True)
            if downloaded is not None and downloaded != originals.get(name):
                if len(downloaded) != len(data) or digest(downloaded) != digest(data):
                    raise MirrorError('Destination download failed size/SHA-256 verification')
                break
            if attempt == 11:
                raise MirrorError('Uploaded attachment is not downloadable yet')
            time.sleep(5)
        print('Verified GitCode attachment:', name, digest(data))
    if desktop_files:
        verify_desktop_metadata(release_url, gc_headers, tag, files)
    if correction:
        require_latest(api(API + '/releases/latest', gc_headers))
    final_metadata = dict(metadata)
    if refresh_existing:
        final_metadata.pop('release_status', None)
    final = api(release_url, gc_headers, method='PATCH', payload=final_metadata)
    if final.get('tag_name') != tag or bool(final.get('prerelease')) != prerelease:
        raise MirrorError('Destination release metadata verification failed')
    if correction:
        require_latest(api(release_url, gc_headers))
        require_latest(api(API + '/releases/latest', gc_headers))
    print('Verified GitCode release:', tag, '(test build)' if prerelease else '(stable)')


def retire_previous(gc_headers):
    # GitCode's release API supports attachment deletion, but has no draft state.
    # The original pair remains on the GitHub draft and in the local archive.
    tag = 'v2.0.0'
    url = API + '/releases/' + tag
    originals = {
        'JimmCL-v2.0.0.exe': ('510043', 16991282, 'e36f60030225a4a3629a4de11026de43993b0865e4e015a51e8b0b54d7bcecd3'),
        'SHA256SUMS.txt': ('510044', 84, 'bf58dd06fbb2a51bfdc7cf7de649fb1ee65a7886ab341e21730ea4a0b8d7dbf3'),
    }
    notice = ('此版已撤回。请下载 v2.0.001 或更新版本喵\n\n'
              '此版已撤回。請下載 v2.0.001 或更新版本喵\n\n'
              'Withdrawn. Please use v2.0.001 or later.')

    def read():
        require_latest(api(API + '/releases/latest', gc_headers))
        prior = api(url, gc_headers, missing=True)
        if prior is None:
            return None
        if (prior.get('tag_name') != tag or prior.get('name') != tag
                or prior.get('release_status') not in ('none', 'pre')):
            raise MirrorError('Unexpected previous GitCode release')
        for name, (identity, size, sha) in originals.items():
            asset = one_asset(prior, name)
            if not asset and prior.get('body') == notice:
                continue
            if (not asset or str(asset.get('id')) != identity or str(asset.get('size')) != str(size)
                    or asset.get('digest') != 'sha256:' + sha):
                raise MirrorError('Previous GitCode files changed')
        return prior

    prior = read()
    if prior is None:
        return
    if prior.get('body') != notice:
        api(url, gc_headers, method='PATCH', payload={'name': tag, 'body': notice})
    for name, (identity, _, _) in originals.items():
        prior = read()
        if prior is None:
            return
        if prior.get('body') != notice:
            raise MirrorError('Withdrawal notice not confirmed')
        if one_asset(prior, name):
            request(f'{url}/attach_files/{identity}', method='DELETE', headers=gc_headers)
    prior = read()
    if prior and any(one_asset(prior, name) for name in originals):
        raise MirrorError('Previous GitCode attachments are still present')
    print('Verified GitCode withdrawal of v2.0.0 binaries')


def sync_source(tag, commit):
    """Opt-in, fast-forward-only source sync for a verified release."""
    if (os.environ.get('GITHUB_REPOSITORY_ID') != str(REPOSITORY_ID)
            or os.environ.get('GITHUB_REF') != 'refs/heads/main'
            or os.environ.get('GITHUB_EVENT_NAME') != 'push'
            or not isinstance(commit, str) or not re.fullmatch('[0-9a-f]{40}', commit)
            or not re.fullmatch(r'v2\.\d+\.\d+', tag)):
        raise MirrorError('Invalid source synchronization request')
    with open('release-manifest.json', encoding='utf-8-sig') as f:
        release = json.load(f)
    if release.get('sourceCommit') != commit or release.get('tag') != tag:
        raise MirrorError('Source request does not match the release manifest')

    remote = 'https://gitcode.com/' + DESTINATION + '.git'
    branch, ref = 'refs/heads/main', 'refs/tags/' + tag
    head = os.environ['GITHUB_SHA']

    def git(*args, publish=False):
        env = dict(os.environ, GIT_TERMINAL_PROMPT='0')
        env.pop('GH_TOKEN', None)
        options = ['-c', 'credential.helper=', '-c', 'http.followRedirects=false']
        if publish:
            # Only the fixed GitCode HTTPS destination receives the existing
            # release credential. Never put its value in arguments or a file.
            helper = ('!f() { if [ "$1" = get ]; then '
                      'printf "username=J1mmyGu0\\npassword=%s\\n" "$GITCODE_TOKEN"; fi; }; f')
            options += ['-c', 'credential.https://gitcode.com.helper=' + helper]
        else:
            env.pop('GITCODE_TOKEN', None)
        result = subprocess.run(['git', *options, *args], env=env, capture_output=True,
                                text=True, timeout=240)
        if result.returncode:
            raise MirrorError('GitCode source sync failed during ' + args[0] +
                              '. Check commit ancestry and repository write permission.')
        return result.stdout.strip()

    if git('rev-parse', 'HEAD') != head:
        raise MirrorError('Unexpected checkout for source sync')
    if git('rev-parse', '--is-shallow-repository') == 'true':
        git('fetch', '--unshallow', '--no-tags', 'origin', head)
    git('merge-base', '--is-ancestor', commit, head)

    def refs():
        return {name: sha for sha, name in
                (row.split() for row in git('ls-remote', '--refs', remote, branch, ref).splitlines())}

    before = refs()
    if not before.get(branch) or before.get(ref, commit) != commit:
        raise MirrorError('Missing GitCode main branch or conflicting tag')
    git('merge-base', '--is-ancestor', before[branch], head)
    if before[branch] != head:
        git('push', remote, head + ':' + branch, publish=True)
    if ref not in before:
        git('push', remote, commit + ':' + ref, publish=True)
    if refs() != {branch: head, ref: commit}:
        raise MirrorError('GitCode source verification failed')
    print('Verified GitCode main', head, 'and', tag, commit)


def main():
    token = os.environ.get('GITCODE_TOKEN', '')
    if not token:
        raise MirrorError('GitCode publishing is not configured: set the GITCODE_TOKEN repository secret.')
    path = os.environ['MANIFEST_PATH']
    with open(path, encoding='utf-8-sig') as f:
        manifest = json.load(f)
    tag = os.environ.get('MIRROR_TAG', '')
    correction = correction_requested(path, manifest, tag)
    refresh_existing = os.environ.get('MIRROR_REFRESH_EXISTING', '').lower() == 'true'
    require_packages = False
    if not tag:
        if manifest.get('withdrawTags'):
            print('No release to mirror for a withdrawal-only manifest.')
            return
        tag = manifest['tag']
        require_packages = manifest.get('linuxPackages', False)
        if not isinstance(require_packages, bool):
            raise MirrorError('Invalid linuxPackages request')
        if 'sourceCommit' in manifest and path == '.github/release/gitcode-request.json':
            sync_source(tag, manifest['sourceCommit'])
    mirror(tag, os.environ['GH_TOKEN'], token, correction=correction, require_linux_packages=require_packages,
           refresh_existing=refresh_existing)
    if correction and manifest.get('withdrawAfterPublish') == 'v2.0.0':
        retire_previous({'PRIVATE-TOKEN': token, 'Accept': 'application/json'})


if __name__ == '__main__':
    try:
        main()
    except MirrorError as exc:
        print('::error::' + str(exc))
        sys.exit(1)
    except Exception:
        print('::error::GitCode mirror failed; no credentials or remote response bodies were logged.')
        sys.exit(1)
