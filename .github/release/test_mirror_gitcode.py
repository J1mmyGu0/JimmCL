import hashlib, importlib.util, json, unittest
from pathlib import Path
from unittest.mock import patch

root=Path(__file__).resolve().parents[2]
spec=importlib.util.spec_from_file_location('mirror',root/'.github/release/mirror-gitcode.py')
m=importlib.util.module_from_spec(spec);spec.loader.exec_module(m)

class MirrorTests(unittest.TestCase):
    def run_flow(self,pre=False,existing=False,conflict=False,tag='v1.0.9'):
        name=f'JimmCL-{tag}.exe'; data=b'verified binary'; sha=m.digest(data)
        sums=(sha+'  '+name+'\n').encode(); payloads={name:data,'SHA256SUMS.txt':sums}
        assets=[dict(name=n,size=len(b),digest='sha256:'+m.digest(b),browser_download_url=f'https://github.com/J1mmyGu0/JimmCL/releases/download/{tag}/{n}') for n,b in payloads.items()]
        source=dict(tag_name=tag,name=tag,body='Short notes',prerelease=pre,draft=False,assets=assets)
        state={'uploads':0,'patches':0,'puts':[],'files':dict(payloads) if existing else {},'release':dict(source) if existing else None}
        if conflict:state['files'][name]=b'different binary'
        def fake_api(url,headers,method='GET',payload=None,missing=False):
            if url.endswith('/repositories/1495679693'):return dict(id=1495679693,private=False,full_name='J1mmyGu0/JimmCL')
            if url.startswith('https://api.github.com/'):
                self.assertTrue(url.endswith(f'/releases/tags/{tag}') or url.endswith('/releases/latest'))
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
                state['patches']+=1;state['release'].update(payload);state['release']['prerelease']=payload['release_status']=='pre'
                return state['release']
            return state['release']
        def fake_request(url,method='GET',data=None,headers=None,redirects=False,missing=False):
            n=m.urllib.parse.unquote(url.split('/')[-1])
            if 'github.com/' in url:return payloads[n]
            if method=='PUT':
                self.assertNotIn('PRIVATE-TOKEN',headers)
                state['files'][n]=data;state['uploads']+=1;return b''
            n=m.urllib.parse.unquote(url.split('/')[-2])
            if headers is not None:
                self.assertTrue(existing)
            return state['files'].get(n)
        with patch.object(m,'api',fake_api),patch.object(m,'request',fake_request):
            if conflict:
                with self.assertRaises(m.MirrorError):m.mirror(tag,'gh-secret','gc-secret')
                self.assertEqual(state['uploads'],0);self.assertEqual(state['patches'],0)
            else:
                m.mirror(tag,'gh-secret','gc-secret');self.assertEqual(state['patches'],1)
                self.assertEqual(state['uploads'],0 if existing else 2)
                self.assertEqual(state['release']['prerelease'],pre)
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
    def test_conflicting_binary_is_not_replaced(self):self.run_flow(existing=True,conflict=True)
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
