#!/usr/bin/env bash
# TrustForge v0.1.1 · 仅适用于 10.0.0.11 -> 10.0.0.13 的 Nextcloud 35
set -Eeuo pipefail
umask 077
trap 'echo "第 $LINENO 行失败，停止本阶段" >&2' ERR
domain=nextcloud.trustforge.internal
target=venti@10.0.0.13
fp=SHA256:xMv/aANuTohWdUiMMmx/6yYIsTrSjhJ1NqQk2BNE0i4
base=/etc/trustforge/tls/nextcloud
site=zz-nextcloud-trustforge.conf
dst=/etc/apache2/sites-available/$site
sec=/etc/trustforge/secrets
fail(){ echo "$*" >&2; exit 1; }
host(){ hostname -I | tr ' ' '\n' | grep -Fx "$1" >/dev/null || fail "请在 $1 执行"; }
occ(){ sudo -u www-data php /var/www/nextcloud/occ "$@"; }
check_web(){
  local body rc
  body=$(curl -fsS --max-time 15 --cacert "$1" --resolve "$domain:443:10.0.0.13" "https://$domain/status.php") || {
    rc=$?
    if [[ $rc == 60 ]]; then
      echo '证书校验失败。sync 只同步配置，请先在后台检查连接、申请证书并确认签发任务成功。若已成功，请核对 Apache 实际提供的证书链与内网根证书。' >&2
    else
      echo "无法读取 Nextcloud status.php（curl $rc）" >&2
    fi
    return "$rc"
  }
  python3 -c 'import sys,json
try:
    d=json.load(sys.stdin)
except ValueError:
    sys.exit("status.php 未返回有效 JSON，请检查虚拟主机和跳转规则")
if not isinstance(d,dict): sys.exit("status.php 响应格式异常")
if d.get("installed") is not True or d.get("maintenance") is not False or d.get("needsDbUpgrade") is not False:
    sys.exit("Nextcloud 尚未就绪")
print("HTTPS 验证通过，Nextcloud",d.get("versionstring"))' <<< "$body"
}
# 下列函数仅在目标机上由 sudo 运行
backup(){
  local dir
  dir=$(mktemp -d /root/tf-nextcloud.XXXXXXXX)
  install -m 600 /var/www/nextcloud/config/config.php "$dir/config.php"
  install -m 600 /etc/apache2/sites-available/nextcloud.conf "$dir/nextcloud.conf"
  if [[ -f /etc/trustforge/actions.json ]]; then cp -p /etc/trustforge/actions.json "$dir/"; fi
  echo "现场备份：$dir"
}
prepare_target(){
  systemctl is-active apache2
  apache2ctl configtest
  for c in php python3 ssh-keygen openssl visudo curl sshd; do command -v "$c" >/dev/null || fail "缺少 $c"; done
  occ status
  backup
  # 保留过渡期旧域名（仅当其仍在列表中），不恢复已删除的地址
  local names
  names=$(occ config:list system --output=json | python3 -c 'import sys,json
a=json.load(sys.stdin)["system"]["trusted_domains"]
s=set(a.values() if isinstance(a,dict) else a)
new="nextcloud.trustforge.internal"
old="nextcloud.internal.ventiwang.com"
if s-{new,old,"10.0.0.38","10.0.0.13"}: sys.exit("存在其他可信域名，请手工核对")
print(json.dumps([new]+([old] if old in s else [])))')
  if [[ -f /usr/local/sbin/trustforge-certctl ]]; then
    cmp -s trustforge-certctl /usr/local/sbin/trustforge-certctl || fail '已有不同版本的助手，停止'
    grep -Fxq -f deploy.pub "$(getent passwd trustforge-deployer | cut -d: -f6)/.ssh/authorized_keys" || fail '现有助手未授权本次公钥'
  else
    sed 's/^[[:space:]]*apt-get -qq .*/        :/' setup.sh > offline.sh
    if grep -Eq '^[[:space:]]*apt(-get)? ' offline.sh; then fail '无法确认离线安装器版本'; fi
    bash -n offline.sh
    bash offline.sh --helper-path "$PWD/trustforge-certctl" --authorized-key-file "$PWD/deploy.pub" \
      --reload-action-id apache2-reload --reload-cmd '/usr/bin/systemctl reload apache2'
  fi
  python3 - <<'PY'
import json,pathlib,os
p=pathlib.Path("/etc/trustforge/actions.json")
a=json.loads(p.read_text())
for key,cmd in {"apache2-reload":["/usr/bin/systemctl","reload","apache2"],
 "nextcloud-443":["/usr/local/libexec/trustforge/check-tls","{service_id}","443","nextcloud.trustforge.internal"]}.items():
    if a.setdefault(key,cmd)!=cmd: raise SystemExit("已有不同动作 "+key)
tmp=p.with_suffix(".tmp."+str(os.getpid()))
with tmp.open("x") as f: json.dump(a,f,indent=2)
tmp.replace(p)
PY
  install -d -m 755 "$base"
  if [[ ! -L $base/current ]]; then
    [[ ! -e $base/current ]] || fail 'current 必须是软链接'
    local boot
    boot=$(mktemp -d "$base/bootstrap.XXXXXXXX")
    openssl req -x509 -nodes -newkey rsa:2048 -days 2 -subj "/CN=$domain" \
      -addext "subjectAltName=DNS:$domain" -keyout "$boot/private-key.pem" -out "$boot/chain.pem"
    cp "$boot/chain.pem" "$boot/certificate.pem"
    ln -s "$boot" "$base/current"
  fi
  openssl x509 -in "$base/current/chain.pem" -noout -checkend 0
  cat > site.conf <<'APACHE'
<VirtualHost *:80>
    ServerName nextcloud.trustforge.internal
    Redirect 308 / https://nextcloud.trustforge.internal/
</VirtualHost>
<VirtualHost *:443>
    ServerName nextcloud.trustforge.internal
    DocumentRoot /var/www/nextcloud
    SSLEngine On
    SSLCertificateFile /etc/trustforge/tls/nextcloud/current/chain.pem
    SSLCertificateKeyFile /etc/trustforge/tls/nextcloud/current/private-key.pem
    <Directory /var/www/nextcloud/>
        Options FollowSymLinks MultiViews
        AllowOverride All
        Require all granted
    </Directory>
    ErrorLog ${APACHE_LOG_DIR}/nextcloud_tf_error.log
    CustomLog ${APACHE_LOG_DIR}/nextcloud_tf_access.log combined
</VirtualHost>
APACHE
  if [[ -e $dst ]]; then
    cmp -s site.conf "$dst" || fail "已有不同站点文件 $dst，请核查"
  else
    install -m 644 site.conf "$dst"
  fi
  local enabled=0
  if [[ -L /etc/apache2/sites-enabled/$site ]]; then enabled=1; fi
  a2ensite "$site"
  if ! apache2ctl configtest || ! systemctl reload apache2; then
    if (( ! enabled )); then a2dissite "$site"; apache2ctl configtest && systemctl reload apache2; fi
    fail 'Apache 检查或重载失败'
  fi
  occ config:system:set trusted_domains --type=json --value="$names"
  apache2ctl -S
  echo '新站点已启用。正式证书通过验证前请勿在新站点登录。'
}
sync_target(){
  python3 - <<'PY'
import json,pathlib,os,re
data=json.loads(pathlib.Path("service.json").read_text())
sid=data.pop("id")
if not re.fullmatch("[a-f0-9]{32}",sid): raise SystemExit("服务 ID 无效")
base="/etc/trustforge/tls/nextcloud/current/"
expected=dict(certificatePath=base+"certificate.pem",chainPath=base+"chain.pem",
 privateKeyPath=base+"private-key.pem",fileOwner="root",fileGroup="root",fileMode="0600",
 remoteHelperId="trustforge-certctl-v1",reloadActionId="apache2-reload",healthCheckId="nextcloud-443")
if data!=expected: raise SystemExit("后台登记字段不匹配 "+str([k for k in expected if data.get(k)!=expected[k]]))
p=pathlib.Path("/etc/trustforge/services")/(sid+".json")
if p.exists():
    if json.loads(p.read_text())!=expected: raise SystemExit("已存在不同服务配置")
else:
    with p.open("x") as f: json.dump(expected,f)
p.chmod(0o600)
print(p)
PY
  local id
  id=$(python3 -c 'import json;print(json.load(open("service.json"))["id"])')
  /usr/local/libexec/trustforge/check-tls "$id" 443 "$domain"
  echo '服务配置和 SNI 证书匹配。请在后台检查连接并申请证书。'
}
finish_target(){
  [[ $(readlink -f "$base/current") == /var/lib/trustforge/releases/* ]] || fail '尚未切换至正式证书'
  check_web "$PWD/root.crt"
  [[ -L /etc/apache2/sites-enabled/$site ]] || fail '新站点未启用'
  backup
  if [[ -L /etc/apache2/sites-enabled/nextcloud.conf ]]; then
    a2dissite nextcloud.conf
    if ! apache2ctl configtest || ! systemctl reload apache2 || ! (set -o pipefail; check_web "$PWD/root.crt"); then
      a2ensite nextcloud.conf
      apache2ctl configtest && systemctl reload apache2
      fail '切换检查失败，已尝试重新启用旧站点'
    fi
  fi
  occ config:system:set overwrite.cli.url --value="https://$domain"
  occ config:system:set trusted_domains --type=json --value='["nextcloud.trustforge.internal"]'
  occ config:system:get trusted_domains
  occ config:system:get overwrite.cli.url
  apache2ctl -S
  check_web "$PWD/root.crt"
}
phase=${1:-}
case "$phase" in
  target-prepare|target-sync|target-finish)
    host 10.0.0.13
    [[ $EUID == 0 ]] || fail '目标机需要 sudo'
    [[ $(ssh-keygen -lf /etc/ssh/ssh_host_ed25519_key.pub | awk '{print $2}') == "$fp" ]] || fail '主机指纹变化'
    src=$(dirname "$0")
    work=$(mktemp -d /run/tf-nextcloud.XXXXXXXX)
    cd "$work"
    case "$phase" in
      target-prepare) cp "$src"/{setup.sh,deploy.pub,trustforge-certctl} . ;;
      target-sync) cp "$src/service.json" . ;;
      target-finish) cp "$src/root.crt" . ;;
    esac
    case "$phase" in
      target-prepare) prepare_target ;;
      target-sync) sync_target ;;
      target-finish) finish_target ;;
    esac
    exit 0 ;;
  prepare|sync|finish) ;;
  *) fail '用法：bash nextcloud-13.sh prepare|sync|finish' ;;
esac
host 10.0.0.11
[[ $EUID != 0 ]] || fail '请使用 venti 运行，不要给整个脚本加 sudo'
systemctl is-active trustforge
sudo -v
tmp=$(mktemp -d)
trap 'rm -f -- "$tmp"/{known,deploy.pub,setup.sh,trustforge-certctl,service.json,root.crt,run.sh}; rmdir "$tmp"' EXIT
# 仅信任本次在目标控制台核实过的 ED25519 主机密钥
ssh-keyscan -T 5 -t ed25519 10.0.0.13 > "$tmp/known"
[[ $(ssh-keygen -lf "$tmp/known" | awk '{print $2}') == "$fp" ]] || fail '13 主机指纹不匹配，请在控制台核验'
opts=(-o "UserKnownHostsFile=$tmp/known" -o GlobalKnownHostsFile=/dev/null -o StrictHostKeyChecking=yes -o HostKeyAlgorithms=ssh-ed25519)
cp "$0" "$tmp/run.sh"
case "$phase" in
prepare)
  sudo bash <<'ROOT'
set -eu
umask 077
cd /etc/trustforge/secrets
k=ssh-nextcloud.ed25519
if [[ ! -e $k && ! -e $k.pub && ! -e ssh-nextcloud.json ]]; then
  ssh-keygen -q -t ed25519 -N '' -f "$k" -C trustforge-nextcloud
fi
test -s "$k"
chmod 600 "$k"
python3 - "$k" <<'PY'
import json,pathlib,sys
k=pathlib.Path(sys.argv[1])
p=pathlib.Path("ssh-nextcloud.json")
data=dict(username="trustforge-deployer",privateKeyPem=k.read_text())
if p.exists():
    if json.loads(p.read_text())!=data: raise SystemExit("已有不同凭据，停止")
else:
    with p.open("x") as f: json.dump(data,f)
PY
chown root:trustforge ssh-nextcloud.json
chmod 640 ssh-nextcloud.json
sudo -u trustforge test -r /etc/trustforge/secrets/ssh-nextcloud.json
ROOT
  sudo ssh-keygen -y -P '' -f "$sec/ssh-nextcloud.ed25519" > "$tmp/deploy.pub"
  sudo cat /opt/trustforge/deploy/bare-metal/install-target-helper.sh > "$tmp/setup.sh"
  sudo cat /opt/trustforge/remote-helper/trustforge-certctl > "$tmp/trustforge-certctl"
  files=(run.sh deploy.pub setup.sh trustforge-certctl) ;;
sync)
  sudo -u postgres psql -XAt -v ON_ERROR_STOP=1 -d trustforge > "$tmp/service.json" <<'SQL'
SELECT json_build_object('id',replace(id::text,'-',''),
'certificatePath',certificate_path,'chainPath',chain_path,'privateKeyPath',private_key_path,
'fileOwner',file_owner,'fileGroup',file_group,'fileMode',file_mode,'remoteHelperId',remote_helper_id,
'reloadActionId',reload_action_id,'healthCheckId',health_check_id)
FROM managed_services WHERE host='10.0.0.13' AND port=22
AND to_jsonb(sans)='["nextcloud.trustforge.internal"]'::jsonb
AND host_key_fingerprint='SHA256:xMv/aANuTohWdUiMMmx/6yYIsTrSjhJ1NqQk2BNE0i4'
AND ssh_credential_ref='secret://file//etc/trustforge/secrets/ssh-nextcloud.json';
SQL
  [[ $(wc -l < "$tmp/service.json") == 1 ]] || fail '需要唯一一条匹配的服务记录，请核对域名、地址、端口、指纹和凭据引用'
  python3 - "$tmp/service.json" <<'PY'
import json,sys
with open(sys.argv[1]) as f:
    service=json.load(f)
errors=[]
for field,label,expected in [('reloadActionId','重载动作','apache2-reload'),('healthCheckId','健康检查','nextcloud-443')]:
    if service.get(field)!=expected:
        errors.append(f"{label}：当前 {service.get(field)!r}，应为 {expected!r}")
if errors:
    sys.exit("服务 "+service["id"]+" 的登记字段不匹配，未发送配置。\n"+"\n".join(errors))
PY
  files=(run.sh service.json) ;;
finish)
  [[ $(getent ahostsv4 "$domain" | awk '{print $1}' | sort -u) == 10.0.0.13 ]] || fail '请检查 11 的 DNS 解析'
  sudo cat "$sec/root_ca.crt" > "$tmp/root.crt"
  check_web "$tmp/root.crt"
  files=(run.sh root.crt) ;;
esac
remote=$(ssh "${opts[@]}" "$target" 'mktemp -d /tmp/tf-nextcloud.XXXXXXXX')
[[ $remote =~ ^/tmp/tf-nextcloud\.[a-zA-Z0-9]{8}$ ]] || fail '目标临时目录异常'
(cd "$tmp" && scp "${opts[@]}" "${files[@]}" "$target:$remote/")
ssh -t "${opts[@]}" "$target" "sudo bash '$remote/run.sh' target-$phase"
if [[ $phase == prepare ]]; then
  sudo ssh "${opts[@]}" -o BatchMode=yes -o IdentitiesOnly=yes -i "$sec/ssh-nextcloud.ed25519" \
    trustforge-deployer@10.0.0.13 'whoami && sudo -n -l /usr/local/sbin/trustforge-certctl'
fi
echo "完成：$phase"
