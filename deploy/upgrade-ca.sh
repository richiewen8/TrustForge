#!/usr/bin/env bash
# Offline upgrade from the v0.1.1 renewal release, using only the verified Linux package.
set -euo pipefail
cd "$(dirname "$0")/.."
[[ $EUID == 0 ]] || { echo '请使用 sudo bash deploy/upgrade-ca.sh'; exit 1; }
sha256sum -c --quiet SHA256SUMS
systemctl is-active --quiet step-ca
test -s /etc/trustforge/secrets/ssh-local.json
test -x /usr/local/sbin/trustforge-certctl
nginx -t
bash deploy/upgrade-health.sh
dest=/opt/trustforge/deploy/bare-metal
install -m 0755 deploy/bare-metal/{setup-nginx-tls.sh,ca-portal.py,enable-ca-http.sh,common.sh} "$dest/"
install -m 0644 docs/OPERATIONS.md /opt/trustforge/docs/
cp -R deploy/bare-metal/portal "$dest/"
bash "$dest/setup-nginx-tls.sh" --portal-only --applications
python3 - <<'PY'
import json, pathlib
state = pathlib.Path("/var/lib/trustforge/install.json")
meta = json.loads(state.read_text())
manifest = json.loads(pathlib.Path("MANIFEST.json").read_text())
meta.update(release=pathlib.Path("/opt/trustforge/app/current").resolve().name,
            packageVersion=manifest["version"], packageGitSha=manifest["gitSha"],
            packageLibrarySha=manifest["libraryGitSha"])
state.write_text(json.dumps(meta, indent=2)+"\n")
PY
echo 'CA 与统一应用门户已验证，请登录后台打开「CA 管理中心」。'
