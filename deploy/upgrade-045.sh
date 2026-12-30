#!/usr/bin/env bash
# In-place update for a 0.4.4 primary. Leave DNS, certificates and role mappings alone.
set -euo pipefail
cd "$(dirname "$0")/.."
[[ $# == 0 || ( $# == 1 && $1 == --rollback ) ]] || exit 2
sha256sum --quiet -c SHA256SUMS
# shellcheck source=/dev/null
source deploy/bare-metal/common.sh
tf_require_root
tf_require_supported_host
exec 9>/run/trustforge-console-upgrade.lock
flock -n 9 || tf_die 'Another upgrade is running'
app=/opt/trustforge/app
state=/var/lib/trustforge/install.json
scripts=/opt/trustforge/deploy/bare-metal
latest=/root/trustforge-045.latest
current=$(readlink -f "$app/current")
[[ $current == "$app/"* && -f $current/TrustForge.dll && -L $app/current ]] || tf_die 'Invalid active release'
switch_to() {
    ln -s "$1" "$app/.switch045-$$" && mv -Tf "$app/.switch045-$$" "$app/current"
}
ready() {
    curl --noproxy '*' -fsS --max-time 4 http://127.0.0.1:5000/health/ready >/dev/null
}
restore() {
    local old
    old=$(cat "$backup/current")
    [[ $old == "$app/"* && -s $old/TrustForge.dll ]] || return 1
    cp -p "$backup/install.json" "$state" &&
    cp -p "$backup/bootstrap-super.py" "$backup/enroll-server.py" "$scripts/" &&
    switch_to "$old" && systemctl restart trustforge.service &&
    tf_wait_for 'Rollback' 45 ready
}
if [[ ${1:-} == --rollback ]]; then
    backup=$(cat "$latest")
    [[ $backup == /root/trustforge-before-045.* && $current == "$(cat "$backup/active")" ]] || tf_die 'Unexpected active release'
    restore
    tf_ok 'Restored v0.4.4. Identity and DNS changes were retained.'
    exit
fi
python3 -I - <<'PY'
import json,pathlib
s=json.loads(pathlib.Path('/var/lib/trustforge/install.json').read_bytes())
m=json.loads(pathlib.Path('MANIFEST.json').read_bytes())
if s.get('packageVersion')!='0.4.4' or m.get('version')!='0.4.5':
    raise SystemExit('Expected v0.4.4 installation and v0.4.5 package')
PY
ready
systemctl is-active --quiet keycloak
backup=$(mktemp -d /root/trustforge-before-045.XXXXXXXX)
cp -p "$state" "$scripts/bootstrap-super.py" "$scripts/enroll-server.py" "$backup/"
echo "$current" > "$backup/current"
new=$app/0.4.5-$(date -u +%Y%m%d%H%M%S)
[[ ! -e $new ]] || exit 1
cp -a "$current" "$new"
install -m 0444 app/TrustForge.dll "$new/TrustForge.dll"
echo "$new" > "$backup/active"
echo "$backup" > "$latest"
trap 'rc=$?; trap - EXIT; if ((rc)); then restore || echo "Rollback failed, inspect $backup" >&2; fi; exit "$rc"' EXIT
install -m 0755 deploy/bare-metal/{bootstrap-super,enroll-server}.py "$scripts/"
switch_to "$new"
systemctl restart trustforge.service
tf_wait_for 'TrustForge v0.4.5' 60 ready
curl --noproxy '*' -fsS --max-time 8 http://127.0.0.1:5000/console.js | grep -F offlineEnroll >/dev/null
python3 -I - <<'PY'
import json,os,pathlib,shutil
p=pathlib.Path('/var/lib/trustforge/install.json')
m=json.loads(pathlib.Path('MANIFEST.json').read_bytes())
s=json.loads(p.read_bytes())
s.update(release=pathlib.Path('/opt/trustforge/app/current').resolve().name,
         packageVersion=m['version'],packageGitSha=m['gitSha'],packageLibrarySha=m['libraryGitSha'])
tmp=p.with_suffix('.json.045')
with tmp.open('x') as f:
    json.dump(s,f,indent=2)
    f.write('\n')
tmp.chmod(0o640)
shutil.chown(tmp,user='root',group='trustforge')
os.replace(tmp,p)
PY
trap - EXIT
tf_ok "v0.4.5 ready. Backup: $backup"
