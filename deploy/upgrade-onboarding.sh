#!/usr/bin/env bash
# In-place overlay for the Debian PostgreSQL appliance. No realm reprovisioning.
set -euo pipefail
cd "$(dirname "$0")/.."
sha256sum --quiet -c SHA256SUMS
# shellcheck source=/dev/null
source deploy/bare-metal/common.sh
tf_require_root
tf_require_supported_host
state=/var/lib/trustforge/install.json
grep -Eq '"packageVersion": "0[.]4[.][23]"' "$state" || tf_die "Expected v0.4.2 or v0.4.3"
exec 8>/run/trustforge-onboarding.lock
flock -n 8 || tf_die "Upgrade already running"
for svc in trustforge nginx postgresql@17-main step-ca keycloak; do
    systemctl is-active --quiet "$svc" || tf_die "Check $svc"
done
zone=$(python3 -I -c 'import json; print(json.load(open("/var/www/trustforge-portal/config.json"))["zone"])')
[[ $zone =~ ^[a-z0-9][a-z0-9.-]+$ ]] || tf_die "Invalid portal zone"
nginx -t
dest=/opt/trustforge/deploy
backup=$(mktemp -d /root/trustforge-before-043.XXXXXXXX)
echo "Backup: $backup"
cp -p "$state" /etc/nginx/sites-available/trustforge-ca.conf /usr/local/sbin/trustforge-ca "$backup/"
cp -L /etc/resolv.conf "$backup/resolv.conf"
if [[ -f /etc/resolv.conf.head ]]; then cp -p /etc/resolv.conf.head "$backup/"; fi
readlink -f /opt/trustforge/app/current > "$backup/current"
tf_dhcpcd_resolver "$zone"
getent ahostsv4 "portal.$zone." >/dev/null || tf_die "Check portal.$zone DNS"
bash deploy/upgrade-console.sh
install -m 0755 deploy/bare-metal/{enable-ca-http.sh,common.sh} "$dest/bare-metal/"
install -m 0755 deploy/ca/{rotate.py,EndpointSetup.exe} "$dest/ca/"
install -m 0644 docs/{OPERATIONS.md,FRESH-040.md} /opt/trustforge/docs/
bash "$dest/bare-metal/enable-ca-http.sh"
install -m 0755 "$dest/ca/rotate.py" /usr/local/sbin/trustforge-ca.new
mv -fT /usr/local/sbin/trustforge-ca.new /usr/local/sbin/trustforge-ca
systemctl enable --now trustforge-ca.timer
systemctl start trustforge-ca.service
python3 -I - <<'PY'
import json,pathlib,os,shutil
p=pathlib.Path('/var/lib/trustforge/install.json')
meta=json.loads(p.read_bytes())
m=json.loads(pathlib.Path('MANIFEST.json').read_bytes())
meta.update(release=pathlib.Path('/opt/trustforge/app/current').resolve().name,
    packageVersion=m['version'],packageGitSha=m['gitSha'],packageLibrarySha=m['libraryGitSha'])
tmp=p.with_suffix('.json.new')
tmp.write_text(json.dumps(meta,indent=2)+'\n')
tmp.chmod(0o640)
shutil.chown(tmp,user='root',group='trustforge')
os.replace(tmp,p)
PY
tf_ok "v0.4.3 · CA 管理中心 → 首次部署向导"
