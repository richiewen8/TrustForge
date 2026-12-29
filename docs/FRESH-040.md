# TrustForge v0.4.2 与 Mailnora v0.0.15 部署与恢复

## CA 阶段续装

适用范围为 v0.4.1 或 v0.4.2 默认域名布局的一体机，已写入安装状态，PostgreSQL 17 迁移已到 ServiceLifecycle，TrustForge 和 DNS 正常运行，尚未生成根 CA。常见情况是旧版编译 Step CA 时无法解析 proxy.golang.org。不要重复全新安装，不需要删除数据库、修改用户目录权限、安装 Go 或使用旧版临时脚本。续装将短暂重启 API 和 DNS。请先拍虚拟机快照。

示例的主域名来自首次命令的 --zone trustforge.internal。全新安装可省略 --zone 在终端输入。续装会读 /var/lib/trustforge/install.json 的 primaryZone，指定不同值会停止。不要用续装更换域名。安装包内置 Linux amd64 Step CA，仍需访问 Debian 软件源及 Keycloak 下载站点。若已安装 Step CLI 则复用。

在 Windows 的安装包目录执行

```powershell
scp .\trustforge-0.4.2-linux.tar.gz .\trustforge-0.4.2-linux.tar.gz.sha256 venti@192.168.77.11:~/
```

在主机执行，使用新解压的目录。确认输出的域名、管理员邮箱和 IP 对应当前环境。

```bash
cd ~ && sha256sum -c trustforge-0.4.2-linux.tar.gz.sha256 &&
tar -xzf trustforge-0.4.2-linux.tar.gz &&
cd trustforge-0.4.2-linux && sha256sum --quiet -c SHA256SUMS &&
sudo env TF_INSTALL_IP=192.168.77.11 bash deploy/bare-metal/install.sh --resume-ca --all-in-one --zone trustforge.internal --admin-email admin@trustforge.internal --check-only &&
sudo env TF_INSTALL_IP=192.168.77.11 bash deploy/bare-metal/install.sh --resume-ca --all-in-one --zone trustforge.internal --admin-email admin@trustforge.internal --yes
```

预检通过才会执行续装。保留已有数据库、DNS 配置及密码，更新主程序和部署工具，接着执行 CA、DNS 验证、Keycloak、HTTPS、管理员初始化与备份计划。参考下文数据库验收和首次登录。已有 CA、OIDC 或 HTTPS 配置时不要删除保护文件或重复执行，按实际失败阶段检查。需要整体回滚时恢复续装前的整机快照。

## 全新安装

仅用于空白服务器。主机使用 PostgreSQL 17 的本地 17/main 集群，trustforge、keycloak、stepca 各用独立数据库和角色。Keycloak 生产模式通过本机 Nginx 终止 HTTPS。无需向局域网开放 5432 或 8280。域名、密钥、DNS 配置及部分审计文件仍在文件系统中。Mailnora 单独使用 RocksDB，安装器不需要 PostgreSQL。

适用于两台全新 Debian 13.8 amd64 虚拟机，登录账号 venti 有 sudo 权限。以下配套脚本专用于此拓扑。先为两台旧机拍摄关机快照，断开旧机网卡，再用干净系统接替原 IP。不要把旧数据盘、Keycloak、数据库或 CA 目录挂回新机。在旧机上重跑安装会复用已有状态。保留 VPN 和离线签名机。主机需可安装依赖，并保持时间同步。核实新机控制台输出的 SSH 主机指纹再接受 SSH 连接，切勿忽略主机密钥变化。

## 0. 新机准备

两台机器分别在控制台以 root 执行以下命令。假定安装 Debian 时已创建 venti。已有 sudo 权限时可以先运行 sudo -i。安装前使用可访问软件源的 DNS 和默认路由，主机还需联网下载 .NET、Smallstep 和 Keycloak 等依赖。安装后按实际网络配置持久化内网 DNS。

```bash
apt-get update &&
apt-get install -y sudo openssh-server ca-certificates curl openssl iproute2 bind9-dnsutils python3 libstdc++6 procps util-linux gpg tar gzip &&
usermod -aG sudo venti &&
systemctl enable --now ssh &&
ssh-keygen -lf /etc/ssh/ssh_host_ed25519_key.pub
ip -br -4 address
```

重新登录 venti 验证 sudo。固定内网 IPv4，主机 192.168.77.11，邮件机 192.168.77.15。使用新装系统盘，避免旧机同时占用地址。软件包支持 Debian 13 的 amd64 系列，安装程序通过 /etc/os-release 的 VERSION_ID=13 检测。Debian 版解压目录名为 trustforge-0.4.2-linux，请单独解压。

## 1. Windows PowerShell 传包

在两个安装包和对应 .sha256 所在目录执行。邮件包单独提供。先通过受信渠道核对文件摘要。

```powershell
scp .\trustforge-0.4.2-linux.tar.gz .\trustforge-0.4.2-linux.tar.gz.sha256 venti@192.168.77.11:~/
scp .\mailnora-v0.0.15-debian-13-amd64-offline.tar .\mailnora-v0.0.15-debian-13-amd64-offline.tar.sha256 venti@192.168.77.15:~/
```

## 2. 主机 192.168.77.11

```bash
cd ~ && sha256sum -c trustforge-0.4.2-linux.tar.gz.sha256 &&
tar -xzf trustforge-0.4.2-linux.tar.gz &&
cd trustforge-0.4.2-linux && sha256sum --quiet -c SHA256SUMS &&
sudo env TF_INSTALL_IP=192.168.77.11 bash deploy/bare-metal/install.sh --all-in-one --zone trustforge.internal --admin-email admin@trustforge.internal --yes &&
sudo cat /etc/trustforge/secrets/initial-superadmin.txt
```

用可信终端私下交接临时密码。Windows 先核对新 CA 指纹及安装程序，再按首次接入流程重新建立信任。不要复用旧设备绑定或把仅能验证旧 CA 的终端直接切到新 CA。验收后按指纹移除旧测试根。新 CA 如启用离线签名，在离线机新建独立空目录运行本版本 rotate.py offline-init，仅传 signing.pem 公钥到主机并用 sudo trustforge-ca pin ~/signing.pem 核对离线指纹。保留旧离线材料用于快照恢复。

访问 https://portal.trustforge.internal/ 用 admin 改密并绑定动态口令。验证第二次登录后删除临时密码文件。只预置一名超级管理员。其他人员用个人账号分配岗位角色，避免共享密码。Keycloak master 与 Mailnora 独立应急账号使用独立凭证。超级管理员的联系地址 admin@trustforge.internal 不会自动接管同名本地系统邮箱。

在 DNS 管理增加 mail 的 A 记录 192.168.77.15 和 @ 的 MX 记录 10 mail.trustforge.internal.。邮件机和办公电脑使用 192.168.77.11 解析企业域。

### 主机数据库验收

```bash
sudo systemctl is-active postgresql@17-main keycloak step-ca trustforge
sudo systemctl show keycloak -p ExecStart
sudo -u postgres psql -X -d postgres -c "SELECT datname,pg_get_userbyid(datdba),pg_size_pretty(pg_database_size(datname)) FROM pg_database WHERE datname IN ('trustforge','keycloak','stepca');"
sudo systemctl list-timers 'trustforge-db-*'
sudo trustforge-db list
sudo cat /var/lib/trustforge-db/status.json
```

确认三库均有业务表、Keycloak 命令包含 start --import-realm、已有一组验证过的备份。在「系统运维 → 数据库管理中心」查看最近采集时间、版本、容量、连接数、备份盘剩余空间和恢复验证结果。仅平台管理员及继承该权限的超级管理员可见。

在「告警中心 → 邮件通知设置」填写 SMTP、发件人和实际可收件的运维邮箱，启用后发送测试邮件。监测过期、数据库连接或版本异常、备份失败、26 小时未完成备份、备份盘可用空间少于 1 GiB 时发送告警。同一问题每 6 小时提醒，恢复后通知。须保证平台进程、DNS 和 SMTP 可用。建议另设外部探活覆盖整机断电或平台无法启动的情况。

## 3. 邮件机 192.168.77.15

容量增长较快时，建议先把独立数据盘通过 UUID 持久挂载到 /var/lib/mailnora。请先核实设备、挂载和剩余空间，不要直接格式化未知磁盘。新盘必须为空，可包含空的 lost+found。服务启动会等待系统挂载，安装时仅对空挂载根目录设置服务账号权限。没有单独挂载时邮件会占用系统盘。附件如使用独立路径，也需持久挂载并单独备份。

```bash
lsblk -f
findmnt -T /var/lib/mailnora || findmnt -T /var/lib
df -h /var/lib/mailnora /var/lib
```

将邮件机的 DNS 持久设为 192.168.77.11。以下两条命令应分别返回 192.168.77.15 和 10 mail.trustforge.internal.。安装器使用 dig 检查实际 A、MX 记录，无需 systemd-resolved。

```bash
dig +short mail.trustforge.internal A
dig +short trustforge.internal MX
```

```bash
cd ~ && kit=mailnora-v0.0.15-debian-13-amd64-offline &&
sha256sum -c "$kit.tar.sha256" && tar -xf "$kit.tar" &&
sudo bash "$kit/install-debian.sh" --offline --mail-domain trustforge.internal mail.trustforge.internal &&
sudo ssh-keygen -lf /etc/ssh/ssh_host_ed25519_key.pub
sudo journalctl -u mailnora -b --no-pager
```

日志中的初始化密码仅限本机查看。Windows 另开窗口保持隧道。

```powershell
ssh -N -L 18080:127.0.0.1:8080 venti@192.168.77.15
```

打开 http://127.0.0.1:18080/admin/ ，用临时 admin 完成向导。选内部目录、RocksDB /var/lib/mailnora/、邮箱域 trustforge.internal 和本地 admin@trustforge.internal。保留 8080 并限制外部访问，配置 443、465、993。验证本地应急登录。

## 4. 下发 HTTPS 证书

主机执行以下命令，输入刚才邮件机的 ED25519 指纹。需允许 venti 从主机 SSH 到邮件机。脚本只传公钥、根证书和助手。

```bash
cd ~/trustforge-0.4.2-linux && bash deploy/mailnora/prepare.sh
```

在服务器管理手动登记 Mailnora，域名 mail.trustforge.internal，地址 192.168.77.15，端口 22，使用上面的指纹。SSH 凭据引用填 `secret://file//var/lib/trustforge/enrollment/mailnora-77.json`，部署路径 `/etc/trustforge/tls/mail/current`，属主和组 root，权限 0600，动作 mailnora-publish，检查 mailnora-check。在部署配置取服务 ID。

邮件机先与主机输出核对压缩包 SHA256，确认相同后再运行第二段，输入服务 ID，并独立核对新根指纹。

```bash
sha256sum ~/mailnora-target-77.tar.gz
```

```bash
mkdir -m 700 ~/tf-mailnora-setup && cd ~/tf-mailnora-setup &&
tar xzf ~/mailnora-target-77.tar.gz && sudo bash setup-mail.sh
```

主机后台检查连接，为 Mailnora 申请并部署证书。邮件机本地管理界面将默认证书链及私钥分别指向 /etc/mailnora-trustforge/current/chain.pem 和 /etc/mailnora-trustforge/current/private-key.pem，保存后执行以下命令。三个端口均须通过。

```bash
cd ~/tf-mailnora-setup && sudo systemctl restart mailnora && sudo bash verify-mail.sh
```

## 5. 统一登录与邮箱管理

主机执行以下命令，输入 AUTO 和 YES。将输出的 MAILNORA_PROVISION_HASH 整行私下交给邮件机操作员，禁止传输原始令牌。

```bash
sudo bash /opt/trustforge/deploy/bare-metal/configure-mailnora.sh
```

邮件机执行以下命令，粘贴摘要行。仅首次接入使用，失败自动恢复环境文件。

```bash
cd ~/tf-mailnora-setup && sudo bash connect.sh
```

主机执行 `curl -fsS https://mail.trustforge.internal/api/sso`，确认 admin_sso 为 true、client_id 为 tf-mailnora。在企业邮箱管理运行连接诊断、立即同步。验证 admin 可通过管理入口访问系统配置，普通员工不可访问。保留独立登录。不要通过员工邮箱组给管理员提权。

## 6. 验收与恢复

新建 xiaowang，验证邮箱归属并核对 Mailnora 组。首次登录后核对邮箱 ID、收发信、冻结及恢复。用超级管理员及平台管理员分别在统一权限中心选择普通员工，点「初始化密码」，核实本人后确认登录名。临时密码只显示一次。员工下次登录必须改密。验证旧密码失败，普通员工、本人及受保护账号不可走此流程。已签发令牌及第三方会话可能保留至到期。

如需回退，关闭并隔离两台新机，同步恢复两台旧机快照及配套客户端信任、离线材料和 DNS。回退会丢失切换后的新增邮件与账号，先单独备份。

### 数据库日常备份与单库恢复

主机完成首次安装时执行一次备份，之后每天服务器本地时间 02:15 逐库在线备份。每个归档都恢复到独立临时库，校验业务表后清理临时库。仅保留最近 7 组成功备份。/var/lib/trustforge-db/private 为 root 专用目录，压缩文件含敏感资料，不提供独立加密。请使用加密磁盘，并另配平台的加密异机灾备。临时库需要额外磁盘空间。三库按顺序快照，涉及跨库回退时优先使用同一维护窗口的完整灾备。

```bash
sudo systemctl start trustforge-db-backup.service
sudo journalctl -u trustforge-db-backup --no-pager -n 20
sudo trustforge-db list
```

实际恢复会中断三个服务，回退该库在备份之后的更改。先隔离外部写入、拍摄快照，并确认没有签发、轮换或其他维护任务。以下命令会要求输入库名、备份编号并二次确认。先检查校验和并恢复到临时库，再停服并交换库名。原库保留为禁止连接的 *_old_*。若切换失败请检查服务及库名，核实原库完整后再启动。禁止混用其他 CA 的配置、证书和私钥。

```bash
sudo trustforge-db list
read -rp '数据库 trustforge / keycloak / stepca: ' db
read -rp '备份编号: ' stamp
sudo trustforge-db restore "$db" "$stamp" &&
sudo systemctl is-active trustforge keycloak step-ca
```

验收登录、权限、证书签发和审计，确认无需回退再由 DBA 清理保留库。完整灾备还需恢复 /etc/trustforge、/etc/step-ca 等文件，按备份清单核对全部三个 dump。切勿只恢复 trustforge.dump 就上线。

### 邮件数据独立管理

在初始化 Mailnora 前为 /var/lib/mailnora 准备容量充足的持久磁盘，按用户数、附件量和保留期定期评估增长。检查 /srv/mailnora/online 及另配的对象存储。单独安排邮箱备份、异机复制和恢复演练。禁止把运行中的 RocksDB 文件逐个复制作为一致备份。新机如使用本地目录，可在停服窗口对邮件数据、配置、证书及附件盘做一致性快照，恢复到隔离主机后验证收发和附件。TrustForge 的数据库定时任务不访问邮件机。
