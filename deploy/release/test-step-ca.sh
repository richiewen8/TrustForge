#!/usr/bin/env bash
# Ephemeral keys and a throwaway PostgreSQL database inside the offline CI container.
set -euo pipefail
[[ -f /.dockerenv && ! -e /etc/trustforge ]]
bin=$(realpath "$1")
work=$(mktemp -d)
cd "$work"
trap 'if [[ -n $pid ]]; then kill "$pid" 2>/dev/null || true; fi; rm -rf -- "$work"' EXIT
pid=
pg_ctlcluster 17 main start
password=$(openssl rand -hex 20)
(cd / && runuser -u postgres -- psql -X -v ON_ERROR_STOP=1 <<SQL
CREATE ROLE stepca LOGIN PASSWORD '$password';
CREATE DATABASE stepca OWNER stepca;
SQL
)
openssl req -x509 -newkey ec -pkeyopt ec_paramgen_curve:P-256 -nodes -subj /CN=TestRoot \
    -addext 'basicConstraints=critical,CA:TRUE,pathlen:1' -addext 'keyUsage=critical,keyCertSign,cRLSign' \
    -addext 'subjectKeyIdentifier=hash' \
    -days 2 -keyout root.key -out root.crt
openssl req -new -newkey ec -pkeyopt ec_paramgen_curve:P-256 -nodes -subj /CN=TestIssuer \
    -keyout issuer.key -out issuer.csr
printf 'basicConstraints=critical,CA:TRUE,pathlen:0\nkeyUsage=critical,keyCertSign,cRLSign\nsubjectKeyIdentifier=hash\nauthorityKeyIdentifier=keyid:always\n' >extensions
openssl x509 -req -in issuer.csr -CA root.crt -CAkey root.key -CAcreateserial \
    -days 1 -extfile extensions -out issuer.crt
openssl verify -x509_strict -CAfile root.crt issuer.crt
cat >ca.json <<EOF
{
  "root":"$work/root.crt","crt":"$work/issuer.crt","key":"$work/issuer.key",
  "address":"127.0.0.1:9000","dnsNames":["127.0.0.1","localhost"],
  "db":{"type":"postgresql","dataSource":"postgresql://stepca:$password@127.0.0.1:5432/stepca?sslmode=disable"},
  "authority":{"provisioners":[{"type":"ACME","name":"acme"}]}
}
EOF
"$bin" ca.json &
pid=$!
for _ in {1..20}; do
    kill -0 "$pid"
    if python3 - <<'PY'
import json,ssl,urllib.request
ctx=ssl.create_default_context(cafile='root.crt')
try:
    with urllib.request.urlopen('https://127.0.0.1:9000/acme/acme/directory',context=ctx,timeout=3) as r:
        assert json.load(r)['newOrder']
except OSError as error:
    raise SystemExit(str(error))
PY
    then
        echo "PASS bundled Step CA, TLS, ACME directory and PostgreSQL 17"
        exit 0
    fi
    sleep 1
done
exit 1
