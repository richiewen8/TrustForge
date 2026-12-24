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


def configure(kc, host):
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
    main()
