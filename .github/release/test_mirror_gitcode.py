import hashlib, importlib.util, json, unittest
from pathlib import Path
from unittest.mock import mock_open, patch

root=Path(__file__).resolve().parents[2]
spec=importlib.util.spec_from_file_location('mirror',root/'.github/release/mirror-gitcode.py')
m=importlib.util.module_from_spec(spec);spec.loader.exec_module(m)

def extra_linux_files(tag):
    return (
        f'JimmCL-{tag}-linux-arm64.zip',
        f'JimmCL-{tag}-linux-x64.AppImage', f'JimmCL-{tag}-linux-arm64.AppImage',
        f'JimmCL-{tag}-linux-x64.deb', f'JimmCL-{tag}-linux-arm64.deb',
        f'JimmCL-{tag}-linux-x64.rpm', f'JimmCL-{tag}-linux-arm64.rpm',
        f'jimmcl-{tag[1:]}-1-x86_64.pkg.tar.zst', f'jimmcl-{tag[1:]}-1-aarch64.pkg.tar.zst',
    )

class MirrorTests(unittest.TestCase):
    def test_source_sync(self):
        head, commit, old = 'a' * 40, 'b' * 40, 'c' * 40
        tag = 'v2.0.005'
        manifest = json.dumps(dict(sourceCommit=commit, tag=tag))
        env = dict(GITHUB_REPOSITORY_ID=str(m.REPOSITORY_ID), GITHUB_REF='refs/heads/main',
                   GITHUB_EVENT_NAME='push', GITHUB_SHA=head, GH_TOKEN='test-github',
                   GITCODE_TOKEN='test-gitcode')
        branch, ref = 'refs/heads/main', 'refs/tags/' + tag
        remote = {branch: old}
        pushes = []
        def run(args, **opts):
            self.assertNotIn(env['GITCODE_TOKEN'], ' '.join(args))
            self.assertNotIn('GH_TOKEN', opts['env'])
            self.assertNotIn('--force', args)
            output = ''
            if 'push' in args:
                self.assertEqual(opts['env']['GITCODE_TOKEN'], env['GITCODE_TOKEN'])
                self.assertEqual(args[-2], 'https://gitcode.com/J1mmyGu0/JimmCL.git')
                sha, name = args[-1].split(':')
                pushes.append(name)
                remote[name] = sha
            elif 'ls-remote' in args:
                output = '\n'.join(f'{sha}\t{name}' for name,sha in remote.items())
            elif 'rev-parse' in args:
                output = head if args[-1] == 'HEAD' else 'true'
            elif 'merge-base' in args and args[-2] == 'd' * 40:
                return m.subprocess.CompletedProcess(args, 1)
            return m.subprocess.CompletedProcess(args, 0, output)
        with patch.dict(m.os.environ, env, clear=True), patch('builtins.open',mock_open(read_data=manifest)), \
                patch.object(m.subprocess, 'run', side_effect=run):
            with self.assertRaises(m.MirrorError):
                m.sync_source(tag, old)
            remote[ref] = old
            with self.assertRaises(m.MirrorError):
                m.sync_source(tag, commit)
            del remote[ref]
            remote[branch] = 'd' * 40
            with self.assertRaises(m.MirrorError):
                m.sync_source(tag, commit)
            self.assertEqual(pushes, [])
            remote[branch] = old
            m.sync_source(tag, commit)
            m.sync_source(tag, commit)
            self.assertEqual(pushes, [branch, ref])
            self.assertEqual(remote, {branch: head, ref: commit})

    def test_withdrawal_only_removes_verified_old_pair(self):
        latest = dict(tag_name='v2.0.001', release_status='latest', prerelease=False)
        old = dict(tag_name='v2.0.0', name='v2.0.0', release_status='none', assets=[
            dict(id=510043, name='JimmCL-v2.0.0.exe', size=16991282,
                 digest='sha256:e36f60030225a4a3629a4de11026de43993b0865e4e015a51e8b0b54d7bcecd3'),
            dict(id=510044, name='SHA256SUMS.txt', size=84,
                 digest='sha256:bf58dd06fbb2a51bfdc7cf7de649fb1ee65a7886ab341e21730ea4a0b8d7dbf3'),
            dict(name='v2.0.0.zip')])
        writes = []
        def api(url, headers, method='GET', payload=None, **kwargs):
            if url.endswith('/latest'):
                return latest
            self.assertEqual(url, m.API + '/releases/v2.0.0')
            if method == 'PATCH':
                self.assertEqual(set(payload), {'name', 'body'})
                writes.append('notice')
                old.update(payload)
            return old
        def request(url, method, headers):
            self.assertEqual(method, 'DELETE')
            self.assertTrue(url.startswith(m.API + '/releases/v2.0.0/attach_files/'))
            identity = int(url.rsplit('/', 1)[1])
            writes.append(identity)
            old['assets'] = [a for a in old['assets'] if a.get('id') != identity]
        with patch.object(m, 'api', api), patch.object(m, 'request', request):
            latest['tag_name'] = 'v2.0.0'
            self.assertRaises(m.MirrorError, m.retire_previous, {})
            latest['tag_name'] = 'v2.0.001'
            old['assets'][1]['id'] = 1
            self.assertRaises(m.MirrorError, m.retire_previous, {})
            self.assertEqual(writes, [])
            old['assets'][1]['id'] = 510044
            m.retire_previous({})
            m.retire_previous({})
            self.assertEqual(writes, ['notice', 510043, 510044])
            self.assertEqual(old['assets'], [dict(name='v2.0.0.zip')])

    def run_flow(self,pre=False,existing=False,conflict=False,tag='v1.0.9',
                 mac=False,missing_asset=None,bad_hash=False,bad_metadata=None,
                 correction=False,scenario=None,linux=False,expanded=False,require_packages=False,
                 refresh_existing=False):
        name=f'JimmCL-{tag}.exe'; data=b'verified binary'; sha=m.digest(data)
        sums=(sha+'  '+name+'\n').encode(); payloads={name:data,'SHA256SUMS.txt':sums}
        win_files = dict(payloads)
        packages = ['osx-arm64.zip','osx-x64.zip'] if mac else []
        if linux:
            packages.append('linux-x64.zip')
        for suffix in packages:
            filename = f'JimmCL-{tag}-{suffix}'
            payloads[filename] = suffix.encode()
            value = 'f'*64 if bad_hash is True or bad_hash == suffix else m.digest(payloads[filename])
            payloads[filename+'.sha256'] = (value+'  '+filename+'\n').encode()
        original_files = dict(payloads)
        extras = extra_linux_files(tag)
        if expanded:
            for filename in extras:
                content = filename.encode()
                value = 'f'*64 if bad_hash == filename else m.digest(content)
                payloads[filename+'.sha256'] = (value+'  '+filename+'\n').encode()
                if expanded == 'one-sidecar':
                    break
                payloads[filename] = content
        if missing_asset:
            del payloads[missing_asset if missing_asset in payloads else f'JimmCL-{tag}-{missing_asset}']
        assets=[dict(name=n,size=len(b),digest='sha256:'+m.digest(b),browser_download_url=f'https://github.com/J1mmyGu0/JimmCL/releases/download/{tag}/{n}') for n,b in payloads.items()]
        if scenario=='duplicate package':
            assets.append(dict(assets[-1]))
        source=dict(tag_name=tag,name=tag,body='Short notes',prerelease=pre,draft=False,assets=assets,
                    id=42 if scenario=='wrong source' else 503211668,release_status='latest')
        state={'uploads':0,'patches':0,'puts':[],'files':dict(payloads) if existing else {},'release':dict(source) if existing else None}
        if scenario=='older':
            state['release']['release_status']='none'
        if existing=='win':
            state['files']=win_files
        if existing=='partial':
            del state['files'][f'JimmCL-{tag}-osx-arm64.zip']
        if existing=='linux-sidecar':
            del state['files'][f'JimmCL-{tag}-linux-x64.zip']
        if existing in ('zip-only','resuming-linux'):
            state['files']=original_files
            if existing=='resuming-linux':
                for key in (extras[0]+'.sha256', extras[0], extras[1]+'.sha256'):
                    state['files'][key]=payloads[key]
        previous={name:b'original EXE','SHA256SUMS.txt':b'previous sums'}
        known={n:(file_id,m.digest(previous[n])) for n,file_id in [(name,511461),('SHA256SUMS.txt',511463)]}
        deleted=[]
        attempts=[]
        if existing=='old':
            state['files']=dict(previous)
            if scenario=='wrong bytes':state['files'][name]=b'other EXE'
            if scenario=='not latest':state['release']['release_status']='normal'
            if scenario=='interrupted':del state['files']['SHA256SUMS.txt']
            if scenario=='resumed':state['files']['SHA256SUMS.txt']=sums
        if conflict:
            key = f'JimmCL-{tag}-{packages[-1]}' if packages else name
            state['files'][extras[-1] if expanded else key]=b'different binary'
        needed = {n for n,b in payloads.items() if state['files'].get(n)!=b}
        def fake_api(url,headers,method='GET',payload=None,missing=False):
            if url.endswith('/repositories/1495679693'):return dict(id=1495679693,private=False,full_name='J1mmyGu0/JimmCL')
            if url.startswith('https://api.github.com/'):
                self.assertTrue(url.endswith(f'/releases/tags/{tag}') or url.endswith('/releases/latest'))
                if scenario=='older' and url.endswith('/releases/latest'):
                    return dict(source,tag_name='v2.0.005',name='v2.0.005')
                return source
            if url == m.API:return {'default_branch':'downloads'}
            if url == m.API + '/tags?per_page=100&page=1':
                return []
            if url == m.API + '/tags':
                self.assertEqual(method,'POST')
                self.assertEqual(payload,{'refs':'downloads','tag_name':tag})
                return {'name':tag}
            if '/upload_url?' in url:
                n=m.urllib.parse.parse_qs(m.urllib.parse.urlsplit(url).query)['file_name'][0]
                return {'url':'https://release.myhuaweicloud.com/'+n,'headers':{'Content-Type':'application/octet-stream'}}
            if method=='POST':
                self.assertEqual(payload['release_status'],'pre')
                self.assertEqual(payload['tag_name'],tag)
                self.assertEqual(payload['target_commitish'],'downloads')
                state['release']=dict(tag_name=tag,prerelease=True,name=payload['name'],body=payload['body'],assets=[])
                return state['release']
            if method=='PATCH':
                self.assertEqual(state['files'],payloads)
                state['patches']+=1;state['release'].update(payload)
                if 'release_status' in payload:state['release']['prerelease']=payload['release_status']=='pre'
                if scenario=='demoted':state['release']['release_status']='normal'
                return state['release']
            if not state['release']: return None
            matches = [dict(name=n,size=len(b),digest='sha256:'+m.digest(b),
                            browser_download_url=f'https://gitcode.com/J1mmyGu0/JimmCL/releases/download/{tag}/{n}')
                       for n,b in state['files'].items()]
            if bad_metadata and matches:
                matches[-1]['digest']=bad_metadata
            for asset in matches:
                n=asset['name']
                if state['files'][n]==previous.get(n):
                    asset['id']=known[n][0]
                    if scenario=='wrong id' or (scenario=='race' and state['uploads']):
                        asset['id']+=1
                    if scenario=='wrong digest':asset['digest']='sha256:'+'0'*64
                if scenario=='broken mac metadata' and n.endswith('.zip'):
                    asset['digest']='sha256:'+'0'*64
            return dict(state['release'],assets=matches)
        def fake_request(url,method='GET',data=None,headers=None,redirects=False,missing=False):
            n=m.urllib.parse.unquote(url.split('/')[-1])
            if 'github.com/' in url:return payloads[n]
            if method=='DELETE':
                target={511461:name,511463:'SHA256SUMS.txt'}[int(n)]
                self.assertEqual(url,m.API+'/releases/v2.0.001/attach_files/'+n)
                self.assertEqual(headers['PRIVATE-TOKEN'],'gc-secret')
                self.assertFalse(redirects)
                self.assertTrue(all(state['files'].get(key)==value for key,value in payloads.items()
                                    if key not in previous))
                self.assertEqual(state['files'].pop(target),previous[target])
                deleted.append(target)
                if scenario=='ambiguous delete':raise m.MirrorError('timeout')
                return b''
            if method=='PUT':
                self.assertNotIn('PRIVATE-TOKEN',headers)
                self.assertNotIn(n,state['files'])
                if n+'.sha256' in payloads:
                    self.assertTrue(all(key in state['files'] for key in payloads if key.endswith('.sha256')))
                if n in previous and data==payloads[n]:
                    attempts.append(n)
                    if scenario=='restore' or (scenario=='transient' and len(attempts)==1):
                        raise m.MirrorError('upload interrupted')
                    if scenario=='ambiguous put':
                        state['files'][n]=data; state['puts'].append(n)
                        raise m.MirrorError('timeout')
                state['puts'].append(n)
                state['files'][n]=data;state['uploads']+=1;return b''
            n=m.urllib.parse.unquote(url.split('/')[-2])
            if headers is not None:
                self.assertTrue(existing)
            return state['files'].get(n)
        with (patch.object(m,'api',fake_api),patch.object(m,'request',fake_request),
              patch.object(m.time,'sleep'),patch.object(m,'ORIGINAL_WINDOWS',known)):
            def run():
                m.mirror(tag,'gh-secret','gc-secret',correction=correction,
                         require_linux_packages=require_packages,refresh_existing=refresh_existing)
            if (conflict or missing_asset or bad_hash or (existing=='old' and not correction)
                    or scenario=='duplicate package'
                    or scenario in ('wrong id','wrong bytes','wrong digest','wrong source','not latest')
                    or (scenario=='older' and not refresh_existing)
                    or (refresh_existing and existing=='partial')):
                with self.assertRaises(m.MirrorError):run()
                self.assertEqual(deleted,[])
                self.assertEqual(state['uploads'],0);self.assertEqual(state['patches'],0)
            elif scenario=='restore':
                with self.assertRaisesRegex(m.MirrorError,'Original restored'):run()
                self.assertEqual(deleted,['SHA256SUMS.txt'])
                self.assertEqual(len(attempts),3)
                self.assertEqual({n:state['files'][n] for n in previous},previous)
                self.assertEqual(state['patches'],0)
            elif scenario=='race':
                with self.assertRaisesRegex(m.MirrorError,'changed during preflight'):run()
                self.assertEqual(deleted,[])
            elif scenario=='broken mac metadata':
                with self.assertRaisesRegex(m.MirrorError,'metadata mismatch'):run()
                self.assertEqual(deleted,[])
            elif scenario=='demoted':
                with self.assertRaisesRegex(m.MirrorError,'latest stable'):run()
            elif bad_metadata:
                with self.assertRaisesRegex(m.MirrorError,'metadata mismatch'):run()
                self.assertEqual(state['patches'],0)
            else:
                run();self.assertEqual(state['patches'],1)
                self.assertEqual(set(state['puts']),needed)
                self.assertEqual(state['release']['prerelease'],pre)
                if scenario=='older':
                    self.assertEqual(state['release'].get('release_status'),'none')
                if correction:
                    self.assertEqual(state['release']['release_status'],'latest')
                    expected = [] if existing is True else [name] if scenario in ('resumed','interrupted') else ['SHA256SUMS.txt',name]
                    self.assertEqual(deleted,expected)
    def test_correction_requires_explicit_request(self):
        path='.github/release/gitcode-request.json'
        manifest={'tag':'v2.0.001','replaceRelease':503211668}
        self.assertTrue(m.correction_requested(path,manifest,''))
        self.assertFalse(m.correction_requested(path,{'tag':'v2.0.001'},''))
        for invalid in [True,False,None,503211668.0,'503211668',503211669]:
            with self.assertRaises(m.MirrorError):
                m.correction_requested(path,dict(manifest,replaceRelease=invalid),'')
        for args in [('release-source.json',manifest,''),(path,dict(manifest,tag='v2.0.0'),''),
                     (path,manifest,'v2.0.001')]:
            with self.assertRaises(m.MirrorError):m.correction_requested(*args)
        self.run_flow(tag='v2.0.001',mac=True,existing='old')
    def test_only_manifest_can_enable_correction(self):
        path='.github/release/gitcode-request.json'
        env={'MANIFEST_PATH':path,'GH_TOKEN':'example-gh','GITCODE_TOKEN':'example-gc'}
        for flag in [True,False]:
            manifest={'tag':'v2.0.001'}
            if flag:manifest['replaceRelease']=503211668
            with (patch.dict(m.os.environ,env,clear=True),patch.object(m,'mirror') as run,
                  patch('builtins.open',mock_open(read_data=json.dumps(manifest))) as opened):
                m.main()
                opened.assert_called_once_with(path,encoding='utf-8-sig')
                run.assert_called_once_with('v2.0.001','example-gh','example-gc',correction=flag,
                                            require_linux_packages=False,refresh_existing=False)
    def test_linux_package_request(self):
        env={'MANIFEST_PATH':'.github/release/gitcode-request.json','GH_TOKEN':'example-gh','GITCODE_TOKEN':'example-gc'}
        for value in (True, 'true', 1):
            manifest={'tag':'v2.0.003','linuxPackages':value}
            with (patch.dict(m.os.environ,env,clear=True),patch.object(m,'mirror') as run,
                  patch('builtins.open',mock_open(read_data=json.dumps(manifest)))):
                if value is True:
                    m.main()
                    run.assert_called_once_with('v2.0.003','example-gh','example-gc',correction=False,
                                                require_linux_packages=True,refresh_existing=False)
                else:
                    self.assertRaises(m.MirrorError,m.main)
                    run.assert_not_called()
    def test_correction_preflight_rejects_changes(self):
        for scenario in ['wrong id','wrong bytes','wrong digest','wrong source','not latest','race','demoted',
                         'broken mac metadata']:
            with self.subTest(scenario=scenario):
                self.run_flow(tag='v2.0.001',mac=True,existing='old',correction=True,scenario=scenario)
        with self.assertRaisesRegex(m.MirrorError,'Unexpected GitHub correction'):
            self.run_flow(tag='v2.0.1',mac=True,existing='old',correction=True)
    def test_correction_recovery_and_retry(self):
        for scenario in [None,'interrupted','resumed','restore','transient','ambiguous delete','ambiguous put']:
            with self.subTest(scenario=scenario):
                self.run_flow(tag='v2.0.001',mac=True,existing='old',correction=True,scenario=scenario)
        self.run_flow(tag='v2.0.001',mac=True,existing=True,correction=True)
    def test_stable_verifies_before_promotion(self):self.run_flow()
    def test_prerelease_stays_prerelease(self):self.run_flow(pre=True)
    def test_desktop_stable(self):self.run_flow(tag='v2.0.0')
    def test_desktop_stable_cannot_be_a_preview(self):
        with self.assertRaises(m.MirrorError):self.run_flow(pre=True,tag='v2.0.0')
    def test_desktop_preview(self):self.run_flow(pre=True,tag='v2.0.0-pre.1')
    def test_desktop_preview_cannot_be_promoted(self):
        with self.assertRaises(m.MirrorError):self.run_flow(pre=False,tag='v2.0.0-pre.1')
    def test_old_experimental_tags_rejected(self):
        with self.assertRaises(m.MirrorError):self.run_flow(pre=True,tag='v2.15.1-ce-modfix.1')
    def test_existing_identical_files_are_not_uploaded(self):self.run_flow(existing=True)
    def test_existing_older_release_metadata_refresh_is_explicit(self):
        self.run_flow(existing=True,scenario='older')
        self.run_flow(existing=True,scenario='older',refresh_existing=True)
    def test_metadata_refresh_rejects_missing_attachment_without_upload(self):
        self.run_flow(tag='v2.0.001',mac=True,existing='partial',scenario='older',refresh_existing=True)
    def test_conflicting_binary_is_not_replaced(self):self.run_flow(existing=True,conflict=True)
    def test_add_mac_to_existing_windows_release(self):self.run_flow(tag='v2.0.001',mac=True,existing='win')
    def test_complete_desktop_release(self):
        for tag in ('v2.0.002', 'v2.0.1', 'v2.1.0'):
            with self.subTest(tag=tag):
                self.run_flow(tag=tag,mac=True,linux=True)
    def test_resume_linux_and_repeat_full_release(self):
        for state in ('linux-sidecar', True):
            with self.subTest(existing=state):
                self.run_flow(tag='v2.0.002',mac=True,linux=True,existing=state)
    def test_append_resume_and_repeat_linux_packages(self):
        for state in ('zip-only','resuming-linux',True):
            with self.subTest(existing=state):
                self.run_flow(tag='v2.0.003',mac=True,linux=True,expanded=True,existing=state)
    def test_linux_package_pairs_are_required(self):
        with self.assertRaisesRegex(m.MirrorError,'Incomplete desktop'):
            self.run_flow(tag='v2.0.003',mac=True,linux=True)
        for filename in extra_linux_files('v2.0.003'):
            for missing in (filename, filename+'.sha256'):
                with self.subTest(missing=missing):
                    self.run_flow(tag='v2.0.003',mac=True,linux=True,expanded=True,
                                  existing='zip-only',missing_asset=missing)
    def test_future_stable_linux_packages_are_all_or_none(self):
        self.run_flow(tag='v2.0.004',mac=True,linux=True)
        self.run_flow(tag='v2.0.004',mac=True,linux=True,expanded=True)
        for options in ({'expanded':'one-sidecar'}, {'require_packages':True}):
            with self.subTest(options=options), self.assertRaisesRegex(m.MirrorError,'Incomplete desktop'):
                self.run_flow(tag='v2.0.004',mac=True,linux=True,**options)
    def test_linux_package_conflicts_before_writes(self):
        for options in ({'bad_hash':'JimmCL-v2.0.003-linux-arm64.AppImage'},
                        {'scenario':'duplicate package'}, {'conflict':True}):
            with self.subTest(options=options):
                self.run_flow(tag='v2.0.003',mac=True,linux=True,expanded=True,existing='zip-only',**options)
    def test_linux_conflict_blocks_other_missing_uploads(self):
        self.run_flow(tag='v2.0.002',mac=True,linux=True,existing='partial',conflict=True)
    def test_require_linux_archive_and_checksum(self):
        with self.assertRaisesRegex(m.MirrorError,'Incomplete desktop'):
            self.run_flow(tag='v2.0.002',mac=True)
        for missing in ['linux-x64.zip','linux-x64.zip.sha256']:
            with self.subTest(missing=missing):
                self.run_flow(tag='v2.0.002',mac=True,linux=True,missing_asset=missing)
    def test_invalid_linux_checksum_blocks_mirroring(self):
        self.run_flow(tag='v2.0.002',mac=True,linux=True,bad_hash='linux-x64.zip')
    def test_repeat_mac_release(self):self.run_flow(tag='v2.0.001',mac=True,existing=True)
    def test_resume_previous_mac_upload(self):self.run_flow(tag='v2.0.001',mac=True,existing='partial')
    def test_conflict_blocks_other_missing_mac_upload(self):
        self.run_flow(tag='v2.0.001',mac=True,existing='partial',conflict=True)
    def test_require_both_architectures_and_checksums(self):
        for missing in ['osx-x64.zip','osx-arm64.zip.sha256']:
            with self.subTest(missing=missing):
                self.run_flow(tag='v2.0.001',mac=True,existing='win',missing_asset=missing)
    def test_new_stable_cannot_mirror_halfway(self):
        with self.assertRaisesRegex(m.MirrorError,'Incomplete desktop'):self.run_flow(tag='v2.0.1')
    def test_reject_wrong_sidecar_even_if_github_digest_matches(self):
        self.run_flow(tag='v2.0.001',mac=True,bad_hash=True)
    def test_reject_wrong_gitcode_digest_before_promotion(self):
        self.run_flow(tag='v2.0.1',mac=True,linux=True,bad_metadata='sha256:'+'0'*64)
    def test_upload_destination_and_credentials(self):
        for url in ['http://release.myhuaweicloud.com/x','https://myhuaweicloud.com.evil.test/x','https://evil.test/x']:
            with self.assertRaises(m.MirrorError):m.upload_target({'url':url,'headers':{}})
        with self.assertRaises(m.MirrorError):m.upload_target({'url':'https://api.gitcode.com/upload/x','headers':{'Cookie':'secret'}})
    def test_redirect_drops_credentials(self):
        req=m.urllib.request.Request('https://api.gitcode.com/file',headers={'PRIVATE-TOKEN':'secret','Authorization':'Bearer secret'})
        redirected=m.SafeRedirect().redirect_request(req,None,302,'',{},'https://download.myhuaweicloud.com/file')
        self.assertIsNone(redirected.get_header('Private-token'));self.assertIsNone(redirected.get_header('Authorization'))
        with self.assertRaises(m.MirrorError):m.SafeRedirect().redirect_request(req,None,302,'',{},'http://download.myhuaweicloud.com/file')
    def test_checksum_or_withdrawn_source_rejected(self):
        e={'name':'JimmCL-v1.0.9.exe','size':10,'digest':'sha256:'+'a'*64}
        with self.assertRaises(m.MirrorError):m.validate_source({'tag_name':'v1.0.9','draft':True},e,b'')
        with self.assertRaises(m.MirrorError):m.validate_source({'tag_name':'v1.0.9'},e,b'b'*64+b'  JimmCL-v1.0.9.exe')

unittest.main()
