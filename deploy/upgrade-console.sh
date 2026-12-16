#!/usr/bin/env bash
# Offline overlay for the 88744731 all-in-one installation. No schema changes.
set -euo pipefail
cd -- "$(dirname -- "${BASH_SOURCE[0]}")"
if [[ -f ../MANIFEST.json && -f ../app/TrustForge.dll ]]; then
    cd ..
    sha256sum -c --quiet SHA256SUMS
    # shellcheck source=/dev/null
    . ./deploy/bare-metal/common.sh
    payload=app
else
    sha256sum -c --quiet SHA256SUMS
    # shellcheck source=/dev/null
    . ./common.sh
    payload=.
fi
tf_require_root
tf_require_ubuntu_2604
exec 9>/run/trustforge-console-upgrade.lock
flock -n 9 || tf_die "另一个升级正在进行"
app=/opt/trustforge/app
env_file=/etc/trustforge/trustforge.env
state=/var/lib/trustforge/install.json
old=$(readlink -f "$app/current")
[[ $old == "$app/0.1.1-8874473-"* && -f $old/TrustForge.dll ]] || tf_die "仅支持 88744731 的 v0.1.1 安装"
grep -Fq '"packageGitSha": "88744731a530ea87b7aa1e27f8dde169fec64a57"' "$state" || tf_die "应用版本不符"
[[ -s /etc/trustforge/secrets/oidc-credentials.env ]] || tf_die "需要本机 Keycloak"
stamp=$(date -u +%Y%m%d%H%M%S)
new=$app/console-$stamp
backup=$env_file.before-console-$stamp
install -m 0600 "$env_file" "$backup"
tf_log "正在配置本地用户权限"
tf_setup_console_users 8280 "$env_file"
[[ ! -e $new ]] || tf_die "升级目录已存在"
cp -a "$old" "$new"
for file in TrustForge.dll TrustForge.Persistence.dll; do
    install -m 0444 -o root -g root "$payload/$file" "$new/$file"
done
activate() {
    ln -s "$1" "$app/.console-$stamp" || return 1
    mv -Tf "$app/.console-$stamp" "$app/current" || return 1
    systemctl restart trustforge.service
}
ready() {
    curl -fsS --noproxy '*' --max-time 4 http://127.0.0.1:5000/health/ready &&
        curl -fsS --noproxy '*' --max-time 4 http://127.0.0.1:5000/ &&
        curl -fsS --noproxy '*' --max-time 4 http://127.0.0.1:5000/console.js
}
tf_log "正在切换应用，API 和 DNS 将短暂重启"
if ! activate "$new" || ! tf_wait_for "管理后台启动" 40 ready; then
    install -m 0600 "$backup" "$env_file"
    activate "$old" || tf_die "旧版启动失败，请查看 journalctl -u trustforge"
    tf_die "启动检查失败，已切回 $old"
fi
printf '%s\n' "$old" >"$new.previous"
tf_ok "管理后台已启动。旧版保留在 $old，原环境配置保留在 $backup"
