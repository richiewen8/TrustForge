# TrustForge

TrustForge combines internal PKI and certificate lifecycle management with the Technitium DNS Server engine in one Linux application. The DNS engine is embedded in the TrustForge process; PostgreSQL is its persistent data service, and an OIDC identity provider supplies API identity. For isolated deployments, the installer can provision the identity and certificate services locally.

## v0.3.5 员工首次接入 · Employee onboarding

管理员在「统一身份管理」复制入职通知，通过可信渠道私发。员工在内网或 VPN 打开通知中的 IP 地址，核对 Windows 通用安装包的 SHA-256 后运行，在 HTTPS 工作台生成一次性配对码，等待 IT 审批。详见[首次接入操作与升级](OPERATIONS.md)。

One Windows x64 installer per organization. Verify its SHA-256 independently before running. Pair in the HTTPS workspace and approve the computer in Endpoint management. Personal installers remain supported.

## v0.3.4 服务生命周期 · Service lifecycle

服务器管理支持扫描 DNS 关联、修复缺失或错误的解析、批量归档、恢复、退役与 IP 迁移。删除独立服务的 A 记录时可联动归档。详见[操作文档](OPERATIONS.md)。

## v0.3.3 企业 VPN 分流 · Enterprise VPN DNS

在「终端管理中心」为 OpenVPN、深信服和华为 VPN 发布自动识别、VPN 原生接管或 TrustForge 接管策略。Windows 员工端和主动启用策略的 Linux 终端支持集中下发。详见[升级与验证](OPERATIONS.md)。

## v0.3.2 Windows 自助安装 · Windows self-service setup

员工登录统一工作台，下载并运行专属的 `TrustForge-Setup.exe`。内含程序、签名公钥与一次性邀请。请勿共享。IT 核对设备编号后批准接入，可统一管理 Windows 办公电脑的 OpenVPN 分流。GitHub 的 MSI 用于管理员手动部署。查看[操作文档](OPERATIONS.md)了解升级和验收步骤。

## v0.3.1 企业终端 · Enterprise endpoints

统一工作台 → 终端管理中心提供 Windows x64 MSI、Linux 客户端、VPN 分流策略导出和网络诊断。已登记的 v0.3.0 终端可原地升级。网络管理默认关闭，部署前阅读[操作文档](OPERATIONS.md)。

## v0.3.0 CA 生命周期 · CA rotation

「CA 管理中心」提供临期巡检、离线签名、双人分发与切换审批、Windows 和 Linux x64 设备覆盖率及应急导入。升级不替换原有信任链。先按[操作手册](OPERATIONS.md)固定离线公钥并登记终端。Keep the signing and new root keys offline. Both distribution and activation require separate two-person approvals.

## 管理员安全与统一工作台 · Admin security and workspace

本地 Keycloak 安装与升级后，请按[操作手册](OPERATIONS.md)绑定永久管理员动态验证码并执行 `sudo trustforge-identity finalize`。完成验证后才会清除引导账号。Keep the admin console open after OTP enrollment, then run finalize. Use `sudo trustforge-identity status` to check migration.

一体机用户访问 `https://portal.trustforge.internal/`，选择中文或 English 登录，按用户权限打开应用及个人中心。新电脑首次使用 `http://ca.trustforge.internal/` 下载根证书，必须经独立渠道核对 SHA-256。安装和离线升级见 [操作文档](OPERATIONS.md)。

## v0.1.4 备份与灾难恢复

一体机平台管理员可在中文后台发起加密备份、安排每日 NAS 备份、执行全量校验和检查 DNS 主从同步。备份需要维护窗口，默认不启用定时停服。升级前准备 restic、rsync 和 dnsutils，详见[恢复操作手册](OPERATIONS.md)。

## 高级 DNS 控制台

日常 DNS 管理继续使用中文后台。一体机自动配置 `https://dns.trustforge.internal/`，授权运维人员可通过统一门户单点登录。默认仅为 SSO 专用组授予主区域查看权限。Mailnora（邮诺）沿用已有邮箱授权和登录地址。

## 中文管理后台

一体化部署后，在内网打开 `https://portal.trustforge.internal/`，使用平台账号登录。在「CA 管理中心」查看签发服务和证书指纹。内网用户可从 `https://ca.trustforge.internal/` 下载公开证书并查看中文安装说明。自定义域名和 v0.3.5 升级见 [操作文档](OPERATIONS.md)。页面包含 DNS 记录、证书申请和下载、吊销、续期策略、SSH 部署目标和用户角色管理。静态资源嵌入应用，无需外部 CDN。详见[使用说明和 v0.1.1 离线升级步骤](deploy/CONSOLE.md)。

## Open and build

Open [`TrustForge.sln`](TrustForge.sln) in Visual Studio, or build it with the .NET 10 SDK:

```sh
dotnet build TrustForge.sln
```

The solution includes the TrustForge API, domain and persistence modules, DNS core, and Linux-compatible DNS applications. Windows service and system tray launchers are not supported TrustForge deployment targets.

## Deploy on Linux

Two supported deployment shapes: [`DEPLOYMENT.md`](DEPLOYMENT.md) for Docker Compose — one TrustForge application container plus PostgreSQL, which is what the lab and acceptance drills validate — or [`BAREMETAL.md`](BAREMETAL.md) for a systemd service on a physical Ubuntu 26.04 host with no container runtime, installed by `deploy/bare-metal/install.sh`. On Linux you can install a [Release](https://github.com/richiewen8/TrustForge/releases) package on a host with no source checkout and no .NET SDK; that same installer still builds from a checkout when you point it at one. Both embed the DNS engine in the TrustForge process; neither deploys a separate Technitium DNS Server. They cover the same endpoints, and their persistent-state locations differ.

## Current capabilities

- PostgreSQL persistence for managed Linux services, certificate jobs, and job state history.
- OIDC JWT authentication with role based API authorization.
- API endpoints for service registration and manual certificate job creation and status queries.
- Embedded Technitium DNS service, including its DNS protocol ports and administration console.
- Linux service deployment model using SSH host key fingerprints and external secret references.

Certificate issuance, durable worker execution, SSH certificate deployment, health checking, rollback, and scheduled renewal remain staged implementation work. See [`IMPLEMENTATION-PLAN.md`](IMPLEMENTATION-PLAN.md) and [`TRUSTFORGE-ARCHITECTURE.md`](TRUSTFORGE-ARCHITECTURE.md).

## Upstream DNS engine

The initial snapshot preserves the exact tree of [Technitium DNS Server at c11fec68](https://github.com/TechnitiumSoftware/DnsServer/commit/c11fec68b7d64b728d74028b754c94f2ef9b36b1). Subsequent TrustForge integration commits also include [upstream security policy updates through 9c161760](https://github.com/TechnitiumSoftware/DnsServer/compare/c11fec68b7d64b728d74028b754c94f2ef9b36b1...9c16176002f17d88a255180d2668169411dc39e7). See the upstream repository for the individual contributions and the original [license](LICENSE) and copyright notices in the source files.

TrustForge builds on the [Technitium DNS Server](https://github.com/TechnitiumSoftware/DnsServer) and its [TechnitiumLibrary](https://github.com/TechnitiumSoftware/TechnitiumLibrary). Releases pin the sibling library checkout by commit, recorded in each package's `MANIFEST.json`. The TrustForge console uses platform roles for DNS changes in authorized zones. The advanced Technitium console on port 5380 retains separate authentication.
