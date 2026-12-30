#!/usr/bin/python3 -I
"""Offline CA ceremony and local, fixed-path TrustForge rotation worker."""
import argparse
import base64
import datetime
import fcntl
import getpass
import grp
import hashlib
import hmac
import http.client
import secrets
import json
import os
from pathlib import Path
import pwd
import runpy
import stat
import subprocess
import sys
import tempfile
import time
from cryptography import x509
from cryptography.hazmat.primitives import hashes, serialization as ser
from cryptography.hazmat.primitives.asymmetric import ec, padding, rsa
from cryptography.x509.oid import NameOID

HOME = Path('/etc/trustforge/rotation')
PUB = Path('/var/lib/trustforge-ca')
QUEUE = PUB/'queue'
REGISTRY = Path('/var/lib/trustforge/ca/devices.json')
STEP = Path('/etc/step-ca')
SITE = Path('/var/www/trustforge-ca')
ROOT = STEP/'certs/root_ca.crt'
ISSUER = STEP/'certs/intermediate_ca.crt'
KEY = STEP/'secrets/intermediate_ca_key'
ANCHOR = Path('/etc/trustforge/secrets/root_ca.crt')
LOCAL = Path('/usr/local/share/ca-certificates')
PEM = ser.Encoding.PEM
DER = ser.Encoding.DER


def require(ok, reason):
    if not ok:
        raise ValueError(reason)


def write(path, data, mode=0o600, owner=0, group=0):
    with tempfile.NamedTemporaryFile(dir=path.parent,delete=False) as f:
        f.write(data)
        if os.geteuid()==0:
            os.fchown(f.fileno(),owner,group)
        os.fchmod(f.fileno(),mode)
        f.flush()
        os.fsync(f.fileno())
    os.replace(f.name,path)


def encode(obj):
    return json.dumps(obj,sort_keys=True,separators=(',',':')).encode()


def read(path):
    require(path.stat().st_size<=65536,'Oversized input')
    return json.loads(path.read_bytes())


def fp(data):
    return hashlib.sha256(data).hexdigest()


def cert(path):
    return x509.load_pem_x509_certificate(path.read_bytes())


def fingerprint(c):
    return fp(c.public_bytes(DER))


def now():
    return datetime.datetime.now(datetime.timezone.utc)


def days(c):
    return (c.not_valid_after_utc-now()).days


def public(key):
    return key.public_key().public_bytes(PEM,ser.PublicFormat.SubjectPublicKeyInfo)


def b64(data):
    return base64.b64encode(data).decode()


def unb64(s):
    return base64.b64decode(s,validate=True)


def protect(label):
    for _ in range(3):
        secret=getpass.getpass(f'设置{label}密码（至少 16 个字符） / New {label} password: ')
        if len(secret)<16:
            print('密码太短，至少需要 16 个字符。 / Password too short.',file=sys.stderr)
        elif len(secret.encode())>1023:
            print('密码超过 1023 字节。 / Password too long.',file=sys.stderr)
        elif secret!=getpass.getpass('再次输入密码 / Repeat: '):
            print('两次密码不一致，请重新设置。 / Passwords do not match.',file=sys.stderr)
        else:
            return ser.BestAvailableEncryption(secret.encode())
    raise SystemExit('已取消，未写入新私钥。 / Cancelled. No new private key was written.')


def unlock(path,label):
    data=path.read_bytes()
    for _ in range(3):
        secret=getpass.getpass(f'输入{label}密码 / {label} password: ')
        try:
            return ser.load_pem_private_key(data,secret.encode())
        except (ValueError,TypeError):
            print('无法解锁，请检查密码和密钥文件。 / Check password and key file.',file=sys.stderr)
    raise SystemExit('签名已取消。 / Signing cancelled.')


def offline_init():
    require(not Path('signing.key').exists() and not Path('signing.pem').exists(),'Use an empty offline directory')
    key=rsa.generate_private_key(public_exponent=65537,key_size=3072)
    write(Path('signing.key'),key.private_bytes(PEM,ser.PrivateFormat.PKCS8,protect('签名私钥 (signing.key)')))
    write(Path('signing.pem'),public(key),0o644)
    print('Signing PEM SHA256:',fp(public(key)))


def authority(name,key,issuer,issuer_key,years,level):
    subject=x509.Name([x509.NameAttribute(NameOID.COMMON_NAME,name)])
    expires=now()+datetime.timedelta(days=365*years)
    if issuer:
        expires=min(expires,issuer.not_valid_after_utc)
    return (x509.CertificateBuilder().subject_name(subject)
        .issuer_name(issuer.subject if issuer else subject).public_key(key)
        .serial_number(x509.random_serial_number()).not_valid_before(now()-datetime.timedelta(minutes=5))
        .not_valid_after(expires).add_extension(x509.BasicConstraints(True,level),True)
        .add_extension(x509.KeyUsage(True,False,False,False,False,True,True,False,False),True)
        .add_extension(x509.SubjectKeyIdentifier.from_public_key(key),False)
        .add_extension(x509.AuthorityKeyIdentifier.from_issuer_public_key(issuer_key.public_key()),False)
        .sign(issuer_key,hashes.SHA256()))


def sign(path):
    req=read(path)
    csr=x509.load_der_x509_csr(unb64(req['csr']))
    require(csr.is_signature_valid and isinstance(csr.public_key(),ec.EllipticCurvePublicKey)
            and csr.public_key().key_size==256,'Invalid CSR')
    require(fp(path.read_bytes())==input('Match request SHA256 from server: ').strip().lower(),'Wrong request')
    require(not Path('update.json').exists(),'Move old update.json first')
    seq=req['sequence']
    require(type(seq)==int and seq>0,'Invalid sequence')
    signer=unlock(Path('signing.key'),'签名私钥 (signing.key)')
    if req.get('reuse'):
        ca=cert(Path('root.crt'))
        require(fingerprint(ca)==req['previous'] and days(ca)>365,'Wrong offline root or rotation due')
        rootkey=unlock(Path('root.key'),'根 CA 私钥 (root.key)')
        require(public(rootkey)==public(ca),'Root key mismatch')
    else:
        require(not Path('root.key').exists() and not Path('root.crt').exists(),'Archive previous offline root first')
        rootkey=ec.generate_private_key(ec.SECP384R1())
        ca=authority('TrustForge Root '+str(seq),rootkey.public_key(),None,rootkey,20,1)
        write(Path('root.key'),rootkey.private_bytes(PEM,ser.PrivateFormat.PKCS8,protect('根 CA 私钥 (root.key)')))
        write(Path('root.crt'),ca.public_bytes(PEM),0o644)
    issuer=authority('TrustForge Issuing CA '+str(seq),csr.public_key(),ca,rootkey,5,0)
    payload=encode(dict(sequence=seq,root=b64(ca.public_bytes(DER)),intermediate=b64(issuer.public_bytes(DER)),
                        previous=req['previous'],expires=int(issuer.not_valid_after_utc.timestamp())))
    sig=signer.sign(payload,padding.PKCS1v15(),hashes.SHA256())
    write(Path('update.json'),encode(dict(payload=b64(payload),signature=b64(sig))),0o644)
    print('New root SHA256:',fingerprint(ca),'Bundle SHA256:',fp(Path('update.json').read_bytes()))


def verified(path):
    obj=read(path)
    data=unb64(obj['payload'])
    key=ser.load_pem_public_key((HOME/'signing.pem').read_bytes())
    key.verify(unb64(obj['signature']),data,padding.PKCS1v15(),hashes.SHA256())
    info=json.loads(data)
    root=x509.load_der_x509_certificate(unb64(info['root']))
    issuer=x509.load_der_x509_certificate(unb64(info['intermediate']))
    root.verify_directly_issued_by(root)
    issuer.verify_directly_issued_by(root)
    for c in (root,issuer):
        require(c.extensions.get_extension_for_class(x509.BasicConstraints).value.ca
                and c.extensions.get_extension_for_class(x509.KeyUsage).value.key_cert_sign
                and c.not_valid_before_utc<=now() and days(c)>90,'Invalid CA lifetime or usage')
    require(info['expires']>time.time(),'Bundle expired')
    return info,root,issuer


def request(st):
    require(st['phase']=='idle','Existing rotation')
    seq=st['counter']+1
    folder=HOME/str(seq)
    folder.mkdir(mode=0o700,exist_ok=True)
    key=ec.generate_private_key(ec.SECP256R1())
    csr=x509.CertificateSigningRequestBuilder().subject_name(x509.Name([
        x509.NameAttribute(NameOID.COMMON_NAME,'TrustForge Issuing CA '+str(seq))])).sign(key,hashes.SHA256())
    password=(STEP/'password.txt').read_bytes().strip()
    write(folder/'key',key.private_bytes(PEM,ser.PrivateFormat.TraditionalOpenSSL,ser.BestAvailableEncryption(password)))
    current=cert(ROOT)
    reuse=st.get('managed',False) and days(current)>365 and days(cert(ISSUER))<=180
    data=encode(dict(sequence=seq,previous=fingerprint(current),csr=b64(csr.public_bytes(DER)),reuse=reuse))
    write(folder/'request.json',data)
    st.update(counter=seq,phase='sign',requestHash=fp(data),reuse=reuse)
    write(HOME/'request.json',data)


def check(st):
    folder=HOME/str(st['counter'])
    path=folder/'update.json'
    info,ca,issuer=verified(path)
    req=read(folder/'request.json')
    require(info['sequence']==st['counter'] and info['previous']==req['previous']==fingerprint(cert(ROOT)),
            'Update does not match current root or sequence')
    key=ser.load_pem_private_key((folder/'key').read_bytes(),(STEP/'password.txt').read_bytes().strip())
    require(public(key)==public(issuer),'Mismatched issuing key')
    return ca,issuer,fp(path.read_bytes())


def stage(st,path):
    require(st['phase']=='sign','Missing pending request')
    target=HOME/str(st['counter'])/'update.json'
    read(path)
    write(target,path.read_bytes())
    ca,issuer,digest=check(st)
    st.update(phase='publish',candidate=fingerprint(ca),candidateIssuer=fingerprint(issuer),digest=digest)


def run(*args):
    subprocess.run(args,check=True,timeout=120)


def refresh():
    run('update-ca-certificates')
    run('systemctl','restart','step-ca.service')
    directory=read(SITE/'policy.json')['directory']
    host=directory.split('/acme/')[0]
    for _ in range(30):
        if not subprocess.run(['curl','--noproxy','*','--fail-early','-fs','--max-time','3','--cacert',str(ROOT),
                host+'/health',directory],stdout=subprocess.DEVNULL).returncode:
            break
        time.sleep(2)
    else:
        raise RuntimeError('New issuer failed health check')
    portal=runpy.run_path('/opt/trustforge/deploy/bare-metal/ca-portal.py')
    portal['generate'](directory,STEP,SITE,ANCHOR)


def replace_material(root,issuer,key):
    step=pwd.getpwnam('step')
    write(ROOT,root,0o644,step.pw_uid,step.pw_gid)
    write(ISSUER,issuer,0o644,step.pw_uid,step.pw_gid)
    write(KEY,key,0o600,step.pw_uid,step.pw_gid)
    write(ANCHOR,root,0o640,0,grp.getgrnam('trustforge').gr_gid)
    write(LOCAL/'step-ca-root.crt',root,0o644)
    refresh()


def restore(folder):
    replace_material(*( (folder/name).read_bytes() for name in ('previous.crt','previous-issuer.crt','previous-key') ))


def activate(st):
    ca,issuer,digest=check(st)
    require(st['digest']==digest,'Proposal changed')
    folder=HOME/str(st['counter'])
    cfg=read(STEP/'config/ca.json')
    for field,path in [('root',ROOT),('crt',ISSUER),('key',KEY)]:
        require(cfg[field]==str(path) and path.resolve()==path,'Unsupported step-ca layout')
    for src,name in [(ROOT,'previous.crt'),(ISSUER,'previous-issuer.crt'),(KEY,'previous-key')]:
        write(folder/name,src.read_bytes())
    write(LOCAL/('trustforge-'+fingerprint(cert(ROOT))+'.crt'),ROOT.read_bytes(),0o644)
    write(HOME/'switching',str(st['counter']).encode())
    replace_material(ca.public_bytes(PEM),issuer.public_bytes(PEM),(folder/'key').read_bytes())
    st.update(phase='idle',managed=True,active=st['counter'],activated=int(time.time()))
    write(HOME/'state.json',encode(st))
    (HOME/'switching').unlink()

def bootstrap_pin(st, pin):
    """Only a root-authorized first pin. Never use an untrusted queue path as a key file."""
    code=HOME/'setup-code'
    pending=QUEUE/'first-pin.json'
    if pin.exists():
        code.unlink(missing_ok=True)
        pending.unlink(missing_ok=True)
        st.pop('pinError',None)
        return
    if st['phase']!='idle' or st['counter']!=0 or st.get('pin') or (PUB/'signing.pem').exists():
        st['pinError']='protected'
        return
    if not code.exists():
        write(code,(secrets.token_hex(16)+'\n').encode())
    try:
        fd=os.open(pending,os.O_RDONLY|os.O_NOFOLLOW|os.O_NONBLOCK)
    except FileNotFoundError:
        return
    except OSError:
        st['pinError']='invalid'
        return
    try:
        with os.fdopen(fd,'rb') as f:
            info=os.fstat(fd)
            require(stat.S_ISREG(info.st_mode) and info.st_size<=8192,'Invalid request')
            req=json.loads(f.read(8193))
        data=unb64(req['pem'])
        message='first-pin:'+fingerprint(cert(ROOT))+':'+fp(data)
        expected=hmac.new(code.read_bytes().strip(),message.encode(),'sha256').hexdigest()
        require(hmac.compare_digest(expected,req['proof']),'Invalid proof')
        key=ser.load_pem_public_key(data)
        require(isinstance(key,rsa.RSAPublicKey) and 3072<=key.key_size<=8192 and
                data==key.public_bytes(PEM,ser.PublicFormat.SubjectPublicKeyInfo),'Invalid key')
    except Exception:
        st['pinError']='invalid'
        print('First signing key rejected',file=sys.stderr)
    else:
        write(pin,data,0o644)
        code.unlink(missing_ok=True)
        st.pop('pinError',None)
        print('First signing key pinned SHA256='+fp(data),file=sys.stderr)
    finally:
        pending.unlink(missing_ok=True)


def verify_download(package):
    # Check the IP virtual host, without following redirects or using a proxy.
    conn=http.client.HTTPConnection('127.0.0.1',80,timeout=5)
    try:
        conn.request('GET','/TrustForge-Setup.exe',headers={'Host':package['address']})
        r=conn.getresponse()
        if r.status!=200:
            return 'http'+str(r.status)
        if r.getheader('Content-Length')!=str(package['size']):
            return 'mismatch'
        return 'ready' if fp(r.read(package['size']))==package['sha256'] else 'mismatch'
    except (OSError,http.client.HTTPException):
        return 'unreachable'
    finally:
        conn.close()


def onboarding(st, pin, template=Path('/opt/trustforge/deploy/ca/EndpointSetup.exe'),
               config=Path('/var/www/trustforge-portal/config.json')):
    # This public artifact must never contain a personal invitation or a private key.
    import ipaddress
    import re
    import socket
    target=SITE/'TrustForge-Setup.exe'
    if not pin.exists() or not template.exists() or not config.exists():
        target.unlink(missing_ok=True)
        st['setupStatus']='unbound' if not pin.exists() else ('template' if not template.exists() else 'config')
        return None
    zone=read(config)['zone']
    require(re.fullmatch(r'[a-z0-9][a-z0-9.-]+',zone),'Invalid zone')
    host='portal.'+zone
    addresses={a[4][0] for a in socket.getaddrinfo(host+'.',443,socket.AF_INET)}
    local={addr['local'] for iface in json.loads(subprocess.check_output(
        ['/usr/sbin/ip','-j','-4','addr','show','scope','global'])) for addr in iface['addr_info']}
    require(len(addresses & local)==1,'Check portal DNS and local IP')
    ip,=addresses & local
    require(not ipaddress.ip_address(ip).is_loopback,'Invalid portal address')
    key=pin.read_bytes()
    root=cert(ROOT).public_bytes(DER)
    require(root==(SITE/'root.cer').read_bytes() and days(cert(ROOT))>0,'Check CA portal root')
    body=encode(dict(portal='https://'+host,ip=ip,key=b64(key),pin=fp(key),
                     root=b64(root),rootHash=fp(root),minimum=st.get('distributed') or 1))
    require(len(body)<=16384,'Installer metadata too large')
    payload=template.read_bytes()+body+len(body).to_bytes(4,'little')
    if not target.exists() or target.read_bytes()!=payload:
        write(target,payload,0o644)
    return dict(address=ip,portal='https://'+host,sha256=fp(payload),size=len(payload))


def describe(st):
    pin=HOME/'signing.pem'
    bootstrap_pin(st,pin)
    group=grp.getgrnam('trustforge').gr_gid
    if pin.exists() and not (PUB/'signing.pem').exists():
        write(PUB/'signing.pem',pin.read_bytes(),0o640,0,group)
    if st['phase']=='sign' and not (PUB/'request.json').exists():
        write(PUB/'request.json',(HOME/'request.json').read_bytes(),0o640,0,group)
    if st['phase']!='sign':
        (PUB/'request.json').unlink(missing_ok=True)
    st.update(current=fingerprint(cert(ROOT)),rootDays=days(cert(ROOT)),issuerDays=days(cert(ISSUER)),
              pin=fp(pin.read_bytes()) if pin.exists() else '',updated=int(time.time()))
    alerts=[]
    st.pop('onboarding',None)
    try:
        package=onboarding(st,pin)
        if package:
            st['setupStatus']=verify_download(package)
            if st['setupStatus']=='ready':
                st['onboarding']=package
            else:
                alerts.append('Windows download: '+st['setupStatus'])
    except Exception as exc:
        st['setupStatus']='generation'
        (SITE/'TrustForge-Setup.exe').unlink(missing_ok=True)
        alerts.append('Windows onboarding unavailable: '+str(exc)[:150])
    live=SITE/'bootstrap-live.html'
    ready=SITE/'bootstrap-ready.html'
    if st.get('onboarding') and ready.is_file():
        if not live.exists() or live.read_bytes()!=ready.read_bytes():
            write(live,ready.read_bytes(),0o644)
    else:
        live.unlink(missing_ok=True)
    for label,n,limit in [('Root',st['rootDays'],365),('Intermediate',st['issuerDays'],180)]:
        if n<=limit:
            alerts.append(f'{label} CA: {n} days')
    if st.get('error'):
        alerts.append(st['error'])
    if st['phase']=='sign':
        alerts.append('Offline signing required')
    if alerts and (alerts!=st.get('alerts') or time.time()-st.get('lastAlert',0)>=86400):
        print('CA ALERT:',*alerts,file=sys.stderr)
        st['lastAlert']=int(time.time())
    st['alerts']=alerts
    write(HOME/'state.json',encode(st))
    write(PUB/'status.json',encode(st),0o640,0,grp.getgrnam('trustforge').gr_gid)


def publish(st):
    ca,_,digest=check(st)
    require(digest==st['digest'],'Proposal changed')
    write(LOCAL/('trustforge-'+fingerprint(ca)+'.crt'),ca.public_bytes(PEM),0o644)
    run('update-ca-certificates')
    write(PUB/'update.json',(HOME/str(st['counter'])/'update.json').read_bytes(),0o640,0,grp.getgrnam('trustforge').gr_gid)
    st.update(phase='activate',published=int(time.time()),distributed=st['counter'],distributedHash=digest)


def quorum(st,marker):
    # Recheck the last pair and inventory just before the privileged switch.
    with os.fdopen(os.open(REGISTRY,os.O_RDONLY|os.O_NOFOLLOW|os.O_NONBLOCK),'rb') as f:
        meta=os.fstat(f.fileno())
        require(stat.S_ISREG(meta.st_mode) and meta.st_size<=32*1024*1024,'Invalid registry')
        records=json.load(f)
    votes=[v for v in records['history'] if v['proposal']==marker.name][-2:]
    require(len(votes)==2 and not votes[0]['complete'] and votes[1]['complete']
            and votes[0]['subject']!=votes[1]['subject']
            and 0<=time.time()-votes[1]['at']<600
            and 0<=votes[1]['at']-votes[0]['at']<86400,'Invalid or expired approval')
    if st['phase']=='activate':
        require(records['devices'] and all(
            d['status']=='installed' and d['sequence']==st['counter']
            and d['fingerprint']==st['candidate'] and d['seen']>=st['published']
            and 0<=time.time()-d['seen']<86400 for d in records['devices']),'Incomplete rollout')
    token=fp(encode(votes))
    consumed=HOME/str(st['counter'])/token
    with consumed.open('xb') as f:
        f.write(encode(votes))


def tick(st):
    if st.get('distributed') and not (PUB/'update.json').exists():
        path=HOME/str(st['distributed'])/'update.json'
        require(fp(path.read_bytes())==st['distributedHash'],'Backup bundle mismatch')
        write(PUB/'update.json',path.read_bytes(),0o640,0,grp.getgrnam('trustforge').gr_gid)
    if st['phase']=='idle' and (days(cert(ROOT))<=365 or days(cert(ISSUER))<=180 or (QUEUE/'request').exists()):
        (QUEUE/'request').unlink(missing_ok=True)
        request(st)
    elif st['phase'] in ('publish','activate'):
        marker=QUEUE/(st['phase']+'-'+st['digest'])
        if marker.exists():
            quorum(st,marker)
            if st['phase']=='publish':
                publish(st)
            else:
                activate(st)
            st.pop('error',None)


def main():
    parser=argparse.ArgumentParser()
    parser.add_argument('action',choices=['offline-init','sign','pin','stage','tick','status','rollback','cancel'])
    parser.add_argument('file',nargs='?',type=Path)
    args=parser.parse_args()
    os.umask(0o077)
    if args.action in ('sign','pin','stage'):
        require(args.file,'Missing file argument')
    if args.action=='offline-init':
        return offline_init()
    if args.action=='sign':
        return sign(args.file)
    require(os.geteuid()==0,'Use sudo')
    lock=open(HOME/'lock','a')
    fcntl.flock(lock,fcntl.LOCK_EX|fcntl.LOCK_NB)
    dr=open('/var/lib/trustforge-dr/lock','a')
    fcntl.flock(dr,fcntl.LOCK_EX|fcntl.LOCK_NB)
    state=HOME/'state.json'
    st=read(state) if state.exists() else dict(counter=0,phase='idle')
    if (HOME/'switching').exists():
        seq=int((HOME/'switching').read_text())
        if st.get('active')!=seq:
            restore(HOME/str(seq))
            st['error']='Interrupted switch rolled back'
        (HOME/'switching').unlink()
    if args.action=='status':
        print(json.dumps(st,indent=2))
        return
    previous_marker=None
    if args.action=='pin':
        require(not (HOME/'signing.pem').exists(),'Signing key already pinned')
        data=args.file.read_bytes()
        key=ser.load_pem_public_key(data)
        require(isinstance(key,rsa.RSAPublicKey) and key.key_size>=3072 and data==key.public_bytes(PEM,ser.PublicFormat.SubjectPublicKeyInfo),'Invalid signing public key')
        require(fp(data)==input('Signing PEM SHA256 from offline host: ').strip().lower(),'Wrong fingerprint')
        write(HOME/'signing.pem',data,0o644)
    elif args.action=='stage':
        stage(st,args.file)
    elif args.action=='rollback':
        require(st.get('active')==st['counter'] and st['phase']=='idle','No current switch to undo')
        require(input('Confirm ROLLBACK: ')=='ROLLBACK','Cancelled')
        restore(HOME/str(st['active']))
        st.update(managed=False,active=None,phase='idle',error='Issuer rolled back')
    elif args.action=='cancel':
        require(st['phase'] in ('sign','publish'),'Cannot cancel after publication')
        st.update(phase='idle')
    else:
        if st['phase'] in ('publish','activate'):
            previous_marker=QUEUE/(st['phase']+'-'+st['digest'])
            if not previous_marker.exists():
                previous_marker=None
        try:
            tick(st)
        except Exception as exc:
            st['error']='Rotation failed: '+type(exc).__name__
            describe(st)
            if (HOME/'switching').exists():
                restore(HOME/str(st['counter']))
                (HOME/'switching').unlink()
            if st['phase'] in ('publish','activate'):
                (QUEUE/(st['phase']+'-'+st['digest'])).unlink(missing_ok=True)
            raise
    describe(st)
    if previous_marker:
        previous_marker.unlink(missing_ok=True)


if __name__=='__main__':
    try:
        main()
    except (KeyboardInterrupt,EOFError):
        sys.exit('\n操作已中止。 / Cancelled.')
    except FileNotFoundError as exc:
        sys.exit(f'找不到文件 / File not found: {exc.filename}')
    except ValueError as exc:
        sys.exit(f'操作失败 / Error: {exc}')
