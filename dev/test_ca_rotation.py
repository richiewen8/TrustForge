"""Disposable offline ceremony and service-switch fixture. No host CA store writes."""
import os
import sys
import json
from pathlib import Path
import tempfile
import runpy
import secrets
from unittest.mock import patch
from types import SimpleNamespace
from cryptography.exceptions import InvalidSignature

tools=runpy.run_path('deploy/ca/rotate.py')
g=tools['sign'].__globals__


def test(base):
    os.chdir(base)
    for d in ('step','local','pub','queue','home'):
        Path(d).mkdir()
    for k,v in dict(SITE='pub',STEP='step',ROOT='step/root.crt',KEY='step/key',ISSUER='step/inter.crt',ANCHOR='anchor',
                    PUB='pub',HOME='home',LOCAL='local',QUEUE='queue').items():
        g[k]=base/v
    (base/'step/config').mkdir()
    (base/'step/config/ca.json').write_text(json.dumps({k:str(g[v]) for k,v in
        [('root','ROOT'),('crt','ISSUER'),('key','KEY')]}))
    (base/'step/password.txt').write_text(secrets.token_hex(20))
    g['KEY'].write_bytes(b'old test material')
    g['run']=lambda *a: None
    g['refresh']=lambda: None
    g['grp']=SimpleNamespace(getgrnam=lambda n:SimpleNamespace(gr_gid=os.getgid()))
    g['pwd']=SimpleNamespace(getpwnam=lambda n:SimpleNamespace(pw_uid=os.getuid(),pw_gid=os.getgid()))
    key=g['ec'].generate_private_key(g['ec'].SECP256R1())
    ca=g['authority']('Old CA',key.public_key(),None,key,1,1)
    for p in ['ROOT','ISSUER','ANCHOR']:
        g[p].write_bytes(ca.public_bytes(g['PEM']))
    v=dict(phase='idle',counter=0)
    g['tick'](v)
    assert v['phase']=='sign'
    password=secrets.token_hex(20)
    with patch('getpass.getpass',side_effect=['short']*3):
        try:
            g['offline_init']()
            raise AssertionError('accepted short password')
        except SystemExit:
            assert not Path('signing.key').exists() and not Path('signing.pem').exists()
    with patch('getpass.getpass',side_effect=[password,'mismatch',password,password]):
        g['offline_init']()
    original=Path('signing.key').read_bytes()
    with patch('getpass.getpass',side_effect=['wrong',password,password,password]),patch('builtins.input',return_value=v['requestHash']):
        g['sign'](Path('home/request.json'))
    assert Path('signing.key').read_bytes()==original
    first=dict(phase='idle',counter=0)
    pin=Path('home/signing.pem')
    request=Path('queue/first-pin.json')
    code=Path('home/setup-code')
    g['bootstrap_pin'](first,pin)
    assert code.stat().st_mode & 0o777 == 0o600
    data=Path('signing.pem').read_bytes()
    request.write_bytes(g['encode'](dict(pem=g['b64'](data),proof='0'*64)))
    g['bootstrap_pin'](first,pin)
    assert first['pinError']=='invalid' and not pin.exists() and not request.exists()
    message='first-pin:'+g['fingerprint'](ca)+':'+g['fp'](data)
    proof=g['hmac'].new(code.read_bytes().strip(),message.encode(),'sha256').hexdigest()
    request.write_bytes(g['encode'](dict(pem=g['b64'](data),proof=proof)))
    g['bootstrap_pin'](first,pin)
    assert pin.read_bytes()==data and not code.exists() and not request.exists()
    request.write_bytes(b'{}')
    g['bootstrap_pin'](first,pin)
    assert pin.read_bytes()==data and not request.exists()
    tampered=g['read'](Path('update.json'))
    tampered['payload']=g['b64'](b'{}')
    Path('bad.json').write_bytes(g['encode'](tampered))
    try:
        g['stage'](v,Path('bad.json'))
        raise AssertionError('accepted modified data')
    except InvalidSignature:
        pass
    g['stage'](v,Path('update.json'))
    g['tick'](v)
    assert v['phase']=='publish' and not (base/'pub/update.json').exists()
    g['REGISTRY']=base/'registry'
    def approve(action):
        proposal=action+'-'+v['digest']
        votes=[dict(proposal=proposal,subject=name,at=int(g['time'].time()),complete=done)
               for name,done in [('one',False),('two',True)]]
        devices=[dict(status='installed',sequence=1,fingerprint=v['candidate'],seen=v.get('published'))]
        g['REGISTRY'].write_bytes(g['encode'](dict(history=votes,devices=devices)))
        (base/'queue'/proposal).touch()
    approve('publish')
    g['tick'](v)
    assert v['phase']=='activate' and g['fingerprint'](g['cert'](g['ROOT']))!=v['candidate']
    approve('activate')
    g['tick'](v)
    assert v['phase']=='idle' and g['fingerprint'](g['cert'](g['ROOT']))==v['candidate']
    g['SITE']=base/'pub'
    (base/'pub/root.cer').write_bytes(g['cert'](g['ROOT']).public_bytes(g['DER']))
    template=base/'setup.exe'
    template.write_bytes(b'MZ')
    config=base/'portal.json'
    config.write_text('{"zone":"corp.test"}')
    ip='192.168.77.11'
    with patch('socket.getaddrinfo',return_value=[(0,0,0,0,(ip,443))]),patch('subprocess.check_output',return_value=json.dumps([dict(addr_info=[dict(local=ip)])])):
        package=g['onboarding'](v,base/'signing.pem',template,config)
        data=(base/'pub/TrustForge-Setup.exe').read_bytes()
        assert package['sha256']==g['fp'](data)
        with patch('http.client.HTTPConnection') as http:
            response=http.return_value.getresponse.return_value
            response.status=503
            assert g['verify_download'](package)=='http503'
            response.status=200
            response.getheader.return_value=str(len(data))
            response.read.return_value=b'bad'
            assert g['verify_download'](package)=='mismatch'
            response.read.return_value=data
            assert g['verify_download'](package)=='ready'
        assert int.from_bytes(data[-4:],'little')==len(data)-6
        meta=json.loads(data[2:-4])
        assert meta['ip']==ip and meta['rootHash']==v['candidate'] and 'invite' not in meta
        assert meta['portal']=='https://portal.corp.test' and meta['pin']==g['fp'](Path('signing.pem').read_bytes())
    g['restore'](base/'home/1')
    assert g['KEY'].read_bytes()==b'old test material'
    assert g['cert'](g['ROOT'])==ca
    print('CA ceremony, tamper rejection, publication, switch and rollback passed')


if __name__=='__main__':
    with tempfile.TemporaryDirectory() as tmp:
        test(Path(tmp))
        if len(sys.argv)>1:
            out=Path(sys.argv[1])
            for file in ('signing.pem','update.json','bad.json'):
                (out/file).write_bytes(Path(file).read_bytes())
