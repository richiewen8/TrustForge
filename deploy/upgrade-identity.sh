#!/usr/bin/env bash
# Console overlay, Ubuntu all-in-one v0.1.1. Retain the original login until verified.
set -euo pipefail
cd "$(dirname "$0")"
if [[ -f ../MANIFEST.json && -f ../app/TrustForge.dll ]]; then
    scripts=bare-metal
    docs=../docs
else
    scripts=.
    docs=.
fi
[[ $EUID == 0 ]] || { echo "请使用 sudo"; exit 1; }
test -f "$scripts/keycloak/trustforge-web.json"
test -f "$scripts/setup-identity.py"
bash ./upgrade-console.sh
source "$scripts/common.sh"
env_file=/etc/trustforge/trustforge.env
dest=/opt/trustforge/deploy/bare-metal
install -d -m 755 "$dest/keycloak" /opt/trustforge/docs
install -m 644 "$scripts/keycloak/trustforge-web.json" "$dest/keycloak/"
install -m 755 "$scripts/setup-identity.py" "$scripts/connect-dns-sso.py" "$dest/"
install -m 644 "$docs/IDENTITY.md" /opt/trustforge/docs/
tf_setup_console_users 8280 "$env_file"
python3 "$dest/setup-identity.py" "$@"
systemctl restart trustforge
tf_wait_for "单点登录入口" 45 curl -fsS --noproxy '*' --max-time 4 http://127.0.0.1:5000/api/v1/session/sso
echo
tf_ok '请用新浏览器窗口登录，进入统一身份管理。应用侧配置见 /opt/trustforge/docs/IDENTITY.md。'
