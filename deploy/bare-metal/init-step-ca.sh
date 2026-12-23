#!/usr/bin/env bash
# Optional: Deploy step-ca (private CA) locally for TrustForge ACME
#
# Usage:
#   init-step-ca.sh --ca-domain <domain> --ca-password <password> [--dry-run]

set -euo pipefail

CA_DOMAIN=
CA_PORT=9000
CA_PASSWORD=
CA_ADMIN_EMAIL=
STEP_CA_VERSION=0.30.2
STEP_CA_DIR=/etc/step-ca
STEP_CA_CONFIG=$STEP_CA_DIR/config
DRY_RUN=0

log() { printf '[init-step-ca] %s\n' "$*"; }
die() { printf '[init-step-ca] ERROR: %s\n' "$*" >&2; exit 1; }
warn() { printf '[init-step-ca] WARNING: %s\n' "$*" >&2; }

usage() {
	cat <<'EOF'
Usage: init-step-ca.sh [OPTION]...

Deploy and configure step-ca (smallstep private CA) for TrustForge ACME.

Options:
  --ca-domain DOMAIN     CA domain name (required)
  --ca-port PORT         CA API port (default: 9000)
  --ca-password PWD      CA root password for securing keys (required)
  --ca-admin-email EMAIL Admin email for CA notifications (default: admin@domain)
  --dry-run              Print actions without executing them
  -h, --help             This text
EOF
}

parse_args() {
	[[ $# -gt 0 ]] || { usage >&2; die "init-step-ca.sh requires arguments"; }
	while [[ $# -gt 0 ]]; do
		case $1 in
			--ca-domain)
				[[ $# -ge 2 ]] || die "--ca-domain needs a value"
				CA_DOMAIN=$2
				shift 2
				;;
			--ca-port)
				[[ $# -ge 2 ]] || die "--ca-port needs a value"
				CA_PORT=$2
				shift 2
				;;
			--ca-password)
				[[ $# -ge 2 ]] || die "--ca-password needs a value"
				CA_PASSWORD=$2
				shift 2
				;;
			--ca-admin-email)
				[[ $# -ge 2 ]] || die "--ca-admin-email needs a value"
				CA_ADMIN_EMAIL=$2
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

	[[ -n $CA_DOMAIN ]] || die "--ca-domain is required"
	[[ -n $CA_PASSWORD ]] || die "--ca-password is required"

	if [[ -z $CA_ADMIN_EMAIL ]]; then
		CA_ADMIN_EMAIL="admin@${CA_DOMAIN}"
	fi
}

install_step_ca() {
	log "Installing step-cli and step-ca..."

	if [[ $DRY_RUN -eq 1 ]]; then
		log "[DRY-RUN] Would install step-cli and step-ca (v${STEP_CA_VERSION})"
		return 0
	fi

	if command -v step-ca >/dev/null 2>&1 && command -v step >/dev/null 2>&1; then
		log "step and step-ca are already installed"
		return 0
	fi

	local os arch tmp_dir
	os=$(uname -s | tr '[:upper:]' '[:lower:]')
	arch=$(uname -m)
	case $arch in
		x86_64) arch=amd64 ;;
		aarch64) arch=arm64 ;;
	esac

	tmp_dir=$(mktemp -d)
	# shellcheck disable=SC2064
	trap "rm -rf '$tmp_dir'" RETURN

	if ! command -v step >/dev/null 2>&1; then
		local cli_url="https://github.com/smallstep/cli/releases/download/v${STEP_CA_VERSION}/step_${os}_${STEP_CA_VERSION}_${arch}.tar.gz"
		curl -fsSL -o "$tmp_dir/step.tar.gz" "$cli_url" || die "Failed to download step CLI"
		tar -xzf "$tmp_dir/step.tar.gz" -C "$tmp_dir"
		sudo install -o root -g root -m 0755 "$tmp_dir/step_${STEP_CA_VERSION}/bin/step" /usr/local/bin/step
	fi

	if ! command -v step-ca >/dev/null 2>&1; then
		local ca_url="https://github.com/smallstep/certificates/releases/download/v${STEP_CA_VERSION}/step-ca_${os}_${STEP_CA_VERSION}_${arch}.tar.gz"
		curl -fsSL -o "$tmp_dir/step-ca.tar.gz" "$ca_url" || die "Failed to download step-ca"
		tar -xzf "$tmp_dir/step-ca.tar.gz" -C "$tmp_dir"
		sudo install -o root -g root -m 0755 "$tmp_dir/step-ca_${STEP_CA_VERSION}/bin/step-ca" /usr/local/bin/step-ca
	fi

	log "step-cli and step-ca installed successfully"
}

initialize_pki() {
	log "Initializing step-ca PKI at $STEP_CA_DIR..."

	if [[ $DRY_RUN -eq 1 ]]; then
		log "[DRY-RUN] Would initialize PKI at $STEP_CA_DIR and enable ACME + CRL"
		return 0
	fi

	if [[ -f "$STEP_CA_CONFIG/ca.json" ]]; then
		log "PKI already initialized"
		return 0
	fi

	sudo useradd --system --user-group --home-dir "$STEP_CA_DIR" --shell /usr/sbin/nologin step-ca 2>/dev/null || true
	sudo install -d -o step-ca -g step-ca -m 0750 "$STEP_CA_DIR"

	local pw_file="$STEP_CA_DIR/password.txt"
	printf '%s\n' "$CA_PASSWORD" | sudo tee "$pw_file" >/dev/null
	sudo chown step-ca:step-ca "$pw_file"
	sudo chmod 0400 "$pw_file"

	sudo -u step-ca STEPPATH="$STEP_CA_DIR" step ca init \
		--name="TrustForge CA" \
		--dns="$CA_DOMAIN,localhost,127.0.0.1" \
		--address=":$CA_PORT" \
		--provisioner="$CA_ADMIN_EMAIL" \
		--password-file="$pw_file" \
		--deployment-type="standalone" >/dev/null ||
		die "Failed to initialize step-ca PKI"

	log "PKI initialized successfully"
}

configure_acme() {
	log "Configuring ACME provisioner and CRL in ca.json..."

	if [[ $DRY_RUN -eq 1 ]]; then
		log "[DRY-RUN] Would enable ACME provisioner and CRL in $STEP_CA_CONFIG/ca.json"
		return 0
	fi

	local idp_url="https://${CA_DOMAIN}:${CA_PORT}/1.0/crl"
	sudo python3 -c '
import json, sys
path, idp_url = sys.argv[1], sys.argv[2]
with open(path, encoding="utf-8") as f:
    cfg = json.load(f)
provisioners = cfg.setdefault("authority", {}).setdefault("provisioners", [])
if not any(p.get("type") == "ACME" and p.get("name") == "acme" for p in provisioners):
    provisioners.append({"type": "ACME", "name": "acme"})
for provisioner in provisioners:
    if provisioner.get("type") == "ACME" and provisioner.get("name") == "acme":
        provisioner.setdefault("claims", {}).update(defaultTLSCertDuration="2160h", maxTLSCertDuration="2160h")
cfg["crl"] = {
    "enabled": True,
    "generateOnRevoke": True,
    "cacheDuration": "3600s",
    "renewPeriod": "600s",
    "idpURL": idp_url,
}
with open(path, "w", encoding="utf-8") as f:
    json.dump(cfg, f, indent=2)
    f.write("\n")
' "$STEP_CA_CONFIG/ca.json" "$idp_url"

	sudo chown step-ca:step-ca "$STEP_CA_CONFIG/ca.json"
	sudo chmod 0640 "$STEP_CA_CONFIG/ca.json"
	log "ACME provisioner and CRL configured"
}

create_systemd_service() {
	log "Creating systemd service for step-ca..."

	if [[ $DRY_RUN -eq 1 ]]; then
		log "[DRY-RUN] Would create step-ca systemd service"
		return 0
	fi

	local service_file="/etc/systemd/system/step-ca.service"
	if [[ -f $service_file ]]; then
		log "Service file already exists"
		return 0
	fi

	local ca_bin
	ca_bin=$(command -v step-ca)

	sudo tee "$service_file" >/dev/null <<EOF
[Unit]
Description=step-ca certificate authority
Documentation=https://smallstep.com/docs/step-ca
After=network-online.target
Wants=network-online.target
StartLimitIntervalSec=30
StartLimitBurst=3

[Service]
Type=simple
User=step-ca
Group=step-ca
Environment=STEPPATH=$STEP_CA_DIR
WorkingDirectory=$STEP_CA_DIR
ExecStart=$ca_bin $STEP_CA_CONFIG/ca.json --password-file $STEP_CA_DIR/password.txt
ProtectSystem=full
ProtectHome=yes
NoNewPrivileges=yes
PrivateTmp=yes
PrivateDevices=yes
ProtectKernelTunables=yes
ProtectKernelModules=yes
ProtectControlGroups=yes
RestrictAddressFamilies=AF_UNIX AF_INET AF_INET6
RestrictNamespaces=yes
LockPersonality=yes
SystemCallFilter=@system-service
SystemCallErrorNumber=EPERM
ReadWritePaths=$STEP_CA_DIR
Restart=always
RestartSec=5

[Install]
WantedBy=multi-user.target
EOF

	sudo systemctl daemon-reload
	log "Service created and registered"
}

start_service() {
	log "Starting step-ca service..."

	if [[ $DRY_RUN -eq 1 ]]; then
		log "[DRY-RUN] Would start and enable step-ca service"
		return 0
	fi

	sudo systemctl enable --now step-ca || warn "Failed to start step-ca service"
	sleep 2

	if sudo systemctl is-active --quiet step-ca; then
		log "step-ca service started successfully"
	else
		warn "step-ca service may not have started (check with systemctl status step-ca)"
	fi
}

main() {
	parse_args "$@"

	log "Deploying step-ca (smallstep private CA)"
	log "CA Domain: $CA_DOMAIN"
	log "CA Port: $CA_PORT"
	log "CA Directory: $STEP_CA_DIR"

	install_step_ca
	initialize_pki
	configure_acme
	create_systemd_service
	start_service

	log "step-ca deployment complete"
	log "ACME Directory: https://$CA_DOMAIN:$CA_PORT/acme/acme/directory"
	log "Root CA Cert: $STEP_CA_DIR/certs/root_ca.crt"
}

main "$@"
