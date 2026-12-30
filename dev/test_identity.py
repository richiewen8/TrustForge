"""Integration fixture. Only temporary Keycloak, no host volumes or production secrets."""
import json, os, secrets, subprocess, tempfile, time, runpy, base64, hashlib, re, html
from urllib.error import HTTPError
from http.cookiejar import CookieJar, DefaultCookiePolicy
from pathlib import Path
from urllib import request, parse

kc = runpy.run_path('deploy/bare-metal/setup-identity.py')
port = 19281
url = f'http://127.0.0.1:{port}'
realm = 'trustforge-dev'
name = 'tf-sso-test-'+secrets.token_hex(4)
pwd = secrets.token_hex(20)
env = dict(KC_BOOTSTRAP_ADMIN_USERNAME='admin',KC_BOOTSTRAP_ADMIN_PASSWORD=pwd,
           TF_OIDC_DEV_USERNAME='operator',TF_OIDC_DEV_PASSWORD=pwd,TF_OIDC_DEV_EMAIL='operator@tf.test')
def docker(*cmd):
    return subprocess.check_output(['docker',*cmd],env={**os.environ,**env},text=True).strip()

def test(api):
    # Exercise the exact restricted service principal created by the Ubuntu installer.
    with tempfile.TemporaryDirectory() as tmp:
        common=Path('deploy/bare-metal/common.sh').read_text()
        snippet=common.split('tf_setup_console_users() {',1)[1].split("<<'PY'\n",1)[1].split('\nwith tempfile.NamedTemporaryFile',1)[0]
        (Path(tmp)/'oidc-credentials.env').write_text(''.join(k+'='+v+'\n' for k,v in env.items()))
        scope={}
        import sys
        sys.argv=[sys.argv[0],str(port)]
        exec(snippet.replace('/etc/trustforge/secrets',tmp),scope)
        from test_keycloak_admin import migrate
        api=migrate(port,Path(tmp)/'oidc-credentials.env',env)
        exec(snippet.replace('/etc/trustforge/secrets',tmp),scope)
        service=kc['Keycloak'](port,kc['read_env'](Path(tmp)/'oidc-credentials.env'))
        service.token=scope['access']
    template = Path('TrustForge.Api/keycloak/trustforge-web.json')
    args = ('trustforge.internal','api.trustforge.internal','/apps/user_oidc/code',template)
    apps = api.provision(*args)
    seed=runpy.run_path('deploy/bare-metal/bootstrap-super.py')['initialize']
    with tempfile.TemporaryDirectory() as d:
        journal=Path(d)/'permissions.history'
        handoff=Path(d)/'initial-superadmin.txt'
        params=(api,url+'/realms/'+realm,'trustforge.internal',journal,handoff)
        seed(*params,check=True)
        assert not journal.exists()
        seed(*params)
        snapshot=journal.read_bytes()
        entry=json.loads(snapshot)['Events'][0]
        assert entry['Role']=='SuperAdmin' and entry['Grant'] and entry['Action']=='approved'
        owner=api.call('users/'+entry['Target'])
        assert 'tf-access-technitium' in {r['name'] for r in api.call('users/'+entry['Target']+'/role-mappings/realm/composite')}
        assert owner['username']=='admin' and owner['email']=='admin@trustforge.internal'
        assert {'UPDATE_PASSWORD','CONFIGURE_TOTP'} <= set(owner['requiredActions'])
        assert handoff.stat().st_mode & 0o777 == 0o600
        assert handoff.read_text().splitlines()[1].encode() not in snapshot
        mapping='users/'+entry['Target']+'/role-mappings/realm'
        dns_role=api.call('roles/tf-access-technitium')
        api.call(mapping,[dns_role],method='DELETE')
        seed(*params)
        assert dns_role['id'] not in {r['id'] for r in api.call(mapping+'/composite')}
        seed(*params,repair_dns=True)
        seed(*params,repair_dns=True)
        assert dns_role['id'] in {r['id'] for r in api.call(mapping+'/composite')}
        handoff.unlink()
        seed(*params)
        assert journal.read_bytes()==snapshot and not handoff.exists()
        journal.unlink()
        try: seed(*params)
        except SystemExit as ex: assert 'already exists' in str(ex)
        else: raise AssertionError('unexpected adoption')
        print('PASS single bootstrap, password update, no account takeover')
    original = api.mail_client()['id']
    with tempfile.TemporaryDirectory() as d:
        state=Path(d)/'identity-clients.json'
        state.write_text(json.dumps(apps))
        for cid in ('tf-stalwart','tf-mailnora','tf-mailnora'):
            api.migrate_mail(args[0],cid,state)
            assert api.mail_client()['id']==original
            assert json.loads(state.read_text())['stalwart']['clientId']==cid
        assert json.loads(state.read_text())==apps
    portal=runpy.run_path('deploy/bare-metal/portal/setup.py')
    for _ in range(2):
        apps['portal']=portal['configure'](api,'portal.trustforge.internal')
    # Recreate the original realm state, then repair it without recreating clients.
    for app in kc['APPS']:
        prefix='authentication/flows/'
        child=api.call(prefix+'tf-login-'+app+'/executions')[0]['flowId']
        flow=api.call(prefix+child)
        assert not flow['topLevel']
        api.call(prefix+child,{**flow,'topLevel':True},method='PUT')
        api.repair_login(app)
        api.repair_login(app)
        assert not api.call(prefix+child)['topLevel']
    nc = apps['nextcloud']
    origin = 'https://nextcloud.trustforge.internal'
    assert nc['redirectUris']==[origin+'/apps/user_oidc/code',origin+'/index.php/apps/user_oidc/code']
    endpoint='clients/'+api.call('clients?clientId=tf-nextcloud')[0]['id']
    for scope in api.call(endpoint+'/default-client-scopes'):
        if scope['name'] in ('profile','email'):
            api.call(endpoint+'/default-client-scopes/'+scope['id'],method='DELETE')
    api.repair_nextcloud()
    api.call(endpoint, {'redirectUris':nc['redirectUris'][:1],'webOrigins':[origin]}, method='PUT')
    assert api.provision(*args)=={k:v for k,v in apps.items() if k!="portal"}
    assert api.call(endpoint)['webOrigins']==[origin]
    assert {k:v for k,v in apps.items() if k!="portal"} == api.provision(*args)
    print('Provisioning and repeat run OK')
    groups = service.call('groups?search=tf-&briefRepresentation=false&max=501')
    assert len(groups)==4 and all(g['path']=='/'+g['name'] and
        g['attributes']['trustforgeManaged']==['v1'] for g in groups)
    group=next(x for x in groups if x['path']=='/tf-stalwart')
    mapping=service.call('groups/'+group['id']+'/role-mappings')
    assert [x['name'] for x in mapping['realmMappings']]==['tf-access-stalwart']
    employee=service.call('users',dict(username='mail-onboard',enabled=True,groups=['/tf-stalwart']))
    assert [x['path'] for x in service.call('users/'+employee+'/groups')]==['/tf-stalwart']
    assert 'tf-access-stalwart' in [x['name'] for x in service.call('users/'+employee+'/role-mappings/realm/composite')]
    membership='users/'+employee+'/groups/'+group['id']
    service.call(membership,method='DELETE')
    assert not service.call('users/'+employee+'/groups')
    for _ in range(2):
        service.call(membership,method='PUT')
        assert [x['id'] for x in service.call('users/'+employee+'/groups')]==[group['id']]
        assert 'tf-access-stalwart' in [x['name'] for x in service.call('users/'+employee+'/role-mappings/realm/composite')]
    service.call('users/'+employee,method='DELETE')
    print('PASS employee mail-only onboarding group')
    # Mirror browser treatment of the test loopback origin. Never follow a redirect off-box.
    jar = CookieJar(DefaultCookiePolicy(secure_protocols=('http','https')))
    op = request.build_opener(kc['NoRedirect'](),request.HTTPCookieProcessor(jar),request.ProxyHandler({}))
    issuer = url+'/realms/'+realm+'/protocol/openid-connect/'
    def login(app, first=False, deny=False, callback=0, locale='en'):
        client = apps[app]
        verifier = secrets.token_urlsafe(40)
        challenge = base64.urlsafe_b64encode(hashlib.sha256(verifier.encode()).digest()).decode().rstrip('=')
        params = dict(client_id=client['clientId'],redirect_uri=client['redirectUris'][callback])
        fragment = app in ('trustforge','portal')
        auth = issuer+'auth?'+parse.urlencode(dict(**params,response_type='code',response_mode='fragment' if fragment else 'query',scope='openid' if app in ('trustforge','account') else 'openid email profile',
                  code_challenge=challenge,code_challenge_method='S256',state='test', ui_locales=locale))
        try:
            page = op.open(auth).read().decode()
            if app=='portal':
                assert ('登录 TrustForge' if locale=='zh-CN' else 'Sign in to TrustForge') in page, re.findall('<h1.*?</h1>',page,re.S)
                assert 'trustforge.css' in page
            assert first, (app,'unexpected interactive page',re.findall('<title>(.*?)</title>',page))
            action = html.unescape(re.search(r'<form[^>]*action="([^"]+)"', page)[1])
            assert action.startswith(url+'/')
            page = op.open(action,parse.urlencode(dict(username='operator',password=pwd)).encode()).read().decode()
            plain = re.sub(r'<script.*?</script>', '', page, flags=re.S)
            raise AssertionError('expected redirect: '+' '.join(re.sub('<[^>]+>', ' ', plain).split())[-75:])
        except HTTPError as e:
            if deny and e.code in (401,403) and b'Access denied' in e.read(): return
            if e.code not in (302,303):
                print(re.sub('<[^>]+>',' ',e.read().decode()).strip()[-450:])
                raise
            location = e.headers['Location']
        assert location.startswith(params['redirect_uri']+('#' if fragment else '?')), app
        query = parse.parse_qs(parse.urlsplit(location).fragment if fragment else parse.urlsplit(location).query)
        if deny:
            assert 'code' not in query and 'error' in query, app
            return
        if 'secret' in client: params['client_secret']=client['secret']
        data = parse.urlencode(dict(**params,grant_type='authorization_code',code=query['code'][0],code_verifier=verifier))
        tokens = json.load(op.open(issuer+'token',data.encode()))
        def claims(t):
            return json.loads(base64.urlsafe_b64decode(tokens[t].split('.')[1]+'=='))
        access = claims('access_token')
        if app=='account':
            assert access.get('sub') and 'account' in access['aud']
            assert 'view-profile' in access['resource_access']['account']['roles']
            for suffix in ('supportedLocales','?userProfileMetadata=true','sessions'):
                req=request.Request(url+'/realms/'+realm+'/account/'+suffix,
                    headers={'Authorization':'Bearer '+tokens['access_token'],'Accept':'application/json'})
                print('ACCOUNT',suffix)
                assert op.open(req).status==200
        if app=='trustforge':
            assert 'PlatformAdmin' in access['role'] and 'trustforge-api' in access['aud'] and access['preferred_username']=='operator'
        if app=='mail-admin':
            assert access['azp']=='tf-mail-admin' and 'tf-mail-admin' in access['aud'] and access['sub']
        if app=='stalwart':
            assert access['email_verified'] is verified and claims('id_token')['email_verified'] is verified
            assert access['azp']=='tf-mailnora' and 'tf-mailnora' in access['aud'] and access['preferred_username']=='operator'
        if app=='technitium': assert claims('id_token')['groups']=='tf-dns-login'
        if app=='portal':
            req=request.Request(issuer+'userinfo',headers={'Authorization':'Bearer '+tokens['access_token']})
            req.add_header('Origin','https://portal.trustforge.internal')
            response=op.open(req)
            assert response.headers.get('Access-Control-Allow-Origin')=='https://portal.trustforge.internal'
            user=json.load(response)
            assert 'PlatformAdmin' in user['portal_roles'] and user['preferred_username']=='operator', user.keys()
            assert ('tf-access-nextcloud' in user['portal_roles']) == granted
            assert 'trustforge-api' in access['aud'] and access['azp']=='tf-portal'
            assert 'PlatformAdmin' in access['role']
            assert ('tf-access-nextcloud' in access['role']) == granted
        if app=='nextcloud':
            user = claims('id_token')
            assert user['sub'] and user['preferred_username']=='operator' and user['email']==env['TF_OIDC_DEV_EMAIL']
        print('SSO OK',app)
    granted=False
    login('portal',first=True,locale='zh-CN')
    jar.clear()
    login('portal',first=True)
    jar.clear()
    login('trustforge',first=True)
    login('portal')
    apps['account']=dict(clientId='account-console',redirectUris=[url+'/realms/'+realm+'/account/'])
    login('account')
    apps['mail-admin']=dict(clientId='tf-mail-admin',redirectUris=['https://mail.trustforge.internal/admin/oauth/callback'])
    login('mail-admin')
    uid = api.call('users?username=operator')[0]['id']
    verified=False
    for app in kc['APPS']:
        login(app,deny=True)
        gid = api.call('groups?search=tf-'+app)[0]['id']
        path = f'users/{uid}/groups/{gid}'
        service.call(path,method='PUT')
        if app=='nextcloud':
            granted=True
            login('portal')
        if app=='stalwart':
            for verified in (False,True):
                service.call('users/'+uid,dict(email=env['TF_OIDC_DEV_EMAIL'],emailVerified=verified),method='PUT')
                login(app)
            print('PASS permitted mail SSO and boolean email_verified before and after confirmation')
        login(app)
        if app=='nextcloud': login(app,callback=1)
        jar.clear()
        login(app,first=True,callback=int(app=='nextcloud'))
        service.call(path,method='DELETE')
        if app=='nextcloud':
            granted=False
            login('portal')
        login(app,deny=True)
    gid=service.call('groups',dict(name='tf-test',attributes={'trustforgeManaged':['v1']}))
    path='groups/'+gid+'/role-mappings/realm'
    role=service.call('roles/tf-access-nextcloud')
    service.call(path,[role])
    assert service.call(path)[0]['name']==role['name']
    service.call(path,[role],method='DELETE')
    assert not service.call('groups/'+gid+'/members?max=1')
    assert not service.call('groups/'+gid+'/children?max=1')
    assert not any(group['id']==gid for group in service.call('default-groups'))
    service.call('groups/'+gid,method='DELETE')
    print('Restricted group administration OK')
    assert api.call('')['editUsernameAllowed']
    username, = [a for a in api.call('users/profile')['attributes'] if a['name']=='username']
    assert username['permissions']['edit']==['admin']
    path='users/'+uid
    before=service.call(path)
    service.call(path,dict(username='renamed'),method='PUT')
    after=service.call(path)
    assert after['username']=='renamed' and after['email']==before['email']
    assert any(r['name']=='PlatformAdmin' for r in service.call(path+'/role-mappings/realm/composite'))
    assert api.call('')['loginWithEmailAllowed']
    for login_name in ('renamed',before['email']):
        with request.urlopen(url+'/realms/'+realm+'/protocol/openid-connect/token',
                parse.urlencode(dict(grant_type='password',client_id='trustforge-cli',username=login_name,password=pwd)).encode(),timeout=10) as result:
            assert json.load(result)['access_token']
    print('Restricted username rename and TLS setup email login OK')
    test_id=service.call('users',dict(username='remove-me',enabled=False))
    service.call('users/'+test_id,method='DELETE')
    assert not service.call('users?username=remove-me&exact=true')
    print('Disabled user deletion OK')

if __name__=='__main__':
    docker('create','--name',name,'-p',f'127.0.0.1:{port}:8080',
        *[v for key in env for v in ('-e',key)],'quay.io/keycloak/keycloak:26.8.2','start-dev','--import-realm')
    try:
        with tempfile.TemporaryDirectory() as tmp:
            folder = Path(tmp)/'data/import'
            folder.mkdir(parents=True)
            (folder/'trustforge-dev-realm.json').write_bytes(Path('TrustForge.Api/keycloak/trustforge-dev-realm.json').read_bytes())
            docker('cp',tmp+'/data/.',name+':/opt/keycloak/data')
        with tempfile.TemporaryDirectory() as tmp:
            import shutil
            shutil.copytree('deploy/bare-metal/portal/theme',tmp+'/trustforge/login')
            docker('cp',tmp+'/trustforge',name+':/opt/keycloak/themes/')
        docker('start',name)
        for i in range(100):
            try:
                request.urlopen(url+'/realms/'+realm,timeout=2).close()
                break
            except OSError: time.sleep(1)
        else: raise RuntimeError('Keycloak startup timeout')
        try:
            test(kc['Keycloak'](port,env))
        except Exception:
            print(docker('logs','--tail','3',name)[-800:])
            raise
    finally:
        docker('rm','-f',name)
