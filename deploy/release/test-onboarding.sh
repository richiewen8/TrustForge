#!/usr/bin/env bash
set -euo pipefail
[[ -f /.dockerenv && ! -e /etc/trustforge ]]
web=/var/www/trustforge-ca
mkdir -p "$web" /etc/trustforge/secrets
openssl req -x509 -newkey ec -pkeyopt ec_paramgen_curve:P-256 -nodes -subj /CN=TestRoot \
    -days 2 -keyout /tmp/root.key -out /etc/trustforge/secrets/root_ca.crt
openssl x509 -in /etc/trustforge/secrets/root_ca.crt -outform DER -out "$web/root.cer"
site=/etc/nginx/sites-available/trustforge-ca.conf
cat >"$site" <<'EOF'
server {
    listen 80;
    server_name ca.corp.test;
    return 308 https://ca.corp.test$request_uri;
}
EOF
ln -s "$site" /etc/nginx/sites-enabled/
bash /pkg/deploy/bare-metal/enable-ca-http.sh --prepare
bash /pkg/deploy/bare-metal/enable-ca-http.sh --prepare
nginx
url=http://127.0.0.1
curl -fsS "$url/" > /tmp/page
grep -F 'Windows Setup is not ready' /tmp/page
if grep -q 'href="/TrustForge-Setup.exe"' /tmp/page; then exit 1; fi
test "$(curl -sS -o /tmp/message -w '%{http_code}' "$url/TrustForge-Setup.exe")" = 503
grep -F 'Windows Setup is not ready' /tmp/message
cd /pkg/deploy/ca
python3 -I - <<'PY'
import pathlib, runpy,json,socket,subprocess
from unittest.mock import patch
g=runpy.run_path('rotate.py')['onboarding'].__globals__
base=pathlib.Path('/tmp')
g['ROOT']=pathlib.Path('/etc/trustforge/secrets/root_ca.crt')
pin=base/'signing.pem'
pin.write_bytes(g['public'](g['rsa'].generate_private_key(public_exponent=65537,key_size=3072)))
cfg=base/'config.json'
cfg.write_text('{"zone":"corp.test"}')
ip='192.168.77.11'
with patch.object(socket,'getaddrinfo',return_value=[(0,0,0,0,(ip,443))]),patch.object(subprocess,'check_output',return_value=json.dumps([dict(addr_info=[dict(local=ip)])])):
    pkg=g['onboarding']({},pin,pathlib.Path('EndpointSetup.exe'),cfg)
assert g['verify_download'](pkg)=='ready'
PY
cp "$web/bootstrap-ready.html" "$web/bootstrap-live.html"
curl -fsS "$url/" | grep -F 'href="/TrustForge-Setup.exe"'
curl -fsS "$url/TrustForge-Setup.exe" | cmp - "$web/TrustForge-Setup.exe"
echo 'PASS pending, HTTP 503, generated installer and HTTP 200 digest'
