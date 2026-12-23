#!/usr/bin/env bash
# Offline fixture. Run from repository root, with Python 3 and OpenSSL.
set -euo pipefail
tmp=$(mktemp -d)
trap 'rm -rf "$tmp"' EXIT
mkdir "$tmp/config" "$tmp/certs"
echo '{"authority":{"provisioners":[{"type":"ACME","name":"acme","claims":{"defaultTLSCertDuration":"2160h"}}]},"crl":{"enabled":true}}' >"$tmp/config/ca.json"
root=$tmp/certs/root_ca.crt
issuer=$tmp/certs/intermediate_ca.crt
openssl req -x509 -newkey ec -pkeyopt ec_paramgen_curve:P-256 -nodes -subj /CN=TestRoot \
    -keyout "$tmp/key" -out "$root" -addext basicConstraints=critical,CA:true
openssl req -new -newkey ec -pkeyopt ec_paramgen_curve:P-256 -nodes -subj /CN=Intermediate \
    -keyout "$tmp/issuer.key" -out "$tmp/request"
openssl x509 -req -in "$tmp/request" -CA "$root" -CAkey "$tmp/key" -out "$issuer" \
    -extfile <(echo basicConstraints=critical,CA:true)
cat "$tmp/key" >>"$root"
python3 -B - "$tmp" <<'PY'
import runpy, sys, json, hashlib
from pathlib import Path
generate = runpy.run_path("deploy/bare-metal/ca-portal.py")["generate"]
base = Path(sys.argv[1])
out = base / "public"
url = "https://cert.example.internal:9000/acme/acme/directory"
root = base / "certs/root_ca.crt"
for _ in range(2):
    assert generate(url, base, out, root) == "cert.example.internal"
assert all(b"PRIVATE KEY" not in p.read_bytes() for p in out.iterdir())
assert hashlib.sha256((out/"root.cer").read_bytes()).hexdigest().upper() in (out/"index.html").read_text()
assert json.loads((out/"policy.json").read_text())["duration"] == "2160h"
for addr,anchor in [(url, base/"certs/intermediate_ca.crt"), (url.replace("cert.", "bad;"),root)]:
    try:
        generate(addr, base, out, anchor)
    except ValueError:
        continue
    raise AssertionError("invalid portal accepted")
PY
echo "CA portal checks OK"
