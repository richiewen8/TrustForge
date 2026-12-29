#!/usr/bin/env bash
# Standalone overlay, no Keycloak client reconciliation or mail server changes.
set -euo pipefail
cd -- "$(dirname -- "${BASH_SOURCE[0]}")"
[[ $EUID == 0 ]] || { echo "Run as root"; exit 1; }
sha256sum -c --quiet SHA256SUMS
root=/opt/trustforge/app
current=$(readlink -f "$root/current")
[[ $current == "$root/"* && -d $current ]]
# Refuse unrelated releases, especially newer console builds.
base=38af8e76e68bf5a5bbbc54d6eb00dee8f4c4972c5c976c8dfed6b116d35fe77c
portal=/var/www/trustforge-portal/portal.js
[[ -s $portal && ! -L $portal ]]
valid(){
    local actual
    actual=$(sha256sum "$1/TrustForge.dll" | cut -d' ' -f1)
    [[ "$actual" == "$base" || "$actual" == 681fb0d616454202766ab7d0a5466196be74102be8bec5415a102c3f73c2dcc8 ]] ||
      { echo "Unknown baseline $actual. Stop and check the installed release." >&2; exit 1; }
}
replace_portal(){
    install -o root -g root -m 0644 "$1" "$portal.tmp-$$" && mv -Tf "$portal.tmp-$$" "$portal"
}
exec 8>/run/trustforge-permissions-upgrade.lock
flock -n 8
case "${1:-install}" in
 install)
    if cmp -s TrustForge.dll "$current/TrustForge.dll"; then
        cmp -s portal.js "$portal" || replace_portal portal.js
        echo 'Permissions already installed'
        exit 0
    fi
    valid "$current"
    backup=$(mktemp /etc/trustforge/portal.before-permissions.XXXXXXXX)
    cp "$portal" "$backup"
    bash upgrade-console.sh
    new=$(readlink -f "$root/current")
    cmp TrustForge.dll "$new/TrustForge.dll"
    printf '%s\n' "$backup" >"$new.portal-before"
    replace_portal portal.js
    echo "Portal upgraded. Backup $backup"
    ;;
 rollback)
    exec 9>/run/trustforge-console-upgrade.lock
    flock -n 9
    cmp -s TrustForge.dll "$current/TrustForge.dll" || { echo 'Current version changed. Stop.'; exit 1; }
    old=$(cat "$current.previous")
    [[ $old == "$root/"* && $(readlink -f "$old") == "$old" && -d $old ]]
    valid "$old"
    backup=$(cat "$current.portal-before")
    [[ $backup == /etc/trustforge/portal.before-permissions.* && -s $backup && ! -L $backup ]]
    source ./common.sh
    activate(){
        ln -s "$1" "$root/.permission-swap-$$" &&
        mv -Tf "$root/.permission-swap-$$" "$root/current" &&
        systemctl restart trustforge.service
    }
    ready(){ curl --noproxy '*' -fsS --max-time 4 http://127.0.0.1:5000/health/ready >/dev/null; }
    if ! activate "$old" || ! tf_wait_for 'TrustForge' 40 ready; then
        activate "$current"
        echo 'Rollback failed, reactivated permission build' >&2
        exit 1
    fi
    replace_portal "$backup"
    echo "Restored $old. Local profiles and audit files retained."
    ;;
 *) echo 'Usage: sudo bash upgrade-permissions.sh [install|rollback]'; exit 2;;
esac
