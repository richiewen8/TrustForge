# 内网统一身份管理

使用 10.0.0.11 上的 Keycloak 领域 `trustforge-dev`。在 Keycloak 左上角切换领域后搜索 `trustforge-operator`。它是安装时导入的 PlatformAdmin。master 中的 admin 仅供引导，按 [v0.2.1 管理员交接与恢复](OPERATIONS.md)迁移到独立的永久管理员。新永久管理员首次登录需配置 TOTP，此设置不会强制普通工作台用户绑定 OTP。

v0.2.1 将安装维护与运行期用户管理分开。仅 root 可读的 `/etc/trustforge/secrets/oidc-credentials.env` 存放 tf-provisioner 的客户端凭据。它用 client_credentials 访问 trustforge-dev，直接授予 realm-management 的 manage-clients、manage-users 和 manage-realm，能改动整个业务域的认证流，禁止将其交给前端或业务服务。运行期沿用 trustforge-users 和 console-users 文件。两者均不需要 master 权限。已有服务密钥认证失败时工具停止，不会回退到个人密码。升级前须确保原引导凭据有效，迁移后不要重新写入 KC_BOOTSTRAP_ADMIN_*。

## 1. 配置控制台

默认的 Ubuntu 本地 Keycloak + HTTPS 新安装会运行初始化。已有 v0.1.1 一体机先备份 Keycloak、环境文件和各应用配置，安排短暂的 DNS 和 API 重启窗口。若曾改过 Keycloak 的 master 管理员凭据，先由管理员在主机上安全更新 oidc-credentials.env。单独升级包解压后执行 `sudo bash upgrade-identity.sh`，完整新包解压后执行 `sudo bash deploy/upgrade-identity.sh`。二选一。不要重新导入整个 realm。

下方命令仅用于已更新控制台二进制后重新同步 Keycloak，工作目录为完整新安装包根目录。凭据只保存在本机。若客户端存在同名冲突，先在 Keycloak 对照实际回调和归属，切勿直接删除业务客户端。

```bash
sudo bash -eu <<'SH'
source deploy/bare-metal/common.sh
tf_setup_console_users 8280 /etc/trustforge/trustforge.env
python3 deploy/bare-metal/setup-identity.py --zone trustforge.internal
systemctl restart trustforge
SH
curl -fsS https://api.trustforge.internal/api/v1/session/sso
```

默认同时注册 Nextcloud 的两种精确回调（带 index.php 和不带 index.php）。旧参数 `--nextcloud-index` 仅改变输出顺序。已有托管客户端只含其中一条时，重跑初始化脚本会补齐另一条。若出现额外路径、其他域名或通配符，请先核对实际业务配置。自定义控制台域名用 `--api-domain`。脚本只连接回环地址，使用现有管理凭据，新增专用客户端和应用角色，不自动接管同名外部客户端。每个外部应用都复用创建时的浏览器认证流程副本，并在登录后检查授权。修改 Keycloak 全局登录策略（例如新增 MFA）时也要同步检查三个 tf-login-*-browser 副本。

启用前在每台主机和浏览器核对 DNS、内网时间和 TrustForge 根 CA。下列地址应能在断网时访问，issuer 必须精确匹配。

```bash
curl -fsS https://id.trustforge.internal/realms/trustforge-dev/.well-known/openid-configuration |
python3 -c 'import sys,json; print(json.load(sys.stdin)["issuer"])'
```

v0.2.1 一体机统一从 `https://portal.trustforge.internal/` 登录。tf-portal 使用精确 HTTPS 回调、授权码与 PKCE S256。工作台通过同源 /api/v1/session/browser 在服务端换取和续订令牌。workspace-audience 设置 trustforge-api 受众，workspace-roles 提供 role 声明。/api/v1/workspace 要求令牌来自 tf-portal，管理接口另行校验平台角色。独立 API 安装仍可使用 trustforge-web。一体机的 /emergency 密码入口仍依赖本地 Keycloak。保留各服务应急账号。

## 2. 分配权限

进入「统一身份管理 → 新增用户」，创建测试账号 venti，默认无平台权限。点击「调整组」加入相应用户组。可以创建新组，再选「调整授权」，一次为整个组增减一个应用。各组权限取并集。列表只显示本平台标记的 tf- 顶层组，页面省略前缀。避免在 Keycloak 中对这些组添加子组、管理角色或外部权限。

| 初始组 | 客户端 | 初始授权 |
|---|---|---|
| trustforge | trustforge-web | Auditor，可读平台清单、下载公开证书 |
| nextcloud | tf-nextcloud | 网盘网页登录 |
| stalwart | tf-mailnora | Mailnora 邮诺 WebUI，沿用邮箱本地权限 |
| technitium | tf-technitium | 原生 DNS 控制台，权限由本地映射组限制 |

平台直接角色单独在「调整角色」管理。PlatformAdmin 可以管理用户、组与应用，CertificateOperator 可管理证书和服务器。两者均不会默认授予其他应用访问权。应用授权限制新登录，应用仍须按下文完成首次接入。撤销组权限后检查其他授权路径。紧急撤权还应停用账号并注销 Keycloak 和相关应用的会话，处理应用密码、API 密钥及已签发令牌。

## 3. Nextcloud 10.0.0.13

启动服务器。联网准备阶段预置适配 Nextcloud 35 的官方 user_oidc 包到本机应用目录。只在首次安装时需要应用包。离线后执行以下命令。

```bash
cd /var/www/nextcloud
sudo -u www-data php occ app:enable user_oidc
sudo -u www-data php occ config:system:set user_oidc httpclient.allowlocal --type=boolean --value=true
```

使用支持 httpclient.allowlocal 的版本，保留 TLS 校验。管理设置 → OpenID Connect 添加提供商 TrustForge。Client ID 填 tf-nextcloud，回调见下表。Discovery 填第 1 节完整发现地址。范围填 openid profile email，用户标识 sub，显示名 preferred_username，邮箱 email，保留唯一用户 ID 和本地登录。不要按邮箱合并原账号。首次使用独立测试账号。

遇到 `invalid_redirect_uri`，在 Keycloak 切换到 trustforge-dev → Clients → tf-nextcloud → Settings → Valid redirect URIs，逐行保存下列地址，勿使用通配符。

```text
https://nextcloud.trustforge.internal/apps/user_oidc/code
https://nextcloud.trustforge.internal/index.php/apps/user_oidc/code
```

用无痕窗口从 Nextcloud 登录页重新发起，不使用旧登录页或回调链接。只比较同一轮请求的 UTC 日志，Keycloak 可用 `sudo journalctl -u keycloak --utc --since "5 minutes ago" --no-pager`。Nextcloud 的 Code login error 说明身份提供商返回了错误，不能单凭这行判断原因。若出现 access_denied，再检查业务用户的 tf-nextcloud 组和 tf-access-nextcloud 有效角色。不要分享含授权码、state 或会话信息的原始日志。

Nextcloud 和 DNS 使用不同的客户端密钥。由管理员在 10.0.0.11 的受控终端仅查看 Nextcloud 所需的一项，填入管理页面后清除剪贴板。勿复制整个文件或发到聊天中。

```bash
sudo python3 -c 'import json; print(json.load(open("/etc/trustforge/secrets/identity-clients.json"))["nextcloud"]["secret"])'
```

### DNS 首页与应急登录

在绑定 tf-technitium 的 HTTPS 控制台，使用新会话打开 `https://dns.trustforge.internal/` 将优先进入 Keycloak。日常从门户使用「高级 DNS 控制台」。如身份服务故障，在新无痕窗口访问 `https://dns.trustforge.internal/?local=1`，使用独立的 Technitium 本地凭据。已有登录、回调错误和退出路径不会强制重新跳转。

### 首次输入密码又回到 Keycloak 登录页

旧版初始化时，复制的浏览器认证流程挂在应用流程内，但保留了顶层标志。已登录 Keycloak 的浏览器可能可以通过，空会话提交密码却反复出现登录表单，最后触发 authentication_expired。用本版本的 setup-identity.py 在 10.0.0.11 上只修复指定客户端。仅需上传脚本，无须重装或重启。执行前备份 Keycloak，确认使用内置领域和本机管理凭据。

```bash
sudo python3 setup-identity.py --repair-login nextcloud
sudo python3 setup-identity.py --repair-login technitium
sudo python3 setup-identity.py --repair-login stalwart
```

命令核对客户端托管标记、流程绑定和拒绝未授权用户的条件，仅在需要时把 tf-login-nextcloud-browser 的 topLevel 设为 false。保留父流程、角色、回调、密钥和已有用户。若提示引用冲突，请先检查是否另有客户端或领域直接使用此流程。对已部署的 Mailnora 或 Technitium 可分别指定 stalwart 或 technitium。

新装与完整升级自动检查这三项。手动修复时只运行对应应用的一条命令，Mailnora 仍使用内部标识 stalwart。关闭全部无痕窗口，新开窗口从目标应用发起，先不要登录其他应用。授权账号应返回目标应用，未授权账号应被拒绝。不要刷新旧表单。仍失败时仅记录新请求的 UTC 时间、主机名、路径和状态码。

### 已有客户端报告 invalid_scope

若 Nextcloud 报 `Invalid scopes: openid email profile`，先在 trustforge-dev → Clients → tf-nextcloud → Client scopes 查看客户端实际关联的 email 和 profile。两者在 realm 中存在仍可能没有关联到客户端。Default 和 Optional 都适用于本次显式请求。不需要新建名为 openid 的客户端作用域，也不要更换密钥。

使用本次版本的脚本在 10.0.0.11 执行以下命令。脚本仅对托管的 tf-nextcloud 生效，会按需在领域内创建缺失的标准作用域，并绑定缺失项。不会重启服务或更改已有用户、角色、回调地址及密钥。

```bash
sudo python3 setup-identity.py --repair-nextcloud-scopes
```

若返回 `temporarily_unavailable / authentication_expired`，关闭旧的登录、回调页和全部无痕窗口。新开无痕窗口从 Nextcloud 发起登录，不刷新旧的认证表单。若新请求仍过期，核对浏览器是否接受身份站点的 Cookie、代理是否保留 HTTPS 和 Host，并用 UTC 对齐本轮日志。不要根据历史错误停用 HTTPS 校验或扩大网络访问权限。

## 4. Technitium DNS 10.0.0.11

v0.1.3 一体机自动配置 dns.<主域名>、nginx-dns 证书、反向代理和 Keycloak 单点登录。默认管理网取自 API 所在网卡的直连私有 IPv4 网段，可在安装或升级时用 TF_DNS_ADMIN_CIDR 收窄。只需中文后台时无需授予原生控制台权限。

授予 technitium 组后，用户在统一门户点击「高级 DNS 控制台」，浏览器访问 `https://dns.trustforge.internal/sso/login`。登录回调为 `https://dns.trustforge.internal/sso/callback`，本地运维登录保留在站点根路径。仅主区域只读权限由本机脚本管理，不覆盖不同的 SSO 配置。不在浏览器或日志中分享令牌和密钥。需要排查时，在主服务器重新验证：

```bash
sudo python3 /opt/trustforge/deploy/bare-metal/connect-dns-sso.py TF-DNS-Readers
```

脚本使用本机的 DNS 管理凭据，在未配置 SSO 的实例上开启仅限映射组注册。已有配置时在原生界面核对 issuer、tf-technitium、独立密钥、openid profile email 和远程组 tf-dns-login 到 TF-DNS-Readers 的映射，禁止未映射用户注册。中文后台操作 DNS 继续使用服务令牌。

## 5. Mailnora 企业邮箱

新版 Mailnora 支持独立的门户登录和受限管理 API。使用「企业邮箱管理」时保留内置账号目录和现有本地管理员，按 [操作手册](OPERATIONS.md#企业邮箱管理) 接入。不要同时切换全局目录。工作台角色决定能否登录应用，平台管理关联记录决定哪些邮箱允许变更，Mailnora 在首次登录时按发行者和用户标识完成实际身份绑定。机器接口只报告是否绑定，无法替管理员判断存量邮箱的归属。

### 旧版全局 OIDC 目录方案（仅供已有部署维护）

沿用已有客户端 tf-mailnora、组 tf-stalwart 和角色 tf-access-stalwart，避免迁移时丢失授权。Mailnora 物理机用 `systemctl is-active mailnora` 检查服务。

先确认 Mailnora 已配置可信 HTTPS 证书，再从浏览器验证 https://mail.trustforge.internal/admin。更换此前暴露的密码，测试恢复管理员流程，移除临时恢复凭据。保留独立管理会话并备份原 Application 和 Authentication 设置。切换默认目录可能影响全部邮箱及旧客户端，请在维护窗口执行。

1. 在 Settings → Authentication → Directories 新增服务器级 Oidc 目录。issuerUrl 填 `https://id.trustforge.internal/realms/trustforge-dev`，acceptedAudiences 加 tf-mailnora，保留签名与受众检查。claimUsername 填 preferred_username，usernameDomain 填 trustforge.internal。不要同步管理组。关闭用户自行修改 Keycloak 用户名和公开注册，逐一核对账号对应关系。venti 对应 venti@trustforge.internal，具有同名邮箱的用户会获得该邮箱已有权限。
2. 在现有 WebUI Application 中设置 oauthClientId 为 tf-mailnora。该客户端公开，使用 PKCE，精确回调为 `https://mail.trustforge.internal/admin/oauth/callback` 和 `https://mail.trustforge.internal/account/oauth/callback`。不填客户端密钥。离线前准备与服务器版本相符的 WebUI 包，使 mailnora 用户只读可访问，将 resourceUrl 指向本地文件，例如 `file:///opt/mailnora/webui.zip`，并验证可重新载入。
3. 确认有已获授权且对应管理员邮箱的 Keycloak 账号，保存 Authentication 的 directoryId 为新目录，重载设置。只在需要全局切换时使用该方式。若要混用内置和外部目录，先核对版本和分域许可、内置客户端对应配置。无法登录时从本机恢复模式还原原目录及 Application。
4. 通过 /account 测试普通用户，/admin 测试管理员。首次登录前未预置的邮箱可能还不能收信。浏览器会话不会自动登录 SMTP/IMAP 客户端，按客户端支持情况单独验证 OAuth 或应用专用凭据。

## 6. 断网验收与回退

保持内网 DNS、时间源、CA 和 Keycloak 在线，断开互联网出口。使用新的浏览器配置文件先访问一个获授权应用，再依次点击其他应用的 SSO 入口。应只需一次 Keycloak 认证。检查未授权用户被拒绝，撤权后关闭应用会话再次尝试，确保无法新登录。重启各服务再次验收，记录每个域名、账号、时间及结果。不要把 HTTP 200 当作单点登录成功。

若需要恢复，先恢复各应用原登录方式，再禁用三个 tf- 客户端和 trustforge-web，在主机环境文件删除 Console__SsoRedirectUri 和 Console__ManagedIdentity 后重启 trustforge。保留用户、组、旧客户端和原数据。不要删除整个领域。
