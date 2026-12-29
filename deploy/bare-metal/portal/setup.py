"""Configure local DNS, the PKCE portal client and the TrustForge realm login theme."""
import json
import re
import runpy
import shutil
import sys
from pathlib import Path
from urllib import parse, request

HERE = Path(__file__).resolve().parent
identity = runpy.run_path(str(HERE.parent / 'setup-identity.py'))
ROOT = identity['ROOT']
MARK = identity['MARK']
ROLES = ['PlatformAdmin', 'CertificateOperator', 'Auditor',
         'tf-access-nextcloud', 'tf-access-technitium', 'tf-access-stalwart']


def repair_account(kc):
    # Imported realms may lack the built-in basic and roles scopes. Only project
    # existing permissions and restore read-only self-service for the bundled realm.
    call = kc.call
    realm = call('')
    if not realm.get('registrationEmailAsUsername') and not realm.get('registrationAllowed') and not realm.get('editUsernameAllowed'):
        profile = call('users/profile')
        username, = [a for a in profile['attributes'] if a['name']=='username']
        username['permissions']['edit'] = ['admin']
        call('users/profile', profile, method='PUT')
        saved, = [a for a in call('users/profile')['attributes'] if a['name']=='username']
        if saved['permissions']['edit'] != ['admin']:
            raise SystemExit('无法限制登录名仅由管理员修改')
        call('', {'editUsernameAllowed':True}, method='PUT')
    clients = call('clients?clientId=account-console')
    if len(clients) != 1 or clients[0]['clientId'] != 'account-console':
        raise SystemExit('请检查 Keycloak 内置 account-console 客户端')
    path = 'clients/' + clients[0]['id']
    models = path + '/protocol-mappers/models'
    direct = call(models)
    effective = list(direct)
    for scope in call(path+'/default-client-scopes'):
        effective.extend(call('client-scopes/'+scope['id']+'/protocol-mappers/models'))
    mapper = identity['mapper']
    target = 'resource_access.account.roles'
    claims = {'access.token.claim':'true', 'id.token.claim':'false',
              'introspection.token.claim':'true'}
    desired = [
        mapper('tf-account-audience','oidc-audience-mapper',
               {**claims,'included.client.audience':'account'}),
        mapper('tf-account-subject','oidc-sub-mapper',claims),
        mapper('tf-account-roles','oidc-usermodel-client-role-mapper',
               {**claims,'usermodel.clientRoleMapping.clientId':'account',
                'claim.name':target,'multivalued':'true','jsonType.label':'String'})
    ]
    for m in desired:
        def covers(other):
            c = other.get('config',{})
            if other['protocolMapper'] != m['protocolMapper'] or c.get('access.token.claim','true')!='true':
                return False
            if m['name']=='tf-account-roles':
                return (c.get('claim.name') in (target,'resource_access.${client_id}.roles')
                        and c.get('usermodel.clientRoleMapping.clientId','') in ('','account'))
            return all(c.get(k)==v for k,v in m['config'].items() if k.startswith('included.'))
        if any(covers(other) for other in effective):
            continue
        if any(other['name']==m['name'] for other in direct):
            raise SystemExit('account-console 映射冲突 '+m['name'])
        call(models,m)

    account, = call('clients?clientId=account')
    aid = account['id']
    role = call('clients/'+aid+'/roles/view-profile')
    if role.get('composite') or role['containerId'] != aid:
        raise SystemExit('拒绝映射自定义的账户权限')
    # Legacy imports can omit the realm default role on individual accounts.
    # Limit the read-only claim to the built-in public interactive client.
    console = call(path)
    if not console.get('publicClient') or console.get('serviceAccountsEnabled'):
        raise SystemExit('请核对 account-console 客户端类型')
    scoped = mapper('tf-account-read-self','oidc-hardcoded-role-mapper',{'role':'account.view-profile'})
    existing = next((item for item in direct if item['name']==scoped['name']),None)
    if not existing:
        call(models,scoped)
    elif existing['protocolMapper'] != scoped['protocolMapper'] or existing['config'].get('role')!='account.view-profile':
        raise SystemExit('account-console 只读映射冲突')


def configure(kc, host):
    repair_account(kc)
    kc.ensure_scopes()
    call = kc.call
    origin = 'https://' + host
    mapper = identity['mapper']
    client = dict(clientId='tf-portal', name='TrustForge', protocol='openid-connect',
                  publicClient=True, standardFlowEnabled=True, enabled=True, fullScopeAllowed=False,
                  directAccessGrantsEnabled=False, implicitFlowEnabled=False, serviceAccountsEnabled=False,
                  redirectUris=[origin + '/'], webOrigins=[origin], defaultClientScopes=['profile', 'email'],
                  attributes={MARK:'v1', 'pkce.code.challenge.method':'S256',
                              'post.logout.redirect.uris':origin + '/'},
                  protocolMappers=[mapper('subject','oidc-sub-mapper',identity['CLAIMS']),
                       mapper('portal-access','oidc-usermodel-realm-role-mapper',
                              {'claim.name':'portal_roles','jsonType.label':'String','multivalued':'true',
                               'userinfo.token.claim':'true','access.token.claim':'true','id.token.claim':'false'})])
    lookup = 'clients?clientId=tf-portal'
    if not call(lookup):
        call('clients', client)
    entry, = call(lookup)
    endpoint = 'clients/' + entry['id']
    actual = call(endpoint)
    for key in ('clientId','publicClient','enabled','fullScopeAllowed','standardFlowEnabled',
                'directAccessGrantsEnabled','implicitFlowEnabled','serviceAccountsEnabled','redirectUris','webOrigins'):
        if actual.get(key, False) != client[key]:
            raise SystemExit('tf-portal 客户端冲突 ' + key)
    if any(actual['attributes'].get(k) != v for k,v in client['attributes'].items()):
        raise SystemExit('tf-portal 非托管客户端或 PKCE 配置冲突')
    # Add only the two managed mappers. Never replace a customized role mapping.
    models = endpoint + '/protocol-mappers/models'
    current = {m['name']: m for m in call(models)}
    for desired in (
        mapper('workspace-audience', 'oidc-audience-mapper',
               {'included.client.audience':'trustforge-api', 'access.token.claim':'true','id.token.claim':'false'}),
        mapper('workspace-roles', 'oidc-usermodel-realm-role-mapper',
               {'claim.name':'role','jsonType.label':'String','multivalued':'true',
                'access.token.claim':'true','userinfo.token.claim':'false','id.token.claim':'false'})
    ):
        found = current.get(desired['name'])
        if not found:
            call(models, desired)
        elif (found['protocolMapper'] != desired['protocolMapper'] or
              any(found['config'].get(k) != v for k,v in desired['config'].items())):
            raise SystemExit('tf-portal 映射冲突 ' + desired['name'])
    scopes = endpoint + '/scope-mappings/realm'
    existing = {r['name'] for r in call(scopes)}
    roles = [r for r in call('roles?max=1000') if r['name'] in ROLES and r['name'] not in existing]
    if roles:
        call(scopes, roles)
    realm = call('')
    locales = sorted(set(realm.get('supportedLocales', [])) | {'zh-CN','en'})
    call('', dict(internationalizationEnabled=True, supportedLocales=locales, defaultLocale='zh-CN',
                  loginTheme='trustforge', displayName='TrustForge'), method='PUT')
    return client


def dns(zone, api, host, validate=None):
    token = (ROOT/'secrets/dns-api-token').read_text().strip()
    http = request.build_opener(request.ProxyHandler({}), identity['NoRedirect']())
    def send(action, **values):
        req = request.Request('http://127.0.0.1:5380/api/zones/records/'+action,
            parse.urlencode(dict(zone=zone, **values)).encode(), {'Authorization':'Bearer '+token})
        with http.open(req, timeout=10) as res:
            body = json.load(res)
        if body['status'] != 'ok':
            raise SystemExit('DNS error: ' + action)
        return body.get('response', {})
    records = send('get', domain=zone, listZone='true')['records']
    def addresses(name):
        return [r['rData']['ipAddress'] for r in records if r['type']=='A'
                and r['name'].rstrip('.').lower()==name and not r.get('disabled')]
    ip, = addresses(api)
    result = validate(ip) if validate else ip
    if any(r['name'].rstrip('.').lower()==host and r['type'] in ('A','AAAA','CNAME') for r in records):
        if addresses(host) != [ip] or any(r['name'].rstrip('.').lower()==host and r['type'] in ('AAAA','CNAME') for r in records):
            raise SystemExit('DNS 冲突，未覆盖记录: '+host)
    else:
        send('add', domain=host, type='A', ipAddress=ip, ttl=3600, overwrite='false')
    return result


def main():
    env = identity['read_env'](ROOT/'trustforge.env')
    zone = env['TechnitiumDns__AllowedZones__0']
    issuer = env['Authentication__Authority'].rstrip('/')
    api, ca, login = sys.argv[1:]
    host = 'portal.'+zone
    if (not all(re.fullmatch(r'[a-z0-9][a-z0-9.-]+', h) for h in (api, ca, login, zone))
            or host in (api, ca, login) or issuer != 'https://'+login+'/realms/trustforge-dev'):
        raise SystemExit('请核对内网域名和本地 Keycloak 领域')
    dns(zone, api, host)
    shutil.copytree(HERE/'theme', '/opt/keycloak/themes/trustforge/login', dirs_exist_ok=True)
    kc = identity['Keycloak'](8280, identity['read_env'](ROOT/'secrets/oidc-credentials.env'))
    configure(kc, host)
    out = Path('/var/www/trustforge-portal')
    out.mkdir(exist_ok=True)
    for name in ('index.html','portal.js','portal.css'):
        shutil.copyfile(HERE/name, out/name)
    (out/'config.json').write_text(json.dumps(dict(issuer=issuer, api=api, ca=ca, zone=zone)))
    for name in ('index.html','portal.js','portal.css','config.json'):
        (out/name).chmod(0o644)
    print(host)


if __name__ == '__main__':
    if sys.argv[1:] == ['--repair-account']:
        repair_account(identity['Keycloak'](8280, identity['read_env'](ROOT/'secrets/oidc-credentials.env')))
        print('已核对 account-console 映射，请退出旧会话后重新登录。')
    else:
        main()
