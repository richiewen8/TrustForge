#!/usr/bin/env bash
# Fresh two-host installation only.
set -euo pipefail
umask 077
envfile=/etc/default/mailnora
cfg=/etc/mailnora-sso.json
[[ $EUID == 0 && -t 0 && -f $envfile && ! -L $envfile && ! -e $cfg && ! -L $cfg && -s /var/lib/mailnora/CURRENT ]]
if grep -Eq '^[[:space:]]*MAILNORA_(PROVISION_|ADMIN_DOMAIN=|SSO_CONFIG=)' "$envfile"; then
    echo 'Existing integration found. Review settings before changing them.' >&2
    exit 1
fi
curl --noproxy '*' -fsS --max-time 10 https://id.trustforge.internal/realms/trustforge-dev/.well-known/openid-configuration >/dev/null
read -rsp 'Paste MAILNORA_PROVISION_HASH=...: ' digest
echo
[[ $digest =~ ^MAILNORA_PROVISION_HASH=[0-9a-f]{64}$ ]]
backup=$(mktemp /root/mailnora-before-sso.XXXXXXXX)
cp -p "$envfile" "$backup"
echo "Backup $backup"
# shellcheck disable=SC2317 # Called by the EXIT trap.
rollback() {
    cp -p "$backup" "$envfile"
    rm -f "$cfg"
    systemctl restart mailnora
}
trap rollback EXIT
install -o root -g mailnora -m 0640 /dev/null "$cfg"
echo '{"issuer":"https://id.trustforge.internal/realms/trustforge-dev","client_id":"tf-mailnora","auto_bind_verified_email":true}' > "$cfg"
printf '\nMAILNORA_SSO_CONFIG=%s\n%s\nMAILNORA_PROVISION_IP=192.168.77.11\nMAILNORA_ADMIN_DOMAIN=trustforge.internal\n' "$cfg" "$digest" >> "$envfile"
systemctl restart mailnora
for _ in {1..30}; do
    if curl -fsS --max-time 3 --noproxy '*' --resolve mail.trustforge.internal:443:127.0.0.1 https://mail.trustforge.internal/api/sso |
        python3 -c 'import json,sys; d=json.load(sys.stdin); sys.exit(0 if d.get("admin_sso") is True and d.get("client_id")=="tf-mailnora" else 1)'; then
        trap - EXIT
        echo 'Mailnora SSO ready'
        exit 0
    fi
    sleep 1
done
exit 1
