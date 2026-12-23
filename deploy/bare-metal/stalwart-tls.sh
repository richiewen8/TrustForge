#!/usr/bin/env bash
# Dedicated single-instance Stalwart deployment, run as root on the mail host.
set -euo pipefail
umask 077
[[ $EUID == 0 ]] || exit 1
base=/etc/trustforge/stalwart
dest=/etc/stalwart-trustforge
active=/etc/trustforge/tls/mail/current
tool=/usr/local/libexec/trustforge/stalwart-tls
if [[ ${1:-} == install ]]; then
    trap 'echo "安装失败，第 $LINENO 行，请核对安装参数和目标机配置" >&2' ERR
    [[ $# == 6 ]] || { echo 'Usage: install SERVICE_UUID SYSTEMD_UNIT DAEMON_USER FQDN TLS_PORT' >&2; exit 2; }
    # install SERVICE_UUID SYSTEMD_UNIT DAEMON_USER FQDN IMPLICIT_TLS_PORT
    id=${2//-/}
    [[ $id =~ ^[0-9a-f]{32}$ && $3 =~ ^stalwart(-mail)?\.service$ && $4 =~ ^[a-z_][a-z0-9_-]*$ ]]
    [[ $5 =~ ^[a-z0-9][a-z0-9.-]+$ && $6 =~ ^(993|465|443)$ ]]
    systemctl is-active --quiet "$3"
    pid=$(systemctl show -p MainPID --value "$3")
    [[ $(ps -o euser:64= -p "$pid" | xargs) == "$4" && $4 != root ]]
    [[ -x /usr/local/libexec/trustforge/check-tls ]]
    [[ -f /etc/trustforge/actions.json ]] || { echo '请先安装目标部署助手' >&2; exit 1; }
    install -d -m 700 "$base" /etc/trustforge/tls/mail /etc/trustforge/services
    if [[ -f $base/settings ]]; then
        if ! printf '%s\n' "$id" "$3" "$4" "$5" "$6" | cmp -s - "$base/settings"; then
            echo "已有 Stalwart 登记与本次参数不符，未覆盖。请核对 $base/settings" >&2
            cat "$base/settings" >&2
            exit 1
        fi
    elif [[ -e $dest || -L $dest || -e $active || -L $active ]]; then
        echo "发现未登记的证书目录，拒绝覆盖 $dest 或 $active" >&2
        exit 1
    fi
    [[ ! -L $dest && ! -L $base/settings ]]
    group=$(id -gn "$4")
    [[ $group == "$4" ]] || { echo "Require a dedicated private group named after the daemon user"; exit 1; }
    python3 - "$id" "$active" "$tool" "$3" "$4" "$5" "$6" <<'PY'
import json, os, pathlib, sys
sid, active, tool, *params = sys.argv[1:]
root = pathlib.Path('/etc/trustforge')
actions = root/'actions.json'
registry = json.loads(actions.read_text())
for mode in ('publish', 'check'):
    name = 'stalwart-' + mode
    if name in registry and registry[name] != [tool, mode, '{service_id}']:
        raise SystemExit('existing action: ' + name)
    registry[name] = [tool, mode, '{service_id}']
conf = dict(certificatePath=active+'/certificate.pem',chainPath=active+'/chain.pem',
            privateKeyPath=active+'/private-key.pem',fileOwner='root',fileGroup='root',fileMode='0600',
            remoteHelperId='trustforge-certctl-v1',reloadActionId='stalwart-publish',healthCheckId='stalwart-check')
service = root/'services'/(sid+'.json')
if service.is_symlink() or (service.exists() and json.loads(service.read_text()) != conf):
    raise SystemExit('服务配置冲突，拒绝覆盖 ' + str(service))
import tempfile
def save(path, text):
    with tempfile.NamedTemporaryFile(mode='w', dir=path.parent, delete=False) as f:
        f.write(text)
    os.replace(f.name, path)
save(root/'stalwart'/'settings', '\n'.join([sid,*params])+'\n')
save(actions, json.dumps(registry,indent=2))
save(service, json.dumps(conf,indent=2))
print(service)
PY
    if [[ ! "$0" -ef "$tool" ]]; then install -m 700 "$0" "$tool"; fi
    install -d -m 750 -o root -g "$group" "$dest"
    echo "Stalwart 服务配置已同步，端口 $6"
    exit
fi
mapfile -t settings < "$base/settings"
sid=${settings[0]} unit=${settings[1]} user=${settings[2]} host=${settings[3]} port=${settings[4]}
[[ ${2:-$sid} == "$sid" ]]
live_check() {
    /usr/local/libexec/trustforge/check-tls "$sid" "$port" "$host"
}
verify_files() {
    local dir=$1
    openssl x509 -in "$dir/chain.pem" -outform DER > "$base/leaf.der"
    openssl x509 -in "$active/certificate.pem" -outform DER > "$base/expected.der"
    cmp "$base/leaf.der" "$base/expected.der"
    openssl verify -verify_hostname "$host" -untrusted "$dir/chain.pem" "$active/certificate.pem"
    openssl x509 -in "$dir/chain.pem" -noout -pubkey > "$base/leaf.pub"
    openssl pkey -in "$dir/private-key.pem" -pubout > "$base/key.pub"
    cmp "$base/leaf.pub" "$base/key.pub"
}
case ${1:-} in
    publish)
        verify_files "$active"
        release=$(basename "$(readlink -f "$active")")
        [[ $release =~ ^[a-f0-9]{32}$ ]]
        group=$(id -gn "$user")
        install -d -o root -g "$group" -m 750 "$dest/$release"
        for file in chain.pem private-key.pem; do
            install -o root -g "$group" -m 640 "$active/$file" "$dest/$release/$file.tmp"
            mv -f "$dest/$release/$file.tmp" "$dest/$release/$file"
        done
        ln -sfn "$release" "$dest/next"
        mv -Tf "$dest/next" "$dest/current"
        if [[ -f $base/live ]]; then systemctl reload-or-restart "$unit"; fi
        ;;
    check|enable)
        systemctl is-active --quiet "$unit"
        if [[ ${1} == check && ! -L $active ]]; then exit 0; fi
        verify_files "$dest/current"
        if [[ $1 == enable || -f $base/live ]]; then
            live_check
            touch "$base/live"
            # The helper keeps rollback material separately. Republish it on rollback.
            keep=$(readlink "$dest/current")
            for old in "$dest"/*; do
                name=${old##*/}
                if [[ $name =~ ^[a-f0-9]{32}$ && $name != "$keep" && ! -L $old ]]; then
                    unlink "$old/private-key.pem" 2>/dev/null || true
                fi
            done
        fi
        ;;
    *) exit 2 ;;
esac
