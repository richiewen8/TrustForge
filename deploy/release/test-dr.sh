#!/bin/bash
# Run only inside an isolated disposable Ubuntu container, never on an installation.
set -euo pipefail
test -f /.dockerenv && test ! -e /etc/trustforge
cd /
node --check /src/TrustForge.Api/Console/console.js
groupadd trustforge
mkdir -p /etc/trustforge/dns /var/lib/trustforge /etc/step-ca/{db,config} /opt/keycloak/data/h2 /etc/nginx /etc/trustforge-dr /run/trustforge-dr/queue
echo '{"db":{"type":"badgerv2","dataSource":"/etc/step-ca/db"}}' >/etc/step-ca/config/ca.json
echo protected >/etc/trustforge/dns/fixture
touch /opt/keycloak/data/h2/keycloakdb.mv.db
service postgresql start
runuser -u postgres -- createdb trustforge
runuser -u postgres -- psql -d trustforge -c 'create table fixture as select 42 as answer'
runuser -u postgres -- psql -d trustforge -c 'create table certificate_jobs(finished_at timestamp,state text)'
cat >/usr/local/bin/systemctl <<'EOF'
#!/bin/bash
echo "$@" >>/tmp/services
EOF
chmod +x /usr/local/bin/systemctl
dr() { python3 -I /src/deploy/bare-metal/trustforge-dr.py "$@"; }
dr init
if dr verify >/dev/null 2>&1; then exit 1; fi
if dr init --nas 2>/dev/null; then exit 1; fi
touch /run/trustforge-dr/queue/backup
dr worker
grep -q 'start step-ca keycloak trustforge' /tmp/services
dr verify
id=$(dr list | awk '/^[a-f0-9]{8} / {print $1; exit}')
dr restore "$id" /root/fixture
root=/root/fixture/var/lib/trustforge-dr/private
cmp /etc/trustforge/dns/fixture "$root/etc/trustforge/dns/fixture"
runuser -u postgres -- createdb drill
runuser -u postgres -- pg_restore -e -d drill <"$root/trustforge.dump"
test "$(runuser -u postgres -- psql -At -d drill -c 'select answer from fixture')" = 42
if dr restore "$id" /root/fixture 2>/dev/null; then exit 1; fi
echo -e '#!/bin/sh\nexit 1' >/usr/local/bin/rsync
chmod +x /usr/local/bin/rsync
if dr backup 2>/dev/null; then exit 1; fi
test "$(grep -c 'start step-ca keycloak trustforge' /tmp/services)" = 2
test ! -d /var/lib/trustforge-dr/private
pack=$(find /var/lib/trustforge-dr/repository/data -type f -print -quit)
printf 'tampered' | dd of="$pack" conv=notrunc status=none
if dr verify >/dev/null 2>&1; then exit 1; fi
echo 'DR drill passed'
