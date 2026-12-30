#!/usr/bin/env bash
# In-place Debian 13 upgrade, keep PostgreSQL, identity and certificate state.
set -euo pipefail
cd "$(dirname "$0")/../.."
sha256sum --quiet -c SHA256SUMS
source deploy/bare-metal/common.sh
tf_require_root
tf_require_supported_host
exec 8>/run/trustforge-mail-upgrade.lock
flock -n 8 || tf_die "Upgrade already running"
state=/var/lib/trustforge/install.json
app=/opt/trustforge/app
portal=/var/www/trustforge-portal/portal.js
if [[ ${1:-} == --rollback ]]; then
    backup=$(cat /root/trustforge-044.latest)
    [[ $backup == /root/trustforge-before-044.* && -s $backup/install.json ]] || exit 1
    old=$(cat "$backup/current")
    [[ $old == "$app/"* && -s $old/TrustForge.dll && $(readlink -f "$app/current") == "$(cat "$backup/active")" ]] || exit 1
    [[ ! -f /etc/trustforge/mail-dkim.json ]] || tf_die "Disable DKIM updates, confirm DNS policy removal and archive /etc/trustforge/mail-dkim.json before rollback."
    ln -s "$old" "$app/.before044-$$"
    mv -Tf "$app/.before044-$$" "$app/current"
    cp -p "$backup/portal.js" "$portal"
    cp -p "$backup/install.json" "$state"
    systemctl restart trustforge
    exit
fi
grep -Eq '"packageVersion": "0[.]4[.]3"' "$state" || tf_die 'Expected v0.4.3'
grep -Eq '"version": *"0[.]4[.]4"' MANIFEST.json || tf_die "Expected v0.4.4 archive"
backup=$(mktemp -d /root/trustforge-before-044.XXXXXXXX)
cp -p "$state" "$portal" "$backup/"
readlink -f "$app/current" > "$backup/current"
bash deploy/upgrade-console.sh
readlink -f "$app/current" > "$backup/active"
printf '%s\n' "$backup" > /root/trustforge-044.latest
install -D -m 0755 deploy/mailnora/dkim.sh /opt/trustforge/deploy/mailnora/dkim.sh
install -D -m 0644 docs/MAIL-SECURITY.md /opt/trustforge/docs/MAIL-SECURITY.md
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
tf_ok "v0.4.4 · Mail security · $backup"
