# TrustForge 中文管理后台

## 新服务器

在 Ubuntu 26.04 LTS 上解压新版 Linux 安装包后，运行 `sudo bash deploy/bare-metal/install.sh --all-in-one --yes`。首次安装需要联网下载依赖，完成后直接访问后台，无需另装补丁。

## 已安装 v0.1.1 的服务器

仅适用于 Ubuntu 26.04 一体化安装，原始发布提交为 `88744731`，本机已运行 PostgreSQL、TrustForge、Keycloak、step-ca 和 Nginx。保留原有 DNS 区域、证书、账号和 PostgreSQL 数据。升级不访问外网。选择没有正在部署的证书任务时执行，TrustForge 重启会短暂中断 API 与内置 DNS。

将新版 Linux 安装包和对应校验文件上传到服务器家目录，在新目录解压。上次遇到 Keycloak 401 且未切换应用的主机也可使用此入口。

```bash
cd ~
sha256sum -c trustforge-0.1.1-linux.tar.gz.sha256 &&
mkdir -p trustforge-update &&
tar -xzf trustforge-0.1.1-linux.tar.gz -C trustforge-update &&
cd trustforge-update/trustforge-0.1.1-linux &&
sudo bash deploy/upgrade-console.sh
```

升级脚本使用现有 root 专用凭据在本机 Keycloak 中创建 `trustforge-users` 客户端，授权其管理用户、查询用户和读取领域角色。只有平台管理员能通过后台调用这些功能。若已修改 Keycloak 初始管理员密码，先同步更新 `/etc/trustforge/secrets/oidc-credentials.env` 中的管理员凭据。运行中的 TrustForge 使用单独的服务凭据文件 `/etc/trustforge/secrets/console-users`。不要把该文件或初始管理员密码发给其他人。

升级脚本切换应用后检查 API、网页和脚本资源。失败时恢复原环境文件和应用链接，Keycloak 中新增的客户端会保留。成功后如需手动回退，可执行

```bash
cd /opt/trustforge/app
old=$(sudo cat "$(readlink -f current).previous")
sudo ln -s "$old" .console-rollback && sudo mv -Tf .console-rollback current
sudo systemctl restart trustforge
```

## 登录与日常使用

**Nextcloud 实例**　参见[内网 HTTPS 操作手册](../docs/nextcloud-10.0.0.13.md)。本例 Apache 站点的重载动作填 `apache2-reload`，健康检查填 `nextcloud-443`。同步部署配置后仍需在“证书管理”提交申请，等“签发任务”成功并验证正式证书后再切换域名。

工作站需能通过内网 DNS 解析 api.trustforge.internal，并信任该服务器的 CA 根证书。访问 https://api.trustforge.internal/，默认平台账号为 trustforge-operator。仅在服务器终端读取平台凭据

```bash
sudo grep -E '^TF_OIDC_DEV_(USERNAME|PASSWORD)=' /etc/trustforge/secrets/oidc-credentials.env
```

- **工作台** 查看服务数量、已部署证书、临近到期的证书和最近的签发任务。令牌仅保存在页面内存中，刷新浏览器后需重新登录。
- **DNS 管理** 在配置的授权区域内增删改查 A、AAAA、CNAME 和 TXT。主机记录填相对名称，根域名用 @。默认区域的 api、id、ca 及 ACME 验证记录受保护。区域创建和高级记录仍使用原 DNS 控制台。
- **服务器管理** 每项对应一个托管服务。同一服务器可登记多个服务。新目标需先安装部署助手、配置 SSH 凭据、核对主机指纹。登记服务后下载部署配置，按页面提示复制到目标服务器，然后检查连接。详见 BAREMETAL.md。
- **证书管理** 选择已登记的服务申请证书。申请使用该服务的域名执行 DNS-01 验证，成功后自动部署和重载。下载可选 PEM 服务器证书或完整证书链，私钥始终留在目标机。吊销不可撤销，先安排替换证书，尤其是后台及登录服务自身。
- **自动续期** 设置提前分钟数，须小于证书的有效期。停用服务会阻止新申请与自动续期，已运行的任务不受影响。吊销不自动关闭续期。
- **用户与权限** 平台管理员可创建、停用、启用用户，授予或移除三个平台角色。操作员可管理托管服务、签发、下载和设置续期。审计员可查看证书、任务及服务，并下载公开证书。权限变更在访问令牌更新后生效。

网页、样式、图标和脚本均随程序集发布。当前一体化安装沿用本地 Keycloak 的 trustforge-dev 领域、trustforge-cli 客户端以及现有开发模式和 H2 存储。用户管理依赖本机 Keycloak 管理接口，正常运行只需要内网。
