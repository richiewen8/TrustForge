#!/usr/bin/env bash
# Initialize an external Technitium DNS server with an ACME challenge zone,
# a least-privilege zone-scoped API token, and TechnitiumDns__* settings in trustforge.env.
#
# Usage:
#   init-dns.sh --dns-host <hostname> [--dns-port <api-port>] --admin-token <token> \
#               [--acme-zone <zone>] --env-file <path> [--dry-run]

set -euo pipefail

DNS_HOST=
DNS_PORT=5380
RESOLVER_PORT=53
ADMIN_TOKEN=
ACME_ZONE=_acme-challenge
ENV_FILE=
TOKEN_FILE=/etc/trustforge/secrets/dns-api-token
DNS_USER=trustforge-acme
DRY_RUN=0
API_TIMEOUT=10

log() { printf '[init-dns] %s\n' "$*"; }
die() { printf '[init-dns] ERROR: %s\n' "$*" >&2; exit 1; }

usage() {
	cat <<'EOF'
Usage: init-dns.sh [OPTION]...

Initialize an external Technitium DNS server with an ACME challenge zone and
least-privilege API token for TrustForge.

Options:
  --dns-host HOST        Technitium DNS host or IP (required)
  --dns-port PORT        Technitium DNS web API port (default: 5380; 8053/53443 uses HTTPS)
  --resolver-port PORT   DNS query port for propagation checks (default: 53)
  --admin-token TOKEN    Administrator API token for Technitium DNS (required)
  --acme-zone ZONE       ACME challenge zone name (default: _acme-challenge)
  --env-file FILE        Path to trustforge.env to update (required)
  --token-file FILE      Secret file to store the DNS token (default: /etc/trustforge/secrets/dns-api-token)
  --dry-run              Print actions without executing them
  -h, --help             This text
EOF
}

parse_args() {
	[[ $# -gt 0 ]] || { usage >&2; die "init-dns.sh requires arguments"; }
	while [[ $# -gt 0 ]]; do
		case $1 in
			--dns-host)
				[[ $# -ge 2 ]] || die "--dns-host needs a value"
				DNS_HOST=$2
				shift 2
				;;
			--dns-port)
				[[ $# -ge 2 ]] || die "--dns-port needs a value"
				DNS_PORT=$2
				shift 2
				;;
			--resolver-port)
				[[ $# -ge 2 ]] || die "--resolver-port needs a value"
				RESOLVER_PORT=$2
				shift 2
				;;
			--admin-token)
				[[ $# -ge 2 ]] || die "--admin-token needs a value"
				ADMIN_TOKEN=$2
				shift 2
				;;
			--acme-zone)
				[[ $# -ge 2 ]] || die "--acme-zone needs a value"
				ACME_ZONE=$2
				shift 2
				;;
			--env-file)
				[[ $# -ge 2 ]] || die "--env-file needs a value"
				ENV_FILE=$2
				shift 2
				;;
			--token-file)
				[[ $# -ge 2 ]] || die "--token-file needs a value"
				TOKEN_FILE=$2
				shift 2
				;;
			--dry-run)
				DRY_RUN=1
				shift
				;;
			-h|--help)
				usage
				exit 0
				;;
			*)
				die "unknown option: $1"
				;;
		esac
	done

	[[ -n $DNS_HOST ]] || die "--dns-host is required"
	[[ -n $ADMIN_TOKEN ]] || die "--admin-token is required"
	[[ -n $ENV_FILE ]] || die "--env-file is required"
}

base_url() {
	local protocol="http"
	if [[ $DNS_PORT == "8053" || $DNS_PORT == "53443" || $DNS_PORT == "443" ]]; then
		protocol="https"
	fi
	printf '%s://%s:%s' "$protocol" "$DNS_HOST" "$DNS_PORT"
}

tech_api() {
	local path=$1
	shift
	local url resp status
	url="$(base_url)${path}"
	resp=$(curl -fsS -m "$API_TIMEOUT" -G "$url" -H "Authorization: Bearer $ADMIN_TOKEN" "$@") ||
		die "Technitium DNS API request failed: $url"
	status=$(printf '%s' "$resp" | python3 -c 'import json,sys; print(json.load(sys.stdin).get("status",""))')
	if [[ $status != "ok" ]]; then
		die "Technitium DNS API $path returned status '${status}': $resp"
	fi
	printf '%s' "$resp"
}

check_dns_connectivity() {
	local url
	url="$(base_url)"
	log "Checking connectivity to Technitium DNS at $url..."

	if [[ $DRY_RUN -eq 1 ]]; then
		log "[DRY-RUN] Would verify $url/api/zones/list"
		return 0
	fi

	tech_api "/api/zones/list" >/dev/null
	log "Successfully connected to Technitium DNS"
}

create_acme_zone() {
	log "Ensuring ACME challenge zone exists: $ACME_ZONE"

	if [[ $DRY_RUN -eq 1 ]]; then
		log "[DRY-RUN] Would ensure Primary zone exists: $ACME_ZONE"
		return 0
	fi

	local existing
	existing=$(tech_api "/api/zones/list" | python3 -c '
import json, sys
zones = json.load(sys.stdin).get("response", {}).get("zones", [])
print("\n".join(z.get("name", "") for z in zones))
')
	if grep -Fxq "$ACME_ZONE" <<<"$existing"; then
		log "Zone $ACME_ZONE already exists"
		return 0
	fi

	tech_api "/api/zones/create" \
		--data-urlencode "zone=$ACME_ZONE" \
		--data-urlencode "type=Primary" >/dev/null
	log "Successfully created ACME challenge zone: $ACME_ZONE"
}

generate_api_token() {
	log "Creating least-privilege user and API token for zone: $ACME_ZONE..."

	if [[ $DRY_RUN -eq 1 ]]; then
		log "[DRY-RUN] Would create/update $DNS_USER, grant View/Modify/Delete on $ACME_ZONE, and mint token"
		printf '__DRY_RUN_TOKEN__'
		return 0
	fi

	local user_pass user_exists token_name resp token
	user_pass=$(openssl rand -hex 20)
	user_exists=$(tech_api "/api/admin/users/list" | python3 -c '
import json, sys
target = sys.argv[1]
users = json.load(sys.stdin).get("response", {}).get("users", [])
print("yes" if any(u.get("username") == target for u in users) else "no")
' "$DNS_USER")

	if [[ $user_exists == "no" ]]; then
		tech_api "/api/admin/users/create" \
			--data-urlencode "user=$DNS_USER" \
			--data-urlencode "pass=$user_pass" >/dev/null
	else
		tech_api "/api/admin/users/set" \
			--data-urlencode "user=$DNS_USER" \
			--data-urlencode "newPass=$user_pass" >/dev/null
	fi

	tech_api "/api/zones/permissions/set" \
		--data-urlencode "zone=$ACME_ZONE" \
		--data-urlencode "userPermissions=${DNS_USER}|true|true|true" >/dev/null

	token_name="trustforge-acme-$(date +%s)"
	resp=$(curl -fsS -m "$API_TIMEOUT" -G "$(base_url)/api/user/createToken" \
		--data-urlencode "user=$DNS_USER" \
		--data-urlencode "pass=$user_pass" \
		--data-urlencode "tokenName=$token_name") ||
		die "Failed to create API token for $DNS_USER"

	token=$(printf '%s' "$resp" | python3 -c '
import json, sys
data = json.load(sys.stdin)
if data.get("status") != "ok":
    sys.exit(1)
print(data.get("token") or data.get("response", {}).get("token", ""))
') || die "Failed to extract token from Technitium API response"

	[[ -n $token ]] || die "Technitium API returned an empty token"
	log "Successfully generated least-privilege API token"
	printf '%s' "$token"
}

set_env_kv() {
	local file=$1 key=$2 val=$3
	python3 -c '
import os, sys, tempfile
path, key, val = sys.argv[1], sys.argv[2], sys.argv[3]
with open(path, encoding="utf-8") as f:
    lines = f.read().splitlines(keepends=True)
found = False
out = []
for line in lines:
    stripped = line.rstrip("\r\n")
    if stripped and not stripped.startswith("#") and "=" in stripped:
        k, _ = stripped.split("=", 1)
        if k == key:
            out.append(f"{key}={val}\n")
            found = True
            continue
    out.append(line)
if not found:
    if out and not out[-1].endswith("\n"):
        out[-1] += "\n"
    out.append(f"{key}={val}\n")
mode = os.stat(path).st_mode & 0o777
fd, tmp = tempfile.mkstemp(prefix=".tf-env-", dir=os.path.dirname(path) or ".")
try:
    with os.fdopen(fd, "w", encoding="utf-8") as f:
        f.writelines(out)
    os.chmod(tmp, mode)
    os.replace(tmp, path)
finally:
    if os.path.exists(tmp):
        os.unlink(tmp)
' "$file" "$key" "$val"
}

update_env_file() {
	local token=$1 url
	url=$(base_url)

	if [[ $DRY_RUN -eq 1 ]]; then
		log "[DRY-RUN] Would write token to $TOKEN_FILE (0640)"
		log "[DRY-RUN] Would update $ENV_FILE with:"
		log "[DRY-RUN]   TechnitiumDns__BaseUrl=$url"
		log "[DRY-RUN]   TechnitiumDns__ApiTokenSecretRef=secret://file//$TOKEN_FILE"
		log "[DRY-RUN]   TechnitiumDns__AllowedZones__0=$ACME_ZONE"
		log "[DRY-RUN]   TechnitiumDns__ResolverAddress=$DNS_HOST"
		log "[DRY-RUN]   TechnitiumDns__ResolverPort=$RESOLVER_PORT"
		return 0
	fi

	[[ -f $ENV_FILE ]] || die "Environment file not found: $ENV_FILE"

	install -d -m 0750 "$(dirname "$TOKEN_FILE")"
	(umask 077; printf '%s' "$token" >"$TOKEN_FILE")
	chmod 0640 "$TOKEN_FILE"

	cp "$ENV_FILE" "$ENV_FILE.bak"
	set_env_kv "$ENV_FILE" "TechnitiumDns__BaseUrl" "$url"
	set_env_kv "$ENV_FILE" "TechnitiumDns__ApiTokenSecretRef" "secret://file//$TOKEN_FILE"
	set_env_kv "$ENV_FILE" "TechnitiumDns__AllowedZones__0" "$ACME_ZONE"
	set_env_kv "$ENV_FILE" "TechnitiumDns__ResolverAddress" "$DNS_HOST"
	set_env_kv "$ENV_FILE" "TechnitiumDns__ResolverPort" "$RESOLVER_PORT"
	chmod 0640 "$ENV_FILE"

	log "Successfully updated $ENV_FILE (backup saved to $ENV_FILE.bak)"
}

main() {
	parse_args "$@"

	log "Initializing external Technitium DNS for TrustForge ACME DNS-01 challenges"
	log "DNS API: $(base_url)"
	log "ACME Zone: $ACME_ZONE"
	log "Environment File: $ENV_FILE"

	check_dns_connectivity
	create_acme_zone
	local token
	token=$(generate_api_token)
	update_env_file "$token"

	log "Technitium DNS initialization complete"
}

main "$@"
