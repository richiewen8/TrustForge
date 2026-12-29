#!/usr/bin/env bash
# Offline console overlay for v0.1.1 all-in-one installations. Apply additive database migrations before activation.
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
[[ $old == "$app/"* && -f $old/TrustForge.dll ]] || tf_die "当前应用目录不符"
grep -Eq '"packageVersion": "(0[.]1[.][12345]|0[.]2[.][01]|0[.]3[.][012345])"' "$state" || tf_die "仅支持 v0.1.1 至 v0.1.5、v0.2.x 或 v0.3.x 安装包"
if [[ $old == "$app/0.1.1-8874473-"* ]]; then
    setup_users=1
else
    setup_users=0
    curl -fsS --noproxy '*' --max-time 5 http://127.0.0.1:5000/console.js >/dev/null ||
        tf_die "未检测到运行中的中文管理后台，停止升级"
fi
[[ -s /etc/trustforge/secrets/oidc-credentials.env ]] || tf_die "需要本机 Keycloak"
stamp=$(date -u +%Y%m%d%H%M%S)
new=$app/console-$stamp
backup=$env_file.before-console-$stamp
install -m 0600 "$env_file" "$backup"
if [[ $setup_users == 1 ]]; then
    tf_log "正在配置本地用户权限"
    tf_setup_console_users 8280 "$env_file"
fi
[[ ! -e $new ]] || tf_die "升级目录已存在"
[[ ! -L /var/lib/trustforge/mailboxes ]] || tf_die "邮箱数据目录不能是符号链接"
install -d -o trustforge -g trustforge -m 0700 /var/lib/trustforge/mailboxes
cp -a "$old" "$new"
if [[ $payload == app ]]; then
    # Keep existing user-defined www/json/*-custom.json files in the staged copy.
    for file in DnsServerCore.dll www/index.html www/js/{common,main,dnsclient,auth,trustforge,trustforge-i18n}.js \
                www/css/trustforge.css www/img/trustforge.svg; do
        install -m 0444 -o root -g root "$payload/$file" "$new/$file"
    done
fi
for file in TrustForge.dll TrustForge.Persistence.dll; do
    install -m 0444 -o root -g root "$payload/$file" "$new/$file"
done
# trustforge.service applies additive migrations through ExecStartPre.
activate() {
    ln -s "$1" "$app/.console-$stamp" || return 1
    mv -Tf "$app/.console-$stamp" "$app/current" || return 1
    systemctl restart trustforge.service
}
ready() {
    curl -fsS --noproxy '*' --max-time 4 http://127.0.0.1:5000/health/ready &&
        curl -fsS --noproxy '*' --max-time 4 http://127.0.0.1:5000/ &&
        curl -fsS --noproxy '*' --max-time 4 http://127.0.0.1:5000/console.js | grep -F 'admin/https-check' >/dev/null
}
tf_log "正在切换应用，API 和 DNS 将短暂重启"
if ! activate "$new" || ! tf_wait_for "管理后台启动" 40 ready; then
    install -m 0600 "$backup" "$env_file"
    activate "$old" || tf_die "旧版启动失败，请查看 journalctl -u trustforge"
    tf_die "启动检查失败，已切回 $old"
fi
printf '%s\n' "$old" >"$new.previous"
portal=/var/www/trustforge-portal/portal.js
if [[ $payload == app && -f $portal && -f deploy/bare-metal/portal/portal.js ]]; then
    install -m 0600 "$portal" "$new.previous-portal.js"
    staged=$(mktemp "$portal.XXXXXXXX")
    install -m 0644 deploy/bare-metal/portal/portal.js "$staged"
    mv -fT "$staged" "$portal"
    tf_ok "工作台已更新，旧页面备份在 $new.previous-portal.js"
fi
tf_ok "管理后台已启动。旧版保留在 $old，原环境配置保留在 $backup"
