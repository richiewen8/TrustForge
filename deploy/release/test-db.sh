#!/bin/bash
# Disposable release fixture only.
set -euo pipefail
test -f /.dockerenv && test ! -e /etc/trustforge
cd /
groupadd trustforge
mkdir -p /etc/trustforge/secrets
pg_ctlcluster 17 main start
psql17(){ runuser -u postgres -- psql -v ON_ERROR_STOP=1 -XAtq "$@"; }
psql17 -c 'CREATE ROLE trustforge LOGIN'
psql17 -c 'CREATE DATABASE trustforge OWNER trustforge'
bash /src/deploy/bare-metal/setup-db.sh init
trustforge-db init
for db in trustforge keycloak stepca; do
    psql17 -d "$db" -c "SET ROLE $db; CREATE TABLE fixture AS SELECT 42 AS answer"
done
test "$(psql17 -c "SELECT has_database_privilege('keycloak','stepca','connect')")" = f
trustforge-db backup
stamp=$(trustforge-db list)
test -n "$stamp"
psql17 -d keycloak -c 'UPDATE fixture SET answer=0'
printf '#!/bin/bash\nexit 0\n' > /usr/local/bin/systemctl
chmod +x /usr/local/bin/systemctl
printf 'keycloak@%s\n' "$stamp" | trustforge-db restore keycloak "$stamp"
test "$(psql17 -d keycloak -c 'SELECT answer FROM fixture')" = 42
echo bad >>"/var/lib/trustforge-db/private/$stamp/keycloak.dump"
if trustforge-db restore keycloak "$stamp" </dev/null; then exit 1; fi
test "$(psql17 -d keycloak -c 'SELECT answer FROM fixture')" = 42
echo 'PASS three isolated PostgreSQL 17 databases, restore, checksum and access controls'
