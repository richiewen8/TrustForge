#!/usr/bin/env bash
# Standalone overlay, no Keycloak client reconciliation or mail server changes.
set -euo pipefail
cd -- "$(dirname -- "${BASH_SOURCE[0]}")"
[[ $EUID == 0 ]] || { echo "Run as root"; exit 1; }
sha256sum -c --quiet SHA256SUMS
root=/opt/trustforge/app
current=$(readlink -f "$root/current")
[[ $current == "$root/"* && -s /etc/trustforge/mailnora.json ]]
# Refuse unrelated releases, especially newer console builds.
base=38af8e76e68bf5a5bbbc54d6eb00dee8f4c4972c5c976c8dfed6b116d35fe77c
case "${1:-install}" in
 install)
    if cmp -s TrustForge.dll "$current/TrustForge.dll"; then
        echo 'Signature module already installed'
        exit 0
    fi
    echo "$base  $current/TrustForge.dll" | sha256sum -c -
    exec bash upgrade-console.sh
    ;;
 rollback)
    exec 9>/run/trustforge-console-upgrade.lock
    flock -n 9
    cmp -s TrustForge.dll "$current/TrustForge.dll" || { echo 'Current version changed. Stop.'; exit 1; }
    old=$(cat "$current.previous")
    [[ $old == "$root/"* && $(readlink -f "$old") == "$old" && -d $old ]]
    echo "$base  $old/TrustForge.dll" | sha256sum -c -
    source ./common.sh
    activate(){
        ln -s "$1" "$root/.signature-swap-$$" &&
        mv -Tf "$root/.signature-swap-$$" "$root/current" &&
        systemctl restart trustforge.service
    }
    ready(){ curl --noproxy '*' -fsS --max-time 4 http://127.0.0.1:5000/health/ready >/dev/null; }
    if ! activate "$old" || ! tf_wait_for 'TrustForge' 40 ready; then
        activate "$current"
        echo 'Rollback failed, reactivated signature build' >&2
        exit 1
    fi
    echo "Restored $old. Local profiles and audit files retained."
    ;;
 *) echo 'Usage: sudo bash upgrade-signatures.sh [install|rollback]'; exit 2;;
esac
