#!/usr/bin/env bash
# The release job runs this in a disconnected Debian container.
set -euo pipefail
pkg=$(realpath "$1")
w=$(mktemp -d)
trap 'rm -rf -- "$w"' EXIT
cd "$pkg/deploy/bare-metal"
sha256sum -c step-ca.sha256
./step-ca --version | grep -F 0.30.2-trustforge
source ./install.sh
APP_ROOT=$w/app-root
INSTALL_LOG=$w/log
STATE_FILE=$w/install.json
SECRETS_DIR=$w/keys
ENV_FILE=$w/env
TF_INSTALL_IP=192.168.77.11
old=0.4.1-868907f-20261229235836
mkdir -p "$SECRETS_DIR" "$APP_ROOT/app/$old"
ln -s "$APP_ROOT/app/$old" "$APP_ROOT/app/current"
printf 'fixture\n' | tee "$SECRETS_DIR/stepca.pg" > "$SECRETS_DIR/keycloak.pg"
cat >"$STATE_FILE" <<EOF
{
  "release": "$old",
  "primaryZone": "trustforge.internal",
  "apiDomain": "api.trustforge.internal",
  "oidcDomain": "id.trustforge.internal"
}
EOF
cat >"$ENV_FILE" <<EOF
Authentication__Authority=https://id.trustforge.internal/realms/trustforge-dev
Authentication__Audience=trustforge-api
EOF
require_root_and_systemd() { :; }
require_supported_host() { :; }
ip() { echo '2: ens33 inet 192.168.77.11/24'; }
systemctl() { [[ $1 == is-active ]]; }
runuser() {
    if [[ $* == *--migrate ]]; then
        [[ $PWD == "$APP_ROOT/app/current" || $PWD == "$APP_ROOT/app/$old" ]]
    else
        [[ $* == *'FROM "__EFMigrationsHistory"' && $* != *' + '* ]] || exit 1
        echo "${migration:-20261227000100_ServiceLifecycle}"
    fi
}
verify_runtime() { :; }
stage_support_files() { echo 'unexpected write' >&2; exit 2; }
test_resume() ( main --all-in-one --admin-email admin@trustforge.internal --resume-ca --check-only "$@"; )
test_resume
test_resume --zone trustforge.internal
expect_rejection() {
    local match=$1
    shift
    if test_resume "$@" >"$w/check" 2>&1; then exit 1; fi
    grep -F "$match" "$w/check"
}
expect_rejection 'requested zone' --zone other.internal
migration=old expect_rejection 'unexpected TrustForge schema'
touch "$SECRETS_DIR/root_ca.crt"
expect_rejection 'already initialized'
cd "$w"
run_migrations
[[ $PWD == "$w" ]]
