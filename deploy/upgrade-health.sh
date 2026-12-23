#!/usr/bin/env bash
# Offline console overlay for installations already running the v0.1.1 renewal update.
set -euo pipefail
cd "$(dirname "$0")"
[[ $EUID == 0 ]] || { echo '请使用 sudo bash'; exit 1; }
if [[ -f ../MANIFEST.json && -f ../app/TrustForge.dll ]]; then
    (cd .. && sha256sum -c --quiet SHA256SUMS)
    scripts=bare-metal
    docs=../docs
else
    sha256sum -c --quiet SHA256SUMS
    scripts=.
    docs=.
fi
[[ -x /opt/trustforge/deploy/bare-metal/recover-login-tls.sh ]] ||
    { echo '请先安装 v0.1.1 的 90 天续期更新'; exit 1; }
exec 8>/run/trustforge-renewal-upgrade.lock
flock -n 8
busy=$(cd / && runuser -u postgres -- psql -XAtq -v ON_ERROR_STOP=1 -d trustforge \
    -c "SELECT count(*) FROM certificate_jobs WHERE finished_at IS NULL AND state <> 'Queued'")
[[ $busy == 0 ]] || { echo '有证书任务正在执行，结束后再升级'; exit 1; }
bash "$scripts/redirect-console.sh"
bash ./upgrade-console.sh
install -m 0755 "$scripts/redirect-console.sh" "$scripts/recover-login-tls.sh" \
    "$scripts/setup-identity.py" "$scripts/enroll-server.py" /opt/trustforge/deploy/bare-metal/
install -m 0644 "$docs/CONSOLE.md" /opt/trustforge/docs/
echo '升级完成，请打开 HTTPS 管理后台，进入「证书健康检查」。'
