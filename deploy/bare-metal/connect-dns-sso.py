#!/usr/bin/env python3
"""Connect the loopback Technitium UI to the local Keycloak realm."""
import ipaddress
import json
import os
import subprocess
import sys
import time
from pathlib import Path
from urllib import error, parse, request

ROOT = Path('/etc/trustforge/secrets')
GROUP = 'TF-DNS-Readers'
DESCRIPTION = 'TrustForge managed DNS readers v1'
REMOTE = 'tf-dns-login'
API = 'http://127.0.0.1:5380/api/'


class LocalOnly(request.HTTPRedirectHandler):
    def redirect_request(self, *args, **kwargs):
        return None


opener = request.build_opener(request.ProxyHandler({}), LocalOnly())


def post(path, token=None, **fields):
    headers = {'Authorization':'Bearer '+token} if token else {}
    req = request.Request(API+path, parse.urlencode(fields).encode(), headers)
    with opener.open(req, timeout=15) as res:
        data = json.load(res)
    if data['status'] != 'ok':
        sys.exit('Technitium 拒绝请求 '+path+'，请核对管理员凭据及本机权限')
    return data.get('response', data)


def subnet(address):
    ip = ipaddress.IPv4Address(address)
    rows = json.loads(subprocess.check_output(['ip','-j','-4','address','show']))
    matches = [a['prefixlen'] for row in rows for a in row['addr_info'] if a['local'] == str(ip)]
    if len(matches) != 1 or ip.is_loopback:
        sys.exit('API 的 A 记录必须指向本机内网网卡')
    network = ipaddress.IPv4Network(os.getenv('TF_DNS_ADMIN_CIDR') or f'{ip}/{matches[0]}', strict=False)
    if not any(network.subnet_of(ipaddress.ip_network(n)) for n in ('10.0.0.0/8','172.16.0.0/12','192.168.0.0/16')):
        sys.exit('请使用 TF_DNS_ADMIN_CIDR 指定私有管理网段')
    return f'{network} {ip}'


def prepare(zone, api, host):
    import runpy
    setup = runpy.run_path(str(Path(__file__).parent/'portal/setup.py'))
    if host != 'dns.'+zone:
        sys.exit('DNS 站点与主域名不一致')
    listeners = subprocess.check_output(['ss','-H','-ltn','sport = :5380'], text=True).splitlines()
    if not listeners or any(line.split()[3] not in ('127.0.0.1:5380','[::1]:5380') for line in listeners):
        sys.exit('要求 Technitium 仅在回环地址监听 5380')
    print(setup['dns'](zone, api, host, subnet))


def grant_view(token, path, **args):
    # Technitium replaces the entire group ACL. Preserve all existing groups and omit userPermissions.
    def acl():
        return post(path+'/get',token,**args)['groupPermissions']
    before = acl()
    entries = []
    for row in before:
        name = row['name']
        if '|' in name:
            sys.exit('不支持包含分隔符的 DNS 用户组')
        if name.casefold() == GROUP.casefold():
            if row['canModify'] or row['canDelete'] or not row['canView']:
                sys.exit('现有 DNS 组权限与只读策略冲突')
            return
        entries.extend([name, *[str(row[k]).lower() for k in ('canView','canModify','canDelete')]])
    entries.extend([GROUP,'true','false','false'])
    if before != acl():
        sys.exit('DNS 权限正在变更，请重试')
    post(path+'/set',token,groupPermissions='|'.join(entries),**args)
    after = acl()
    if not all(row in after for row in before) or not any(
            r['name']==GROUP and r['canView'] and not r['canModify'] and not r['canDelete'] for r in after):
        sys.exit('DNS 只读授权验证失败')


def configure(token, zone, issuer, app, group):
    current = post('admin/sso/get', token, includeGroups='true')
    mapping = [dict(remoteGroup=REMOTE,localGroup=group)]
    if current.get('ssoMetadataAddress'):
        sys.exit('已有自定义 SSO 元数据，未覆盖')
    existing = any(current.get(k) for k in ('ssoEnabled','ssoClientId','ssoGroupMap','ssoAuthority','ssoClientSecret'))
    if existing and not (current['ssoEnabled'] and (current.get('ssoAuthority') or '').rstrip('/') == issuer
            and current['ssoClientId'] == app['clientId'] and current['ssoGroupMap'] == mapping
            and current['ssoAllowSignup'] and current['ssoAllowSignupOnlyForMappedUsers']
            and set(current['ssoScopes'])=={'openid','profile','email'}):
        sys.exit('已有不同的 SSO 配置，未覆盖')
    if group not in current['localGroups']:
        if group != GROUP:
            sys.exit('请先创建专用只读组')
        post('admin/groups/create', token, group=group, description=DESCRIPTION)
    if group == GROUP:
        if post('admin/groups/get',token,group=GROUP).get('description') != DESCRIPTION and not existing:
            sys.exit('已有同名非托管组，未自动授权')
        for perm in post('admin/permissions/list', token)['permissions']:
            for row in perm['groupPermissions']:
                if row['name'] in (group,'Everyone') and (row['canModify'] or row['canDelete']):
                    sys.exit('本地组已有写权限，请先核对 '+perm['section'])
        grant_view(token, 'admin/permissions', section='Zones')
        grant_view(token, 'zones/permissions', zone=zone)
    if not existing:
        post('admin/sso/set',token,ssoEnabled='true',ssoAuthority=issuer,
             ssoClientId=app['clientId'],ssoClientSecret=app['secret'],ssoScopes='openid|profile|email',
             ssoAllowSignup='true',ssoAllowSignupOnlyForMappedUsers='true',ssoGroupMap=REMOTE+'|'+group)


def verify(origin, issuer, app):
    # The web service restarts after saving OIDC settings. Check the actual HTTPS challenge.
    for _ in range(30):
        try:
            with opener.open(origin+'/sso/login', timeout=8):
                pass
        except error.HTTPError as exc:
            location = parse.urlsplit(exc.headers.get('Location',''))
            params = parse.parse_qs(location.query)
            # Keycloak supports pushed authorization requests (PAR). The callback
            # is then in the back-channel request, not in the browser URL.
            pushed = params.get('request_uri', [''])[0].startswith('urn:ietf:params:oauth:request_uri:')
            callback_ok = params.get('redirect_uri') == app['redirectUris'] or (pushed and 'redirect_uri' not in params)
            if (exc.code == 302 and location._replace(query='',fragment='').geturl() == issuer+'/protocol/openid-connect/auth'
                    and params.get('client_id') == [app['clientId']] and callback_ok):
                print('Technitium DNS SSO OK', origin, app['redirectUris'][0])
                return
        except (OSError, error.URLError):
            pass
        time.sleep(1)
    sys.exit('DNS SSO 跳转验证失败，请检查 OIDC 服务、内网解析、证书及反向代理')


def main():
    if os.geteuid() or len(sys.argv)<2:
        sys.exit('用法：sudo python3 connect-dns-sso.py TF-DNS-Readers')
    env = dict(line.split('=',1) for line in (ROOT.parent/'trustforge.env').read_text().splitlines() if '=' in line)
    zone = env['TechnitiumDns__AllowedZones__0']
    host = 'dns.'+zone
    info = json.loads((ROOT/'identity-clients.json').read_text())
    issuer = env['Authentication__Authority'].rstrip('/')
    app = info['technitium']
    origin = 'https://'+host
    if (not issuer.startswith('https://') or issuer != info['issuer'] or app['clientId'] != 'tf-technitium'
            or app['redirectUris'] != [origin+'/sso/callback'] or not app.get('secret')):
        sys.exit('请核对 Keycloak tf-technitium 及其回调')
    if sys.argv[1] == '--prepare':
        return prepare(zone, sys.argv[2], sys.argv[3])
    group = sys.argv[1]
    if not group or any(c in group for c in '|\r\n') or group.strip().casefold() in (
            'administrators','everyone','dns administrators','dhcp administrators'):
        sys.exit('请选择专用的受限 DNS 组')
    with opener.open(issuer+'/.well-known/openid-configuration',timeout=10) as res:
        if json.load(res)['issuer']!=issuer:
            sys.exit('Issuer 不匹配')
    with opener.open(origin+'/api/status',timeout=10) as res:
        if json.load(res).get('status')!='ok':
            sys.exit('请先完成 DNS 管理站点的 HTTPS 配置')
    token = post('user/login',user='admin', **{'pass':(ROOT/'dns-admin-password').read_text().strip()})['token']
    try:
        configure(token, zone, issuer, app, group)
    finally:
        try:
            post('user/logout',token)
        except OSError:
            pass
    verify(origin,issuer,app)


if __name__=='__main__':
    main()
