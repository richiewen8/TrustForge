#!/usr/bin/env bash
# Upgrade only the existing TrustForge virtual hosts. Keep other port 80 sites intact.
set -euo pipefail
[[ $EUID == 0 ]] || { echo '请使用 sudo'; exit 1; }
nginx -t
backup=$(mktemp -d /root/trustforge-redirect.XXXXXXXX)
echo "Nginx 备份目录 $backup"
sites=/etc/nginx/sites-available
changed=()
rollback() {
    trap - EXIT
    for file in "${changed[@]}"; do cp -p "$backup/$file" "$sites/$file"; done
    nginx -t && systemctl reload nginx
    echo '跳转检查失败，已尝试恢复原配置，请查看上方错误。' >&2
    exit 1
}
trap rollback EXIT
for site in api oidc; do
    file=trustforge-$site.conf
    conf=$sites/$file
    enabled=/etc/nginx/sites-enabled/$file
    if [[ $site == oidc && ! -f $enabled ]]; then continue; fi
    [[ -f $conf && ! -L $conf && $conf -ef $enabled ]] || { echo "请核对 $enabled"; exit 1; }
    domain=$(awk '$1=="server_name" {sub(/;$/, "", $2); print $2; exit}' "$conf")
    [[ $domain =~ ^[a-zA-Z0-9.-]+$ && $domain == *.* ]] || { echo "请核对 $conf 的域名"; exit 1; }
    if ! grep -Eq '^[[:space:]]*listen[[:space:]]+([^;[:space:]]*:)?80([;[:space:]])' "$conf"; then
        cp -p "$conf" "$backup/$file"
        changed+=("$file")
        {
            cat <<EOF
server {
    listen 80;
    listen [::]:80;
    server_name ${domain};
    return 308 https://${domain}\$request_uri;
}

EOF
            cat "$backup/$file"
        } > "$conf"
    fi
    echo "$domain" >> "$backup/domains"
done
nginx -t
systemctl reload nginx
while read -r domain; do
    target="https://$domain/health/ready?check=1"
    for attempt in {1..10}; do
        response=$(curl --noproxy '*' --max-time 4 --resolve "$domain:80:127.0.0.1" -sS -o /dev/null \
            -w '%{http_code} %{redirect_url}' "http://$domain/health/ready?check=1" || true)
        if [[ $response == "308 $target" || $response == "301 $target" ]]; then break; fi
        if (( attempt == 10 )); then echo "$domain 跳转未生效"; exit 1; fi
        sleep 1
    done
    echo "$response"
done < "$backup/domains"
trap - EXIT
