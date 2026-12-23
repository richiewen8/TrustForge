#!/usr/bin/env python3
"""Bind the loopback Technitium admin UI to the local realm after HTTPS is ready."""
import json
import os
import sys
from pathlib import Path
from urllib import request, parse

root = Path('/etc/trustforge/secrets')
if os.geteuid() or len(sys.argv)!=2 or any(c in sys.argv[1] for c in '|\r\n'):
    sys.exit('用法：sudo python3 connect-dns-sso.py DNS只读组')
group = sys.argv[1]
if group.casefold() in ('administrators','everyone','dns administrators'):
    sys.exit('请选择专用的受限 DNS 组')
info = json.loads((root/'identity-clients.json').read_text())
app = info['technitium']

class LocalOnly(request.HTTPRedirectHandler):
    def redirect_request(self, *args, **kwargs):
        return None

opener = request.build_opener(request.ProxyHandler({}), LocalOnly())
def post(path, token=None, **fields):
    headers = {'Authorization':'Bearer '+token} if token else {}
    req = request.Request('http://127.0.0.1:5380/api/'+path,parse.urlencode(fields).encode(),headers)
    with opener.open(req,timeout=15) as res:
        data = json.load(res)
    if data['status']!='ok':
        sys.exit('Technitium 拒绝请求 '+path+'，请核对管理员凭据及本机权限')
    return data.get('response',data)

with opener.open(info['issuer']+'/.well-known/openid-configuration',timeout=10) as res:
    if json.load(res)['issuer']!=info['issuer']:
        sys.exit('Issuer 不匹配')
with opener.open(app['redirectUris'][0].split('/sso/')[0]+'/',timeout=10) as res:
    if res.status!=200:
        sys.exit('请先完成 DNS 管理站点的 HTTPS 配置')
token = post('user/login',user='admin', **{'pass':(root/'dns-admin-password').read_text().strip()})['token']
try:
    current = post('admin/sso/get',token,includeGroups='true')
    if current.get('ssoEnabled') or current.get('ssoClientId') or current.get('ssoGroupMap'):
        sys.exit('已有 SSO 配置，请在原生管理界面核对，未覆盖')
    if group not in current['localGroups']:
        sys.exit('请先在 Technitium 中创建指定的受限本地组')
    post('admin/sso/set',token,ssoEnabled='true',ssoAuthority=info['issuer'],
         ssoClientId=app['clientId'],ssoClientSecret=app['secret'],ssoScopes='openid|profile|email',
         ssoAllowSignup='true',ssoAllowSignupOnlyForMappedUsers='true',ssoGroupMap='tf-dns-login|'+group)
    print('已保存 SSO 配置。请核对回调地址',app['redirectUris'][0])
finally:
    try:
        post('user/logout',token)
    except OSError:
        print('DNS 管理服务正在重载，请核对管理会话。')
