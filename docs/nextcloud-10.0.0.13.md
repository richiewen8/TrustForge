# Nextcloud 接入 TrustForge ｜ 内网 HTTPS 操作手册

**现场操作记录 · TrustForge v0.1.1 · Ubuntu 26.04.1 · 2026-12-16**

管理员已确认正式证书签发成功，`finish` 已完成。正式入口为 **https://nextcloud.trustforge.internal/**。已上线主机日常巡检从第 7 节的证书验证开始，跳过首次登记、临时证书生成和切换命令。首次接入其他主机时须按实际拓扑、指纹、站点路径和域名调整配置。

| 操作位置 | 用途 | 所需权限 |
|---|---|---|
| 10.0.0.11，简称 11 | TrustForge、内网 DNS、CA、部署用 SSH 私钥 | venti + sudo |
| 10.0.0.13，简称 13 | Nextcloud、HTTPS 入口、证书私钥 | venti + sudo |
| 管理工作站 | 浏览器、下载配置、验证用户访问 | 平台管理员、SSH 客户端 |
| 10.0.0.12 | 已有 Office 服务 | 本次不改动 |

每段命令都在标题指定的机器上运行。报错或输出与预期不同就停在该步。11 需能访问 13 的 TCP 22 和 443，13 需能访问本机 127.0.0.1:443，客户端需能访问 13 的 TCP 443，内网解析器需能查询 11 的 DNS。无需双向免密、外部 DNS 或公网 CA。

## 快速执行（与下方手工步骤二选一）

先按第 1 节确认现场环境，在第 2 节设置 DNS。将 [nextcloud-13.sh](nextcloud-13.sh) 上传至 11 的 venti 家目录，使用 venti 执行下列命令。脚本需要 11 上已安装 TrustForge v0.1.1，13 上已安装 Apache、SSH、Nextcloud 和相关依赖。脚本比对本次现场 ED25519 指纹，若主机重装或换钥，请先重新核验。SSH 可能多次询问 13 的密码。

在 Windows 工作站的项目根目录执行以下命令。确认 11 对应的 SSH 主机指纹后再传输。

```powershell
scp .\docs\nextcloud-13.sh venti@10.0.0.11:~/
ssh venti@10.0.0.11
```

在 11 执行 `sed -i 's/\r$//' ~/nextcloud-13.sh && bash -n ~/nextcloud-13.sh`。以下步骤之间包含后台操作，不能连续运行三个阶段。

1. 在 11 执行 `bash ~/nextcloud-13.sh prepare`，备份配置，安装助手，加载临时证书，移除已销毁 IP。若仍有旧域名则暂时保留。新站点使用临时证书期间不要登录。
2. 按第 5 节表格登记服务后，在 11 执行 `bash ~/nextcloud-13.sh sync`。脚本只读查询本机 PostgreSQL，按服务 ID 安装目标配置，代替下载和手工复制 JSON。
3. 回到后台检查连接并申请证书。按第 7 节完成受信任的 HTTPS 验证和用户登录测试。若耗时超过 48 小时且临时证书已过期，核实现场状态后再处理，勿直接删除 current。
4. 验证通过后在 11 执行 `bash ~/nextcloud-13.sh finish`。该操作停用旧站点并将可信域名和 CLI URL 切换到新域名。只需核对第 7.1 节末尾的验收条件，无需再次运行手工切换命令。旧 DNS 和共享续期任务不会由脚本自动删除。

## 手工接入（第 1 至 7 节）

脚本方式可对照以下章节核查各阶段的操作。手工方式采用第 5 节下载 JSON 的办法，脚本方式采用 sync，选择其中一种即可。脚本备份存放在 13 的 `/root/tf-nextcloud.XXXXXXXX/` 随机目录，实际路径以终端输出为准。手工备份目录为 `/root/tf-nextcloud-backup/`。

## 1　确认现有站点及回退基准

**最终配置**　10.0.0.13 仅作为 DNS A 记录和 SSH 目标。Nextcloud 的 trusted_domains 仅保留 `nextcloud.trustforge.internal`，overwrite.cli.url 设为 `https://nextcloud.trustforge.internal`。不启用 IP 访问，不配置强制 overwritehost。证书由 11 签发，Apache 使用 nextcloud-443 健康检查和 apache2-reload 重载动作。

**2026-12-16 现场记录**　Nextcloud 35.0.0 已安装，维护模式关闭，无待升级数据库。10.0.0.38 已销毁，第 2 步清除该地址。旧站点证书已于 2026-11-10 18:58:35 UTC 到期，仅在过渡期保留旧配置。第 7 步验收新证书后停用旧站点。回退配置不会恢复旧证书的有效性。

现场已确认 Ubuntu 26.04.1、Apache 监听 80 和 443、PHP CLI 8.5.4、应用目录 /var/www/nextcloud、运行用户 www-data。原站点 nextcloud.internal.ventiwang.com 使用 /etc/apache2/sites-enabled/nextcloud.conf。切换前临时保留原域名、证书、私钥和默认站点顺序，新域名用独立的 Apache 虚拟主机访问同一个 Nextcloud。

**13 上执行，只读。** 留存原域名证书指纹与 HTTP 响应，后续对照。仅输出选定字段，不要对外发送完整 config.php 或任何私钥。

```bash
hostname -I
sudo ssh-keygen -lf /etc/ssh/ssh_host_ed25519_key.pub
sudo apache2ctl -S
sudo readlink -f /etc/apache2/sites-enabled/nextcloud.conf
sudo grep -Ei '^[[:space:]]*(</?VirtualHost|ServerName|ServerAlias|DocumentRoot|SSLCertificate(File|KeyFile|ChainFile)|Redirect|Rewrite(Cond|Rule)|Include|Alias|ProxyPass|SetHandler|UseCanonicalName)' /etc/apache2/sites-enabled/nextcloud.conf
cd /var/www/nextcloud && sudo -u www-data php occ status
for key in trusted_domains overwritehost overwriteprotocol overwrite.cli.url overwritewebroot; do
  printf '%s = ' "$key"
  sudo -u www-data php /var/www/nextcloud/occ config:system:get "$key" || echo '未设置或读取失败'
done
openssl s_client -connect 127.0.0.1:443 -servername nextcloud.internal.ventiwang.com </dev/null 2>/dev/null |
  openssl x509 -noout -fingerprint -sha256 -dates -ext subjectAltName
curl -ksSI --resolve nextcloud.internal.ventiwang.com:443:127.0.0.1 https://nextcloud.internal.ventiwang.com/ | grep -Ei '^(HTTP/|location:)'
```

只有这次无凭据的基准探测跳过客户端信任校验。若 occ 报错、维护模式开启、存在固定 overwritehost、通配 ServerAlias、旧域名强制跳转或子路径部署，先核实影响再变更。不要直接删除覆盖项。

**11 上执行。** 首次连接时与上一步主机指纹逐字核对，一致后才输入 yes。提示密码时使用 13 的 venti 密码。

```bash
hostname -I
systemctl is-active trustforge
ssh -o HostKeyAlgorithms=ssh-ed25519 venti@10.0.0.13 'hostname -I'
```

## 2　设置 DNS 与 Nextcloud 可信域名

登录 [TrustForge 中文后台](https://api.trustforge.internal/)，在 **DNS 管理 → 新增记录** 选择区域 `trustforge.internal`，主机记录填 `nextcloud`，类型 A，值 `10.0.0.13`，TTL 300 秒。已有相同记录可跳过，先处理冲突的 A、AAAA 或 CNAME。已有内网 DNS 时，可为该区域配置指向 11 的条件转发。

在 11 和 13 执行 `getent ahostsv4 nextcloud.trustforge.internal`，工作站执行 `nslookup nextcloud.trustforge.internal`，均应返回 10.0.0.13。

**13 上执行。** 以下以应用根目录 /var/www/nextcloud、运行用户 www-data 为例，按第 1 步调整路径和 PHP 版本。先备份配置，记录原来的可信域名和命令行 URL。

```bash
cd /var/www/nextcloud && sudo -u www-data php occ status
sudo -u www-data php occ config:system:get trusted_domains
sudo -u www-data php occ config:system:get overwrite.cli.url
```

**首次迁移时执行一次。** 先确认 installed 为 true。以下命令备份配置并整体替换可信域名数组，立即移除已销毁的 IP，临时保留旧域名至第 7 步。仅适用于本次已核实的主机。若已完成切换，不要重跑此段。

```bash
(
set -eu
cd /var/www/nextcloud
sudo install -d -m 700 /root/tf-nextcloud-backup
sudo install -m 600 config/config.php "/root/tf-nextcloud-backup/config.php.$(date +%Y%m%d-%H%M%S)"
sudo -u www-data php occ config:system:set trusted_domains --type=json \
  --value='["nextcloud.trustforge.internal","nextcloud.internal.ventiwang.com"]'
sudo -u www-data php occ config:system:get trusted_domains
)
```

若已确认旧域名不再服务任何客户端，可以在上面直接使用 `--value='["nextcloud.trustforge.internal"]'`，但正式证书部署前可能无法从浏览器访问。

## 3　为 13 单独生成部署凭据

**只在 11 执行。** 若已生成本机专用凭据，直接检查可读性。不要将 JSON 凭据或私钥传给 13。

```bash
sudo bash <<'BASH'
set -eu
umask 077
hostname -I | tr ' ' '\n' | grep -Fxq 10.0.0.11
cd /etc/trustforge/secrets
k=ssh-nextcloud.ed25519
if [ ! -e "$k" ] && [ ! -e ssh-nextcloud.json ]; then
  ssh-keygen -t ed25519 -N "" -f "$k" -C trustforge-nextcloud
fi
test -s "$k.pub" && test -s "$k" || exit 1
python3 - "$k" <<'PY'
import json, pathlib, sys
key = pathlib.Path(sys.argv[1]).read_text()
p = pathlib.Path("ssh-nextcloud.json")
data = dict(username="trustforge-deployer", privateKeyPem=key)
if p.exists():
    if json.loads(p.read_text()) != data:
        sys.exit("已有凭据不同，停止以免覆盖")
else:
    with p.open("x") as f:
        json.dump(data, f)
PY
chmod 600 "$k"
chown root:trustforge ssh-nextcloud.json
chmod 640 ssh-nextcloud.json
sudo -u trustforge test -r /etc/trustforge/secrets/ssh-nextcloud.json
echo "凭据可读"
BASH
```

**11 上继续执行。** 仅传输助手、安装器和公钥。请确认 13 的家目录中没有同名的其他项目文件。

```bash
(
set -eu
umask 077
dir=$(mktemp -d)
cd "$dir"
mkdir tf-nextcloud
sudo cat /opt/trustforge/deploy/bare-metal/install-target-helper.sh > tf-nextcloud/setup.sh
sudo cat /opt/trustforge/remote-helper/trustforge-certctl > tf-nextcloud/trustforge-certctl
sudo cat /etc/trustforge/secrets/ssh-nextcloud.ed25519.pub > tf-nextcloud/deploy.pub
scp -r tf-nextcloud venti@10.0.0.13:~/
)
```

## 4　安装离线助手并注册带域名的健康检查

**13 上执行。** 仅用于首次安装。已安装助手时先核对授权公钥、动作文件和现有服务，避免影响共用助手。脚本在副本中替换 apt-get 命令，保留 if 语法。缺少依赖时先从内网软件源补齐。

```bash
WEB=apache2
(
set -eu
hostname -I | tr ' ' '\n' | grep -Fxq 10.0.0.13
systemctl is-active "$WEB"
systemctl is-active ssh
cd ~/tf-nextcloud
for cmd in openssl python3 sudo ssh-keygen; do command -v "$cmd"; done
sudo test -x /usr/sbin/visudo
sudo test ! -e /usr/local/sbin/trustforge-certctl || { echo '已有助手，停止'; exit 1; }
sed 's/^[[:space:]]*apt-get -qq .*/        :/' setup.sh > offline.sh
if grep -Eq '^[[:space:]]*apt(-get)? ' offline.sh; then echo '安装器版本不同'; exit 1; fi
bash -n offline.sh
sudo bash offline.sh --helper-path "$PWD/trustforge-certctl" \
  --authorized-key-file "$PWD/deploy.pub" --reload-action-id "$WEB-reload" \
  --reload-cmd "/usr/bin/systemctl reload $WEB"
)
```

**13 上继续执行。** 给 Nextcloud 单独登记 SNI，避免多站点共用 443 时检查到别的证书。

```bash
sudo python3 - <<'PY'
import json, pathlib
p = pathlib.Path("/etc/trustforge/actions.json")
a = json.loads(p.read_text())
cmd = ["/usr/local/libexec/trustforge/check-tls", "{service_id}", "443", "nextcloud.trustforge.internal"]
if a.setdefault("nextcloud-443", cmd) != cmd:
    raise SystemExit("同名动作已存在，请核对")
p.write_text(json.dumps(a, indent=2) + "\n")
print("动作列表", list(a))
PY
```

**11 上测试部署身份。** 输入的命令应输出 trustforge-deployer。主机指纹异常时停止，不关闭主机验证。

```bash
sudo ssh -o UserKnownHostsFile="$HOME/.ssh/known_hosts" -o StrictHostKeyChecking=yes \
  -o BatchMode=yes -o IdentitiesOnly=yes -o HostKeyAlgorithms=ssh-ed25519 \
  -i /etc/trustforge/secrets/ssh-nextcloud.ed25519 trustforge-deployer@10.0.0.13 whoami
```

## 5　登记服务并安装服务配置

在后台 **服务器管理 → ＋ 登记服务** 填写下表。已有同域名服务时先核对现有配置，避免重复登记。保存前复核所有字段，v0.1.1 的“设置”只能调整启用与续期策略。

| 字段 | 值 |
|---|---|
| 服务名称 | Nextcloud |
| 主机名或 IP / SSH 端口 | 10.0.0.13 / 22 |
| 负责人 / 环境 | venti / production |
| 域名 | nextcloud.trustforge.internal |
| SSH 主机指纹 | `SHA256:xMv/aANuTohWdUiMMmx/6yYIsTrSjhJ1NqQk2BNE0i4`（与 13 现场核对） |
| SSH 凭据引用 | `secret://file//etc/trustforge/secrets/ssh-nextcloud.json` |
| 部署路径 | `/etc/trustforge/tls/nextcloud/current` |
| 重载动作 | `apache2-reload` |
| 健康检查 | `nextcloud-443` |
| 私钥属主 / 属组 | root / root |

点击 **登记服务 → Nextcloud 所在行的部署配置 → 下载配置**。文件名是本次服务 ID 去掉连字符后的 32 位字符串。不要使用任务编号或 Office 的文件。核对预览中三个文件名为 certificate.pem、chain.pem、private-key.pem，父目录均为上表中的 current。

**管理工作站 Windows PowerShell**，在下载目录执行，粘贴后台显示的文件名（含 .json）。

```powershell
$file = Read-Host 'Nextcloud 配置文件名'
if ($file -cnotmatch '^[0-9a-f]{32}\.json$') { throw '请核对服务配置文件名' }
scp "./$file" venti@10.0.0.13:~/tf-nextcloud/
```

**13 上执行。** 只接受单个服务文件。校验内容后写入 root 专用目录。按实际服务选择 WEB。

```bash
WEB=apache2
(
set -eu
cd ~/tf-nextcloud
set -- *.json
[[ $# == 1 && $1 =~ ^[0-9a-f]{32}\.json$ ]] || { echo '请只保留此次下载的 JSON'; exit 1; }
sudo python3 - "$1" "$WEB" <<'PY'
import json,sys,pathlib,os
name,web = sys.argv[1:]
c = json.loads(pathlib.Path(name).read_text())
base = "/etc/trustforge/tls/nextcloud/current/"
expected = dict(certificatePath=base+"certificate.pem", chainPath=base+"chain.pem",
    privateKeyPath=base+"private-key.pem", fileOwner="root", fileGroup="root", fileMode="0600",
    remoteHelperId="trustforge-certctl-v1", reloadActionId=web+"-reload", healthCheckId="nextcloud-443")
if c != expected:
    raise SystemExit("请核对后台字段 " + str([k for k in expected if c.get(k)!=expected[k]]))
os.umask(0o077)
dst = pathlib.Path("/etc/trustforge/services") / name
if dst.exists():
    if json.loads(dst.read_text()) != c: raise SystemExit("已有不同配置，停止")
else:
    with dst.open("x") as f: json.dump(c,f)
os.chown(dst,0,0)
dst.chmod(0o600)
print(dst)
PY
)
```

对照后台弹窗确认打印的完整路径一致。该文件只描述部署路径和动作，凭据文件 ssh-nextcloud.json 必须留在 11。

## 6　准备首次 HTTPS 切换

**13 上执行。** 仅为新域名创建临时证书，保留原站点现有证书路径。临时证书只用于部署自检，正式签发通过前不要在新域名登录或发送业务数据。

```bash
sudo bash <<'BASH'
set -eu
umask 077
base=/etc/trustforge/tls/nextcloud
install -d -m 0755 "$base"
cd "$base"
if [ -e current ] || [ -L current ]; then echo 'current 已存在，请先核对'; exit 1; fi
mkdir bootstrap
openssl req -x509 -newkey rsa:2048 -nodes -days 2 \
  -subj /CN=nextcloud.trustforge.internal -addext subjectAltName=DNS:nextcloud.trustforge.internal \
  -keyout bootstrap/private-key.pem -out bootstrap/chain.pem
cp bootstrap/chain.pem bootstrap/certificate.pem
ln -s "$base/bootstrap" current
BASH
```

### 创建独立的 Apache 站点

13 上备份旧配置，再新建一个排序靠后的站点文件。以下配置匹配现场应用根路径和目录权限。原站的 HTTP-01 路径保持不动，新站通过 TrustForge 的 DNS-01 验证。临时证书阶段不设置 HSTS。正式证书验证通过、客户端已信任根证书且续期可靠后，再按原站策略在新站 443 块启用 HSTS。

```bash
(
set -eu
src=/etc/apache2/sites-enabled/nextcloud.conf
dst=/etc/apache2/sites-available/zz-nextcloud-trustforge.conf
sudo test ! -e "$dst" || { echo '新站点文件已存在，请先核查'; exit 1; }
sudo install -d -m 700 /root/tf-nextcloud-backup
sudo install -m 600 "$src" "/root/tf-nextcloud-backup/nextcloud.conf.$(date +%Y%m%d-%H%M%S)"
sudo test -s /etc/trustforge/tls/nextcloud/current/chain.pem
sudo test -s /etc/trustforge/tls/nextcloud/current/private-key.pem
sudo tee "$dst" >/dev/null <<'APACHE'
<VirtualHost *:80>
    ServerName nextcloud.trustforge.internal
    Redirect 308 / https://nextcloud.trustforge.internal/
</VirtualHost>

<VirtualHost *:443>
    ServerName nextcloud.trustforge.internal
    DocumentRoot /var/www/nextcloud
    SSLEngine on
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
)
```

```bash
sudo a2ensite zz-nextcloud-trustforge.conf && sudo apache2ctl configtest && sudo apache2ctl -S
```

确认原域名仍是 80 和 443 的默认站点、新域名在两个端口各出现一次，再执行 `sudo systemctl reload apache2`。检查失败时先执行 `sudo a2dissite zz-nextcloud-trustforge.conf`，修正副本后再启用。执行 `curl -sSI --resolve nextcloud.trustforge.internal:80:127.0.0.1 http://nextcloud.trustforge.internal/status.php`，确认 Location 为 https://nextcloud.trustforge.internal/status.php。

### 检查新旧入口

13 必须能通过 127.0.0.1:443 访问同一个站点。以下命令无报错并打印“证书匹配”后，再在后台点击 **服务器管理 → Nextcloud → 检查连接**。预期看到“SSH 和部署配置检查通过”。

```bash
(
set -eu
cd ~/tf-nextcloud
set -- *.json
[[ $# == 1 && $1 =~ ^[0-9a-f]{32}\.json$ ]] || exit 1
sudo /usr/local/libexec/trustforge/check-tls "${1%.json}" 443 nextcloud.trustforge.internal
echo '证书匹配'
)
```

## 7　签发、验证和续期

1. 进入 **证书管理 → ＋ 申请证书**，选择 Nextcloud，复核域名后点击 **确认申请**。系统通过内网 DNS-01 验证，私钥在 13 生成。无需开放公网 80 端口。
2. 打开 **签发任务**，记录任务编号并等待成功。失败时按下表排查，避免连续提交。13 上执行 `sudo readlink -f /etc/trustforge/tls/nextcloud/current`，应已指向 /var/lib/trustforge/releases 下的正式版本。
3. **11 上执行**以下验证。不使用 -k。预期返回 Nextcloud 状态 JSON，installed 为 true，maintenance 为 false。若部署在子路径，请同步修改 URL。

```bash
sudo curl --fail --show-error --silent --cacert /etc/trustforge/secrets/root_ca.crt \
  https://nextcloud.trustforge.internal/status.php
openssl s_client -connect 10.0.0.13:443 -servername nextcloud.trustforge.internal </dev/null 2>/dev/null |
  openssl x509 -noout -subject -issuer -dates -serial -ext subjectAltName
```

4. 从可信渠道分发 11 上的公开根证书 `/etc/trustforge/secrets/root_ca.crt`，通过独立渠道核对 SHA-256 指纹后导入客户端受信任根证书库。浏览器打开 https://nextcloud.trustforge.internal/，检查无警告、登录、上传、下载和 WebDAV 同步。配置了 Office 集成时额外测试打开、编辑和保存文档，确保两端互相解析并信任内网 CA。
5. 按下方步骤完成单域名切换。
6. **自动续期 → Nextcloud → 调整策略**，确认服务与续期均开启。提前量必须短于实际证书寿命，默认有效期 90 天，提前 30 天（43200 分钟）续期。到首次自动续期后，复查任务时间、证书序列号变化与有效期延长。一次手动签发只能证明首次部署成功。

### 7.1　正式切换为单域名

**仅在新站点证书链、登录和文件读写验证通过后，在 13 执行。** 先检查新站点已启用、能读到正式证书，随后停用旧虚拟主机。保留旧文件备查。若配置检查或重载失败，恢复原站点的启用状态并停止。

```bash
(
set -eu
cd /var/www/nextcloud
sudo a2query -s zz-nextcloud-trustforge
sudo readlink -f /etc/trustforge/tls/nextcloud/current | grep -q '^/var/lib/trustforge/releases/'
sudo apache2ctl configtest
sudo a2dissite nextcloud.conf
if ! sudo apache2ctl configtest || ! sudo systemctl reload apache2; then
  sudo a2ensite nextcloud.conf
  sudo apache2ctl configtest && sudo systemctl reload apache2
  exit 1
fi
sudo -u www-data php occ config:system:set overwrite.cli.url --value=https://nextcloud.trustforge.internal
sudo -u www-data php occ config:system:set trusted_domains --type=json --value='["nextcloud.trustforge.internal"]'
sudo -u www-data php occ config:system:get trusted_domains
sudo -u www-data php occ config:system:get overwrite.cli.url
sudo apache2ctl -S
)
```

验收时 trusted_domains 只输出新域名，Apache 的 Nextcloud 站点只剩新域名的 80 和 443。重新验证第 7 步的 HTTPS 和 Office 回写。更新桌面客户端、移动端、WebDAV 挂载、监控、身份认证回调和 Office 回调中的旧地址。检查原 DNS 和续期计划，仅清理已确认归属旧 Nextcloud 的记录与任务，不停用其他服务共用的 CA 或定时器。原有 Office 服务仍指向 10.0.0.12。

## 8　故障定位与回退

| 现象 | 优先检查 |
|---|---|
| sync 成功，finish 报 curl (60) self-signed certificate | sync 仅核对当前站点和磁盘证书是否匹配，临时证书也能通过。先在签发任务中查看 Nextcloud，若尚未提交则按第 7 节申请。签发成功后核实 current 指向正式版本，检查实际证书链和 status.php，验证通过再运行 finish。旧脚本随后出现的 JSONDecodeError 是空响应引起的，不需要修改服务 JSON |
| sync 报 reloadActionId、healthCheckId 不匹配 | 13 上用 `sudo cat /etc/trustforge/actions.json` 核对动作，11 上核对 managed_services 的 reload_action_id 与 health_check_id。该站应为 apache2-reload 和 nextcloud-443。不要沿用控制台默认的 nginx-reload 和 tls-health-443。修正原记录后重新执行 sync，无需重装助手 |
| Connecting 提示 secrets/ 权限不足 | 在 11 检查凭据引用是否包含 ssh-nextcloud.json，运行 `sudo -u trustforge test -r /etc/trustforge/secrets/ssh-nextcloud.json && echo OK`。不要放宽目录权限。登记错误时暂停任务，按变更流程修复服务记录 |
| services/…json 不存在 | 对比报错中的服务 ID 与第 5 步后台路径，重新下载该服务的部署配置并安装到 13 |
| SSH 指纹不匹配 | 在 13 控制台重查 ED25519 主机指纹，确认目标和 SSH 主机密钥后再处理 |
| unexpected token fi | 从原始 setup.sh 重新生成副本，用冒号替换 apt-get，不删除整个条件分支 |
| current 不是软链接 | 先核查原证书用途。不得直接删除或覆盖已有目录 |
| TLS 检查失败 | 在 13 对照动作名、SNI、127.0.0.1:443、站点配置和 current 指向，查看对应 Web 服务日志 |
| DNS-01 失败 | 核对签发域名、授权区域和 CA 使用的内网 DNS，查看 11 上 `sudo journalctl -u trustforge -n 80 --no-pager` |
| 浏览器提示不受信任 / Nextcloud 拒绝域名 | 分别检查客户端根证书链、域名 SAN 和 Nextcloud trusted_domains |

### 8.1　本次 sync 失败的定位与修复

首次提示“需要唯一一条匹配的服务记录”时，查询返回零条或多条，现场未记录具体原因。后续传输 service.json 成功，说明已找到唯一记录。第二次报错明确列出 reloadActionId 和 healthCheckId，13 尚未写入配置。此时先在 13 运行 `sudo cat /etc/trustforge/actions.json`，确认 apache2-reload 对应 systemctl reload apache2，nextcloud-443 使用带域名的 check-tls。再在 11 只读检查登记值。

```bash
sudo -u postgres psql -X -d trustforge <<'SQL'
SELECT id, name, host, port, sans, host_key_fingerprint, ssh_credential_ref,
       reload_action_id, health_check_id
FROM managed_services WHERE host='10.0.0.13' OR name='Nextcloud';
SQL
```

当时唯一记录为 nginx-reload 和 tls-health-443。v0.1.1 后台不能编辑这两个字段。现场更正记录返回 UPDATE 1。下列复现命令增加了服务 ID、旧值及活动任务检查，**仅供同一记录再次出现相同问题时使用**。先备份数据库，确认无进行中的任务。已修复的实例不要执行。

```bash
sudo -u postgres psql -X -v ON_ERROR_STOP=1 -d trustforge <<'SQL'
UPDATE managed_services AS s
SET reload_action_id='apache2-reload', health_check_id='nextcloud-443', updated_at=now()
WHERE s.id='f0512a02-570d-4d41-8ed1-8f1622992909'
  AND s.host='10.0.0.13' AND s.port=22
  AND to_jsonb(s.sans)='["nextcloud.trustforge.internal"]'::jsonb
  AND s.ssh_credential_ref='secret://file//etc/trustforge/secrets/ssh-nextcloud.json'
  AND s.host_key_fingerprint='SHA256:xMv/aANuTohWdUiMMmx/6yYIsTrSjhJ1NqQk2BNE0i4'
  AND s.reload_action_id='nginx-reload' AND s.health_check_id='tls-health-443'
  AND NOT EXISTS (
      SELECT 1 FROM certificate_jobs j WHERE j.service_id=s.id
        AND j.state IN ('Queued','Connecting','GeneratingCsr','CreatingOrder',
          'AwaitingChallenge','Signing','Staging','Activating','Verifying'))
RETURNING s.id, s.name, s.reload_action_id, s.health_check_id;
SQL
```

UPDATE 0 时复查查询结果及任务状态，不放宽条件。UPDATE 1 后执行 `bash ~/nextcloud-13.sh sync`。本次结果为“服务配置和 SNI 证书匹配”。随后曾直接执行 finish，因临时自签名证书被拒绝而中止，旧站点仍启用。回到第 7 节完成正式签发后再运行 finish 成功。当前仓库脚本在传输前提示错误动作值，且 curl 失败时不再尝试解析空响应。

### 8.2　回退

先在后台停用该服务并确认没有进行中的签发任务。优先修复新域名。若必须恢复旧站点，先确保旧域名的 DNS 与有效证书可用。已过期的证书不能用于恢复可信访问。禁止恢复已销毁的 IP。

```bash
(
set -eu
cd /var/www/nextcloud
sudo a2ensite nextcloud.conf
sudo apache2ctl configtest && sudo systemctl reload apache2 || exit 1
sudo -u www-data php occ config:system:set trusted_domains --type=json \
  --value='["nextcloud.internal.ventiwang.com","nextcloud.trustforge.internal"]'
sudo -u www-data php occ config:system:set overwrite.cli.url --value=https://nextcloud.internal.ventiwang.com
)
```

确认旧入口完成登录验证后，才可按需停用新站点并重载。不要直接覆盖整个 config.php，保留其他业务变更和证书版本。

### 8.3　子服务器双向 HTTPS 验证

13 访问 Office 最初出现 `curl (6)`，修复 DNS 后已解析到 10.0.0.12，随后出现 `curl (60) unable to get local issuer certificate`。11 使用指定的 TrustForge 根证书访问 Office 返回 true。现场已向 12 和 13 复制公开根证书，但第一次只在 11 执行了系统信任库更新。需要在每台发起 HTTPS 请求的机器上分别建立信任。

在 11 通过可信终端获取根证书 SHA-256 指纹。只复制公开证书，不复制私钥。

```bash
sudo install -m 0644 /etc/trustforge/secrets/root_ca.crt ~/trustforge-root-ca.crt
openssl x509 -in ~/trustforge-root-ca.crt -noout -subject -fingerprint -sha256
for ip in 10.0.0.12 10.0.0.13; do
  scp ~/trustforge-root-ca.crt "venti@$ip:~/"
done
```

在 **12 和 13 各自** 执行。先核对下方命令输出与 11 的指纹完全一致，若不一致立即停止。通过后台安装过同一根证书的主机可直接验证，避免重复导入。

```bash
openssl x509 -in ~/trustforge-root-ca.crt -noout -subject -fingerprint -sha256
```

```bash
sudo install -m 0644 ~/trustforge-root-ca.crt /usr/local/share/ca-certificates/trustforge-root-ca.crt &&
sudo update-ca-certificates &&
openssl verify -CAfile /etc/ssl/certs/ca-certificates.crt ~/trustforge-root-ca.crt
```

回到 **11**，通过 SSH 让两台子服务器各自使用系统默认信任库发起请求。不要添加 `-k` 或指定单独的 CA 文件。

```bash
ssh venti@10.0.0.13 'curl -fsS https://office.trustforge.internal/healthcheck'
echo
ssh venti@10.0.0.12 'curl -fsS https://nextcloud.trustforge.internal/status.php'
echo
```

这两项检查覆盖域名解析、TLS 和 HTTP 健康接口。应用内另需用实际账号打开、编辑并保存文档，关闭后重新打开确认修改已回写。

## 9　现场验收记录

| 项目 | 验收证据 | 结果 |
|---|---|---|
| 目标环境 | 10.0.0.13，Apache2，Nextcloud 35.0.0，原站点 nextcloud.conf | 已核实 |
| 服务登记与同步 | 13 上的 /etc/trustforge/services/f0512a02570d4d418ed18f1622992909.json，SNI 匹配 | 已通过 |
| 正式签发 | 管理员确认签发成功，未提供任务 ID、序列号和到期时间 | 已完成 |
| 正式切换 | 管理员确认 finish 成功，脚本校验正式版本、证书链与 status.php | 已完成 |
| 子服务器根证书 | 12 与 13 均核对指纹并安装，openssl verify 均返回 OK | 已通过 |
| Nextcloud → Office | 13 使用默认信任库访问 /healthcheck，返回 true | 已通过 |
| Office → Nextcloud | 12 访问 /status.php，版本 35.0.4，已安装、无维护、无需数据库升级 | 已通过 |
| 业务与离线运行 | 浏览器登录、上传下载、WebDAV、Office 回写及旧任务清理 | 待现场核验 |
| 自动续期 | 首次自动任务 ID、新序列号、到期时间 | 待观察 |

核对资料：[Nextcloud 可信域名](https://docs.nextcloud.com/server/stable/admin_manual/configuration_server/config_sample_php_parameters.html#trusted-domains) · [occ 命令](https://docs.nextcloud.com/server/stable/admin_manual/occ_apps.html) · [Apache 基于名称的虚拟主机](https://httpd.apache.org/docs/2.4/vhosts/name-based.html) · [TrustForge 后台说明](../deploy/CONSOLE.md)。这些链接仅供查阅，部署命令不访问外网。
