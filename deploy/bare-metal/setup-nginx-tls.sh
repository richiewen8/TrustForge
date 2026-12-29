#!/usr/bin/env bash
# Configures Nginx HTTPS reverse proxy on the TrustForge host for TrustForge API (and optional
# local Keycloak OIDC), registers the service(s) in TrustForge with auto-renewal enabled,
# and triggers initial ACME DNS-01 certificate issuance.
set -euo pipefail

SCRIPT_DIR=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)
# shellcheck source=/dev/null
. "$SCRIPT_DIR/common.sh"

ENV_FILE=/etc/trustforge/trustforge.env
SECRETS_DIR=/etc/trustforge/secrets
STEP_PATH=/etc/step-ca
API_URL="http://127.0.0.1:5000"
PORTAL=0
PORTAL_ONLY=0
APPLICATIONS=0
API_DOMAIN=""
OIDC_DOMAIN=""
TARGET_HOST="127.0.0.1"
SSH_SECRET_FILE="$SECRETS_DIR/ssh-local.json"
RENEWAL_LEAD_TIME="30.00:00:00"
SKIP_ISSUE=0
PACKAGES_INSTALLED=0

usage() {
    cat <<'EOF'
Usage: setup-nginx-tls.sh --api-domain FQDN [OPTION]...

Configures Nginx as the HTTPS reverse proxy in front of TrustForge API (127.0.0.1:5000) and
optionally local Keycloak OIDC (127.0.0.1:8280), registers the TLS service in TrustForge
with automatic renewal enabled, and issues the first real ACME DNS-01 certificate.

Options:
  --api-domain FQDN            HTTPS domain for TrustForge API (e.g. api.trustforge.internal)
  --oidc-domain FQDN           Optional HTTPS domain for local Keycloak (proxies to 127.0.0.1:8280)
  --portal                     Add the local CA download site
  --applications               Provision the local bilingual SSO portal after HTTPS setup
  --portal-only                Install/update only the local CA site without apt
  --ssh-secret PATH            SSH credential JSON path (default: /etc/trustforge/secrets/ssh-local.json)
  --renewal-lead-time SPAN     .NET TimeSpan strictly less than CA cert lifetime (default: 30.00:00:00)
  --skip-issue                 Configure Nginx + bootstrap cert only; do not register/issue via API yet
  -h, --help                   Show this help
EOF
}

while [[ $# -gt 0 ]]; do
    case $1 in
        --applications) APPLICATIONS=1; shift ;;
        --portal) PORTAL=1; shift ;;
        --portal-only) PORTAL=1; PORTAL_ONLY=1; PACKAGES_INSTALLED=1; shift ;;
        --api-domain) API_DOMAIN=${2:?--api-domain needs a domain}; shift 2 ;;
        --oidc-domain) OIDC_DOMAIN=${2:?--oidc-domain needs a domain}; shift 2 ;;
        --ssh-secret) SSH_SECRET_FILE=${2:?--ssh-secret needs a path}; shift 2 ;;
        --renewal-lead-time) RENEWAL_LEAD_TIME=${2:?--renewal-lead-time needs a TimeSpan}; shift 2 ;;
        --skip-issue) SKIP_ISSUE=1; shift ;;
        --packages-installed) PACKAGES_INSTALLED=1; shift ;;
        -h|--help) usage; exit 0 ;;
        *) usage >&2; tf_die "unknown option: $1" ;;
    esac
done

mint_bootstrap_cert() {
    local name=$1 domain=$2
    local base="/etc/nginx/trustforge/${name}"
    local boot="${base}/bootstrap"
    local current="${base}/current"

    if [[ -L $current && -s $current/chain.pem && -s $current/private-key.pem ]]; then
        tf_ok "existing TLS symlink $current preserved"
        return 0
    fi

    install -d -m 0755 -o root -g root "$base" "$boot"
    if [[ -f $STEP_PATH/certs/root_ca.crt ]] && command -v step >/dev/null 2>&1 && [[ -r $STEP_PATH/password.txt ]]; then
        local ca_port=9000
        if [[ -f $STEP_PATH/config/ca.json ]]; then
            ca_port=$(python3 -c 'import json,sys; addr=json.load(open(sys.argv[1])).get("address",":9000"); print(addr.split(":")[-1])' "$STEP_PATH/config/ca.json" || echo 9000)
        fi
        STEPPATH="$STEP_PATH" step ca certificate "$domain" \
            "$boot/chain.pem" "$boot/private-key.pem" \
            --ca-url "https://127.0.0.1:${ca_port}" \
            --root "$STEP_PATH/certs/root_ca.crt" \
            --provisioner "admin" \
            --provisioner-password-file "$STEP_PATH/password.txt" \
            --force >/dev/null
        cp "$boot/chain.pem" "$boot/certificate.pem"
    else
        openssl req -x509 -newkey rsa:2048 -nodes -days 7 \
            -keyout "$boot/private-key.pem" -out "$boot/certificate.pem" \
            -subj "/CN=${domain}" -addext "subjectAltName=DNS:${domain}" >/dev/null 2>&1
        cp "$boot/certificate.pem" "$boot/chain.pem"
    fi

    chown root:www-data "$boot/certificate.pem" "$boot/chain.pem" "$boot/private-key.pem"
    chmod 0644 "$boot/certificate.pem" "$boot/chain.pem"
    chmod 0600 "$boot/private-key.pem"
    ln -sfn "$boot" "$current"
    tf_ok "prepared bootstrap symlink $current -> $boot for $domain"
}

write_nginx_site() {
    local name=$1 domain=$2 upstream=$3
    cat >/etc/nginx/sites-available/trustforge-"${name}".conf <<EOF
server {
    listen 80;
    listen [::]:80;
    server_name ${domain};
    return 308 https://${domain}\$request_uri;
}

server {
    listen 443 ssl;
    listen [::]:443 ssl;
    http2 on;
    server_name ${domain};

    ssl_certificate     /etc/nginx/trustforge/${name}/current/chain.pem;
    ssl_certificate_key /etc/nginx/trustforge/${name}/current/private-key.pem;
    ssl_protocols       TLSv1.2 TLSv1.3;

    location / {
        proxy_pass ${upstream};
        proxy_http_version 1.1;
        proxy_set_header Host \$host;
        proxy_set_header X-Real-IP \$remote_addr;
        proxy_set_header X-Forwarded-For \$proxy_add_x_forwarded_for;
        proxy_set_header X-Forwarded-Proto https;
        proxy_set_header X-Forwarded-Host \$host;
        proxy_set_header X-Forwarded-Port 443;
    }
}
EOF
    ln -sfn "/etc/nginx/sites-available/trustforge-${name}.conf" "/etc/nginx/sites-enabled/trustforge-${name}.conf"
}

write_ca_site() {
    local domain=$1 site=/etc/nginx/sites-available/trustforge-ca.conf
    cat >"$site" <<EOF
server {
    listen 80;
    listen [::]:80;
    server_name $domain;
    return 308 https://$domain\$request_uri;
}
server {
    listen 443 ssl;
    listen [::]:443 ssl;
    server_name $domain;
    ssl_certificate /etc/nginx/trustforge/ca/current/chain.pem;
    ssl_certificate_key /etc/nginx/trustforge/ca/current/private-key.pem;
    ssl_protocols TLSv1.2 TLSv1.3;
    root /var/www/trustforge-ca;
    add_header Content-Security-Policy "default-src 'none'; style-src 'unsafe-inline'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'" always;
    add_header X-Content-Type-Options nosniff always;
    add_header Cache-Control no-store always;
    location = / { try_files /index.html =404; }
    location ~ ^/(root[.]cer|root[.]crt|intermediate[.]crt)$ {
        types { }
        default_type application/octet-stream;
        try_files \$uri =404;
    }
    location / { return 404; }
}
EOF
    ln -sfn "$site" /etc/nginx/sites-enabled/trustforge-ca.conf
}

register_health_action() {
    local action_id=$1 sni=$2
    python3 -c '
import json, sys
path = "/etc/trustforge/actions.json"
data = json.load(open(path, encoding="utf-8"))
data[sys.argv[1]] = ["/usr/local/libexec/trustforge/check-tls", "{service_id}", "443", sys.argv[2]]
with open(path, "w", encoding="utf-8") as f:
    json.dump(data, f, indent=2)
    f.write("\n")
' "$action_id" "$sni"
    chmod 0600 /etc/trustforge/actions.json
}

get_oidc_token() {
    local oidc_cred="$SECRETS_DIR/oidc-credentials.env"
    [[ -r $oidc_cred ]] || tf_die "OIDC credentials file $oidc_cred not found; obtain a token from your OIDC provider or run setup-oidc.sh"
    local auth_url dev_user dev_pass token_endpoint
    auth_url=$(tf_env_get "$ENV_FILE" "Authentication__Authority")
    # The bundled realm accepts the original email even after an operator rename.
    dev_user=$(tf_env_get "$oidc_cred" "TF_OIDC_DEV_EMAIL" || true)
    if [[ -z $dev_user ]]; then dev_user=$(tf_env_get "$oidc_cred" "TF_OIDC_DEV_USERNAME"); fi
    dev_pass=$(tf_env_get "$oidc_cred" "TF_OIDC_DEV_PASSWORD")

    tf_wait_for "OIDC discovery at $auth_url" 30 curl -fsS --max-time 5 "${auth_url}/.well-known/openid-configuration" ||
        tf_die "OIDC discovery unreachable at ${auth_url}/.well-known/openid-configuration"
    token_endpoint=$(curl -fsS --max-time 10 "${auth_url}/.well-known/openid-configuration" | tf_json_get token_endpoint)
    curl -fsS -X POST "$token_endpoint" \
        -d grant_type=password -d client_id=trustforge-cli \
        --data-urlencode "username=$dev_user" --data-urlencode "password=$dev_pass" | tf_json_get access_token
}

register_and_issue() {
    local name=$1 domain=$2 health_id=$3 access_token=$4 fingerprint=$5
    local cert_path="/etc/nginx/trustforge/${name}/current/certificate.pem"
    local chain_path="/etc/nginx/trustforge/${name}/current/chain.pem"
    local key_path="/etc/nginx/trustforge/${name}/current/private-key.pem"

    local service_id
    service_id=""
    if [[ $TARGET_HOST == 127.0.0.1 ]]; then
        service_id=$(curl -fsS "${API_URL}/api/v1/console" -H "Authorization: Bearer $access_token" |
            python3 -c '
import json,sys,uuid
rows = [s for s in json.load(sys.stdin)["inventory"]["services"]
        if s["host"] == "127.0.0.1" and (s["chainPath"] == sys.argv[2] or s["healthCheckId"] == "nginx-health-"+sys.argv[3])]
if rows:
    s, = rows
    if (s["sans"] != [sys.argv[1]] or s["host"] != "127.0.0.1" or s["chainPath"] != sys.argv[2]
            or s["healthCheckId"] != "nginx-health-"+sys.argv[3] or s["reloadActionId"] != "nginx-reload"):
        sys.exit("nginx service conflicts with an existing service")
    print(uuid.UUID(s["id"]))
' "$domain" "$chain_path" "$name")
        if [[ -n $service_id && -s /etc/trustforge/services/${service_id//-/}.json &&
              -L /etc/nginx/trustforge/$name/current &&
              $(readlink -f "/etc/nginx/trustforge/$name/current") != /etc/nginx/trustforge/"$name"/bootstrap ]]; then
            tf_ok "existing managed nginx-$name preserved"
            return
        fi
    fi
    if [[ -z $service_id ]]; then
    service_id=$(curl -fsS -X POST "${API_URL}/api/v1/services" \
        -H "Authorization: Bearer $access_token" \
        -H "Content-Type: application/json" -d @- <<EOF | tf_json_get id
{
  "name": "nginx-${name}",
  "environment": "production",
  "owner": "platform-team",
  "host": "${TARGET_HOST}",
  "port": 22,
  "hostKeyFingerprint": "${fingerprint}",
  "sshCredentialRef": "secret://file//${SSH_SECRET_FILE}",
  "profileId": "11111111-1111-1111-1111-111111111111",
  "sans": ["${domain}"],
  "certificatePath": "${cert_path}",
  "chainPath": "${chain_path}",
  "privateKeyPath": "${key_path}",
  "fileOwner": "root",
  "fileGroup": "www-data",
  "fileMode": "0600",
  "remoteHelperId": "trustforge-certctl-v1",
  "reloadActionId": "nginx-reload",
  "healthCheckId": "${health_id}",
  "renewalEnabled": true,
  "renewalLeadTime": "${RENEWAL_LEAD_TIME}"
}
EOF
)

    fi
    local guid_nodash
    guid_nodash=$(printf '%s' "$service_id" | tr -d '-')
    install -d -m 0700 -o root -g root /etc/trustforge/services
    (
        umask 077
        cat >"/etc/trustforge/services/${guid_nodash}.json" <<EOF
{
  "certificatePath": "${cert_path}",
  "chainPath": "${chain_path}",
  "privateKeyPath": "${key_path}",
  "fileOwner": "root",
  "fileGroup": "www-data",
  "fileMode": "0600",
  "remoteHelperId": "trustforge-certctl-v1",
  "reloadActionId": "nginx-reload",
  "healthCheckId": "${health_id}"
}
EOF
    )
    tf_ok "registered service nginx-${name} ($service_id)"

    local job_id state="" i
    job_id=$(curl -fsS -X POST "${API_URL}/api/v1/services/${service_id}/certificate-jobs" \
        -H "Authorization: Bearer $access_token" \
        -H "Idempotency-Key: bootstrap-${name}-$(date +%s)" | tf_json_get id)
    tf_log "issuing ACME DNS-01 certificate for $domain (job: $job_id)"

    for ((i = 1; i <= 90; i++)); do
        state=$(curl -fsS "${API_URL}/api/v1/certificate-jobs/${job_id}" \
            -H "Authorization: Bearer $access_token" | tf_json_get state)
        case "$state" in
            Succeeded) break ;;
            Failed|FailedRolledBack|RollbackFailed|Cancelled)
                curl -fsS "${API_URL}/api/v1/certificate-jobs/${job_id}" \
                    -H "Authorization: Bearer $access_token" >&2 || true
                tf_die "certificate job $job_id for $domain ended in $state"
                ;;
        esac
        sleep 2
    done
    [[ $state == "Succeeded" ]] || tf_die "timed out waiting for certificate job $job_id (last state: $state)"
    tf_ok "issued and deployed certificate for https://${domain} (auto-renewal enabled, leadTime=${RENEWAL_LEAD_TIME})"
}

setup_dns_console() {
    local fingerprint=$1 api=$2 host=$3 network token backup address result
    local site=/etc/nginx/sites-available/trustforge-dns.conf
    local link=/etc/nginx/sites-enabled/trustforge-dns.conf
    [[ $host =~ ^dns\.[a-z0-9.-]+$ && ! -L $site ]] || tf_die "invalid DNS host or site"
    if [[ -e $site ]] && ! grep -Fxq '# TrustForge native DNS console' "$site"; then
        tf_die "检测到自定义 DNS 站点，未覆盖"
    fi
    if [[ -e $link || -L $link ]]; then
        [[ $site -ef $link && -L $link ]] || tf_die "DNS site conflict"
    elif nginx -T 2>/dev/null | awk -v host="$host" '$1=="server_name" {for(i=2;i<=NF;i++){sub(/;$/,"",$i);if($i==host) found=1}} END{exit !found}'; then
        tf_die "DNS 域名已绑定其他 Nginx 站点，未覆盖"
    fi
    local saved=""
    if [[ -f $site ]]; then saved=$(awk '$2=="management-cidr"{print $3;exit}' "$site"); fi
    result=$(TF_DNS_ADMIN_CIDR=${TF_DNS_ADMIN_CIDR:-$saved} python3 -B "$SCRIPT_DIR/connect-dns-sso.py" --prepare "$api" "$host")
    read -r network address <<<"$result"
    [[ $address =~ ^[0-9.]+$ ]] || tf_die "invalid DNS host address"
    [[ $network =~ ^[0-9.]+/[0-9]+$ ]] || tf_die "invalid DNS management subnet"
    mint_bootstrap_cert dns "$host"
    register_health_action nginx-health-dns "$host"
    backup=$(mktemp -d /root/trustforge-dns.XXXXXXXX)
    if [[ -f $site ]]; then cp -p "$site" "$backup/site"; fi
    tf_log "DNS 管理网段 $network，站点备份 $backup"
    cat >"$site" <<EOF
# TrustForge native DNS console
# management-cidr $network
server {
    listen 80;
    listen [::]:80;
    server_name $host;
    return 308 https://$host\$request_uri;
}
server {
    listen 443 ssl;
    listen [::]:443 ssl;
    server_name $host;
    ssl_certificate /etc/nginx/trustforge/dns/current/chain.pem;
    ssl_certificate_key /etc/nginx/trustforge/dns/current/private-key.pem;
    ssl_protocols TLSv1.2 TLSv1.3;
    add_header Referrer-Policy no-referrer always;
    add_header X-Frame-Options SAMEORIGIN always;
    location / {
        allow 127.0.0.1;
        allow ::1;
        allow $address;
        allow $network;
        deny all;
        proxy_pass http://127.0.0.1:5380;
        proxy_cookie_flags token secure samesite=lax;
        proxy_set_header Host $host;
        proxy_set_header X-Forwarded-Host $host;
        proxy_set_header X-Forwarded-Proto https;
        proxy_set_header X-Forwarded-For \$remote_addr;
        proxy_set_header X-Real-IP \$remote_addr;
        proxy_set_header X-Forwarded-Prefix "";
        proxy_set_header Forwarded "";
    }
}
EOF
    ln -sfn "$site" "$link"
    if ! nginx -t || ! systemctl reload nginx; then
        if [[ -f $backup/site ]]; then cp -p "$backup/site" "$site"; else unlink "$link"; fi
        tf_die "DNS nginx configuration failed"
    fi
    token=$(get_oidc_token)
    register_and_issue dns "$host" nginx-health-dns "$token" "$fingerprint"
    python3 -B "$SCRIPT_DIR/connect-dns-sso.py" TF-DNS-Readers
    tf_ok "Technitium DNS https://$host/  SSO https://$host/sso/login"
}

setup_applications() {
    local fingerprint=$1 api login ca host token backup site oidc
    site=/etc/nginx/sites-available/trustforge-portal.conf
    oidc=/etc/nginx/sites-available/trustforge-oidc.conf
    [[ ! -L $site && ! -L $oidc && ! -L /var/www/trustforge-portal &&
       $oidc -ef /etc/nginx/sites-enabled/trustforge-oidc.conf ]] || tf_die "请检查 Nginx 站点路径"
    if [[ -e $site ]] && ! grep -Fq '# TrustForge application portal' "$site"; then
        tf_die "existing custom portal site"
    fi
    api=$(awk '$1=="server_name"{sub(/;$/,"",$2); print $2; exit}' /etc/nginx/sites-enabled/trustforge-api.conf)
    login=$(awk '$1=="server_name"{sub(/;$/,"",$2); print $2; exit}' "$oidc")
    ca=$(awk '$1=="server_name"{sub(/;$/,"",$2); print $2; exit}' /etc/nginx/sites-enabled/trustforge-ca.conf)
    install -d -m 0755 /var/www/trustforge-portal
    host=$(python3 -B "$SCRIPT_DIR/portal/setup.py" "$api" "$ca" "$login")
    [[ $host =~ ^portal\.[a-z0-9.-]+$ ]] || tf_die "invalid portal domain"
    mint_bootstrap_cert portal "$host"
    register_health_action nginx-health-portal "$host"
    backup=$(mktemp -d /root/trustforge-portal.XXXXXXXX)
    cp -p "$oidc" "$backup/oidc"
    if [[ -f $site ]]; then cp -p "$site" "$backup/portal"; fi
    tf_log "Nginx backup $backup"
    cat >"$site" <<EOF
# TrustForge application portal
server {
    listen 80;
    listen [::]:80;
    server_name $host;
    return 308 https://$host\$request_uri;
}
server {
    listen 443 ssl;
    listen [::]:443 ssl;
    server_name $host;
    ssl_certificate /etc/nginx/trustforge/portal/current/chain.pem;
    ssl_certificate_key /etc/nginx/trustforge/portal/current/private-key.pem;
    ssl_protocols TLSv1.2 TLSv1.3;
    root /var/www/trustforge-portal;
    add_header Content-Security-Policy "default-src 'none'; script-src 'self'; style-src 'self'; img-src 'self'; connect-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'self'" always;
    add_header Referrer-Policy no-referrer always;
    add_header Cache-Control no-store always;
    add_header X-Content-Type-Options nosniff always;
    location = / { try_files /index.html =404; }
    location ~ ^/(portal[.](js|css)|config[.]json)$ { try_files \$uri =404; }
    location = /api/v1/session { return 404; }
    location ~ ^/(console[.](css|js)$|favicon[.]ico$|api/v1/) {
        proxy_pass http://127.0.0.1:5000;
        proxy_set_header Host \$host;
        proxy_set_header X-Forwarded-Proto https;
        proxy_set_header X-Real-IP \$remote_addr;
    }
    location / { return 404; }
}
EOF
    ln -sfn "$site" /etc/nginx/sites-enabled/trustforge-portal.conf
    if ! nginx -t || ! systemctl reload nginx; then
        if [[ -f $backup/portal ]]; then cp -p "$backup/portal" "$site"
        else unlink /etc/nginx/sites-enabled/trustforge-portal.conf; fi
        tf_die "portal nginx configuration failed"
    fi
    token=$(get_oidc_token)
    register_and_issue portal "$host" nginx-health-portal "$token" "$fingerprint"
    curl --noproxy '*' -fsS --max-time 10 --cacert "$SECRETS_DIR/root_ca.crt" "https://$host/" |
        cmp - /var/www/trustforge-portal/index.html
    if ! grep -Fq "location = / { return 302 https://$host/; }" "$oidc"; then
        grep -Eq '^[[:space:]]*location / \{' "$oidc" || tf_die "请检查登录站点配置"
        sed -i "/^[[:space:]]*location \/ {/i\    location = / { return 302 https://$host/; }" "$oidc"
        if ! nginx -t || ! systemctl reload nginx; then
            cp -p "$backup/oidc" "$oidc"
            tf_die "login redirect failed"
        fi
    fi
    local api_site=/etc/nginx/sites-available/trustforge-api.conf
    [[ -f $api_site && ! -L $api_site && $api_site -ef /etc/nginx/sites-enabled/trustforge-api.conf ]] ||
        tf_die "请检查 API 站点路径"
    if ! grep -Fq '# TrustForge workspace entry' "$api_site"; then
        grep -Eq '^[[:space:]]*location / \{' "$api_site" || tf_die "请检查 API 站点代理配置"
        cp -p "$api_site" "$backup/api"
        sed -i "/^[[:space:]]*location \\/ {/i\    # TrustForge workspace entry\n    location = / { return 302 https://$host/; }\n    location = /emergency { proxy_pass http://127.0.0.1:5000/; }" "$api_site"
        if ! nginx -t || ! systemctl reload nginx; then
            cp -p "$backup/api" "$api_site"
            tf_die "API 入口切换失败"
        fi
    fi
    tf_ok "统一工作台 https://$host/  应急管理 https://$api/emergency"
    setup_dns_console "$fingerprint" "$api" "dns.${host#portal.}"
}

main() {
    tf_require_root
    tf_require_ubuntu_2604
    [[ -n $API_DOMAIN || $PORTAL_ONLY == 1 ]] || tf_die "--api-domain is required"

    export DEBIAN_FRONTEND=noninteractive
    if [[ $PACKAGES_INSTALLED == 0 ]]; then
        apt-get -qq update
        apt-get -qq -y --no-install-recommends install nginx openssl curl python3
    fi

    if [[ ! -x /usr/local/sbin/trustforge-certctl ]]; then
        "$SCRIPT_DIR/install-target-helper.sh" --local --control-plane-secret "$(basename "$SSH_SECRET_FILE")"
    fi

    local ca_domain=""
    if [[ $PORTAL == 1 ]]; then
        [[ ! -L /var/www/trustforge-ca && ! -L /etc/nginx/sites-available/trustforge-ca.conf ]] ||
            tf_die "unexpected CA site symlink"
        install -d -m 0755 -o root -g root /var/www/trustforge-ca
        ca_domain=$(python3 "$SCRIPT_DIR/ca-portal.py" "$(tf_env_get "$ENV_FILE" SmallstepAcme__DirectoryUrl)")
        mint_bootstrap_cert ca "$ca_domain"
        register_health_action nginx-health-ca "$ca_domain"
        write_ca_site "$ca_domain"
        bash "$SCRIPT_DIR/enable-ca-http.sh" --prepare
    fi
    if [[ $PORTAL_ONLY == 0 ]]; then
    mint_bootstrap_cert "api" "$API_DOMAIN"
    write_nginx_site "api" "$API_DOMAIN" "http://127.0.0.1:5000"
    register_health_action "nginx-health-api" "$API_DOMAIN"

    if [[ -n $OIDC_DOMAIN ]]; then
        mint_bootstrap_cert "oidc" "$OIDC_DOMAIN"
        write_nginx_site "oidc" "$OIDC_DOMAIN" "http://127.0.0.1:8280"
        register_health_action "nginx-health-oidc" "$OIDC_DOMAIN"
    fi

    fi
    nginx -t >/dev/null
    systemctl enable --now nginx
    systemctl reload nginx
    tf_ok "Nginx HTTPS reverse proxy running"

    if [[ $SKIP_ISSUE -eq 1 ]]; then
        tf_log "--skip-issue set; Nginx is serving bootstrap certificates."
        return 0
    fi

    local access_token fingerprint
    access_token=""
    if [[ $PORTAL_ONLY == 0 ]]; then access_token=$(get_oidc_token); fi
    fingerprint=$(ssh-keygen -lf /etc/ssh/ssh_host_ed25519_key.pub | awk '{print $2}')

    if [[ -n $OIDC_DOMAIN && $PORTAL_ONLY == 0 ]]; then
        register_and_issue "oidc" "$OIDC_DOMAIN" "nginx-health-oidc" "$access_token" "$fingerprint"
    fi
    if [[ $PORTAL_ONLY == 0 ]]; then
        register_and_issue "api" "$API_DOMAIN" "nginx-health-api" "$access_token" "$fingerprint"
    fi
    if [[ $PORTAL == 1 ]]; then
        access_token=$(get_oidc_token)
        register_and_issue ca "$ca_domain" nginx-health-ca "$access_token" "$fingerprint"
        curl --noproxy '*' --max-time 10 -fsS --cacert "$SECRETS_DIR/root_ca.crt" \
            "https://$ca_domain/root.cer" | cmp - /var/www/trustforge-ca/root.cer
        tf_ok "CA portal https://$ca_domain/"
    fi
    if [[ $APPLICATIONS == 1 ]]; then setup_applications "$fingerprint"; fi
}

main
