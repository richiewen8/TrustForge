# TrustForge 中文管理后台

v0.2.0 一体机统一使用 `https://portal.trustforge.internal/`。日常管理直接在工作台侧栏完成。API 首页跳转到工作台，`https://api.trustforge.internal/emergency` 保留独立管理界面。升级请按 OPERATIONS.md 使用完整 Linux 包及 deploy/upgrade-ca.sh，下文旧版独立补丁不适用于本次完整升级。

## 编辑现有服务

平台管理员和证书操作员在「服务器管理」搜索服务名称、域名、地址、负责人或环境，点「编辑」。可同时更新服务名称、负责人、所属环境、启停状态和自动续期策略。三项文本必填，长度上限分别为 128、256、64。审计员只读。发生并发编辑冲突时先刷新，再核对其他人的修改。

例如将 `10.0.0.15:22` 上的 Stalwart 改为 Mailnora，保留原有负责人、环境和续期策略，保存后再搜索 `mail.trustforge.internal` 确认。服务 ID、证书、历史任务和 SSH 部署目标保持不变。这个名称不控制目标机进程或应用权限。纯策略调整仍可通过「自动续期 → 调整策略」完成。

首次打开后台没有会话时，恢复请求返回 204，图标允许匿名读取。DNS 首页优先使用统一认证，本地应急入口为 `https://dns.trustforge.internal/?local=1`。自定义 DNS 列表缺失时自动使用内置列表。登录与升级排查详见 [操作手册](../OPERATIONS.md)。

## v0.1.3 高级 DNS 与 Mailnora

常用区域与记录由「DNS 管理」维护。需要原生界面时，在「统一身份管理」将用户加入 technitium 组，刷新门户权限，选择「高级 DNS 控制台」。原生组 TF-DNS-Readers 默认仅获主区域查看权限，未授权用户无需该入口。Mailnora 邮诺保留内部组名 stalwart 与客户端 tf-stalwart。详见 OPERATIONS.md。

## v0.1.2 统一应用门户

用户打开 `https://portal.trustforge.internal/`，在右上角切换中文或 English。进入「统一身份管理」修改用户组和应用权限后，在门户的个人中心点击「刷新权限」。个人中心提供资料、修改密码和登录设备入口。证书中心对所有用户开放。管理后台仍使用原平台角色。首次安装入口 `http://ca.trustforge.internal/` 仅分发 root.cer，完整文件哈希需向管理员独立核实。原版 v0.1.2 也可运行此次重建包的 `sudo bash deploy/upgrade-ca.sh`。

## v0.1.2 CA 管理中心

进入「证书服务 → CA 管理中心」，刷新检查 step-ca、ACME 目录、CRL 下载和门户根证书比对。证书读取权限即可查看。选择「打开证书门户」查看各系统安装步骤。通过「自动续期」调整 nginx-ca 提前量，通过「证书健康检查」检查和修复站点证书。管理中心不提供私钥导出。已有 90 天续期的 v0.1.1 一体机使用新包中的 `sudo bash deploy/upgrade-ca.sh`，无需重复执行旧版补丁。

## 新服务器

在 Ubuntu 26.04 LTS 解压包含域名选择功能的新版安装包，运行 `sudo bash deploy/bare-metal/install.sh --all-in-one --yes`，按提示输入自己管理的内网主域名，如 `corp.internal`。无人值守时追加 `--zone corp.internal`。后台、登录和证书服务分别使用 `api.corp.internal`、`id.corp.internal` 和 `ca.corp.internal`。首次安装需要联网下载依赖。

已升级 90 天续期的 v0.1.1 一体机可解压离线补丁并运行 `sudo bash upgrade-health.sh`。升级会重启应用和内置 DNS，刷新页面后首次需重新登录。HTTP 跳转脚本只调整现有 TrustForge 虚拟主机，保留其他站点。只需修复跳转时可单独运行 `sudo bash redirect-console.sh`。

## 已安装 v0.1.1 的服务器

适用于 Ubuntu 26.04 v0.1.1 一体化安装，包括已有中文后台及初始版本 `88744731`，本机已运行 PostgreSQL、TrustForge、Keycloak、step-ca 和 Nginx。保留原有 DNS 区域、证书、账号和 PostgreSQL 数据。升级不访问外网。选择没有正在部署的证书任务时执行，TrustForge 重启会短暂中断 API 与内置 DNS。

将新版 Linux 安装包和对应校验文件上传到服务器家目录，在新目录解压。上次遇到 Keycloak 401 且未切换应用的主机也可使用此入口。

```bash
cd ~
sha256sum -c trustforge-0.1.1-linux.tar.gz.sha256 &&
mkdir -p trustforge-update &&
tar -xzf trustforge-0.1.1-linux.tar.gz -C trustforge-update &&
cd trustforge-update/trustforge-0.1.1-linux &&
sudo bash deploy/upgrade-console.sh
```

已有中文后台时跳过账号初始化。仅初始版本升级时，脚本使用现有 root 专用凭据在本机 Keycloak 中创建 `trustforge-users` 客户端，授权其管理用户、查询用户和读取领域角色。只有平台管理员能通过后台调用这些功能。仅在首次迁移前，若已修改 Keycloak 初始管理员密码，先同步更新 `/etc/trustforge/secrets/oidc-credentials.env` 中的管理员凭据。v0.2.1 迁移后切勿写回管理员密码，维护工具使用独立服务账号。运行中的 TrustForge 使用单独的服务凭据文件 `/etc/trustforge/secrets/console-users`。不要把该文件或初始管理员密码发给其他人。

升级脚本切换应用后检查 API、网页和脚本资源。失败时恢复原环境文件和应用链接，Keycloak 中新增的客户端会保留。成功后如需手动回退，可执行

```bash
cd /opt/trustforge/app
old=$(sudo cat "$(readlink -f current).previous")
sudo ln -s "$old" .console-rollback && sudo mv -Tf .console-rollback current
sudo systemctl restart trustforge
```

## 平台管理员一键接入

通过 HTTPS 登录，进入 **服务器管理 → 一键接入**。适用于 Ubuntu systemd 裸机。需要 Python 3、OpenSSL、OpenSSH Server、sudo 和 systemd-resolved，离线安装助手不访问软件源。

1. 在目标机运行 `ssh-keygen -lf /etc/ssh/ssh_host_ed25519_key.pub`，核对并复制 SHA256 指纹。输入服务名、目标内网 IPv4、端口和可 sudo 的 SSH 账号与密码。sudo 密码相同时留空。密码仅用于本次连接。
2. 选择目标机可达的主机端 DNS 地址，填写已授权区域内的完整域名。目标机应单独运行 Apache2 或 Nginx，已配置唯一同名 ServerName 或 server_name。支持常规 80 站点及直接声明证书和私钥的 443 站点。共享别名、通配默认站点、复杂 include、双服务并存和应用自身可信域名需人工核对。
3. 在主机端运行 `sudo openssl x509 -in /etc/trustforge/secrets/root_ca.crt -noout -fingerprint -sha256`，通过可信渠道与页面指纹比对，不符时停止。提交一键接入即确认将该根 CA 安装到目标机系统信任库。后台和子机分别校验 SHA-256，已信任相同根证书时跳过写入，同名证书不同则停止。只发送公开根证书。
4. 选择双向验证对端和两端的检查路径，默认对端为主机 api.<授权区域>，需解析至本机。提交后自动识别服务，检查或新增 A 记录，生成专用密钥，配置目标机 DNS，校验并安装根 CA，安装部署助手与服务 JSON，并提交内网 DNS-01 签发。首次激活时才切换站点证书路径、测试配置、重载并验证 SNI。在“签发任务”查看最终结果，确认自动续期提前量小于证书寿命。
5. 目标机原站点备份位于 `/etc/trustforge/web/<服务 ID>/original`。部署身份保存在主机端 `/var/lib/trustforge/enrollment/`，备份时加密保护。证书私钥留在目标机。后续步骤失败不会清除已创建的记录。安装中断可用原参数重试，已失败的签发任务需在“证书管理”重新申请。

## 双向 HTTPS 验证

正式签发成功后由后台执行，关闭浏览器不影响验证。结果保存在主机 `/var/lib/trustforge/enrollment/checks/`，可在“服务器管理”和“签发任务”分别查看两个方向的结果及检查时间。对端必须能解析新站点，并信任同一根 CA。不会自动修改对端的信任库。检查失败不撤销已生效的证书。

已部署的 Nextcloud 与 Office 直接使用 **服务器管理 → 双向验证**，无需重新签发。选择接入机 Nextcloud，路径 `/status.php`；对端 Office，路径 `/healthcheck`。检查器用各自部署身份分别请求对端，验证系统解析、登记 IP、根 CA 指纹、TLS 证书链、域名和 HTTP 响应。Office 应返回 true，Nextcloud 应已安装且不在维护或升级状态。通用首页允许 2xx/3xx，不跟随重定向。此检查不代替实际文件编辑回写测试。

## 已接入服务器修复 DNS

例如 10.0.0.13 访问 Office 报 curl (6)，在 DNS 管理确认 office 有唯一启用的 A 记录 10.0.0.12。进入 **服务器管理 → 配置内网 DNS**，目标填 10.0.0.13，主机端 DNS 选 10.0.0.11，验证域名填 office.trustforge.internal。填写 **13 的** SSH 账号和指纹。不会重新登记或签发证书。反向访问可在 12 上验证 nextcloud.trustforge.internal。

目标需能连接主机端 UDP/TCP 53。写入 `/etc/systemd/resolved.conf.d/90-trustforge-<区域>.conf`，设置 `Domains=~<区域>`，保留网卡 DNS 配置。重启 resolved 后核对解析，失败则恢复本次变更。若 resolv.conf 指向 systemd 上游列表，则改指向存根，原链接保存在 `/etc/trustforge/backup/resolv-link`。不强制替换静态或其他管理器控制的 resolv.conf。

也可以将新版安装包中的 `deploy/bare-metal/enroll-server.py` 复制到 13 的家目录，在 13 上运行

```bash
sudo python3 -I ~/enroll-server.py --dns 10.0.0.11 --zone trustforge.internal \
  --domain office.trustforge.internal --expected 10.0.0.12
getent ahostsv4 office.trustforge.internal
curl -fsS https://office.trustforge.internal/healthcheck
```

若解析成功后出现 curl (60)，检查目标机根证书信任及 Office 证书链。

## 登录与日常使用

**Nextcloud 实例**　参见[内网 HTTPS 操作手册](../docs/nextcloud-10.0.0.13.md)。本例 Apache 站点的重载动作填 `apache2-reload`，健康检查填 `nextcloud-443`。同步部署配置后仍需在“证书管理”提交申请，等“签发任务”成功并验证正式证书后再切换域名。

工作站需能通过内网 DNS 解析 portal.trustforge.internal 和 id.trustforge.internal，并信任该服务器的 CA 根证书。访问 https://portal.trustforge.internal/，默认平台账号为 trustforge-operator。仅在服务器终端读取平台凭据

```bash
sudo grep -E '^TF_OIDC_DEV_(USERNAME|PASSWORD)=' /etc/trustforge/secrets/oidc-credentials.env
```

- **工作台** 查看服务数量、已部署证书、临近到期的证书和最近的签发任务。通过 HTTPS 登录后，刷新可恢复有效会话和所在栏目。浏览器使用 Secure、HttpOnly、SameSite=Strict 会话 Cookie，刷新令牌仅在主机内存中保存。退出、会话失效或服务重启后需要重新登录。HTTP 访问自动跳转到对应的 HTTPS 域名。
- **证书健康检查** 点击“检查全部服务器”，或单独检查一台。结果只反映检查时的状态。按登记的内网 IPv4 地址和授权区域内的域名，对比在线证书的域名、有效期、内部 CA 信任链和 SHA-256 指纹。默认检查 443，使用 Stalwart 部署配置的服务还检查 465、993、25（SMTP STARTTLS）。停用服务不发起连接。吊销状态取自平台数据库，不在线下载 CRL。
- **失败重试与告警** 详情按任务编号关联最近一次自动失败和它的重试。手动签发未计入自动重试。“最早可重试”还需等下一轮扫描，未出现过失败时无法据此证明重试已执行。告警已投递表示日志或配置的 Webhook 已接收。
- **一键修复** 证书操作员或管理员确认后可启用自动续期、调整至 30 天或提交重新签发部署任务。仅修复确认框内列出的项目。签发任务成功后再次检查。停用服务、吊销记录、进行中的任务不会自动覆盖；仅网络中断不会触发换证。无法解析、端口不可达和告警接收端故障需先修复相应配置。
- **DNS 管理** 平台管理员选择区域，再点击“添加域名记录”。例如在 corp.internal 下填 nas，类型 A，值 10.0.0.20，即得到 nas.corp.internal。主机记录填相对名称，根域名用 @。支持 A、AAAA、CNAME、TXT。主区域的 api、id、ca 及 ACME 验证记录受保护。
- **新增域名区域** 在默认 Ubuntu 一体机上输入独立域名，如 lab.internal。后台通过本机 Technitium 创建主区域并授权 trustforge-acme 管理记录。接入已有区域请先确认该账号有查看、修改及删除记录权限。授权区域清单保存在 /var/lib/trustforge/enrollment/dns-zones.json，备份和恢复时应包含此文件。添加区域不会迁移原平台域名、签发证书或自动修改现有客户机。添加记录后通过服务器管理接入服务，再执行证书健康检查。原有子服务器使用分域解析时，重新执行“配置内网 DNS”以包含新增区域。
- **服务器管理** 每项对应一个托管服务。同一服务器可登记多个服务。新目标需先安装部署助手、配置 SSH 凭据、核对主机指纹。登记服务后下载部署配置，按页面提示复制到目标服务器，然后检查连接。详见 BAREMETAL.md。
- **证书管理** 选择已登记的服务申请证书。申请使用该服务的域名执行 DNS-01 验证，成功后自动部署和重载。下载可选 PEM 服务器证书或完整证书链，私钥始终留在目标机。吊销不可撤销，先安排替换证书，尤其是后台及登录服务自身。
- **自动续期** 设置提前分钟数，须小于证书的有效期。停用服务会阻止新申请与自动续期，已运行的任务不受影响。吊销不自动关闭续期。
- **统一身份管理** 平台管理员可创建、停用、启用用户，授予或移除平台角色，创建用户组，按组分配四个应用的登录权限。新用户默认无平台角色。操作员可管理托管服务、签发、下载和设置续期。审计员可查看证书、任务及服务，并下载公开证书。权限变更在重新登录或访问令牌更新后生效。

网页、样式、图标和脚本均随程序集发布。浏览器单点登录使用本地 Keycloak 的 trustforge-dev 领域和 trustforge-web 客户端，密码入口仍使用 trustforge-cli。安装仍使用 Keycloak 开发模式和 H2 存储。升级和各应用接入见 IDENTITY.md。正常登录只需要内网。
