"""Exercise the real 26.8.2 admin console in dev/test_identity.py's disposable realm."""
import base64
import hashlib
import hmac
import html
import re
import runpy
import secrets
import time
from http.cookiejar import CookieJar, DefaultCookiePolicy
from unittest.mock import patch
from urllib import request, parse
from urllib.error import HTTPError


def migrate(port, path, env):
    tools = runpy.run_path('deploy/bare-metal/trustforge-identity.py')
    g = tools['prepare'].__globals__
    g['credentials'] = path
    g['environment'] = path.with_name('keycloak.env')
    g['environment'].write_text(path.read_text())
    g['write_env'] = lambda p,v: tools['atomic'](p, ''.join(k+'='+a+'\n' for k,a in v.items()))
    values = env.copy()
    pwd = secrets.token_hex(24)
    name = 'tf-test-admin'
    with patch('builtins.input',return_value=name), patch('getpass.getpass',return_value=pwd):
        tools['prepare'](port, values, True)
        tools['prepare'](port, values, True)
    master = tools['Keycloak'](port,env,'master')
    try:
        tools['remove_temporary'](master,name)
        raise AssertionError('deleted permanent account')
    except SystemExit:
        pass
    origin = 'http://127.0.0.1:'+str(port)
    jar = CookieJar(DefaultCookiePolicy(secure_protocols=('http','https')))
    http = request.build_opener(request.HTTPCookieProcessor(jar), request.ProxyHandler({}))
    def submit(page, **fields):
        target = html.unescape(re.search('<form[^>]*action="([^"]+)"',page)[1])
        assert target.startswith(origin+'/')
        return http.open(target,parse.urlencode(fields).encode(),timeout=15).read().decode()
    challenge = base64.urlsafe_b64encode(hashlib.sha256(secrets.token_bytes(32)).digest()).decode().rstrip('=')
    addr = origin+'/realms/master/protocol/openid-connect/auth?'+parse.urlencode(dict(
        client_id='security-admin-console',scope='openid',response_type='code',
        redirect_uri=origin+'/admin/master/console/',code_challenge_method='S256',code_challenge=challenge))
    page = submit(http.open(addr,timeout=15).read().decode(),username=name,password=pwd)
    seed = re.search('name="totpSecret"[^>]*value="([^"]+)"',page)[1]
    def code():
        mac = hmac.digest(seed.encode(),(int(time.time())//30).to_bytes(8,'big'),'sha1')
        i = mac[-1]&15
        return '%06d'%((int.from_bytes(mac[i:i+4],'big')&0x7fffffff)%1000000)
    assert 'Administration Console' in submit(page,totp=code(),totpSecret=seed,userLabel='fixture')
    with patch('getpass.getpass',side_effect=[pwd,'00000000']):
        try:
            tools['finalize'](port,values)
            raise AssertionError('accepted invalid OTP')
        except HTTPError as exc:
            assert exc.code in (400,401)
    assert tools['user'](master,'admin')
    time.sleep(31-time.time()%30)
    with patch('getpass.getpass',side_effect=[pwd,code()]), patch('subprocess.run') as restart:
        tools['finalize'](port,values)
        restart.assert_called_once_with(['systemctl','restart','keycloak.service'],check=True)
    assert 'KC_BOOTSTRAP' not in path.read_text()+g['environment'].read_text()
    assert 'TF_KC_PROVISIONER_SECRET' not in g['environment'].read_text()
    tools['check_service'](port, values)
    print('Permanent admin, TOTP, bootstrap removal and service credentials OK')
    return tools['Keycloak'](port,values)
