#!/usr/bin/env python3
"""Local installation only. The API must be stopped while writing its journal."""
import fcntl
import json
import os
from pathlib import Path
import runpy
import secrets
import subprocess
import sys
import tempfile
import time
import uuid

NAME = 'admin'
identity = runpy.run_path(str(Path(__file__).with_name('setup-identity.py')))


def initialize(api, realm, zone, journal, handoff, check=False, repair_dns=False):
    if journal.is_symlink() or journal.parent.is_symlink():
        raise SystemExit('Unsafe permission path')
    data = json.loads(journal.read_text()) if journal.exists() else dict(Realm=realm, Events=[])
    if not realm or data['Realm'] != realm or not isinstance(data['Events'], list):
        raise SystemExit('Permission journal realm mismatch')
    owners = set()
    for e in data['Events']:
        if e['Role']=='SuperAdmin' and e['Action']=='approved':
            uid = str(uuid.UUID(e['Target']))
            if type(e['Grant']) is not bool:
                raise SystemExit('Invalid SuperAdmin grant')
            (owners.add if e['Grant'] else owners.discard)(uid)
    if len(owners)>1:
        raise SystemExit('Multiple super admins: retain one via reviewed revocations before upgrade.')
    def verify(uid):
        user=api.call('users/'+uid)
        roles=api.call('users/'+uid+'/role-mappings/realm/composite')
        if (not user['enabled'] or user['id']!=uid or user.get('serviceAccountClientId')
                or not any(r['name']=='PlatformAdmin' for r in roles)):
            raise SystemExit('Check the existing super admin in Keycloak')
        return user['username']
    def dns_login():
        role=api.call('roles/tf-access-technitium')
        if role.get('composite') or role['name']!='tf-access-technitium':
            raise SystemExit('Check DNS login role')
        return role
    if owners:
        uid=next(iter(owners))
        print('Retained sole super admin:', verify(uid))
        if repair_dns and not check:
            role=dns_login()
            mapping='users/'+uid+'/role-mappings/realm'
            def granted():
                return any(r['id']==role['id'] for r in api.call(mapping+'/composite'))
            if not granted():
                api.call(mapping,[role])
                if not granted():
                    raise SystemExit('DNS login grant could not be verified')
                subprocess.run(['logger','-t','trustforge','Local DNS login grant to sole super admin '+uid],check=True)
            print('Verified DNS login role. Sign out and sign in again.')
        return
    if repair_dns:
        raise SystemExit('No existing super admin. Refusing repair.')
    email=NAME+'@'+zone
    if (api.call('users?username='+NAME+'&exact=true') or api.call('users?email='+email+'&exact=true')
            or handoff.exists()):
        raise SystemExit('Super admin name, address or handoff already exists. No account was adopted.')
    if check:
        return
    role=api.call('roles/PlatformAdmin')
    password=secrets.token_urlsafe(30)+'aA8!'
    user=dict(username=NAME,enabled=False,firstName='TrustForge',lastName='Administrator',
              email=email,emailVerified=False,requiredActions=['UPDATE_PASSWORD','CONFIGURE_TOTP'],
              credentials=[dict(type='password',temporary=True,value=password)])
    uid=str(uuid.UUID(api.call('users',user)))
    path='users/'+uid
    created=False
    try:
        api.call(path+'/role-mappings/realm',[role,dns_login()])
        event=dict(Request=str(uuid.uuid4()),Target=uid,Username=NAME,Role='SuperAdmin',Grant=True,
                   Actor=str(uuid.UUID(int=0)),Operator='local-installer',Action='approved',At=int(time.time()))
        data['Events'].append(event)
        with os.fdopen(os.open(handoff,os.O_CREAT|os.O_EXCL|os.O_WRONLY,0o600),'w') as f:
            created=True
            f.write(NAME+'\n'+password+'\n')
            f.flush()
            os.fsync(f.fileno())
        api.call(path,dict(enabled=True),method='PUT')
        if verify(uid)!=NAME:
            raise SystemExit('Unexpected bootstrap identity')
        with tempfile.NamedTemporaryFile('w',dir=journal.parent,delete=False) as f:
            tmp=Path(f.name)
            try:
                json.dump(data,f)
                f.flush()
                parent=journal.parent.stat()
                os.fchown(f.fileno(),parent.st_uid,parent.st_gid)
                os.fsync(f.fileno())
                os.replace(tmp,journal)
            finally:
                tmp.unlink(missing_ok=True)
    except (Exception,SystemExit):
        api.call(path,method='DELETE')
        if created:
            handoff.unlink()
        raise
    print('Created sole super admin:',NAME,'Temporary credential file:',handoff)


def main():
    if os.geteuid() or sys.argv[1:] not in ([],['--check'],['--repair-dns']):
        raise SystemExit('Run as root: bootstrap-super.py [--check|--repair-dns]')
    root=identity['ROOT']
    env=identity['read_env'](root/'trustforge.env')
    realm=env['Authentication__Authority'].rstrip('/')
    zone=env['TechnitiumDns__AllowedZones__0']
    if not realm.endswith('/realms/'+identity['REALM']):
        raise SystemExit('Expected local Keycloak realm')
    directory=Path('/var/lib/trustforge/mailboxes')
    with open('/run/trustforge-super.lock','a') as lock:
        fcntl.flock(lock,fcntl.LOCK_EX|fcntl.LOCK_NB)
        api=identity['Keycloak'](8280,identity['read_env'](root/'secrets/oidc-credentials.env'))
        args=(api,realm,zone,directory/'permissions.history',root/'secrets/initial-superadmin.txt')
        if '--repair-dns' in sys.argv:
            initialize(*args,repair_dns=True)
            return
        initialize(*args,check=True)
        if '--check' in sys.argv:
            return
        subprocess.run(['systemctl','stop','trustforge.service'],check=True)
        try:
            initialize(*args)
            marker=root/'secrets/installer-user.id'
            if marker.exists():
                uid=str(uuid.UUID(marker.read_text().strip()))
                matches=api.call('users?username=tf-install-'+uid+'&exact=true')
                if matches:
                    if len(matches)!=1 or matches[0]['id']!=uid or matches[0]['username']!='tf-install-'+uid:
                        raise SystemExit('Installation identity mismatch')
                    api.call('users/'+uid,method='DELETE')
                marker.unlink()
        finally:
            subprocess.run(['systemctl','start','trustforge.service'],check=True)


if __name__=='__main__':
    main()
