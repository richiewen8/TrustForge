#!/usr/bin/env bash
# Offline upgrade of an installed Ubuntu v0.1.1 all-in-one system.
set -Eeuo pipefail
[[ $EUID == 0 ]] || { echo '请用 sudo bash 执行'; exit 1; }
cd "$(dirname "$0")/.."
exec 9>/run/trustforge-renewal-upgrade.lock
flock -n 9
sha256sum --quiet -c SHA256SUMS
base=/var/lib/trustforge
app=/opt/trustforge/app
ca=/etc/step-ca/config/ca.json
cfg=/etc/trustforge/trustforge.env
old=$(readlink -e "$app/current")
[[ -L $app/current && $old == "$app/"* && -f app/TrustForge.dll && -f $ca && ! -L $ca ]]
grep -Eq '^SmallstepAcme__DirectoryUrl=.*[/]acme/acme/directory' "$cfg"
grep -Eiq '^CertificateJobs__Worker__Enabled=.*true' "$cfg"
for path in "$base" "$base"/{artifacts,enrollment,state,jobs,releases,install.json}; do
    [[ ! -L $path ]] || { echo "异常符号链接 $path"; exit 1; }
done
db() { (cd / && runuser -u postgres -- psql -X -v ON_ERROR_STOP=1 -d trustforge "$@"); }
idle() {
    [[ $(db -Atc "SELECT count(*) FROM certificate_jobs WHERE finished_at IS NULL AND state <> 'Queued'") == 0 ]] ||
        { echo '有任务正在执行，请在任务结束后升级'; return 1; }
}
idle
install -d -o root -g trustforge -m 0750 "$base"
install -d -o trustforge -g trustforge -m 0750 "$base/artifacts"
install -d -o trustforge -g trustforge -m 0700 "$base/enrollment"
backup=$(mktemp -d /root/trustforge-renewal.XXXXXXXX)
echo "备份位置 $backup"
cp -p "$ca" "$backup/ca.json"
cp -p "$base/install.json" "$backup/install.json"
echo "$old" >"$backup/previous-app"
release=$(mktemp -d "$app/0.1.1-renewal.XXXXXXXX")
cp -R --no-preserve=ownership app/. "$release/"
chmod -R a+rX,a-w "$release"
install -m 755 deploy/bare-metal/recover-login-tls.sh /opt/trustforge/deploy/bare-metal/
switch_app() {
    ln -s "$1" "$app/.switch-$$"
    mv -Tf "$app/.switch-$$" "$app/current"
}
rollback() {
    trap - ERR
    set +e
    echo "升级未完成，正在恢复原服务。备份位置 $backup" >&2
    systemctl stop trustforge
    switch_app "$old"
    cp -p "$backup/ca.json" "$ca"
    cp -p "$backup/install.json" "$base/install.json"
    systemctl restart step-ca
    systemctl start trustforge
    exit 1
}
trap rollback ERR
systemctl stop trustforge
idle
python3 - "$ca" "$base/install.json" "${release##*/}" <<'PY'
import json, pathlib, sys
ca, state = map(pathlib.Path, sys.argv[1:3])
cfg = json.loads(ca.read_text())
auth = cfg["authority"]
if auth.get("enableAdmin"):
    sys.exit("远程管理的 CA 请单独设置签发策略")
acme, = [p for p in auth["provisioners"] if p["type"] == "ACME" and p["name"] == "acme"]
acme.setdefault("claims", {}).update(defaultTLSCertDuration="2160h", maxTLSCertDuration="2160h")
meta = json.loads(state.read_text())
manifest = json.loads(pathlib.Path("MANIFEST.json").read_text())
meta.update(release=sys.argv[3], packageGitSha=manifest["gitSha"], packageLibrarySha=manifest["libraryGitSha"])
for path, data in ((ca,cfg),(state,meta)):
    path.write_text(json.dumps(data, indent=2)+"\n")
PY
systemctl restart step-ca
port=$(python3 -c 'import json,sys;print(int(json.load(open(sys.argv[1]))["address"].split(":")[-1]))' "$ca")
ready() { curl --noproxy '*' -fsS --retry 20 --retry-delay 1 --retry-all-errors --max-time 4 "$@" -o /dev/null; }
ready --cacert /etc/trustforge/secrets/root_ca.crt "https://127.0.0.1:$port/acme/acme/directory"
switch_app "$release"
systemctl start trustforge
api=$(python3 -c 'import sys,json;print(json.load(open(sys.argv[1]))["apiBind"])' "$base/install.json")
ready "http://$api/health/ready"
db -c "UPDATE managed_services SET renewal_lead_time=interval '30 days',updated_at=now()
       WHERE renewal_lead_time=interval '8 hours' RETURNING name,renewal_lead_time"
trap - ERR
echo '升级完成，已保留自定义提前量。使用 sudo bash /opt/trustforge/deploy/bare-metal/recover-login-tls.sh status 检查管理站点。'
