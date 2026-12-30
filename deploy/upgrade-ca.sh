#!/usr/bin/env bash
# Offline upgrade of local all-in-one installations with the renewal update.
set -euo pipefail
cd "$(dirname "$0")/.."
[[ $EUID == 0 ]] || { echo '请使用 sudo bash deploy/upgrade-ca.sh'; exit 1; }
sha256sum -c --quiet SHA256SUMS
python3 -I -c 'import cryptography; assert int(cryptography.__version__.split(".")[0]) >= 42' ||
    { echo '请先离线安装 python3-cryptography >= 42'; exit 1; }
systemctl is-active --quiet step-ca
test -s /etc/trustforge/secrets/ssh-local.json
test -x /usr/local/sbin/trustforge-certctl
nginx -t
if grep -Eq '"packageVersion": "0[.]4[.][23]"' /var/lib/trustforge/install.json; then
    exec bash deploy/upgrade-onboarding.sh
fi
python3 -I deploy/bare-metal/bootstrap-super.py --check
if [[ ! -s /etc/trustforge/secrets/identity-clients.json ]]; then
    api=$(awk '$1=="server_name"{sub(/;$/,"",$2); print $2; exit}' /etc/nginx/sites-enabled/trustforge-api.conf)
    python3 -B deploy/bare-metal/setup-identity.py --api-domain "$api"
else
    # Existing clients keep their credentials, redirect URIs and application grants.
    for app in technitium nextcloud stalwart; do
        python3 -B deploy/bare-metal/setup-identity.py --repair-login "$app"
    done
    if [[ -f /etc/trustforge/mailnora.json ]]; then
        python3 -B deploy/bare-metal/setup-identity.py --repair-mail
    fi
fi
bash deploy/bare-metal/setup-dr.sh
install -m 0644 docs/VMWARE-RECOVERY.md /opt/trustforge/docs/
bash deploy/upgrade-health.sh
dest=/opt/trustforge/deploy/bare-metal
install -m 0755 deploy/bare-metal/{configure-mailnora.sh,bootstrap-super.py,setup-identity.py,setup-nginx-tls.sh,ca-portal.py,enable-ca-http.sh,connect-dns-sso.py,common.sh,setup-oidc.sh,trustforge-identity.py} "$dest/"
install -m 0644 docs/OPERATIONS.md docs/IDENTITY.md /opt/trustforge/docs/
cp -R deploy/bare-metal/portal "$dest/"
bash "$dest/setup-nginx-tls.sh" --portal-only --applications
# shellcheck source=/dev/null
. "$dest/common.sh"
tf_install_identity_tool "$dest"
cp -R deploy/ca /opt/trustforge/deploy/
bash /opt/trustforge/deploy/ca/setup.sh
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
python3 -I deploy/bare-metal/bootstrap-super.py
python3 -I deploy/bare-metal/setup-identity.py --mail-client tf-mailnora
echo 'CA、统一应用门户及高级 DNS 登录跳转已验证，请登录后台打开「CA 管理中心」。'
