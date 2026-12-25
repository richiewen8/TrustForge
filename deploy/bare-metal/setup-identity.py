#!/usr/bin/env python3
"""Provision the local TrustForge Keycloak realm. No calls outside loopback."""
import argparse
import json
import os
import re
import tempfile
from pathlib import Path
from urllib import request, parse, error

REALM = 'trustforge-dev'
HERE = Path(__file__).resolve().parent
ROOT = Path('/etc/trustforge')
MARK = 'trustforgeManaged'
CLAIMS = {'id.token.claim':'true','access.token.claim':'true','userinfo.token.claim':'true'}
APPS = {'nextcloud': 'nextcloud', 'stalwart': 'mail', 'technitium': 'dns'}


def read_env(path):
    return dict(line.split('=', 1) for line in path.read_text().splitlines() if '=' in line and not line.startswith('#'))


def atomic(path, value, preserve=False):
    with tempfile.NamedTemporaryFile('w', dir=path.parent, delete=False) as f:
        if preserve:
            st = path.stat()
            os.fchown(f.fileno(), st.st_uid, st.st_gid)
            os.fchmod(f.fileno(), st.st_mode & 0o777)
        f.write(value)
    os.replace(f.name, path)


class NoRedirect(request.HTTPRedirectHandler):
    def redirect_request(self, *args, **kwargs):
        return None


class Keycloak:
    def __init__(self, port, credentials, realm=REALM):
        self.realm = realm
        self.url = 'http://127.0.0.1:' + str(port)
        self.http = request.build_opener(request.ProxyHandler({}), NoRedirect())
        if 'TF_KC_PROVISIONER_SECRET' in credentials:
            issuer = REALM
            form = dict(client_id='tf-provisioner', grant_type='client_credentials',
                        client_secret=credentials['TF_KC_PROVISIONER_SECRET'])
        else:
            issuer = 'master'
            form = dict(client_id='admin-cli', grant_type='password',
                        username=credentials['KC_BOOTSTRAP_ADMIN_USERNAME'],
                        password=credentials['KC_BOOTSTRAP_ADMIN_PASSWORD'])
            if credentials.get('totp'):
                form['totp'] = credentials['totp']
        with self.http.open(self.url+'/realms/'+issuer+'/protocol/openid-connect/token', parse.urlencode(form).encode(), timeout=12) as r:
            self.token = json.load(r)['access_token']

    def call(self, path, body=None, method=None):
        url = self.url+'/admin/realms/'+self.realm+('/'+path if path else '')
        req = request.Request(url, None if body is None else json.dumps(body).encode(), method=method,
            headers={'Content-Type':'application/json','Authorization':'Bearer '+self.token})
        try:
            with self.http.open(req, timeout=15) as r:
                raw = r.read()
                return json.loads(raw) if raw else r.headers.get('Location','').split('/')[-1]
        except error.HTTPError as e:
            if path=='authentication/executions':
                raise SystemExit(f'认证步骤 {body}: HTTP {e.code} {e.read()[:300]}') from None
            raise SystemExit(f'Keycloak {req.get_method()} {path}: HTTP {e.code}') from None

    def repair_login(self, app):
        cid = 'tf-'+app
        matches = self.call('clients?clientId='+cid)
        if len(matches)!=1 or matches[0]['clientId']!=cid:
            raise SystemExit('未找到唯一客户端 '+cid)
        client = self.call('clients/'+matches[0]['id'])
        root = client.get('authenticationFlowBindingOverrides',{}).get('browser')
        if not root or client.get('attributes',{}).get(MARK)!='v1':
            raise SystemExit('客户端没有托管的登录流程 '+cid)
        self.gate(app, 'tf-access-'+app, expected_root=root)
        print('已核对登录流程和授权条件',cid)

    def gate(self, app, role, expected_root=None):
        # A required browser subflow handles both the cookie and interactive authentication.
        # A subsequent conditional denial runs even when there was an existing SSO cookie.
        call = self.call
        name = 'tf-login-'+app
        flows = 'authentication/flows'
        executions = 'authentication/executions'
        def flow(alias):
            return next((f['id'] for f in call(flows) if f['alias'] == alias), None)
        def create(alias, top):
            return call(flows, dict(alias=alias, providerId='basic-flow', topLevel=top, builtIn=False))
        def step(parent, priority, requirement, **kw):
            return call(executions, dict(parentFlow=parent, priority=priority, requirement=requirement, **kw))
        root = flow(name)
        if expected_root is not None and root != expected_root:
            raise SystemExit('客户端绑定了不同的登录流程，未修改 '+name)
        if root is None:
            source = parse.quote(call('')['browserFlow'], safe='')
            call(flows+'/'+source+'/copy', {'newName':name+'-browser'})
            root = create(name, True)
            guard = create(name+'-guard', False)
            step(root, 10, 'REQUIRED', authenticatorFlow=True, flowId=flow(name+'-browser'))
            step(root, 20, 'CONDITIONAL', authenticatorFlow=True, flowId=guard)
            condition = step(guard, 10, 'REQUIRED', authenticator='conditional-user-role')
            call(executions+'/'+condition+'/config',
                 dict(alias=name+'-role', config={'condUserRole':role,'negate':'true'}))
            step(guard, 20, 'REQUIRED', authenticator='deny-access-authenticator')
        rows = call(flows+'/'+name+'/executions')
        top = [r for r in rows if r['level']==0]
        checks = [r for r in rows if r['level']==1][-2:]
        if ([(r.get('displayName'),r['requirement']) for r in top] !=
                [(name+'-browser','REQUIRED'),(name+'-guard','CONDITIONAL')]
                or [(r.get('providerId'),r['requirement']) for r in checks] !=
                [('conditional-user-role','REQUIRED'),('deny-access-authenticator','REQUIRED')]):
            raise SystemExit('拒绝使用不完整的认证流程 '+name)
        cfg = call('authentication/config/'+checks[0]['authenticationConfig'])['config']
        if cfg.get('condUserRole') != role or cfg.get('negate') != 'true':
            raise SystemExit('角色校验配置不一致 '+name)
        self.nest_browser(top[0]['flowId'], name+'-browser')
        return root

    def nest_browser(self, flow_id, alias):
        path = 'authentication/flows/'+flow_id
        browser = self.call(path)
        if browser['alias']!=alias or browser.get('builtIn') or browser['providerId']!='basic-flow':
            raise SystemExit('拒绝修改非托管浏览器流程 '+alias)
        if browser['topLevel']:
            if alias in self.call('').values():
                raise SystemExit('该流程被领域直接引用，未修改 '+alias)
            for client in self.call('clients?max=1000'):
                if flow_id in client.get('authenticationFlowBindingOverrides',{}).values():
                    raise SystemExit('该流程被客户端直接引用，未修改 '+alias)
            self.call(path, {**browser,'topLevel':False}, method='PUT')
            if self.call(path)['topLevel']:
                raise SystemExit('子流程修复失败 '+alias)
            print('已修正浏览器子流程',alias)

    def group(self, app, role):
        name = 'tf-'+app
        groups = self.call('groups?search='+name+'&exact=true&briefRepresentation=false')
        if not groups:
            self.call('groups', dict(name=name,attributes={MARK:['v1']}))
            group = self.call('groups?search='+name+'&exact=true&briefRepresentation=false')[0]
            self.call('groups/'+group['id']+'/role-mappings/realm', [self.call('roles/'+role)])
        elif len(groups)!=1 or groups[0].get('attributes',{}).get(MARK)!=['v1']:
            raise SystemExit('同名外部用户组 '+name)

    def ensure_scopes(self):
        call = self.call
        scopes = {s['name'] for s in call('client-scopes')}
        for scope, prop, claim in [('profile','username','preferred_username'),('email','email','email')]:
            if scope not in scopes:
                call('client-scopes',dict(name=scope,protocol='openid-connect',
                    attributes={'include.in.token.scope':'true'},protocolMappers=[
                        mapper(claim,'oidc-usermodel-property-mapper',{**CLAIMS,'user.attribute':prop,
                            'claim.name':claim,'jsonType.label':'String'})]))
        return {s['name']:s['id'] for s in call('client-scopes') if s['protocol']=='openid-connect'}

    def repair_nextcloud(self):
        matches = self.call('clients?clientId=tf-nextcloud')
        if len(matches)!=1 or matches[0]['clientId']!='tf-nextcloud':
            raise SystemExit('请检查 trustforge-dev 中的 tf-nextcloud 客户端')
        path = 'clients/'+matches[0]['id']
        client = self.call(path)
        if (client.get('attributes',{}).get(MARK)!='v1' or client.get('publicClient')
                or client.get('protocol')!='openid-connect'):
            raise SystemExit('仅支持 TrustForge 托管的 tf-nextcloud 机密客户端')
        scopes = self.ensure_scopes()
        def assigned():
            return {s['name'] for kind in ('default','optional')
                    for s in self.call(path+'/'+kind+'-client-scopes')}
        required = {'email','profile'}
        for name in sorted(required-assigned()):
            if name not in scopes:
                raise SystemExit('缺少 OIDC 客户端作用域 '+name)
            self.call(path+'/default-client-scopes/'+scopes[name],method='PUT')
            print('已补绑 tf-nextcloud',name)
        if not required.issubset(assigned()):
            raise SystemExit('tf-nextcloud 作用域校验失败')
        print('tf-nextcloud 已分配 email 和 profile')

    def provision(self, zone, api, nc_path, template):
        call = self.call
        result = {}
        self.ensure_scopes()
        existing = {c['clientId']:c for c in call('clients?max=1000')}
        roles = {r['name'] for r in call('roles?max=1000')}
        for app in ['trustforge',*APPS]:
            if app == 'trustforge':
                obj = json.loads(template.read_text())
                obj['redirectUris'] = ['https://'+api+'/']
                self.group(app,'Auditor')
            else:
                role = 'tf-access-'+app
                if role not in roles:
                    call('roles',dict(name=role,description='TrustForge SSO '+app))
                elif call('roles/'+role).get('composite'):
                    raise SystemExit('禁止复用复合角色 '+role)
                self.group(app,role)
                url = 'https://'+APPS[app]+'.'+zone
                nc_paths = ['/apps/user_oidc/code', '/index.php/apps/user_oidc/code']
                if nc_path == nc_paths[1]:
                    nc_paths.reverse()
                paths = {'nextcloud':nc_paths, 'technitium':['/sso/callback'],
                         'stalwart':['/admin/oauth/callback','/account/oauth/callback']}[app]
                obj = dict(clientId='tf-'+app,protocol='openid-connect',publicClient=app=='stalwart',
                    enabled=True,standardFlowEnabled=True,directAccessGrantsEnabled=False,
                    implicitFlowEnabled=False,serviceAccountsEnabled=False,fullScopeAllowed=False,
                    authenticationFlowBindingOverrides={'browser':self.gate(app,role)},
                    redirectUris=[url+p for p in paths],webOrigins=[url] if app=='stalwart' else [],
                    defaultClientScopes=['profile','email'],attributes={},
                    protocolMappers=[mapper('subject','oidc-sub-mapper',CLAIMS)])
                if app == 'stalwart':
                    obj['attributes']['pkce.code.challenge.method']='S256'
                    obj['protocolMappers'].append(mapper('mail-audience','oidc-audience-mapper',
                        {'included.custom.audience':'tf-stalwart','access.token.claim':'true'}))
                if app == 'technitium':
                    obj['protocolMappers'].append(mapper('dns-access','oidc-hardcoded-claim-mapper',
                        {'claim.name':'groups','claim.value':'tf-dns-login','jsonType.label':'String',
                         'id.token.claim':'true','access.token.claim':'true','userinfo.token.claim':'true'}))
            cid = obj['clientId']
            obj['attributes'][MARK]='v1'
            if cid not in existing:
                call('clients',obj)
            current = call('clients?clientId='+cid)[0]
            current = call('clients/'+current['id'])
            for field in ('publicClient','standardFlowEnabled','directAccessGrantsEnabled',
                          'authenticationFlowBindingOverrides','implicitFlowEnabled','serviceAccountsEnabled'):
                default = {} if field=='authenticationFlowBindingOverrides' else False
                if current.get(field,default) != obj.get(field,default):
                    raise SystemExit('客户端设置冲突 '+cid+' '+field)
            if any(current['attributes'].get(k)!=v for k,v in obj['attributes'].items()):
                raise SystemExit('非托管或配置不同的客户端 '+cid)
            origins = set(current.get('webOrigins',[]))
            if origins != set(obj.get('webOrigins',[])) and not (app=='nextcloud' and origins=={url}):
                raise SystemExit('客户端 Web Origins 不一致 '+cid)
            actual, expected = set(current['redirectUris']), set(obj['redirectUris'])
            if actual != expected:
                # Only extend a managed single-path Nextcloud client on this exact origin.
                if app != 'nextcloud' or len(actual) != 1 or not actual < expected:
                    raise SystemExit('回调地址冲突 '+cid)
                endpoint = 'clients/'+current['id']
                call(endpoint, {'redirectUris':obj['redirectUris']}, method='PUT')
                if set(call(endpoint)['redirectUris']) != expected:
                    raise SystemExit('回调地址更新失败 '+cid)
            if app == 'nextcloud':
                self.repair_nextcloud()
            result[app] = dict(clientId=cid,redirectUris=obj['redirectUris'])
            if not obj['publicClient']:
                result[app]['secret']=call('clients/'+current['id']+'/client-secret')['value']
            print('已核对',cid,*obj['redirectUris'])
        return result


def mapper(name, provider, config):
    return dict(name=name,protocol='openid-connect',protocolMapper=provider,config=config)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('--zone')
    parser.add_argument('--api-domain')
    parser.add_argument('--port',type=int,default=8280)
    parser.add_argument('--repair-login', choices=list(APPS), help='仅修复指定应用的浏览器子流程')
    parser.add_argument('--repair-nextcloud-scopes',action='store_true',help='只核对和补齐 tf-nextcloud 缺失的 email/profile 作用域')
    parser.add_argument('--nextcloud-index',action='store_true',help='优先列出带 index.php 的回调，两种精确路径均注册')
    args = parser.parse_args()
    env = ROOT/'trustforge.env'
    args.zone = args.zone or read_env(env).get("TechnitiumDns__AllowedZones__0")
    if not args.zone:
        parser.error('请指定 --zone 内网主域名')
    api = args.api_domain or 'api.'+args.zone
    if os.geteuid() or not all(re.fullmatch(r'[a-z0-9][a-z0-9.-]+',s) for s in (api,args.zone)):
        parser.error('需要 root 和有效的内网域名')
    issuer = read_env(env)['Authentication__Authority'].rstrip('/')
    if not issuer.startswith('https://') or not issuer.endswith('/realms/'+REALM):
        parser.error('仅适用于内置 Keycloak HTTPS 领域')
    template = HERE/'keycloak/trustforge-web.json'
    if not template.exists():
        template = HERE.parent.parent/'TrustForge.Api/keycloak/trustforge-web.json'
    kc = Keycloak(args.port,read_env(ROOT/'secrets/oidc-credentials.env'))
    if args.repair_login:
        return kc.repair_login(args.repair_login)
    if args.repair_nextcloud_scopes:
        return kc.repair_nextcloud()
    path = ('/index.php' if args.nextcloud_index else '')+'/apps/user_oidc/code'
    info = kc.provision(args.zone,api,path,template)
    atomic(ROOT/'secrets/identity-clients.json',json.dumps(dict(issuer=issuer,**info),indent=2))
    lines = [s for s in env.read_text().splitlines() if not s.startswith(('Console__ManagedIdentity=','Console__SsoRedirectUri='))]
    lines.extend(['Console__ManagedIdentity=true','Console__SsoRedirectUri=https://'+api+'/'])
    atomic(env,'\n'.join(lines)+'\n',True)


if __name__ == '__main__':
    main()
