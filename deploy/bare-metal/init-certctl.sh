#!/usr/bin/env bash
# Deploy trustforge-certctl to remote target machine via SSH
#
# Usage:
#   init-certctl.sh --target-host <host> [--target-user <user>] --certctl-binary <path> \
#                   --service-id <uuid> [--target-ssh-key <key>] [--dry-run]

set -euo pipefail

TARGET_HOST=
TARGET_USER=root
TARGET_SSH_PORT=22
TARGET_SSH_KEY=
CERTCTL_BINARY=
SERVICE_ID=
DRY_RUN=0
DEPLOY_USER=trustforge-deployer

log() { printf '[init-certctl] %s\n' "$*"; }
die() { printf '[init-certctl] ERROR: %s\n' "$*" >&2; exit 1; }
warn() { printf '[init-certctl] WARNING: %s\n' "$*" >&2; }

usage() {
	cat <<'EOF'
Usage: init-certctl.sh [OPTION]...

Deploy trustforge-certctl to a remote Linux target machine.

Options:
  --target-host HOST     Target machine hostname or IP (required)
  --target-user USER     SSH user for target machine (default: root)
  --target-ssh-port PORT SSH port on target machine (default: 22)
  --target-ssh-key KEY   Path to SSH private key (optional)
  --certctl-binary PATH  Path to trustforge-certctl script (required)
  --service-id UUID      Service UUID for certificate management (required)
  --dry-run              Print actions without executing them
  -h, --help             This text
EOF
}

parse_args() {
	[[ $# -gt 0 ]] || { usage >&2; die "init-certctl.sh requires arguments"; }
	while [[ $# -gt 0 ]]; do
		case $1 in
			--target-host)
				[[ $# -ge 2 ]] || die "--target-host needs a value"
				TARGET_HOST=$2
				shift 2
				;;
			--target-user)
				[[ $# -ge 2 ]] || die "--target-user needs a value"
				TARGET_USER=$2
				shift 2
				;;
			--target-ssh-port)
				[[ $# -ge 2 ]] || die "--target-ssh-port needs a value"
				TARGET_SSH_PORT=$2
				shift 2
				;;
			--target-ssh-key)
				[[ $# -ge 2 ]] || die "--target-ssh-key needs a value"
				TARGET_SSH_KEY=$2
				shift 2
				;;
			--certctl-binary)
				[[ $# -ge 2 ]] || die "--certctl-binary needs a value"
				CERTCTL_BINARY=$2
				shift 2
				;;
			--service-id)
				[[ $# -ge 2 ]] || die "--service-id needs a value"
				SERVICE_ID=$2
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

	[[ -n $TARGET_HOST ]] || die "--target-host is required"
	[[ -n $CERTCTL_BINARY ]] || die "--certctl-binary is required"
	[[ -n $SERVICE_ID ]] || die "--service-id is required"
	[[ -f $CERTCTL_BINARY ]] || die "trustforge-certctl not found: $CERTCTL_BINARY"
}

run_ssh() {
	local -a cmd=(ssh -p "$TARGET_SSH_PORT")
	if [[ -n $TARGET_SSH_KEY ]]; then
		cmd+=(-i "$TARGET_SSH_KEY")
	fi
	cmd+=("${TARGET_USER}@${TARGET_HOST}" "$@")
	"${cmd[@]}"
}

run_scp() {
	local -a cmd=(scp -P "$TARGET_SSH_PORT")
	if [[ -n $TARGET_SSH_KEY ]]; then
		cmd+=(-i "$TARGET_SSH_KEY")
	fi
	cmd+=("$@")
	"${cmd[@]}"
}

check_ssh_connectivity() {
	log "Verifying SSH connectivity to ${TARGET_USER}@${TARGET_HOST}:${TARGET_SSH_PORT}..."

	if [[ $DRY_RUN -eq 1 ]]; then
		log "[DRY-RUN] Would check SSH connectivity"
		return 0
	fi

	run_ssh "true" 2>/dev/null || die "SSH connection failed to $TARGET_HOST"
	log "SSH connectivity verified"
}

deploy_binary() {
	log "Deploying trustforge-certctl to ${TARGET_HOST}..."

	if [[ $DRY_RUN -eq 1 ]]; then
		log "[DRY-RUN] Would deploy trustforge-certctl to /usr/local/sbin/trustforge-certctl"
		return 0
	fi

	run_scp "$CERTCTL_BINARY" "${TARGET_USER}@${TARGET_HOST}:/tmp/trustforge-certctl" ||
		die "Failed to copy trustforge-certctl to target"

	run_ssh "sudo install -o root -g root -m 0750 /tmp/trustforge-certctl /usr/local/sbin/trustforge-certctl && rm -f /tmp/trustforge-certctl" ||
		die "Failed to install trustforge-certctl on target"

	log "trustforge-certctl deployed successfully"
}

setup_directories() {
	log "Setting up required directories on target..."

	if [[ $DRY_RUN -eq 1 ]]; then
		log "[DRY-RUN] Would create /etc/trustforge/services and /var/lib/trustforge directories"
		return 0
	fi

	run_ssh "sudo install -d -o root -g root -m 0755 /etc/trustforge && \
	         sudo install -d -o root -g root -m 0700 /etc/trustforge/services && \
	         sudo install -d -o root -g root -m 0700 /var/lib/trustforge" ||
		die "Failed to create directories on target"

	log "Directories created"
}

configure_sudo() {
	log "Configuring deployer user and sudo rule for $DEPLOY_USER..."

	if [[ $DRY_RUN -eq 1 ]]; then
		log "[DRY-RUN] Would ensure $DEPLOY_USER exists and add sudo rule for /usr/local/sbin/trustforge-certctl"
		return 0
	fi

	run_ssh "id -u '$DEPLOY_USER' >/dev/null 2>&1 || sudo useradd --create-home --shell /bin/bash '$DEPLOY_USER'; \
	         echo '$DEPLOY_USER ALL=(root) NOPASSWD: /usr/local/sbin/trustforge-certctl' | sudo tee /etc/sudoers.d/trustforge-deployer >/dev/null && \
	         sudo chmod 0440 /etc/sudoers.d/trustforge-deployer" ||
		warn "Failed to configure sudo rule (may require manual setup)"

	log "Sudo rule configured"
}

create_service_config() {
	log "Creating service configuration template for service: $SERVICE_ID..."

	if [[ $DRY_RUN -eq 1 ]]; then
		log "[DRY-RUN] Would create service config at /etc/trustforge/services/${SERVICE_ID//-/}.json"
		return 0
	fi

	local service_file_name="${SERVICE_ID//-/}"
	local service_config
	service_config=$(cat <<EOF
{
  "certificatePath": "/etc/nginx/trustforge/${SERVICE_ID}/current/certificate.pem",
  "chainPath": "/etc/nginx/trustforge/${SERVICE_ID}/current/chain.pem",
  "privateKeyPath": "/etc/nginx/trustforge/${SERVICE_ID}/current/private-key.pem",
  "fileOwner": "root",
  "fileGroup": "www-data",
  "fileMode": "0640",
  "remoteHelperId": "trustforge-certctl-v1",
  "reloadActionId": "nginx-reload",
  "healthCheckId": "nginx-health"
}
EOF
)

	printf '%s\n' "$service_config" | run_ssh "sudo tee '/etc/trustforge/services/${service_file_name}.json' >/dev/null && \
		sudo chmod 0600 '/etc/trustforge/services/${service_file_name}.json' && \
		sudo chown root:root '/etc/trustforge/services/${service_file_name}.json'" ||
		warn "Failed to create service config template"

	log "Service configuration template created"
}

main() {
	parse_args "$@"

	log "Deploying trustforge-certctl to target machine"
	log "Target: ${TARGET_USER}@${TARGET_HOST}:${TARGET_SSH_PORT}"
	log "Service ID: $SERVICE_ID"

	check_ssh_connectivity
	deploy_binary
	setup_directories
	configure_sudo
	create_service_config

	log "trustforge-certctl deployment complete"
}

main "$@"
