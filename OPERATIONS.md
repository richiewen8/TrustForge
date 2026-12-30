# TrustForge operations manual

**v0.4.3 Debian 全新安装** 请先看[双机部署、数据库备份与恢复手册](docs/FRESH-040.md)。本地 PostgreSQL 17 管理 trustforge、keycloak、stepca 三个数据库。Keycloak 使用生产模式。本版本不执行 H2、Badger 原地迁移。下文旧版示例中的预置账号及单库恢复步骤不适用于本次全新安装。Mailnora 继续独立使用 RocksDB。

## v0.4.5 Debian 13.8 新装和升级

全新独立主机按 [一体机安装说明](docs/FRESH-040.md) 准备网络和域名，使用本版归档，在解压目录执行 `sudo bash deploy/bare-metal/install.sh --all-in-one --yes`。已有主机不要重复初始化。

仅限 v0.4.4 单机主服务器原地升级。先备份主机、数据库、配置与证书，保留旧版本目录。核对发布的 SHA256，在解压目录运行 `sudo bash deploy/upgrade-045.sh`。升级会短暂重启 API 和 DNS，保留原数据库、密钥、邮件和 DNS 设置。通过就绪检查后重新登录，检查服务器管理、统一权限中心和现有 DNS 记录。

启动或版本检查失败时脚本尝试自动回退。已升级主机可在同一解压目录运行 `sudo bash deploy/upgrade-045.sh --rollback`。回退只恢复应用、接入脚本和安装状态，不撤销授权、DNS 更新或已安装到目标机的文件。旧版请先按对应版本说明升级到 v0.4.4。

### 首次管理授权与服务器接入

新安装的唯一超级管理员可从工作台「基础设施 → DNS 管理」维护授权区域记录，从「我的应用 → 高级 DNS 控制台」登录 Technitium。高级控制台操作范围由 Technitium 组权限决定。旧安装保留原授权。确认需要补齐高级登录入口且已更新本机脚本后，在主机执行 `sudo python3 -I /opt/trustforge/deploy/bare-metal/bootstrap-super.py --repair-dns`，退出并重新登录。此命令仅对审计记录中的唯一、启用且仍有平台权限的超级管理员补充登录角色。

1. 在统一身份管理创建并启用第二人的普通账号。首次授权前，取消已提交的同一账号或平台管理员申请。
2. 在统一权限中心核对用户名和标识，选择「指定首位平台管理员」并确认。仅在没有其他平台管理员且没有历史平台授权执行记录时可用。授权包含跨应用继承，后续授权需双人审批。操作中断时先核对身份服务角色和审核记录，避免重复授权。
3. 在「服务器管理 → 新服务器接入向导」按清单准备独立站点和 SSH 主机指纹。允许密码登录时使用「一键接入」。仅使用 SSH 密钥时选择「生成接入文件」，核对根 CA 指纹后登记并下载。此时服务及 A 记录可能已创建，尚未签发。下载失败时用原参数重试。
4. 按页面命令传输并校验文件，确认目标机与指纹一致后执行。安装会检查站点、配置或验证内部 DNS、导入根 CA 并安装受限部署助手。看到 `ok` 后检查连接，再从证书管理申请签发并验证 HTTPS。安装失败时检查已登记服务和 DNS 记录，修正后重试。Mailnora 等自带 TLS 的应用使用专用流程。

## v0.3.5 统一权限增强包

已应用增强包时，账号授权、入职后的忘记密码处理及回滚以[统一权限操作手册](docs/UNIFIED-PERMISSIONS.md)为准。原有的直接分配角色入口已改为申请复核。

## v0.3.5 首次接入补丁（另行安装）

- 补丁包只适用于已安装 0.3.5 的一体机。先备份 Keycloak 和 TrustForge，在解压目录运行 `sudo bash install.sh`。管理平台及 DNS 短暂重启。补丁保留旧应用和安装模板，Keycloak 的变更需用单独的备份回退。等待 CA 任务刷新后重新复制通知和下载文件，旧安装包不会自动变更。
- 「统一身份管理」新增用户时生成 24 位随机临时密码。创建成功后点击「复制完整入职通知」，一次复制账号、临时密码和安装配对说明，通过可信的加密私聊交付给本人。密码默认遮挡，关闭弹窗后无法再次查看。如提示安装包未就绪，只能复制账号和密码，需另行补发安装说明。首次在工作台登录按要求改密。已有账号不变，如需重置，在 Keycloak 的 trustforge-dev → Users → 对应账号 → Credentials 设置临时密码并保持 Temporary 开启。无需删除重建。
- 点击工作台顶部左侧的侧栏按钮，可在完整菜单和图标栏之间切换。悬停图标查看名称，浏览器记住本机选择。窄屏使用抽屉菜单，选择功能后自动收起。
- 在统一工作台右上角选择 English 或简体中文。语言切换覆盖导航、角色、管理页面说明、表格、状态、操作和弹窗，不改动用户名、业务名称、域名、原始审计数据或后端返回的诊断信息。
- 页面滚动时，顶部工具栏和标签栏保持可见。标签较多时可横向滚动。点击左侧菜单可打开页面标签，重复点击会切换到已有标签。工作台固定，其他标签可用 × 关闭。关闭当前标签后优先切到右侧，右侧为空则切到左侧。切换时重新读取数据，刷新保留同一浏览器标签页内的页面列表。退出后清空。点击分组标题可独立收起或展开，浏览器记住折叠状态。整栏收起时显示全部有权限的图标。
- 企业邮件通知（Linux 一体机）。平台管理员进入「告警中心 → 邮件通知设置」，填写证书匹配的内网 SMTP 域名、465 TLS 或 587/25 STARTTLS、专用发信账号、应用密码、发件邮箱及最多 20 个管理员邮箱（英文逗号分隔）。受控免认证中继可留空账号和密码。要求系统信任邮件服务器证书，禁止明文降级。先关闭自动发送并保存，再点「发送测试邮件」核对收件范围，收到后再选择范围并开启。变更主机、端口或账号需重新输入密码。配置与本机保护密钥保存在 /var/lib/trustforge/notifications，限制目录权限并加密备份，勿对外共享。
- 证书任务处理器运行时，警告及严重事件覆盖证书到期提醒、任务失败、部署回滚、回滚失败、吊销及吊销失败。选择仅严重时普通警告不会发送。邮件包含事件、时间和服务及告警 ID，不包含原始错误、凭据或私钥。CA 与设备巡检、入职通知暂不自动发送。既有 Webhook 与 SMTP 共用投递任务，任一通道失败按原策略重试（默认最多 5 次），可能重复收到同 ID 的邮件。投递状态为任务整体状态，SMTP 接收不保证最终进入收件箱。
- Mailnora 收信示例。若邮箱为 user@trustforge.internal，在「DNS 管理」选 trustforge.internal 区域，先给 mail 添加 A 或 AAAA 记录，指向邮件服务器当前实际地址。再添加主机记录 @、类型 MX、优先级 10、记录值 mail.trustforge.internal、TTL 3600。记录值可带末尾的点，不含 IP、协议、端口或优先级。若有实际备用邮件服务器，可在同一主机记录再添加优先级 20 的 MX，数字较小者优先。编辑和删除按原服务器名和优先级定位。已有 Null MX（.）在此界面只读。用 Resolve-DnsName trustforge.internal -Type MX -Server 192.168.77.11 检查内网解析。
- 初始账号改名。用另一名平台管理员登录「统一身份管理」，在目标行选择「改登录名」。新名为 3–64 位小写英文、数字、点、下划线或短横线，以字母或数字开头。不得与现有账号重复。保持原 ID、密码、邮箱、角色和设备绑定。先核对依赖用户名的应用、脚本和邮箱，改名后退出旧会话验证新登录名，历史日志保留原名。不可通过删除重建来改名。
- 默认一体机在升级时将 Keycloak 用户资料的 username 编辑权限限制为管理员并开启登录名编辑。已开放自助注册、以邮箱作用户名或已开启编辑的自定义域沿用原策略，请另行核对。内置 TLS 配置脚本优先使用原始邮箱登录，需保留邮箱登录和有效的部署凭据。旧升级包会覆盖脚本，请勿重跑。
- 离职时先交接文件、邮件和应用数据，停用账号并结束会话，再移除平台角色和用户组、注销终端、处理待审批设备并等待有效配对码失效。确认无需恢复后，另一名平台管理员可点「删除」并输入完整用户名永久删除。仅删除 Keycloak 身份，不清除独立业务应用的数据、终端根证书或历史审计。避免同时修改该账号，不要将旧登录名分配给其他人。
- 用户组行点「移除」需确认。系统组、非托管组、默认组、有子组、成员或角色映射的组不能移除。先调整成员和授权，再移除不用的自建组。操作期间不要同时从外部修改同一组。
- 个人中心读取资料和登录设备只需 account-console 令牌中有 account 受众及本人只读 view-profile。补丁不会添加平台管理角色或修改其他应用的令牌。单独修复时使用补丁中的 `sudo python3 -I portal/setup.py --repair-account`。退出旧会话后重新登录，检查 supportedLocales、userProfileMetadata 和 sessions。Keycloak 会话设备与终端审批列表分别记录。
- 验收时用未导入企业根的 Windows 办公电脑。先从 IT 获取当前根指纹和安装包 SHA-256，安装后确认本机根库中证书的 DER SHA-256 等于服务器 status 的 current，工作台和身份服务 HTTPS 均受信任。配对窗口显示网络检查进度，浏览器需自行打开。审批前核实申请人和设备编号，审批后查看终端回报。若旧版已经安装根和本机凭据却未出现配对框，可在工作台以本人登录后下载个人安装包并运行，核对身份后审批。不要分发个人包。

## v0.3.5 员工首次接入中心

### 管理员准备

1. 新装使用一键安装流程。已部署主机按「现有服务器离线升级」执行 `sudo bash deploy/upgrade-ca.sh`。保留已有设备身份、个人安装包入口和审批记录，历史无账号的设备显示「—」，不自动认领。旧版个人安装包见下方「Windows 员工自助安装」。
2. 查看 `sudo trustforge-ca status`。没有 pin 时按下文完成首次离线签名公钥固定，已有 pin 不重新初始化。CA 定时任务每分钟核对当前根、公钥、工作台域名及本机 IPv4，生成企业共用的 Windows x64 文件。确认 onboarding.address、portal 和 sha256。若缺失，检查 alerts、`getent ahostsv4 portal.trustforge.internal`、`ip -4 addr`、`sudo journalctl -u trustforge-ca -n 30`。工作台应解析到唯一的本机业务 IPv4。定制域名按实际值替换。
3. 仅向企业内网和 VPN 开放入口。验证 `curl -fsS http://192.168.77.11/TrustForge-Setup.exe | sha256sum` 与管理端一致。IP 是示例，HTTP 只用于引导和下载，不收密码。更新、地址迁移或根切换后重新生成通知，丢弃旧副本。GitHub 上的 MSI 和包内 EndpointSetup.exe 模板不能直接代替企业通用包。
4. 「统一身份管理」新增 xiaoming 后，在成功弹窗点「复制完整入职通知」，按工作台语言生成中文或英文通知。核对收件人，通过可信加密渠道私发给本人，随后清理剪贴板。按需为 xiaoming 分配应用组。补发时点用户行「入职通知」。如果员工已有密码，点「仅复制接入说明」。如果遗失初始密码，先核验员工身份和账号，勾选确认后点「重发临时密码并生成完整通知」，再点「复制完整入职通知」。旧密码立即失效，请勿使用旧通知。系统不保存可回看的明文密码。只有平台管理员可为其他已启用、仍被要求改密且没有已批准绑定设备的本地员工重发。已改密员工请走常规密码恢复流程。首次改密要求已解除且至少一台绑定设备通过审批后，刷新用户列表会隐藏该用户的「入职通知」，账号和权限操作仍保留。待审批设备不计入。点击生成不会自动发邮件、推送或写入员工收件箱。首次接入前不要依赖新开通的内网邮箱。没有可信分发渠道时由 IT 现场核验并安装。
5. 「终端管理中心」→「待确认的办公电脑」核对申请人、计算机名和设备编号，独立联系员工确认后批准。申请 24 小时有效，拒绝后需重新配对。批准后查看设备行的账号、网络回报和证书状态。设备审批控制终端服务，不替代应用授权。离职或转交时另行注销设备，停用账号不会自动撤销本机根信任。

### 员工操作与验收

1. 连公司网络或 VPN，打开通知中的 HTTP IP 地址，也可访问 `http://ca.trustforge.internal/`。下载 TrustForge-Setup.exe。在下载目录运行 `Get-FileHash .\TrustForge-Setup.exe -Algorithm SHA256`，与 IT 独立提供的完整值核对。文件按企业动态生成，未做 Authenticode 签名。HTTP 页面或包内自带的校验值无法证明安装程序来源。建议 IT 预先核验后通过受管软件分发渠道提供文件。出现安全策略阻止或无法核验时联系 IT。
2. 双击并授权。安装程序先用内置根和工作台域名对指定 IP 的 TLS 服务进行验证，再导入本机可信根。即使后续配对取消，已导入的根、安装文件和任务仍会保留。新办公电脑优先使用可用的系统 DNS，支持 OpenVPN、深信服和华为适配器自动识别。直连办公网段会先核验工作台，必要时仅对企业域名配置分流。已有手动配置和中央策略优先，Windows Server 不启用首次办公分流。跨路由网段无可识别 VPN 时，需网络管理员配置企业 DNS。不要关闭 HTTPS 验证。
3. 保持安装窗口打开，在浏览器打开通知中的 HTTPS 工作台，使用本人账号登录。首页或个人中心「企业终端」点「生成设备配对码」，复制到本机安装窗口。10 分钟内有效，单次使用，重新生成使上一枚失效。不要转发配对码。在个人中心按需修改初始密码。仅将电脑名和设备编号私发 IT。
4. 审批通过后等待下一轮网络任务，刷新终端管理中心。验证员工账号一致，重复使用配对码应失败。断开 VPN 后检查本产品临时分流规则清理，重连后验证内外网解析。首次失败可重新运行并生成新码。已登记设备保留原归属，不能通过重装更换所有者。重名或跨账号冲突需 IT 处理。

## v0.3.4 服务下线、恢复和地址迁移

### 上线与升级

全新部署沿用一键安装。已有一体机先备份 PostgreSQL、DNS 区域和平台配置，再按本文「现有服务器离线升级」运行 deploy/upgrade-ca.sh。服务启动前由 systemd 的 ExecStartPre 执行增量数据库迁移，新增归档表和操作事件表，旧目标保留当前状态。升级不会自动删除记录、吊销证书或将旧的停用服务归档。部署自定义服务单元时请确认已配置 --migrate。无需升级员工客户端。

### 清理已删除域名的旧服务

平台管理员进入「服务器管理 → 扫描关联」。系统读取已授权的 DNS 区域，按服务证书域名对比登记地址。「已启用」表示允许调度，在线状态请用「检查连接」或证书健康检查确认。

| 情况 | 操作 |
|---|---|
| DNS 被误删，服务器还在原地址 | 核对服务与 SSH 地址，点击「一键修复」。验证已固定的主机指纹和部署助手后补建 A 记录。没有原 TTL 时用 300 秒。 |
| 解析与登记不同 | 如登记正确，选「修复解析」并输入服务名。若主机已经搬迁，选「变更 IP」。代理、浮动 IP 和负载均衡场景先核对设计。 |
| 主机暂时关闭或已销毁 | 选择「下线归档」，也可勾选多台后输入 ARCHIVE 批量归档。批量操作保留 DNS，逐台提交，失败项单独核查。无需连接旧主机。 |
| 共享域名、共享在用证书、多域名或多条地址记录 | 暂停自动联动，人工核对影响范围。主区 api、id、ca、portal、dns 和回环目标不能按普通业务下线。 |

例如原 mail、nextcloud、office 记录都已删除，若三台虚拟机都停用，可将它们批量归档。不要对仍使用旧地址的停机设备直接补建解析。

### 从 DNS 管理删除记录

删除关联独立服务的唯一匹配 A 记录时可选择「归档并删除解析」或「仅删除解析」。前者需输入服务名称确认。后者保留续期和签发资格，扫描时会提示解析缺失。单独的 TXT、复杂记录和外部 DNS 工具的删除不会触发级联。归档也可保留解析，便于维护。存在未结束的签发任务时先等待其完成。

归档停止新签发、自动续期和重试、到期提醒及批量证书巡检。已有告警和历史记录保留。远端应用进程、证书文件、SSH 凭据和单点登录授权不会被清除。有效证书仍可在证书管理查看。需永久退役时，先归档、核对并删除剩余解析，在证书管理单独确认吊销，等待吊销完成或证书过期，再在「归档与退役」确认永久退役。吊销和永久退役不可撤销。

恢复时先启动原主机并确认主机指纹与部署助手仍有效。选择「恢复服务」，核验原地址后补建缺失记录，恢复原续期策略。恢复后检查证书有效期，已吊销证书不能恢复，需重新申请。最近 50 条成功操作显示在服务器管理中。失败详情可查 journalctl -u trustforge。DNS 和数据库跨系统变更失败时会尝试反向补偿，如有超时、并发变更或回滚警告，重新扫描并核对实际解析。

### 原域名重新签发与历史证书

证书管理默认隐藏永久退役的服务，点击「显示已退役服务」可查历史。吊销证书不会删除服务。仅归档的服务仍占用域名。永久退役后保留签发、吊销和审计记录，一键接入和关联扫描不再把已退役的同域名服务算作冲突。仍有多条未退役登记时需人工核对。不要删除正在使用的 mail 解析或吊销新服务的证书来清理历史。

原 Nextcloud 主机继续使用时，先确认 SSH 地址、主机指纹和部署助手。若已归档，进入「服务器管理 → 归档与退役 → 恢复服务」，核对 DNS 后检查连接。若服务已启用，直接从「证书管理 → 重新申请」签发新证书。检查签发任务、证书健康和 HTTPS 域名。Nextcloud 与 Office 分别核对。已永久退役或全新域名可在「服务器管理 → 一键接入」登记受支持的 Apache 或 Nginx 服务器。并存的旧登记、共享证书、不同机器和不匹配的解析需先核实。

### 业务服务器 IP 变更

先在同一台业务服务器配置好新 IP，保留原 SSH 端口、主机密钥和助手。选择「变更 IP」，输入新私网 IPv4 和服务名。验证通过后同步 SSH 地址与 A 记录，保留原 TTL。旧记录缺失会补建，记录已切到新地址则只更新登记。若更换了机器或密钥，按新服务器流程核验接入，不要关闭主机指纹校验。核对 VPN 路由、防火墙并执行证书健康检查。

### 主服务器 IP 迁移

1. 从 VMware 控制台先给主机配置新地址并持久化，尽量在过渡期保留旧地址。确认新地址未占用、主机 SSH 可达、DNS 的 UDP/TCP 53 与 HTTPS 443 可访问。备份网卡和 Nginx 配置，提前缩短 DNS 缓存时间。此功能只迁移已绑定地址的应用配置，不重写 Netplan。
2. 用 `curl --resolve portal.trustforge.internal:443:192.168.77.11 https://portal.trustforge.internal/ -I` 等方式核对新地址与证书。进入「服务器管理 → 平台 IP 迁移」，核对五个核心域名，选择本机新 IP，输入原 IP。每个域名都应有唯一启用的旧或新 A 记录。保留 TTL，更新 API、登录、CA、工作台、DNS 入口，保持本机 SSH 127.0.0.1。终端集中策略的工作台、主备 DNS 引用原地址时同步更新。若提示策略冲突，手动核对后重新发布。
3. 若旧地址已不可达，使用本机控制台运行 `sudo trustforge-move-primary 10.0.0.11 192.168.77.11`。此命令仅更新核心解析，需要数据库与本地 DNS API 正常。登录恢复后在网页以同样参数再执行一次，同步终端策略。不要对配置目录全局替换 IP。
4. 另行调整 OpenVPN 的内网路由和 DNS、局域网 DHCP、静态解析、子服务器 DNS、辅助 DNS、主机防火墙与 Nginx 的 trustforge-dns.conf 管理访问列表。只允许授权管理网段，不要直接向全部 VPN 用户放开 DNS 控制台。修改后 `sudo nginx -t && sudo systemctl reload nginx`。验证五个域名、SSO、终端和证书健康，通过后等待旧缓存过期再移除旧地址。需要回退时先恢复旧网卡地址，按相反方向迁移并还原外围配置。

## v0.3.3 企业 VPN 与 DNS 分流

### 升级顺序

1. 按「现有服务器离线升级」更新平台。新版一键安装包已包含两端程序、管理员 MSI 和个人安装模板。升级不会自动发布策略。先保持现有 VPN 原生解析可用。
2. 已安装 v0.3.2 的员工从原工作台重新下载个人安装程序并原位运行，保留设备配置。先升级终端再发布新模式。旧策略继续按原设置执行。v0.3.2 员工端收到新模式会撤回旧分流，升级后会重新拉取。v0.3.1 本地策略需由管理员迁移。
3. Linux 使用下文的管理员安装流程，明确需要集中管理时，在安装目录执行 `sudo bash install-linux.sh --managed-dns`。升级保留已启用标记。默认 Linux 和 Windows Server 不订阅。Linux 分流需要 systemd-resolved 和独立的 VPN 接口。
4. 首次注册、更新和撤回都需要能访问受信任的工作台 HTTPS。外出前在公司内网完成首次同步。断网期间继续使用已缓存策略。设备凭据只用于本机上报与拉取，不授予发布权限。

### 统一工作台 → 终端管理中心 → 统一下发策略

| 模式 | 行为 |
|---|---|
| 自动识别（新策略默认） | 匹配单条隧道时，若系统解析工作台得到预期 IPv4，沿用现有解析。否则验证企业 DNS 经隧道返回预期地址后再接管。已有自己的规则时持续探测主备，避免把自己的解析误判为原生。断开重连后重新判断。 |
| VPN 原生接管 | 清理 TrustForge 旧绑定，保留 VPN 配置，只检查系统解析。适用于已下发分流的 OpenVPN Access Server。 |
| TrustForge 接管 | 经匹配网卡验证主备 DNS 后，仅配置企业后缀。优先主 DNS，主不可达时使用可用的备用 DNS。已有外部冲突规则时暂停，不强行替换。 |

示例域名 `trustforge.internal`，工作台 IP 和主 DNS 均填 `192.168.77.11`，备用留空。不要将离线签名机当作备用 DNS。OpenVPN 可将网卡填为 `auto`，地址池填为 `172.27.224.0/20` 或 `auto`。客户端上报的 /22、/32 等表示本机地址前缀，不代表网关完整地址池。无需通配符或协议前缀。

每家 VPN 的网卡与地址池可都填 auto，清空两项则停用该配置。Windows 匹配 OpenVPN、TAP、DCO、带 OpenVPN 标记的 Wintun、Sangfor/EasyConnect、SecoClient 或带 VPN/虚拟标记的华为网卡。Linux 按 tun、tap、ovpn、openvpn、sangfor、easyconnect、secoclient、huaweivpn 等接口前缀匹配。通用 tun/TAP 无法可靠区分厂商，必要时停用重叠配置，指定实际网卡全名及规范 IPv4 CIDR。仅有浏览器代理且没有独立网卡的 SSL VPN 不支持自动接管。多隧道匹配时清理旧绑定并报告冲突。

### 试点与回退

- 策略面向全部订阅终端，先在测试环境验证。等待网络任务执行两轮，刷新查看版本、网卡和实际模式，点击「一键诊断」检查系统解析与 HTTPS。自动模式的系统解析检查不能证明所有域名的流量路径。
- Windows 连接后用 `Find-NetRoute -RemoteIPAddress 192.168.77.11` 核对路由，用 `Resolve-DnsName portal.trustforge.internal -Type A -DnsOnly -NoHostsFile` 验证系统分流。再查一个允许访问的外部域名。通过 `Get-DnsClientNrptRule` 检查 TrustForge 标记。Linux 使用 `resolvectl status` 和 `resolvectl query portal.trustforge.internal`。
- 断开 VPN 后等下一轮任务，确认本产品规则清理，原有策略仍在。重连后检查恢复。在测试网关闭 VPN 原生下发再验证自动回退，保留到企业 DNS 的路由和 UDP/TCP 53 访问。主备切换需两台可用的企业 DNS。
- 后台「撤回」在下次成功拉取后清理本产品规则，不恢复旧手动文件。终端失联时按下文停用任务并执行 restore。建议每个厂商、驱动和网关版本分别试点。

## Windows 员工自助安装

### 获取安装包

管理员先按本文「现有服务器离线升级」部署 v0.3.5，确认 `sudo trustforge-ca status` 中的 pin 与离线机签名公钥的 SHA256 一致。全新服务器请先按「根证书轮换和终端分发」完成初始化。统一工作台按登录用户生成安装包，GitHub 发布的是完整 Linux 包、管理员 MSI、源码和校验文件。不要分发一体机包内的 EndpointSetup.exe 模板，它没有邀请信息。

### 发给员工的通知

请在公司网络内用自己的账号登录统一工作台，在首页点击「下载 Windows 安装程序」。双击 TrustForge-Setup.exe，确认系统授权。安装完成后将电脑名和设备编号告知 IT。不要转发安装包。没有管理员权限、看到证书警告或系统阻止运行时，请联系 IT。

### IT 上线与验收

1. 升级一体机并确认已有离线公钥固定。工作台要能通过受信任的 HTTPS 打开，Windows 本地计算机也应信任企业根 CA。首次接入请在内网完成，可先用企业组策略部署根证书。个人安装包未经 Authenticode 签名，如执行策略要求签名，应先走组织软件审批流程。不能通过跳过 HTTPS 校验引导信任。
2. 工作台登录用户通过 POST 下载专属安装程序。仅最新一份邀请有效，期限 24 小时，一次使用。程序内含 x64 MSI、平台地址和公开签名公钥，不含现有设备令牌或 CA 私钥。新设备在本机生成凭据，后台仅接收摘要。此前用同一工作台、同一公钥登记的电脑保留原有设备身份与证书代次。升级期间不要删除 ProgramData 中的原文件。Windows 员工模式仅用于工作站。Windows Server 安装个人包也不会启用员工 DNS，服务器请使用后文管理员部署方式。
3. 初次安装进入「终端管理中心 → 待确认的办公电脑」。请通过独立渠道核对申请人、设备名称与编号，再批准。待确认请求保留 24 小时，未批准前不能获取策略或 CA 更新。批准后保留电脑在内网约两分钟，确认回报；证书检查仍遵循原计划。已批准的设备纳入根证书切换覆盖率，退役按双人审批流程注销。
4. 按本文开头「统一工作台 → 终端管理中心 → 统一下发策略」配置并验证，旧版本升级时核对企业 IP。
5. 集中策略缓存到 managed.json，优先于手动 network.json，独立于 CA 签名包。
6. 在测试电脑上分别验证新装、原位升级、撤回和断开重连，并确认服务器未被接管。员工不需要复制 config.json、signing.pem、network.json 或运行 PowerShell。不要把管理员部署目录打包发给员工。

### 升级和故障处理

- 从 v0.3.1 升级请用原工作台下载新的个人包，在原电脑运行。无需卸载 MSI、注销设备或重新生成密钥。安装前保存原有配置的受控备份，升级后核对后台没有同名新设备、原设备编号不变。旧版已经存在的 network.json 保留，启用集中策略后以后台为准。
- 邀请 24 小时有效，重新下载会替换旧邀请，成功登记和升级都会消费邀请。安装中断时先查看后台是否已有待确认设备。遇到邀请失效可重新下载运行。签名公钥或平台不符时请联系 IT 核对原工作台，不要删除旧身份。
- IT 可用管理员 PowerShell 运行以下命令。任务应指向 Program Files 下的客户端。员工 DNS 标志只应在使用个人包的办公电脑上存在。管理员手动部署的服务器无需启用。

```powershell
Get-ScheduledTask -TaskName TrustForgeAgent,TrustForgeNetwork |
    ForEach-Object { $_.Actions | Select-Object Execute,Arguments }
Test-Path "$env:ProgramData\TrustForgeAgent\employee.enabled"
& "$env:ProgramFiles\TrustForge Endpoint\trustforge-agent.exe" diagnose
```

- 在 Windows 10/11 试点电脑上分别执行新装和原位升级，检查系统授权提示、管理员批准、心跳、OpenVPN 连接后域名解析以及断开后的规则清理。发布流程使用隔离 Windows Server 运行器验证安装、升级与卸载，未覆盖桌面交互和企业 VPN 网关。

## v0.3.1 企业终端管理中心

服务端先按本文「现有服务器离线升级」安装完整的一键包，再分批更新客户端。已有 v0.3.0 设备继续接收 CA 更新，网络状态要等新版客户端首次回报才会显示。保留原设备凭据、签名指纹、证书代次和审批记录。升级不更换 CA，不修改 VPN 路由，不要求重新登记。以下示例适用于 x64，部署之后不需要公网。构建机需另备 Go 1.25、wixl 和 msitools。

### 准备与策略

1. 平台管理员在统一工作台 → 终端管理中心中登记新设备，每台独立保存 config.json，下载 signing.pem，按下文从离线机核对 SHA256。已有设备复用本机配置，切勿把一台设备的令牌复制到另一台。
2. 确认 VPN 已提供到两台企业 DNS 的 TCP/UDP 53 路由和到工作台的 HTTPS 路由。确认两台 DNS 均能返回工作台预期的 IPv4。备用机需先完成主从同步。没有备用 DNS 时将备用地址留空，不会执行故障切换。VPN 已有分流策略时选择「仅诊断」。
3. 连接 VPN，在 Windows 用 `Get-NetIPAddress -AddressFamily IPv4` 查看 InterfaceAlias，在 Linux 用 `ip -4 addr` 查看隧道名。点击「导出分流策略」。填写准确网卡名、VPN 分配网段（网络地址，前缀 8 到 32）、工作台所属域名后缀、工作台 IPv4、主备 DNS。下例仅供参考，10.0.0.16 需要实际部署。

```json
{"interface":"tun0","openvpnNative":false,"cidr":"10.8.0.0/24","domain":"trustforge.internal","portalIP":"10.0.0.11","primary":"10.0.0.11","secondary":"10.0.0.16"}
```

策略由管理员核对后本地安装，不通过设备凭据远程修改。它与独立签名的 CA 更新包分开，需通过可信渠道传送，限制写权限。每台设备可以保存 OpenVPN、深信服 SSL VPN、华为防火墙 VPN 三组配置，使用同一个企业后缀。VPN 客户端须有独立网卡，匹配名称、启用状态和 IPv4 地址段，常驻隧道若断线仍持有地址，客户端会记录 DNS 不可达，直到接口关闭或地址移除。网卡匹配不能证明 VPN 身份。出差网络地址重叠时，先由 VPN 管理员修复路由。

### OpenVPN、深信服 SSL VPN 与华为防火墙 VPN

同一份 network.json 可以按下表配置一至三条隧道。界面默认「仅诊断」，确认由客户端管理时才选择「启用企业分流」。仅诊断会根据接口识别 VPN 并检查系统解析和 HTTPS，不写入 DNS，也不主动测试备用服务器。手工编写文件时应显式填写布尔值。

| 网关或客户端 | 网卡、网段、仅诊断字段 | 部署要点 |
|---|---|---|
| OpenVPN | interface、cidr、openvpnNative | Linux 常见 tun0，Windows 按实际 TAP、Wintun 或 DCO 网卡别名填写。网关已推送 DNS 策略时选仅诊断。 |
| 深信服 SSL VPN | sangforInterface、sangforCIDR、sangforNative | 使用 EasyConnect 等客户端的三层隧道模式。确认 DNS 和门户都在授权资源中。 |
| 华为防火墙 VPN | huaweiInterface、huaweiCIDR、huaweiNative | 使用 SSL VPN 网络扩展或提供独立三层接口的远程接入模式。确认虚拟地址池、回程路由与安全策略。 |

三者均通过操作系统虚拟接口适配，客户端不负责登录 VPN。只提供网页代理、应用代理或无本地虚拟网卡的模式不能由客户端接管 DNS。此时使用厂商自身的解析策略。对于同名接口需分配不重叠的地址池。检测到多条隧道同时匹配时撤回客户端规则、报告冲突，待仅剩一条后恢复。网卡不变而隧道长期保留时由网关管理 DNS 更合适。

在现网先分别连接三种 VPN，记录实际网卡与网段，逐一核对工作台识别结果。至少测试一次从 OpenVPN 断开切换到备用 VPN、重连、待机唤醒和同时连接。不同厂商版本需要实机验收。以下三组网卡名和地址池仅为示例，使用现有单台 DNS 10.0.0.11，尚未启用备用解析。

```json
{
  "domain":"trustforge.internal", "portalIP":"10.0.0.11",
  "primary":"10.0.0.11", "secondary":"",
  "interface":"tun0", "cidr":"10.8.0.0/24", "openvpnNative":false,
  "sangforInterface":"EasyConnect", "sangforCIDR":"10.9.0.0/24", "sangforNative":true,
  "huaweiInterface":"Huawei VPN", "huaweiCIDR":"10.10.0.0/24", "huaweiNative":true
}
```

### Windows 10/11 x64

从终端管理中心下载 TrustForgeEndpoint.msi，或使用 GitHub 发布的 TrustForgeEndpoint-0.3.1-x64.msi。核对可信发布渠道的 SHA256。MSI 未做 Authenticode 签名，执行组织要求的签名或审批流程。双击安装或用管理员 PowerShell 安装，随后执行登记脚本。MSI 只安装程序和脚本，不含凭据。若策略要求所有脚本签名，请先由组织签名。

```powershell
Set-Location C:\TrustForge-Setup
Get-FileHash .\TrustForgeEndpoint.msi
# 核对后执行
$p = Start-Process msiexec.exe -ArgumentList '/i "C:\TrustForge-Setup\TrustForgeEndpoint.msi" /qn /norestart' -Wait -PassThru -WindowStyle Hidden
if ($p.ExitCode -ne 0) { throw "MSI failed $($p.ExitCode)" }
$bin = "$env:ProgramFiles\TrustForge Endpoint"
$data = "$env:ProgramData\TrustForgeAgent"
# 已登记设备使用原目录，新设备使用放有 config.json、signing.pem 的目录
$source = if (Test-Path "$data\config.json") { $data } else { 'C:\TrustForge-Setup' }
& "$bin\install-windows.ps1" -EnrollmentDirectory $source
Get-ScheduledTask TrustForgeAgent,TrustForgeNetwork
```

按提示粘贴离线签名公钥的 SHA256。新登记目录如有 network.json 将一并安装。旧设备需要启用分流时，将已核对的 network.json 复制到上述 $data，检查文件 ACL 仅限管理员和 SYSTEM 写入。删除暂存目录中的设备凭据副本。原证书任务保持开机及每 6 小时检查，网络任务每分钟运行，电池供电也会执行。

```powershell
& "$bin\trustforge-agent.exe" diagnose
Get-DnsClientNrptPolicy -Effective
Resolve-DnsName portal.trustforge.internal -Type A
Get-ScheduledTaskInfo TrustForgeNetwork
```

### Ubuntu x64

需要 systemd-resolved 和使用其本地存根的解析器。用 `resolvectl status` 核对 VPN 接口没有其他 DNS 或域名规则。放入下载的 trustforge-agent 和 install-linux.sh。新设备同时放入专属 config.json、signing.pem，按需放入 network.json。旧设备在受保护的临时目录中先执行下列两条命令取回原配置。

```bash
sudo install -m 600 /etc/trustforge-agent/config.json ./
sudo install -m 600 /etc/trustforge-agent/signing.pem ./
```

```bash
sudo bash install-linux.sh
systemctl list-timers 'trustforge-*'
sudo /usr/local/sbin/trustforge-agent diagnose
resolvectl status
sudo journalctl -u trustforge-network -n 15 --no-pager
```

策略可单独通过 `sudo install -m 600 network.json /etc/trustforge-agent/` 更新。完成后清理临时凭据。请勿手动覆盖 /etc/resolv.conf。

### 验收、诊断与还原

- 连接 VPN 后等待一个检查周期。Windows 使用带 TrustForge 标记的 NRPT 规则，Linux 使用 VPN 接口上的 ~域名 路由。只管理企业域名相关配置。检查内网解析、公共域名原有解析和 HTTPS。浏览器若绕过系统 DNS 需单独配置企业策略。
- 在隔离测试网限制客户端到主 DNS 的访问，确认展示备用，再恢复主 DNS 验证回切。探测查询工作台地址，同时核对发包源地址属于 VPN 接口。两台均失败时保留企业 DNS 路径，排查路由或防火墙。断开 VPN 后再次检查规则，确认本客户端添加的规则已清理。外部工具改写接口时先人工检查冲突。
- 后台点「一键诊断」，下一次在线轮询检查系统解析和工作台 HTTPS 握手，约一分钟后刷新。HTTPS 成功不代表应用登录成功。请求 15 分钟过期，心跳相同约 4 分钟落盘一次，10 分钟未更新标为过期。完全离线请运行本地 diagnose。它不会修改 DNS，Primary、Secondary 仅在隧道匹配时探测。网络心跳不计入 CA 安装确认。
- 回退前停用网络任务，执行 restore，再移走 network.json。保留 state.json 与 signing.pem。恢复后若需继续诊断，重新启用网络任务。卸载 MSI 前还需注销两个计划任务，保留原凭据与已信任根。设备正式退役时在平台双人确认注销。

```powershell
Disable-ScheduledTask TrustForgeNetwork
Stop-ScheduledTask TrustForgeNetwork
& "$bin\trustforge-agent.exe" restore
if ($LASTEXITCODE) { throw 'Check NRPT policy' }
if (Test-Path "$data\network.json") { Rename-Item "$data\network.json" network.disabled }
# 仅完整卸载时执行，随后用 Windows 已安装应用卸载 MSI
# Unregister-ScheduledTask TrustForgeNetwork,TrustForgeAgent
```

```bash
sudo systemctl disable --now trustforge-network.timer
sudo systemctl stop trustforge-network.service
sudo /usr/local/sbin/trustforge-agent restore
sudo mv -n /etc/trustforge-agent/network.json /etc/trustforge-agent/network.disabled
```

## v0.3.1 根证书轮换和终端分发

适用一键安装的 Ubuntu 26.04 单机、默认路径的 step-ca 和本地 Keycloak。外部 CA、HSM、多节点、改过签发密钥路径的站点请继续由原 CA 管理员轮换。原有 HTTPS 证书和 90 天续期策略保持不变。升级只安装巡检与工具，不会直接替换任何根。受信任根能为任意域名建立信任，请先在隔离网络演练整套流程。

### 部署与巡检

- 现有 v0.2.1 系统按下文「现有服务器离线升级」操作。新安装仍运行包内 deploy/bare-metal/install.sh。主机和离线签名工作站使用 Ubuntu 26.04 的 Python 3 和 python3-cryptography 42 以上版本。离线升级前从受信任的内网源备齐依赖。客户端已编译，无需 Go 或联网下载。源码打包需 Go 1.25 和原有构建工具。
- 确保有两名分别保管凭据、不同 Keycloak 用户 ID 的平台管理员。使用独立浏览器会话，避免共享账号，限制平台角色分配权限。普通用户、审计员、证书操作员不能批准。master 管理员的 OTP 不会自动覆盖工作台账号，请按本地身份策略给两名审批人开启 MFA。审批按工作台令牌中的 sub 识别，不是两份独立硬件签名。
- 首先完成加密备份及隔离恢复验证，记录旧根 SHA-256、管理员控制台和 VMware 应急入口，确认终端、签名机、服务器使用一致时间。维护期间避免备份、签发和轮换并发。轮换工具与备份共用互斥锁。
- 「CA 管理中心」展示根和中间 CA 剩余天数、签名公钥摘要、终端覆盖情况和审批记录。启动后约 90 秒巡检，之后每分钟执行。根剩余 365 天或中间 CA 剩余 180 天时告警并自动生成请求。后台「告警中心」显示 CA、安装失败、超过一天未回报及巡检停滞。系统日志记录变化和每日到期提醒。未配置外部短信或邮件。查看队列进度时刷新页面。

```bash
sudo systemctl status trustforge-ca.timer --no-pager
sudo trustforge-ca status
sudo journalctl -u trustforge-ca.service -n 40 --no-pager
sudo openssl x509 -in /etc/trustforge/secrets/root_ca.crt -noout -dates -fingerprint -sha256
```

### 第一次建立独立签名信任

1. 从校验过的 Linux 包复制 deploy/ca/rotate.py 到离线签名机。使用全新加密目录，执行以下命令。设置独立强密码，记录显示的 SHA-256。管理员和签名保管员应分离。留两份离线加密备份，签名私钥 signing.key、根私钥 root.key 及密码都不能传给服务器或终端。

```bash
umask 077
mkdir -m 700 ~/tf-offline
cd ~/tf-offline
python3 -I /media/release/deploy/ca/rotate.py offline-init
sha256sum signing.pem
```

2. 将 signing.pem 原样复制到主机。用电话或现场核验离线签名机的摘要。此处指纹是整个公钥文件的 SHA-256，不是根证书指纹。以下操作只允许首次固定，工具不会接受网页更换公钥。

```bash
sudo trustforge-ca pin ./signing.pem
sudo trustforge-ca status
```

3. 初次安装的旧 step-ca 根私钥可能仍在原主机。新轮换根仅在离线机生成。按原 CA 的保管流程安全归档旧密钥，升级不会自动销毁旧根或旧备份。丢失独立签名密钥时从离线备份恢复，怀疑泄露时立即停用分发，隔离并通过可信设备管理渠道重新建立信任，禁止通过旧密钥自动替换新公钥。

### 终端接入

管理员在统一工作台「CA 管理中心 → 登记设备」为每台机器下载一个 config.json。它含一次展示的设备凭据，不能在多台终端共用。网页下载的程序及脚本须同经过校验的发布包 deploy/ca 目录逐字节核对，客户端签名公钥 SHA-256 必须独立比对。浏览器可能给重复下载的文件改名。将文件放在管理员独占的临时目录中。安装后移除下载目录里的凭据副本。

- Windows x64 准备 trustforge-agent.exe、install-windows.ps1、config.json 和 signing.pem。使用管理员 PowerShell 执行，遵循组织脚本执行和签名策略。计划任务以 SYSTEM 运行，向本机受信任根存储添加证书。首次安装前确保没有同名的未知目录或任务。
- Ubuntu/Debian x64 需 systemd、openssl 和 ca-certificates。准备 trustforge-agent、install-linux.sh、config.json 和 signing.pem。Agent 将根写入 /usr/local/share/ca-certificates 并刷新系统信任库。
- 首次在线拉取依赖已受信的工作台 HTTPS。新设备尚未信任旧根时先按 CA 门户说明安装并独立核对，或导入已获批准的签名包。独立 Java、浏览器、容器和应用内信任库需要另行验证。设备凭据仅能取包和报告本机状态，回报属于客户端自报，不能证明所有应用都已信任。

```powershell
.\install-windows.ps1
Get-ScheduledTaskInfo -TaskName TrustForgeAgent
```

```bash
sudo bash install-linux.sh
sudo systemctl status trustforge-agent.timer --no-pager
sudo journalctl -u trustforge-agent -n 20 --no-pager
```

客户端启动和每 6 小时检查一次，失败约 15 分钟重试。Windows 每次定时触发最多重试 24 次。网页列出每台设备的最后回报和安装指纹。丢失设备或凭据时由两名管理员分别在同一设备点击「注销」并确认，凭据作废，已安装根保留。重新登记时重新下载配置。禁止为了凑足覆盖率注销仍在使用的设备。

### 一次轮换的操作顺序

1. 到期自动触发或点击「生成签名请求」。服务器在 /etc/trustforge/rotation 下保留加密中间私钥。下载 request.json 到离线机，也可从 /etc/trustforge/rotation/request.json 安全导出。在服务器控制台执行 `sudo sha256sum /etc/trustforge/rotation/request.json` 核对请求。生成请求不改变签发服务。
2. 在离线目录签名。先归档之前的 update.json。reuse 为 true 时使用已归档且匹配当前指纹的 root.crt 和 root.key 续签中间 CA。首次轮换或需要新根时先将旧 root.crt 和 root.key 成对移入加密归档，保留 signing.key。新根有效期 7300 天，中间证书最长 1825 天。同一签名密钥只服务一套平台。不要对同一代签署多份互相冲突的包。

```bash
cd ~/tf-offline
python3 -I /media/release/deploy/ca/rotate.py sign ./request.json
sha256sum update.json
```

3. 仅带回 update.json。在主机执行 `sudo trustforge-ca stage ./update.json`。独立核对离线机、服务器与界面上的候选根和签名包 SHA-256。两位管理员分别点击「审批分发」。签名包经签名、当前根、代次、中间密钥及期限验证后，下次巡检自动发布。保留该已批准的包作为离线应急介质。未分发前可以执行 `sudo trustforge-ca cancel` 放弃申请。
4. 新旧根并行信任。检查所有纳管设备，包括平台和业务服务器的相互 HTTPS 信任，清点未纳管设备。至少一台登记设备，且全部在分发后 24 小时内回报当前代次与正确指纹才允许切换。可执行 `sudo systemctl start trustforge-agent` 或 `Start-ScheduledTask TrustForgeAgent` 立即检查。
5. 在维护窗口，两人分别点击「审批切换」。每一阶段要求 24 小时内不同账号复核，第二票后巡检程序在 10 分钟内复核并执行，超时重新审批。系统备份旧材料、切换 step-ca、刷新系统信任和 CA 门户并检查健康与 ACME 目录。健康检查失败会尝试恢复旧材料。执行失败请检查日志并重新审批。系统不会主动删除旧根，也不会同时重签所有站点。
6. 用测试域名签发证书，在已更新的 Windows、Linux 验证 HTTPS，随后分批更新工作台、身份平台、邮件和文件服务。通过「证书健康检查」检查服务，按签发链核对证书。仅当旧链完全退役才由组织按指纹移除旧根。接近旧根到期时应提前安排重签，不能只等待正常自动续期。完成后重新加密备份。

### 离线应急与恢复

旧根失效导致门户不可访问时，使用此前固定的 signing.pem 和已批准的 update.json。核对离线介质文件摘要，在已安装 Agent 的设备本地执行。签名不符、证书链无效、过期或回退的包会被拒绝。不得重置本机 state.json 来跳过版本检查。

```powershell
& "$env:ProgramData\TrustForgeAgent\trustforge-agent.exe" import .\update.json
Start-ScheduledTask TrustForgeAgent
```

```bash
sudo /usr/local/sbin/trustforge-agent import ./update.json
sudo systemctl start trustforge-agent
```

本机导入不需要网络。若门户叶证书也已失效，在主机按本文的应急 TLS 恢复流程重签并验证。若新签发链异常且旧链仍有效，在下一次生成请求前用 `sudo trustforge-ca rollback` 并输入 ROLLBACK，恢复最近一次切换前的签发材料。该命令不会撤销新签证书或从终端删除已信任的根。若旧链也已到期，不要回滚到过期链。没有已批准的签名包时，使用加密备份在隔离主机恢复平台并完成双人审批，避免绕过审批。灾备恢复后从原版安装包重新运行 `sudo bash deploy/ca/setup.sh` 并核对版本、签名公钥、设备清单与最近的审批。若恢复点落后于终端，先恢复最新代次的可信状态并核对离线签名记录。

## v0.3.1 一体机使用与升级

### 首次安装与旧版升级后的管理员交接

下方「现有服务器离线升级」适用于 v0.2.0。本节仅适用于本机单节点 Keycloak 26.8.2。外部身份提供方继续由其管理员维护。升级前完成加密备份和恢复验证，另存恢复密钥，确认能从 VMware 控制台使用 sudo。保留当前管理会话，先校准手机和服务器时钟。安装和升级后均需完成以下交接。

1. 安装或升级脚本会创建业务域维护账号并提示输入永久管理员名称，例如 `kc-ops`。使用独立的至少 16 位密码。回车跳过或无人值守时，临时管理员仍然存在，稍后在服务器交互终端执行 `sudo trustforge-identity prepare`。同名用户不会被覆盖。密码、验证码和二维码禁止发到工单或聊天。
2. 新开隐私窗口访问 [Keycloak 管理控制台](https://id.trustforge.internal/admin/master/console/)，使用新账号登录 master，按提示用离线 TOTP 应用扫码或手工录入，输入验证码完成绑定。确认可以管理领域并保持页面打开。此密码与工作台用户密码独立。只在可信管理网开放管理控制台。
3. 等待下一组动态验证码。在维护窗口执行以下命令，输入永久管理员密码和新验证码。程序校验业务维护账号、永久用户 ID、master 管理员角色、OTP、浏览器会话及旧用户的临时标记。验证成功才删除临时用户并清理两个配置文件内的引导凭据。Keycloak 将短暂重启。

```bash
sudo trustforge-identity finalize
sudo systemctl is-active keycloak
curl -fsS https://id.trustforge.internal/realms/trustforge-dev/.well-known/openid-configuration >/dev/null &&
sudo trustforge-identity status
```

4. 服务初始化可能需要数十秒。确认 status 退出码为 0，再用全新窗口验证永久管理员需要密码和动态验证码，原临时账号已消失。用普通账号登录工作台，分别核对已授权和未授权应用。检查 DNS 查询、证书健康和备份任务。迁移完成后重新做一次加密备份，旧备份可能包含仍能登录的旧身份数据。

若密码或验证码错误，先检查时间与输入，勿连续重试。已创建账号可重复 prepare 继续。若删除成功后因重启失败中断，先修复并启动 Keycloak，再重新登录永久管理员，重新执行 finalize。不要把永久管理员密码写入配置文件。若发现旧凭据不符、同名客户端、非临时管理员或权限异常，停止变更并核对原配置。回滚时恢复同一时间点的应用、Keycloak 数据和配置，单独回退旧脚本会重新依赖已删除的账号。

### 管理员丢失密码或手机

只适用于本安装器管理的单节点、默认本地 H2 数据库及 /opt/keycloak。若仍有另一名永久管理员，优先在 master 中重设密码或移除丢失的 OTP 并要求重新绑定。全部管理员不可用时，使用主机控制台。先确认备份可用、没有其他节点或进程访问同一数据库。该操作会暂停统一登录，不依赖工作台或外网。

```bash
sudo trustforge-identity recover
```

输入 `RECOVER`，设置独立应急密码并记录输出的随机用户名。工具停服后调用 Keycloak 的 bootstrap-admin，并在退出时尝试重新启动。若启动失败，检查 `sudo journalctl -u keycloak -n 60`。服务就绪后用该临时用户登录 master，修复原永久管理员，重新绑定 OTP。用另一窗口确认永久管理员可登录。立即执行 `sudo trustforge-identity cleanup tf-recovery-实际随机后缀`，按提示用永久管理员验证，确认应急账号已删除，检查管理事件。应急用户没有自动过期机制。status 验证维护权限与本机迁移凭据，不代替应急账号清点。

普通用户收藏 [统一工作台](https://portal.trustforge.internal/)。示例使用 trustforge.internal，请替换为安装时填写的主域名。新电脑先按本文的 CA 首次信任步骤核对指纹并安装根证书。日常操作无需输入 API、DNS 或身份服务地址。

1. 点击「统一登录」，在本机 Keycloak 的 trustforge-dev 领域使用个人账号。登录后默认进入工作台，刷新可恢复当前标签页上次访问的授权页面。用户未分配应用时仍能查看个人中心和根证书。
2. 管理员从侧栏「统一身份管理」新建用户，普通员工选择「不授予平台权限」。在用户组中授予应用并添加成员，例如把 venti 加入已授权 Nextcloud 的组。用户在「个人中心 → 刷新权限」重新获取授权。交接或撤权时管理员还应结束旧会话。
3. 工作台按授权提供 Nextcloud、Mailnora 和高级 DNS。业务应用在新标签页使用原生界面，保留当前工作台。Office 通过已配置集成的 Nextcloud 打开文档。首次使用前按 IDENTITY.md 配置应用端 OIDC。应用自身要求的二次认证或授权确认仍会出现。
4. 有运维权限时使用侧栏或「运维概览」。DNS 管理可查看本机近一小时统计并编辑已授权区域。告警中心列出最近 100 条证书告警，操作审计可查看和导出证书任务、部署、吊销及相关告警数据。导出文件可能包含内部地址和操作信息，请按权限保存。身份登录事件在 Keycloak 查阅。

| 角色 | 可用范围 |
| --- | --- |
| 普通用户 | 工作台、已授予应用、个人中心、公开根证书 |
| Auditor | 增加只读运维视图、证书下载、告警与审计 |
| CertificateOperator | 增加证书签发、部署、续期、服务器管理与健康修复 |
| PlatformAdmin | 增加 DNS 管理、统一身份管理、吊销和灾备管理 |

平台角色不自动授予独立应用访问权。高级 DNS 仍执行管理网限制和 Technitium 本地权限。工作台与个人中心支持中英文，部分运维表单为中文。登录状态由服务端维护，刷新令牌不写入浏览器存储。用户退出工作台后按身份服务提示确认退出，公用电脑还应退出已打开的第三方应用。

### 升级与验收

已有一体机按下文「现有服务器离线升级」操作，使用完整的 `deploy/upgrade-ca.sh`。仅运行 upgrade-console.sh 无法更新入口、Keycloak 映射与反向代理。升级前保留 SSH 会话，备份数据库、配置和密钥并确认独立恢复介质可用。已有 v0.1.x 门户的用户请重新登录。

* 从原 API 和身份服务首页访问，均应跳到工作台。原 API 路径和 OIDC 发现路径仍应可用。
* 分别以普通用户、审计员、管理员登录。普通用户不应看到运维数据，审计员不应看到身份与灾备管理。管理员在同一标签页完成 DNS、证书、服务器及用户管理，刷新后不应重复输入密码。
* 若工作台可见但登录失败，检查本机时间、TLS、tf-portal 精确回调、workspace-audience 和 workspace-roles 映射。检查浏览器请求 `/api/v1/workspace` 是否返回 200。不要截取或转发授权码、令牌、Cookie。

### 工作台故障时

| 故障 | 独立入口与依赖 |
| --- | --- |
| 门户静态页面或反向代理故障 | 访问 `https://api.trustforge.internal/emergency`，使用平台账号。仍需要 API 与 Keycloak 正常，不能绕过认证 |
| 单点登录异常 | 在授权管理网访问 `https://dns.trustforge.internal/?local=1`，使用 Technitium 本地应急账号。通过 `https://id.trustforge.internal/admin/` 修复身份配置 |
| 登录证书失效 | 通过 SSH 按下文的 recover-login-tls.sh 步骤检查和恢复证书 |
| 主机或数据库不可用 | 使用独立恢复介质、离线密钥和 NAS 快照，按 docs/VMWARE-RECOVERY.md 执行恢复。内置 DNS 与 API 共用进程，应提前部署辅助 DNS |

入口回退时核对 `/root/trustforge-portal.*` 对应变更批次，可从其中的 api、oidc、portal 备份还原相应 Nginx 配置。先执行 `sudo nginx -t`，通过后执行 `sudo systemctl reload nginx`。配置回退不会回退应用、数据库或 Keycloak 映射。整机回退使用升级前同一时间点的完整备份。

## 服务器管理 → 编辑

以下功能需要包含本次修复的后台和升级脚本。若页面仍显示「设置」，当前运行的版本尚未包含「编辑」功能。请勿删除原服务后重复登记。

1. 用平台管理员或证书操作员账号登录中文后台，打开「服务器管理」。审计员只能查看。
2. 搜索 `mail.trustforge.internal`，核对地址为 `10.0.0.15:22`，点击该行的「编辑」。将服务名称从 Stalwart 改为 Mailnora，按实际情况填写负责人和所属环境。只需改名时保留其他字段原值。
3. 核对服务启停、自动续期和提前分钟数，点击「保存」。名称、负责人、所属环境必填，最多分别为 128、256、64 个字符。负责人和环境仅用于标识，不改变账号权限。若收到修改冲突提示，关闭窗口，刷新后重新核对。
4. 通过域名再次搜索，确认新名称、负责人和环境，进入「自动续期」核对原策略。如只需调整续期，可直接点「自动续期 → 调整策略」。90 天证书通常提前 43200 分钟续期。

编辑沿用原服务 ID，保留 SSH 凭据、域名、证书、部署目录和历史任务。无需重新下发配置或重启目标机。吊销确认时输入新名称。此操作不改邮件软件、systemd 服务名、Keycloak 客户端或 DNS 记录。内置站点改名后可按域名定位，例如 `ca.trustforge.internal`。

### 登录与浏览器检查

首次打开 HTTPS 管理后台或服务重启后，浏览器会尝试恢复会话。没有可恢复的会话时，`POST /api/v1/session/browser` 返回 204，显示登录页。恢复成功时返回 200。图标 `/favicon.ico` 可匿名读取。提交凭据或访问受保护接口时的 401 仍需检查账号、会话和身份服务。无需关闭认证或放宽管理网段。

DNS 控制台的拦截列表、快捷转发器和 DNS 客户端服务器列表按需异步加载。缺少对应的 `www/json/*-custom.json` 时由本机返回内置列表，保留已有自定义文件的优先级。无需创建空文件，空数组会覆盖内置选项。登录、改密、代理、SSO 和 LDAP 密码字段已补齐表单归属及自动填充提示。浏览器偶发的耗时提示不能单独作为认证失败的判断依据。

## v0.1.4 备份与灾难恢复

适用于 Ubuntu systemd 本地一体机，含 PostgreSQL trustforge、Keycloak 本机 H2、step-ca 本机 Badger 和内嵌 DNS。支持一个主区与一个辅助节点。外部数据库、其他机器、本机操作系统和应用二进制要另行备份。保留匹配版本的离线安装介质和虚拟机副本，参见 [VMware 恢复操作卡](docs/VMWARE-RECOVERY.md)。

### 投产前准备

1. 新装使用 `sudo bash deploy/bare-metal/install.sh --all-in-one --yes`，安装时自动补齐依赖。旧版按本文「现有服务器离线升级」执行，**先**从受信任内网源或离线介质安装 `restic rsync dnsutils`，确认 `restic restore --help` 支持 `--verify`。离线升级脚本不会联网安装。运行期间无需公网。
2. 将 `/etc/trustforge-dr/` 单独加密托管到离线保管库，包含恢复口令 password、绑定标识 local.id 和初始化后生成的 nas.id。每次绑定新仓库后更新托管。禁止放在 NAS 备份目录、聊天、工单或代码库中。丢失密钥将无法解密。主机暂存区含明文，生产应使用加密磁盘。
3. 以 PlatformAdmin 进入「备份与灾难恢复」。先验证独立的辅助 DNS。**备份会停用 trustforge、keycloak 和 step-ca**，期间主 DNS、API、登录与签发受影响。确认无签发或部署操作，冻结变更，维护窗口内点击本机加密备份。服务在本地复制后启动，随后才写入加密仓库。恢复时间取决于数据量和启动速度。请刷新查看结果，不要重复点击。
4. 本机仓库为 `/var/lib/trustforge-dr/repository`。备份包含业务库逻辑转储、DNS、身份数据、证书与密钥、部署配置、Nginx 及相关系统配置。成功后做仓库结构检查。定期点击「全量校验」读取所有数据，再做独立恢复演练。校验不能确认业务功能或备份时效。生产建议监控最近成功时间、剩余容量和失败日志，配置 NAS 不可变快照及独立离线副本。本版不自动删除历史快照。

### NAS 与每日任务

由系统管理员在 `/mnt/trustforge-backup` 挂载专用 NFS 或 SMB 共享，使用受限读写账号，凭据仅存于主机受保护的凭据文件。配置开机挂载，确认只有指定主机能写入。不要把恢复口令交给 NAS。以下命令不会创建挂载。

```bash
sudo findmnt --mountpoint /mnt/trustforge-backup
sudo trustforge-dr init --nas
sudo trustforge-dr list --nas
sudo systemctl status trustforge-dr.timer --no-pager
```

再次托管密钥目录。先在维护窗口运行一次「NAS 加密备份」和「NAS 全量校验」。选择每天的服务器本地小时。启动前会检查挂载类型和仓库标识，NAS 缺失时不会写回本地同名目录。任务串行执行，每约 30 秒检查队列，同日选定小时内最多自动尝试一次。错过窗口或失败不会跨时段补停服务。需先排除故障，再人工提交。关闭定时备份不取消执行中的任务。

查看 `sudo journalctl -u trustforge-dr.service --since today` 和 `sudo cat /var/lib/trustforge-dr/status.json`。Web 记录仅涵盖后台和定时任务。命令行可用 `sudo trustforge-dr list` 查实际快照。停服异常时先查看服务与日志，`sudo trustforge-dr resume` 只恢复工具标记暂停的服务。若残留 private 暂存目录，排除运行中的任务后由管理员安全隔离，防止误收录旧数据。

### DNS 主从同步

以下 IP 为示例，请确认 10.0.0.14 空闲且属于独立宿主机。配置辅助节点为独立 Technitium，管理端口 5380 仅回环访问。只在可信内网或加密隧道中允许必要的 UDP/TCP 53，TSIG 提供认证，不加密区内容。两端校准时间，在两台原生控制台配置同名同值的独立 HMAC-SHA256 TSIG 密钥，示例名称 tf-xfr。关闭全局传送白名单，检查原有 NS 和传送策略。

1. 主机执行 `sudo trustforge-dr peer trustforge.internal 10.0.0.14 tf-xfr`。命令仅绑定目标。在后台刷新后点「启用主区传送和通知」，将原默认传送范围改为该辅助 IP 并要求 TSIG。已有自定义策略时停止，须人工审核。辅助区未创建时首次检查会失败。
2. 将已校验安装包中的 `deploy/bare-metal/trustforge-dr.py` 复制到辅助机。执行 `sudo python3 -I trustforge-dr.py secondary trustforge.internal 10.0.0.11 tf-xfr`，按提示输入该机本地 Technitium 管理员密码。已有辅助区仅按原设置重传，不改来源。若为同名主区则拒绝覆盖。
3. 主机点击「核对主从序列号」，以后约每五分钟检查。两端必须返回权威 SOA。新增临时 A 记录，在辅助机用 `dig @10.0.0.14 主机名 A +norecurse` 确认后删除并复验，再向客户端分发两个解析地址。单独核验其他业务区、转发和递归策略。辅助区不会自动提升成可写主区，需监控 SOA 到期时间。撤销时先在主机原生控制台禁用该区域传送、清理通知及专用密钥，再移除绑定文件 replica.json。

### 独立恢复演练

在断开生产网络的隔离副本操作，准备同版本系统和工具。若平台无法登录，可用包内 `sudo python3 -I deploy/bare-metal/trustforge-dr.py` 替代下方的 `sudo trustforge-dr`。从保管库恢复原 `/etc/trustforge-dr`，目录 root 0700、口令 root 0600。接入原 NAS 或复制本机仓库，禁止初始化新仓库代替原数据。使用本地仓库时去掉 --nas。

```bash
sudo trustforge-dr --nas list
sudo trustforge-dr --nas verify
read -rp '快照 ID: ' snapshot
sudo trustforge-dr --nas restore "$snapshot" /root/tf-drill
```

命令拒绝已存在的目标，按快照校验并输出恢复根目录。下列示例在隔离机新建数据库，已存在同名库时停止。要求已存在原 trustforge 数据库角色。

```bash
sudo bash <<'DRILL'
set -eu
cd /root/tf-drill/var/lib/trustforge-dr/private
test -s manifest.json
test -s trustforge.dump
runuser -u postgres -- createdb -O trustforge trustforge_drill
runuser -u postgres -- pg_restore --exit-on-error --single-transaction --no-owner --role=trustforge -d trustforge_drill <trustforge.dump
runuser -u postgres -- psql -d trustforge_drill -c 'SELECT count(*) FROM managed_services'
DRILL
```

恢复工具不会自动覆盖生产数据。接管时停用恢复机上的定时器和业务服务，按第 3 节还原正式库，核对原数据库角色口令。比对恢复树中的 etc、var、opt、usr 与目标机，逐项恢复业务目录、属主、权限和符号链接。先审核 systemd、sudoers 和可执行文件，禁止整体覆盖系统根目录。核验 CA 指纹、吊销记录、身份与权限差异，按 VMware 操作卡验收后再切换。完成演练后按组织要求安全清除明文副本。

## v0.3.1 日常 DNS 管理与高级控制台

### 新版 DNS 工作台

1. 使用获授权的统一账号，从应用门户打开 DNS，或访问 `https://dns.trustforge.internal/`。自定义主域名的环境请替换域名后缀。登录后首先显示有权访问的页面，窄屏点左上角菜单展开导航。没有「权限管理」或「设置」时先核实账号的权限。
2. 右上角点「EN / 中文」切换界面语言，点月亮或太阳切换深浅色。选择保存在当前浏览器的 DNS 站点下。账号菜单仍可选择跟随系统。区域名称、记录值、服务器返回的原始错误、部分高级帮助及插件内容保留原文。
3. 「运行概览」默认查看近一小时，也可选择其他时段或自定义起止日期。刷新后核对更新时间、查询总量、查询成功率（NOERROR 占比）、缓存命中率（缓存应答占比）和活跃客户端数。零查询时百分比显示为零，不能据此判断服务故障。
4. 「查询趋势」点图例隐藏或恢复曲线，展开「更多」查看服务器失败、域名不存在、拒绝等指标。下方可查查询类型、应答来源、传输协议、域名与客户端排行。排行中的操作受原有权限限制。明细为空时先确认时段、节点、实际查询流量和统计开关。
5. 「解析区域」管理区域和记录，「DNS 查询」可向本机查询已知域名。「日志」用于排查查询异常。主从区域的传送和通知仍在区域选项中配置，备份与主从序列号核对在 TrustForge 管理后台完成。

### 升级验收

按下文「现有服务器离线升级」执行。新装和升级均从本机提供脚本、图标、翻译和样式，保留 Technitium DNS 引擎、原有 API、版权与许可证。升级保留自定义列表。升级后用 Ctrl+F5 刷新旧页面，确认新导航出现，切换语言和主题后重新加载，检查偏好保留。分别用只读账号和管理员核对菜单权限。用 DNS 查询工具核对一个已知 A 记录，刷新统计并检查日志。若显示空白，核查以下本机资源，四项均应返回 200。

```bash
for asset in css/trustforge.css img/trustforge.svg js/trustforge-i18n.js js/trustforge.js; do
    curl --noproxy '*' -fsS -o /dev/null -w "$asset %{http_code}\n" "http://127.0.0.1:5380/$asset"
done
```

### 入口与权限

日常在「TrustForge → DNS 管理」创建区域、维护 A、AAAA、CNAME、MX 和 TXT 记录。平台用独立服务令牌访问内置 Technitium。无需给普通用户开通原生控制台，也不需要单独部署第二台 DNS 服务器。

高级控制台供指定运维人员查看原生记录、诊断及检查服务器设置。按需授权，能看到哪些功能由 Technitium 本地权限决定。新安装和离线升级均为主域名自动配置 dns 子域名、Nginx HTTPS、nginx-dns 托管服务和 tf-technitium 单点登录。默认申请 90 天证书并提前 30 天续期。DNS 解析仍用 53，原生管理端口 5380 保持仅回环监听。

| 操作 | 入口 |
| --- | --- |
| 日常 DNS 管理 | https://portal.trustforge.internal/ |
| 应用门户 → 高级 DNS 控制台 | https://dns.trustforge.internal/sso/login |
| DNS 首页，未登录时优先进入统一认证 | https://dns.trustforge.internal/ |
| 本地管理员应急登录 | https://dns.trustforge.internal/?local=1 |
| Keycloak 精确回调（不要手动打开） | https://dns.trustforge.internal/sso/callback |

默认允许本机和 API 所在网卡直连的私有 IPv4 网段访问高级控制台。建议独立管理网。可在安装或升级命令前指定管理网段，例如 `sudo env TF_DNS_ADMIN_CIDR=10.0.0.0/24 bash deploy/upgrade-ca.sh`。后续运行沿用已保存的管理网段。不要在外层代理转发该站点，除非已限制真实客户端来源。原有同名 DNS 地址冲突、非托管站点或不同 SSO 映射会停止自动配置；请先核对，不要删除原站点或现有账号。

### 登录异常与应急入口

已配置 tf-technitium 的 HTTPS 站点优先使用 Keycloak。回调报错、退出或短时间重复跳转时保留本地登录页，可手动点 OpenID Connect。身份服务故障时请在新的无痕窗口使用上表的应急入口，输入 Technitium 本地管理员凭据。该入口仍受管理网段和本地认证限制。不要把 Keycloak master 管理员或平台账号填入本地表单。

一体机新装和完整升级会核对 Nextcloud、Mailnora 和 Technitium 的浏览器子流程。若从空会话输入密码后反复回到 Keycloak，备份身份服务后可在主机单独修复 DNS 登录。

```bash
sudo python3 /opt/trustforge/deploy/bare-metal/setup-identity.py --repair-login technitium
```

关闭旧登录页，从新无痕窗口重新进入。若显示配置冲突，先核对托管标记和认证流程，勿删除客户端或重置密钥。排查时只记录时间、路径和状态码，勿分享登录链接、请求体或 Cookie。

### 给 venti 授权和验收

1. 平台管理员打开「统一身份管理」，查找 venti，点击「调整组 → 加入 technitium」。无需给用户 PlatformAdmin。若使用自建组，确认该组已授权 Technitium DNS。默认将 Keycloak 的 tf-dns-login 映射至本地 TF-DNS-Readers，给主区域查看权限，不给写入、删除和管理员角色。原来已有的用户或其他组权限仍需独立审计。
2. 使用无痕窗口打开门户，登录 venti，点击「刷新权限 → 高级 DNS 控制台」。确认无需再输入本地 DNS 密码，能看到主区域，不能修改记录。未授权账号应看不到入口，直接通过 SSO 也应被拒绝。若只需要中文后台，可不加入该组。
3. 在「证书健康检查」核对 nginx-dns。HTTP 403 先查管理网段；跳转失败检查内网时钟、DNS、根 CA、tf-technitium 回调和密钥。升级前备份 /etc/trustforge、/etc/nginx、Keycloak 与 PostgreSQL，避免同时编辑 DNS 权限。单点登录首次启用时 Technitium 会重载管理服务。
4. Mailnora 邮诺使用 tf-mailnora 客户端、权限和 /account/ 地址。企业邮箱管理与单点登录的配置见[企业邮箱管理](#企业邮箱管理)。

```bash
getent ahostsv4 dns.trustforge.internal
sudo ss -lntp 'sport = :5380'
curl -fsS https://dns.trustforge.internal/api/status
curl -sS -o /dev/null -w '%{http_code}\n' https://dns.trustforge.internal/sso/login
sudo nginx -t
```

预期主机解析至 10.0.0.11，5380 只监听本机，状态包含 ssoEnabled=true，登录返回 302。还须用浏览器完成回调验收。只需重新核对组映射和登录跳转时，可执行 `sudo python3 /opt/trustforge/deploy/bare-metal/connect-dns-sso.py TF-DNS-Readers`。

## v0.3.1 统一工作台 · Workspace

新装和升级均使用下节的 Linux 包。请使用 v0.2.0 归档及匹配的校验文件。安装完成后使用内网 DNS、Keycloak、step-ca 和本地静态资源，不访问外网。域名示例按实际主域名替换。

| 入口 | 用途 |
| --- | --- |
| https://portal.trustforge.internal/ | 登录、切换语言、我的应用和个人中心 |
| https://id.trustforge.internal/ | 仅根路径跳转至门户，OIDC 协议端点继续使用原地址 |
| https://id.trustforge.internal/admin/ | 保留原生管理与应急入口，按现场管理网策略限制访问 |
| https://api.trustforge.internal/ | 根路径跳转至工作台，API 路径保持不变 |
| http://ca.trustforge.internal/ | 新设备仅下载 DER 根证书，先独立核对指纹 |
| https://ca.trustforge.internal/ | 公开证书与安装指南 |

### 登录、个人中心和应用授权

1. 新设备先按下方 HTTP 流程建立信任。打开门户，界面首次跟随浏览器语言，右上角可切换简体中文或 English。点击「统一登录」，使用 trustforge-dev 用户，例如 venti。不要使用 master 管理员登录应用。
2. 个人中心展示用户名、邮箱。账户资料和登录设备由本地 Keycloak 账户中心提供，修改密码使用 Keycloak 的 UPDATE_PASSWORD 流程。退出时完成身份服务的确认。共享电脑还需逐个退出有独立会话的应用。
3. 管理员在「统一身份管理」中为用户组分配应用，再将用户加入组。用户点击「刷新权限」重新获取授权。应用侧仍需按 IDENTITY.md 完成接入，并校验每次访问。撤权后及时结束已有应用会话。
4. 所有登录用户可见证书中心。有 PlatformAdmin、CertificateOperator 或 Auditor 的用户可在原页面进入运维模块。tf-access-nextcloud、tf-access-stalwart、tf-access-technitium 分别显示 Nextcloud、Mailnora 邮诺（`https://mail.trustforge.internal/account/`）、Technitium DNS。Mailnora 沿用 tf-mailnora 客户端和原用户组 tf-stalwart。高级 DNS 入口由一体化安装器自动配置。一体机不安装外部业务服务。无应用权限时不会展示对应卡片。

**English quick start** — Verify the DER root certificate against a SHA-256 fingerprint from your administrator using a separate trusted channel. Open the portal, choose English and sign in with your organization account. My applications shows your assigned services. Select Refresh access after a group change. My account links to profile settings, password change and device activity. Sign out of individual applications on shared devices.

### 运维验收

一体机按 API 的 A 记录创建 portal，同名冲突时停止。使用独立的 tf-portal 公共客户端、精确 HTTPS 回调和 PKCE S256。授权码通过 URL 片段返回，令牌不写入浏览器存储。登录主题只应用到 trustforge-dev。站点 nginx-portal 与 nginx-ca 分开托管，检查「证书健康检查」和「自动续期」。升级前保留管理员会话并备份 Keycloak、DNS、Nginx 及平台数据，核对本地管理员与操作员凭据文件仍有效。

```bash
getent ahostsv4 portal.trustforge.internal
curl -fsSI https://portal.trustforge.internal/
curl -fsSI https://id.trustforge.internal/
curl -fsS https://id.trustforge.internal/realms/trustforge-dev/.well-known/openid-configuration >/dev/null
curl -fsS http://ca.trustforge.internal/root.cer | sha256sum
sudo sha256sum /var/www/trustforge-ca/root.cer
```

检查门户返回 200、登录首页返回 302 且 Location 指向门户、发现端点可读。使用两个不同权限的账号验证应用列表、语言切换和退出。若已有自定义登录站点，请核对精确的根路径跳转，保留 /realms/、/resources/ 和 /admin/ 代理。脚本输出 /root/trustforge-portal.* 下的 Nginx 备份路径；恢复跳转时将其中 oidc 还原至 /etc/nginx/sites-available/trustforge-oidc.conf，运行 sudo nginx -t 后再重载。若登录主题异常，在 master 管理端将 trustforge-dev 的 Login theme 切回原主题。该操作不删除用户或授权。

## v0.1.4 内网 CA 管理中心与证书门户

全新 Ubuntu 26.04 一体机在解压目录执行 `sudo bash deploy/bare-metal/install.sh --all-in-one --yes`。输入主域名后自动建立 ca 子域名，支持 `--ca-domain`。下例使用 trustforge.internal。门户与管理平台使用不同站点，门户不需要账号和外网资源。防火墙只允许可信内网访问，签发仍使用原有 9000 端口。外部 CA 和仅 API 安装不自动启用本机门户。

### 现有服务器离线升级

适用已安装 90 天续期修复的 v0.1.1 、v0.1.2、v0.1.3、v0.1.4、v0.1.5、v0.2.0、v0.2.1、v0.3.0 和 v0.3.1 本地一体机。先备份系统，确认本机 Keycloak、平台操作员凭据、SSH 部署助手、step-ca、DNS 及 API 可用，没有运行中的证书任务。将 Linux 包与同版校验文件复制到主机家目录，在维护窗口执行。API 和 DNS 会短暂重启，需重新登录。

```bash
cd ~
sha256sum -c trustforge-0.3.5-linux.tar.gz.sha256 &&
update=$(mktemp -d "$HOME/trustforge-update.XXXXXXXX") &&
tar -xzf trustforge-0.3.5-linux.tar.gz -C "$update" &&
cd "$update/trustforge-0.3.5-linux" &&
sudo bash deploy/upgrade-ca.sh
```

升级包含高级 DNS 控制台、统一应用门户、中英文登录主题、健康检查和 HTTP 首次安装入口，保留原 CA、账户和业务证书。新建 nginx-ca 托管服务，使用 DNS-01 申请，默认提前 30 天续期。该提前量仅适用于签发寿命超过 30 天的策略。若后台已更新但门户步骤失败，修复报错后执行 `sudo bash /opt/trustforge/deploy/bare-metal/setup-nginx-tls.sh --portal-only --applications`，无需重装。此命令也用于更新签发策略快照和公开证书，已托管的站点证书会保留。若证书已过期，到证书健康检查中修复 nginx-ca。

### 新设备首次安装（HTTP 入口补丁）

只想为原版 v0.1.2 开启 HTTP 下载时，使用新包单独执行 `sudo bash deploy/bare-metal/enable-ca-http.sh`。若使用旧版 --portal-only 重建站点，需要重新应用补丁。新版一体化脚本自动配置。仅对可信内网开放 80 端口。管理后台和登录站点仍强制 HTTPS。

管理员在主机上运行 `sudo sha256sum /var/www/trustforge-ca/root.cer`，通过独立可信渠道分发指纹和校验步骤。新电脑打开 `http://ca.trustforge.internal/`，只保存 root.cer。HTTP 页面和文件都可能被替换，不能信任同页指纹或执行同页命令。在 Windows 下载目录用 `Get-FileHash .\root.cer -Algorithm SHA256` 核对完整文件；Linux 用 `sha256sum root.cer`，macOS 用 `shasum -a 256 root.cer`。逐位核对后再导入。Linux 可用 `openssl x509 -inform DER -in root.cer -out root.crt` 转换格式。浏览器若强制 HTTPS 或阻止下载，改用管理员离线分发，不关闭安全策略。

### 分发与验收

1. 管理员在主机控制台独立获取根指纹，再通过已验证的渠道告知用户。
2. 已信任设备打开 `https://ca.trustforge.internal/`，选择 Windows、Linux、macOS、iOS 或 Android 中文步骤。首次接入若证书不受信任，由管理员通过已核验的 SSH 或离线介质提供 `/var/www/trustforge-ca/root.cer`（DER）或 `root.crt`（PEM）。不要关闭 TLS 验证。Windows 对 DER 使用 Get-FileHash，PEM 应使用 openssl x509 计算证书指纹。只安装根证书。
3. 登录管理后台，打开「CA 管理中心」并刷新。检查有效期和在线状态，CRL 下载检查只验证可获取性，不验证签名或时效。ACME 目录检查不能代替实际签发。签发策略读取部署时快照。进入「证书健康检查」检查 nginx-ca 在线证书和重试告警。

```bash
sudo openssl x509 -in /etc/step-ca/certs/root_ca.crt -noout -fingerprint -sha256
curl -fsS https://ca.trustforge.internal/root.cer | openssl x509 -inform DER -noout -fingerprint -sha256
curl -fsS https://ca.trustforge.internal:9000/health
curl -fsS https://ca.trustforge.internal:9000/acme/acme/directory
```

### CA 备份与恢复

在维护窗口停止签发，确认没有执行中的任务，停止 trustforge 和 step-ca。使用受控加密备份保存整个 /etc/step-ca、ca.json 中 db.dataSource 指向的数据库、/etc/trustforge、/var/lib/trustforge、/etc/nginx 和 PostgreSQL 一致性备份。保留属主、权限和符号链接，密钥与口令分权保管。恢复时先在隔离环境还原同版本服务和同一时间点的数据，核对原始根证书指纹及中间证书链，再启动 TrustForge、step-ca、Nginx 并验证登录，执行上面的 --portal-only 和验收步骤。根不匹配时停止分发并检查备份，切勿重新初始化 CA。门户只存放公开副本，不能作为 CA 备份。

## 证书续期与离线升级

内置 step-ca 对 acme 签发器使用 2160 小时（90 天）。根证书、中间证书和其他签发器保持原策略。全新接入默认提前 30 天（43200 分钟）申请。独立外部 CA 应先核对签发寿命，再设置提前时间。

已有 v0.1.1 默认 Ubuntu 一体机请先核对内网时间，确认没有执行中的证书任务，并在维护窗口校验同次下载的安装包。进入新解压的包目录执行 `sudo bash deploy/upgrade-renewal.sh`。该脚本短暂停止 TrustForge（包括 DNS），备份本机 CA 配置及安装信息至 /root，保留旧程序目录，切换程序并重启服务。旧 8 小时策略改成 30 天，其他提前量、禁用状态和现有用户保留。已签发证书无法直接延长，签发新证书后再检查有效期。

服务启动立即扫描，包括已过期的活动证书。默认每 5 分钟检查一次，同一服务上次自动任务结束 1 小时后允许再试，已有执行中任务时跳过。失败告警保存在数据库，默认写入系统日志。可在后台首页、自动续期和签发任务页查看最近失败，或执行 `sudo journalctl -u trustforge --since today --no-pager | grep -Ei 'Certificate alert|renewal'`。若配置了告警 Webhook，请使用内网地址。目标机关机时检查网络，恢复后等待下次重试。

## 登录站点和 API 证书过期，激活时报目录属主错误

适用于 v0.1.1 本机 PostgreSQL、Nginx 和 Keycloak 部署。先核对主机 UTC 时间和内网时间源。若最近证书任务为 `RollbackFailed`，且错误包含 `/var/lib/trustforge must be root-owned`，在主服务器解压目录运行下列命令。

```bash
sudo bash deploy/bare-metal/recover-login-tls.sh status
sudo bash deploy/bare-metal/recover-login-tls.sh recover
```

脚本将父目录设为 root:trustforge 0750，保留应用对 artifacts 和 enrollment 的写权限。不要递归修改 jobs、state 或 releases 的属主。脚本通过本机数据库为符合条件的 nginx-oidc（id.trustforge.internal）和 nginx-api（api.trustforge.internal）创建新任务，保留历史记录。status 只读。recover 仅对已过期、启用自动续期且没有吊销记录的默认管理站点补签。它无需 Web 登录，依赖本地 PostgreSQL、TrustForge 任务处理器、CA、Nginx 和 Keycloak。已在运行的任务不会重复提交。

等待约三分钟，确认两个任务均为 Succeeded，两个 HTTPS 检查都返回 HTTP 200。若出现其他失败原因，先检查最新任务及 journalctl -u trustforge 日志。子服务器连接失败需要另行恢复网络和 SSH，再从后台重新申请。

## 旧版 Stalwart 邮件证书下发（10.0.0.15）

以下旧版助手针对原服务名。Mailnora 使用 mailnora.service，请勿直接套用旧版部署命令。

适用 Ubuntu 裸机、单个运行中的 stalwart.service 或 stalwart-mail.service、独立非 root 用户及同名专用组、支持文件证书的版本。示例假定 IMAPS 在 127.0.0.1:993 可达。也可用 Stalwart 自己监听的 465 或 443。不要用反代端口或 STARTTLS 端口作为助手的检查端口。保留原证书配置和管理会话。此方法使用手动登记，无需安装 Nginx。

### 1. 邮件机检查

```bash
systemctl list-units --type=service --all | grep -i stalwart
sudo ss -lntp | grep -E ':(25|443|465|587|993|8080)\b'
sudo ssh-keygen -lf /etc/ssh/ssh_host_ed25519_key.pub
UNIT=stalwart.service   # 按上述结果调整
PID=$(systemctl show "$UNIT" -p MainPID --value)
ps -o euser:32,egroup:32,comm -p "$PID"
sudo readlink -f "/proc/$PID/exe"
sudo "/proc/$PID/exe" --version
```

在 TrustForge 的 DNS 管理中添加 mail 的 A 记录指向 10.0.0.15。在「服务器管理 → 配置内网 DNS」填写目标 10.0.0.15、主机端 DNS 10.0.0.11、验证域名 office.trustforge.internal，核对邮件机 SSH 指纹，选择校验并安装本机根 CA 并核对主机根证书指纹。在邮件机运行 `getent ahostsv4 mail.trustforge.internal`，确认返回 10.0.0.15。所有邮件客户端也需要信任该根 CA。

### 2. 准备专用凭据

在项目目录的 PowerShell 执行以下命令。首次连接比对步骤 1 的 SSH 指纹。旧安装包中没有 stalwart-tls.sh。

```powershell
scp deploy/bare-metal/stalwart-tls.sh deploy/bare-metal/install-target-helper.sh remote-helper/trustforge-certctl venti@10.0.0.15:
```

在 10.0.0.11 执行。只传输 SSH 公钥。保留已存在的凭据，文件冲突时停止。

```bash
(
set -eu
sudo install -d -o trustforge -g trustforge -m 700 /var/lib/trustforge/enrollment
sudo -u trustforge bash <<'KEY'
set -eu
umask 077
cd /var/lib/trustforge/enrollment
test ! -e mail.json
ssh-keygen -q -t rsa -b 3072 -m PEM -N '' -f mail.rsa
python3 - <<'PY'
import json, pathlib
with open('mail.json','x') as f:
    json.dump(dict(username='trustforge-deployer',privateKeyPem=pathlib.Path('mail.rsa').read_text()), f)
PY
unlink mail.rsa
KEY
sudo -u trustforge cat /var/lib/trustforge/enrollment/mail.rsa.pub > ~/mail.pub
scp ~/mail.pub venti@10.0.0.15:
)
```

### 3. 服务器管理 → 手动登记

| 字段 | 值 |
|---|---|
| 服务名、地址、端口 | Stalwart、10.0.0.15、22 |
| 域名 | mail.trustforge.internal |
| SSH 指纹 | 步骤 1 的 SHA256 值 |
| SSH 凭据引用 | secret://file//var/lib/trustforge/enrollment/mail.json |
| 部署路径 | /etc/trustforge/tls/mail/current |
| 重载动作 | stalwart-publish |
| 健康检查 | stalwart-check |
| 私钥属主、属组 | root、root |

保存后打开「部署配置」，复制文件名中的 32 位服务 ID（去掉 .json）。助手用 ID 创建对应配置，无需上传 JSON。切勿把签发任务 ID 当作服务 ID。

### 4. 在邮件机安装并下发

先确认服务没有使用共享账号，组内没有无关人员。已有助手可复用，但须确保其授权了 mail.pub。下列安装适用于新目标。

```bash
cd ~
sudo bash install-target-helper.sh --offline --helper-path "$PWD/trustforge-certctl" \
  --authorized-key-file "$PWD/mail.pub" --reload-action-id stalwart-preflight \
  --reload-cmd "/usr/bin/systemctl is-active stalwart.service"
read -rp '服务 ID: ' SID
# 按步骤 1 核对实际单元、进程用户和监听端口
sudo bash stalwart-tls.sh install "$SID" stalwart.service stalwart mail.trustforge.internal 993
```

若后台提示找不到 /etc/trustforge/services/ 下的 JSON，核对报错文件名与后台服务 ID 一致后，用最新脚本和相同参数重新执行上述安装命令。脚本会补齐缺失的配置。已有 ID、端口或动作冲突时会停止，请对照 `sudo cat /etc/trustforge/stalwart/settings` 和后台部署配置，避免删除原有登记。可在邮件机本地验证助手（SID 使用 32 位小写服务 ID）。

```bash
printf '{"operation":"validate","serviceId":"%s"}\n' "$SID" | sudo /usr/local/sbin/trustforge-certctl
```

后台依次点击「检查连接」「证书管理 → 申请」。首次成功只表示文件已通过证书链、主机名、私钥匹配检查并已写入。此时不会重启服务。首次切换前先在邮件机核对文件对运行用户可读。

```bash
sudo -u stalwart test -r /etc/stalwart-trustforge/current/private-key.pem && echo OK
sudo openssl x509 -in /etc/stalwart-trustforge/current/chain.pem -noout -issuer -dates -ext subjectAltName
```

### 5. 绑定文件，验证上线

在支持 Certificate 文件来源的 Stalwart 管理界面为 mail.trustforge.internal 配置下表，选择对应证书，避免同名证书竞争。没有 File 选项时先核对版本，勿把路径作为 PEM 文本粘贴。不要让另一套 ACME 同时管理该名称。

| File 字段 | 绝对路径 |
|---|---|
| certificate | /etc/stalwart-trustforge/current/chain.pem |
| privateKey | /etc/stalwart-trustforge/current/private-key.pem |

保存后在 WebUI 执行 ReloadTlsCertificates，或使用已配置管理员身份的 `stalwart-cli create Action/ReloadTlsCertificates`。在邮件机执行下方命令对比 993 在线证书和下发证书指纹，匹配后启用自动更新。续期运行 `systemctl reload-or-restart stalwart.service`。先用 `systemctl show stalwart.service -p CanReload` 检查，若为 no，每次续期会重启并短暂中断连接。

```bash
sudo /usr/local/libexec/trustforge/stalwart-tls enable && echo '已启用续期后重载与在线检查'
```

在信任根 CA 的另一台内网机器检查实际开放的端口。每个命令应显示验证成功。587 使用 STARTTLS，465 和 993 使用直接 TLS。SMTP 25 如启用 STARTTLS 可按 587 验证。

```bash
host=mail.trustforge.internal
for port in 993 465 443 25; do
  args=()
  if [ "$port" = 25 ]; then args=(-starttls smtp); fi
  timeout 12 openssl s_client -brief -connect "$host:$port" -servername "$host" \
    -verify_hostname "$host" -verify_return_error "${args[@]}" </dev/null
done
```

首次切换失败时恢复原 Stalwart 证书选择并重载。若需停用自动重启，先在后台停用该服务续期，确认没有运行中任务，再将 /etc/trustforge/stalwart/live 改名。此流程只检查指定的一个本地 TLS 端口，其余端口需单独验收。内网 CA 仅适用于已配置信任的终端。

## 中文后台添加域名与内网单点登录

用 PlatformAdmin 进入「DNS 管理」，选择 `trustforge.internal`，点「添加域名记录」（旧版为「新增记录」），主机名填 `mail`，类型 A，值 `10.0.0.15`，TTL 300。先检查已有同名记录，避免重复。添加独立区域需要先在 Technitium 的 Zones → Add Zone 建立 Primary 区域，并为服务账号授权、增加对应的 `TechnitiumDns__AllowedZones__序号` 环境变量，重启 TrustForge。管理记录使用服务令牌，无需个人再次登录 DNS。

统一身份管理的客户端配置、应用接入、断网验收和恢复方法见[内网单点登录手册](IDENTITY.md)。新安装会在内置 Keycloak 中初始化，已有安装请先升级控制台，再运行手册中的配置命令。不要重新导入整个领域。

**中文案例**　[第 8 节 · Nextcloud 接入内网 HTTPS](#nextcloud-https) 记录了 Ubuntu 26.04 上 Apache 的证书部署、故障处理及续期验收。

## 中文后台通用接入（v0.1.1 更新）

平台管理员通过 HTTPS 进入 **服务器管理 → 一键接入**。详细步骤见[中文后台说明](deploy/CONSOLE.md)（安装包内为 `docs/CONSOLE.md`）。下文第 8 节保留历史现场脚本，已接入的主机无需重跑。

1. 确认目标 SSH ED25519 指纹、主机根 CA 的 SHA-256 指纹、目标站点域名及 DNS 可达地址。目标机需能访问主机 UDP/TCP 53，两端应允许所选站点 HTTPS 443。
2. 选择接入机与对端的检查路径。提交后自动处理内网 DNS、根 CA 信任、助手、配置同步和证书签发。系统信任库会影响该机其他应用，指纹不符时停止。
3. 签发后查看双向验证。现有两台服务器可直接选择 **双向验证**，Nextcloud 使用 `/status.php`，Office 使用 `/healthcheck`。每个方向独立验收。若 DNS 失败或缺少根 CA，在发起请求的那台主机使用 **配置内网 DNS**，核对目标 A 记录并选择安装根 CA 后重测。
4. 备份 `/var/lib/trustforge/enrollment/` 时加密并限制权限，其中包含部署密钥、对端选择及检查结果。远端原始站点文件保存在 `/etc/trustforge/web/<服务 ID>/original`。切回旧后台前先停用新增接入任务并核对部署状态。

This manual is for operators who run TrustForge in production: where durable state lives,
how to back it up and restore it, how to rotate keys, how to upgrade the schema, and how to
monitor the system. The backup/restore procedure here is rehearsed end to end by the
disposable lab drills `dev/acme-lab/drill-backup.sh` and `dev/acme-lab/drill-restore.sh`.

TrustForge is one application process (API + embedded Technitium DNS + certificate worker)
with PostgreSQL as its persistence dependency and an external Smallstep `step-ca` as the ACME
issuer. It runs either as a container pair under Compose ([DEPLOYMENT.md](DEPLOYMENT.md)) or as
a systemd service on a physical host ([BAREMETAL.md](BAREMETAL.md)); the schema, the pipeline and
most of this manual are identical. Where a procedure differs, both forms are shown, marked
**Compose** and **bare metal**. See [CERTIFICATE-PIPELINE.md](CERTIFICATE-PIPELINE.md) for the
durable stage protocol.

## 1. Where state lives

| State | Location | Secret? | Backup method |
| --- | --- | --- | --- |
| Jobs, transitions, services, deployment versions, alerts | PostgreSQL (`certificate_jobs`, `certificate_job_transitions`, `managed_services`, `deployment_versions`, `certificate_alerts`) | No private keys; secret **references** only | `pg_dump -Fc` |
| CA root/intermediate keys, ACME account/order DB, provisioner config | step-ca data volume (`/home/step`) | **Yes — CA keys** | volume tar (CA stopped) |
| Issued public certificate bundles | `trustforge-certificate-artifacts` volume | No (public material) | volume tar |
| DNS zone files, users, API tokens | `trustforge-dns-config` volume (embedded Technitium) | API token hashes | volume tar |
| Target service/action registrations, releases, **per-job private keys**, served `current` symlink | each Linux target's filesystem (`/etc/trustforge`, `/var/lib/trustforge`, `/etc/trustforge-demo`) | **Yes — target private keys** | target filesystem tar |
| ACME account key, DNS API token, SSH deployer credential, CA root PEM | secret store referenced by `secret://…` (lab: `dev/acme-lab/secrets/`) | **Yes** | secret-store backup |

On a bare-metal host the same state lives on directories instead of volumes
(`deploy/bare-metal/install.sh` fixes these paths; the first three are in the unit's
`ReadWritePaths`):

| State | Bare-metal location |
| --- | --- |
| Jobs, services, versions, alerts | the PGDG cluster `postgresql@17-main` (`/var/lib/postgresql/17/main`) |
| Issued public certificate bundles | `/var/lib/trustforge/artifacts` |
| DNS zone files, users, API tokens | `/etc/trustforge/dns` (**frozen at first boot**, see BAREMETAL.md) |
| ACME account key, DNS API token, SSH deployer credentials, CA root PEM | `/etc/trustforge/secrets` (`0750 root:trustforge`, files `0640`, read-only to the service) |
| Runtime configuration | `/etc/trustforge/trustforge.env` (`0600`, root) |

`/run/trustforge/secrets` is the **container** path only. On a host it is tmpfs and would vanish at
reboot, so secret references authored for a bare-metal install must name `/etc/trustforge/secrets` —
and because those references are stored in the database (`sshCredentialRef`), that choice is one-way.

Two invariants shape every procedure below:

- **Private keys never enter PostgreSQL, logs or checkpoints.** They are generated on the
  target and stay there; the CA keys stay in the step-ca volume. A PostgreSQL dump alone is
  therefore *not* a full backup — you must also capture the CA volume and the targets.
- **The database stores only secret references** (`secret://env/NAME`,
  `secret://file//<abs>` — the double slash is required so the remainder parses as an absolute
  path; see `TrustForge.Api/EnvironmentSecretResolver.cs`).
  Restoring the database does not restore the secrets themselves; the secret store must be
  restored independently and reachable at the same references.

## 2. Certificate Authority operations

### 2.1 Known step-ca defect (order index corruption)

step-ca's nosql ACME backend (v0.30.2, still unfixed upstream at the time of writing)
corrupts the account order index once every order of an account has completed: listing
orders stores empty bytes, and every later new-order/list for that account fails with HTTP
500 (`error unmarshaling orderIDs ... unexpected end of JSON input`, or `changed since last
read`). TrustForge's order reconciliation lists orders, so it triggers this on unpatched
servers. The lab builds step-ca with a two-line fix (`dev/acme-lab/step-ca/Dockerfile`).
**Production step-ca deployments need the same patch or a fixed release.** If new-order
suddenly returns 500 after a period of success, suspect an unpatched/stale step-ca image
before touching TrustForge. The patch is specific to the nosql backend; re-verify it if you
move step-ca to a SQL backend (see [HSM-KMS-HA-EVALUATION.md](HSM-KMS-HA-EVALUATION.md)).

### 2.2 Backing up the CA

Stop step-ca first so the badger DB is consistent, then archive its data:

**Compose:**

```sh
docker compose stop step-ca
docker run --rm -v <project>_stepca-data:/data:ro --entrypoint sh <helper-image> \
    -c 'tar -czf - -C /data .' > stepca.tar.gz
docker compose up -d step-ca
```

**Bare metal** (step-ca installed as a host service, the usual shape next to a
`deploy/bare-metal` TrustForge): stop the unit and tar its directory, no helper container needed:

```sh
systemctl stop step-ca
tar -czf - -C /home/step . > stepca.tar.gz
systemctl start step-ca
```

`stepca.tar.gz` contains the root and intermediate **private keys** — store it encrypted,
access-controlled, and off-host. The lab uses the target image as the helper with
`--entrypoint sh` (without that override the image ENTRYPOINT starts lab services and
blocks).

### 2.3 Restoring the CA — restore BEFORE first start

> **Critical:** the step-ca image runs `DOCKER_STEPCA_INIT_*` initialization on an *empty*
> data volume. If you start step-ca before restoring its volume, it generates a **brand-new
> CA** and the restored root no longer matches anything. Always populate the volume first.

```sh
docker compose down -v                 # removes the empty volume
docker run --rm -i -v <project>_stepca-data:/data --entrypoint sh <helper-image> \
    -c 'tar -xzf - -C /data' < stepca.tar.gz
docker compose up -d step-ca           # sees existing state, does NOT re-initialize
```

**Bare metal:** the same ordering applies — the directory must be non-empty before step-ca first
starts, or its own init will mint a different CA:

```sh
systemctl stop step-ca
install -d -o step -g step /home/step && tar -xzf stepca.tar.gz -C /home/step
systemctl start step-ca
```

After restore, the CA root PEM distributed to TrustForge (`SmallstepAcme:RootCertificatePath`)
and to every target must be the **restored** root, not a freshly generated one. On a bare-metal
host that file lives under `/etc/trustforge/secrets` and `RootCertificatePath` must name it there.

### 2.4 Root / intermediate rotation vs ACME account-key rotation

These are different operations:

- **CA root/intermediate rotation** is a step-ca operation (`step ca root`, renewing the
  intermediate, or standing up a new root and cross-signing). It changes the trust anchor:
  every relying party (TrustForge's `RootCertificatePath`, every target's trust store) must
  receive the new root, and already-issued certificates remain valid only until they expire
  or are re-issued under the new intermediate. Plan it as a scheduled re-issuance window
  driven by the renewal scheduler, not an emergency.
- **ACME account-key rotation** changes only the key TrustForge uses to authenticate to the
  CA. Generate a new EC P-256 PKCS#8 key, update the secret behind
  `SmallstepAcme:AccountKeySecretRef`, and restart the worker. The issuer registers the new
  key as a new ACME account; existing orders belong to the old account and are not reused.
  This does **not** change the trust anchor and does not require touching targets.

### 2.5 Renewal and expiry operations

- Automatic renewal is per-service (`renewalEnabled`, `renewalLeadTime`). The
  `RenewalSchedulerWorker` scans every `CertificateJobs:Renewal:ScanInterval` and creates at
  most one renewal job per service per `MinimumRenewalInterval`, keyed by certificate
  fingerprint (`renewal-{fingerprint}`). Failed renewals append `-retry-{failedJobId}` after the cooldown. Keep `renewalLeadTime` **below** the issued
  certificate lifetime: a lead time ≥ lifetime leaves the service permanently inside its own
  renewal window, so the scheduler renews continuously — one issuance every
  `MinimumRenewalInterval` — instead of resting until the next real expiry. The interval
  throttles that cascade; it does not prevent it. Sustained `renewal-scheduler` jobs for a
  service that is not approaching expiry are the symptom; check its lead time against the
  certificate lifetime.
- Expiry reminders are independent of renewal: the `ExpiryReminderWorker` scans every
  `CertificateJobs:Expiry:ScanInterval` and raises a `CertificateExpiring` (Warning) alert
  for every enabled service whose active certificate is inside
  `CertificateJobs:Expiry:ReminderWindow`, deduped per service+fingerprint
  (`expiring:{serviceId}:{fingerprint}`). Reminders fire even for renewal-enabled services
  as a safety net. Tune the window so operators have lead time to act if renewal fails.
- Durations use the .NET constant format `d.hh:mm:ss`. **`25:00:00` parses as 25 days, not
  25 hours** — use `1.01:00:00` for 25 hours.

### 2.6 Revocation and CRL distribution

Enabling CRL publication on step-ca (the OSS CA ships with it **disabled**, which makes
revocations invisible to relying parties) means adding a `crl` block to `ca.json` and
restarting the CA:

```json
{ "crl": { "enabled": true, "generateOnRevoke": true,
           "renewPeriod": "600s", "cacheDuration": "3600s",
           "idpURL": "https://step-ca:9000/1.0/crl" } }
```

The list is then served by `GET /1.0/crl` on the CA port, and already-stored revocations
appear in it after the next generation. Measured with that block on step-ca 0.30.2: the
`nextUpdate` of the published CRL is `lastUpdate + cacheDuration` (3600 s), and a serial revoked
through the API was listed within seconds, because `generateOnRevoke` triggers the regeneration —
without it, budget up to `renewPeriod`/`cacheDuration` before the serial is visible, and a
publication timeout is then a timing question rather than a lost revocation. Two CA limits to plan
around: issued leaves carry **no** CRL Distribution Points extension even when `idpURL` is set, so
relying parties must be pointed at the CRL URL out of band; and OSS step-ca has no OCSP responder.
TrustForge's own deployment verification uses `X509RevocationMode.NoCheck` — it proves the chain
builds against the configured root and matches the deployed fingerprint, while revocation status is
asserted against the CA's CRL.

To revoke:

```sh
curl -X POST "$API/api/v1/services/$SERVICE_ID/revocations" \
  -H "Authorization: Bearer $PLATFORM_ADMIN_TOKEN" \
  -H "Idempotency-Key: incident-2026-11-23-01" \
  -H "Content-Type: application/json" \
  -d '{"reason":"KeyCompromise"}'
```

- Requires the `PlatformAdmin` role: revocation is irreversible, so it is deliberately
  narrower than issuance (`CertificateOperator`).
- The revoked certificate is the one behind the service's `Active` deployment version, read
  back from the stored artifact; the caller cannot name a serial. Expected outcomes are
  `200 revoked`/`200 replayed`, `202 pending` (CA unreachable — the durable retry worker
  finishes it), and `409 service_job_active` / `409 no_active_certificate`.
- Re-sending with a different idempotency key replays the same record; the CA is asked at
  most once per serial, and an `alreadyRevoked` answer is treated as success.
- **Revoking does not touch the deployment.** The target keeps serving the revoked leaf
  until the next issuance replaces it, so for a compromised key the sequence is revoke →
  immediately issue (which also regenerates the target-side private key).
- Verify at the CA, then check the audit trail:

```sh
openssl crl -in crl.der -inform DER -noout -text | grep -A2 "$SERIAL"
curl "$API/api/v1/services/$SERVICE_ID/revocations" -H "Authorization: Bearer $TOKEN"
```

Watch for `RevocationFailed` (Critical), raised only after
`CertificateJobs:Revocation:MaxAttempts` give-up retries; a row still `Pending` with a
scheduled next attempt means the retry worker will keep trying (its `lastError` may be empty
when the worker, not the request, owns the current attempt), so keep
`CertificateJobs:Revocation:Enabled=true` wherever revocation is used. If the API itself is
unavailable, the same CA-side revocation can be performed with the ACME account key
configured in `SmallstepAcme:AccountKeySecretRef` against the `revokeCert` URL published by
the ACME directory — no other authorization is accepted by step-ca.

## 3. PostgreSQL backup, restore and upgrade

### 3.1 Backup schedule

Take a logical dump on a schedule (e.g. nightly) plus before every schema upgrade:

**Compose:**

```sh
docker compose exec -T postgres pg_dump -U trustforge -d trustforge -Fc > trustforge.dump
```

**Bare metal** (the cluster is local, so run `pg_dump` as the `postgres` OS user; there is no
container to exec into):

```sh
sudo -u postgres pg_dump -U trustforge -d trustforge -Fc > trustforge.dump
```

A `trustforge-pg_dump.service` + `.timer` pair in `/etc/systemd/system/` replaces the "nightly"
schedule there; copy the dump off-host, because unlike a Compose volume it is just a directory on
the machine that is being backed up.

`-Fc` (custom format) is compressed and supports selective, parallel restore. For
point-in-time recovery (PITR) beyond logical dumps, enable WAL archiving
(`archive_mode=on`, `archive_command`) and take periodic base backups (`pg_basebackup`);
restore by replaying WAL to the target time. Logical dumps are sufficient for the lab and
for recovering to the dump instant; PITR is recommended for production RPO < 24h. On bare metal
PITR matters more than the container path implies: PostgreSQL is a peer unit on the same host
rather than a sidecar, so host loss takes the database with the application.

A **complete** application backup is the dump **plus** the CA data, the issued-bundle store, the
DNS config, every target filesystem, and the secret store (section 1). Under Compose those are the
`trustforge-certificate-artifacts` and `trustforge-dns-config` volumes; on a bare-metal host they are
`/var/lib/trustforge/artifacts`, `/etc/trustforge/dns` and `/etc/trustforge/secrets`:

```sh
tar -czf dns-config.tgz    -C /etc/trustforge dns
tar -czf artifacts.tgz     -C /var/lib/trustforge artifacts
tar -czf secrets.tgz       -C /etc/trustforge secrets      # private: encrypt before shipping
```
The lab `drill-backup.sh` captures all of these and writes a `manifest.json` with row counts and the
dump SHA-256.

### 3.2 Restore runbook

Order matters. The full lab procedure is `drill-restore.sh`; the production equivalent:

1. Stop the application workers (no new writes).
2. Restore the secret store so every `secret://…` reference resolves again.
3. Restore PostgreSQL into an empty database **before** starting TrustForge:

   **Compose:**
   ```sh
   docker compose up -d postgres        # wait until healthy
   docker compose exec -T postgres pg_restore -U trustforge -d trustforge \
       --no-owner --no-privileges --exit-on-error < trustforge.dump
   ```
   **Bare metal:** create an empty database first (the dump owns its tables, so drop or rename the
   live one rather than restoring on top of it), then restore as that role:
   ```sh
   sudo systemctl stop trustforge
   sudo -u postgres dropdb --if-exists trustforge
   sudo -u postgres createdb -O trustforge trustforge
   sudo -u postgres pg_restore -U trustforge -d trustforge \
       --no-owner --no-privileges --exit-on-error < trustforge.dump
   ```
   `--no-owner --no-privileges` avoids role mismatches; `--exit-on-error` fails loudly.
4. Restore the CA volume **before** step-ca first starts (section 2.3).
5. Restore the artifacts and dns-config volumes before starting TrustForge. On a bare-metal host
   these are directories: restore `/var/lib/trustforge/artifacts` and, if the DNS zones were lost,
   `/etc/trustforge/dns` — then confirm the owner is still `trustforge:trustforge` with mode 0750,
   since `ProtectSystem=strict` gives the service no other writable path to fall back on.
6. Restore each target filesystem (registrations, releases, keys, `current` symlink), then
   restart the target services. **Never rebuild the target image to restore it** — in the
   lab the SSH host keys are baked into the image and rebuilding changes the pinned
   fingerprint.
7. Start TrustForge. Its entrypoint runs `dotnet TrustForge.dll --migrate`; because the dump
   already contains `__EFMigrationsHistory`, this is a no-op when the dump matches the
   image's migrations. On a bare-metal host the same migration is the unit's `ExecStartPre`.
   Then start the OIDC issuer dependency.
8. Verify: row counts match the backup manifest, `/health/ready` returns ready, and a fresh
   issuance job for a known service reaches `Succeeded` (this proves the restored CA keys,
   DNS, SSH target and pipeline all work together). The lab asserts exactly this.

### 3.3 Upgrade / migration procedure

TrustForge applies checked-in EF Core migrations only; it never auto-generates schema at
runtime.

1. Back up PostgreSQL (3.1) and the CA volume (2.2).
2. Build the new image. On start it runs `--migrate`, applying any pending migrations
   forward-only. Migrations are additive and idempotent; the readiness endpoint returns 503
   while migrations are pending. On a bare-metal host, re-run
   `sudo bash deploy/bare-metal/install.sh --yes --skip-postgres` from the new checkout, or with
   `--package-file trustforge-<version>-linux.tar.gz` (or from inside an unpacked release) to install a
   published package with no checkout and no SDK on the host: it stages a
   new release under `/opt/trustforge/app/`, flips the `current` symlink atomically, and the unit's
   `ExecStartPre` applies the pending migrations on the next start. `--skip-postgres` is what keeps
   it from touching your cluster or re-issuing `CREATE ROLE`, and the recorded password in
   `/etc/trustforge/secrets/database-password` is reused rather than regenerated.
3. To apply migrations explicitly without starting the API:
   ```sh
   dotnet run --project TrustForge.Api -- --migrate
   ```
   On an installed host, let systemd supply the environment rather than parsing
   `/etc/trustforge/trustforge.env` in a shell — the file is EnvironmentFile syntax, and the
   connection string contains `;`, which bash would treat as a command separator:
   ```sh
   sudo systemctl stop trustforge
   sudo systemd-run --wait --collect --unit=trustforge-migrate \
       -p EnvironmentFile=/etc/trustforge/trustforge.env \
       -p User=trustforge -p Group=trustforge \
       /opt/dotnet/dotnet /opt/trustforge/app/current/TrustForge.dll --migrate
   ```
   `--migrate` exits before Kestrel or any DNS listener starts (`TrustForge.Api/Program.cs:74-80`)
   and needs only `ConnectionStrings:TrustForge`, not the OIDC settings. The unit's `ExecStartPre` is
   the normal single migration site; two concurrent `--migrate` runs are not safe.
4. Verify `/health/ready` and run a smoke issuance job.

**Authoring convention** (for developers): migrations live in
`TrustForge.Persistence/Migrations` with sequential IDs `yyyyMMddNNNN_Name`. Scaffold with
`dotnet ef migrations add <Name> --project TrustForge.Persistence --startup-project TrustForge.Api --output-dir Migrations`,
then rename the generated files and the `[Migration("…")]` attribute to the next sequential
ID. After any model change, `dotnet ef migrations has-pending-model-changes` must report no
pending changes before commit. The current migration chain ends at
`202611150003_ExpiryReminders` (nullable `certificate_alerts.job_id`, partial unique indexes,
`dedupe_key`).

**Upgrading a database that already holds production data:** restore a production dump into
a staging database, run the new image's `--migrate` against it, and confirm the pending
migrations apply cleanly and the readiness check passes before promoting. The lab restore
drill rehearses the surrounding mechanics — it restores a *populated* dump and then starts
the new image, whose `--migrate` runs safely against existing data (a no-op when the dump
already matches the image's migrations) — but rehearse a genuine old-schema → new-schema
upgrade on staging before each production upgrade. The lab's `drill-migration.sh` rehearses
exactly this: it seeds production-like rows at the `202611150001_DeploymentVersionsAndAlerts`
baseline, upgrades through the real `--migrate` path, and asserts data preservation, the new
column defaults/indexes/constraints, idempotent re-runs and new-shape writes — and that a
database with incompatible live data (a duplicate active job for one service) is rejected
with PostgreSQL `23505` and rolled back per migration, leaving the schema at the baseline.

## 4. Key and credential rotation

| Credential | Where referenced | Rotation |
| --- | --- | --- |
| PostgreSQL password | `ConnectionStrings:TrustForge`, Compose `POSTGRES_PASSWORD`, or `/etc/trustforge/trustforge.env` on a bare-metal host | Change the role password and the connection secret together; restart the app. No schema impact. **Compose:** `ALTER ROLE` then recreate with the new `.env`. **Bare metal:** `sudo -u postgres psql -c "ALTER ROLE trustforge PASSWORD '...'"`, update the same value in `/etc/trustforge/trustforge.env` **and** `/etc/trustforge/secrets/database-password` (the installer reuses the latter), then `systemctl restart trustforge`. |
| DNS console administrator | embedded Technitium `auth.config` in the dns-config volume / `/etc/trustforge/dns` | Rotate **inside the DNS console** (or its API). `DNS_SERVER_ADMIN_PASSWORD_FILE` is read only while `auth.config` does not exist, so editing it later changes nothing — see BAREMETAL.md. |
| SSH deployer key | per-service `sshCredentialRef` → secret JSON `{username, privateKeyPem}` | Generate a new key pair, append the new public key to each target's `authorized_keys`, update the secret, verify with `POST /services/{id}/connection-test`, then remove the old public key. The pinned **host** key is separate and unchanged. |
| SSH host key (target) | per-service `hostKeyFingerprint` | If a target host key changes, update the service's pinned fingerprint out-of-band; a mismatch aborts every remote operation before it runs. |
| DNS API token | `TechnitiumDns:ApiTokenSecretRef` | Create a new least-privilege token for the challenge-zone user, update the secret, restart the worker, revoke the old token. |
| ACME account key | `SmallstepAcme:AccountKeySecretRef` | See 2.4 (new account; no target impact). |
| OIDC issuer signing keys | external issuer (Keycloak) | Rotate in the issuer; TrustForge validates via the issuer's JWKS automatically. Update `Authentication:Authority`/`Audience` only if the realm changes. |

Secret values are resolved at runtime through `ISecretResolver` and are never persisted or
logged. The shipped `EnvironmentSecretResolver` resolves `secret://env/NAME` and
`secret://file//<abs>`; production should plug a vault/KMS-backed resolver (see
[HSM-KMS-HA-EVALUATION.md](HSM-KMS-HA-EVALUATION.md)).

## 5. Disaster recovery

### 5.1 Failure domains

| Loss | Impact | Recovery |
| --- | --- | --- |
| TrustForge container/host | API + DNS + worker down; in-flight jobs stall | Restart/recreate the container, or `systemctl restart trustforge` on a bare-metal host (`journalctl -u trustforge` for the reason). Jobs resume from persisted state after lease expiry (fencing tokens prevent double writes). DNS config survives in its volume, or in `/etc/trustforge/dns` on a host. |
| PostgreSQL data | All job/service/version/alert history lost | Restore the dump (3.2). Active jobs re-claim from restored state. On bare metal the cluster is a unit on the same host, so this is lost *with* the host unless dumps or WAL archiving go off-box. |
| step-ca volume | CA keys lost; cannot issue or validate against the old root | Restore the CA volume before first start (2.3). If no backup exists, stand up a new CA, distribute the new root, and re-issue every service. |
| artifacts volume | Issued public bundles lost | Restore the volume (`/var/lib/trustforge/artifacts` on a host), or re-issue (bundles are reproducible from the CA). Deployment history references remain in PostgreSQL. |
| dns-config volume | Zone + token lost | Restore the volume (`/etc/trustforge/dns` on a host), or recreate the zone/token and update the DNS secret. On a host, recreating the directory from empty also re-applies the `DNS_SERVER_*` seed — see BAREMETAL.md before doing that. |
| A target filesystem | That target's keys/registrations/served cert lost | Restore the target tar; if unrecoverable, re-register the service and run a fresh job (generates a new target key pair). |
| Secret store | References resolve to nothing | Restore the secret store; the database alone is insufficient. |

### 5.2 Manual recovery runbook (no backup of a component)

If a component cannot be restored from backup, rebuild it forward:

1. Restore PostgreSQL from the newest dump.
2. If the CA is gone, initialize a new step-ca (patched), extract the new root, update
   `SmallstepAcme:RootCertificatePath` and every target trust store.
3. Recreate the DNS zone and least-privilege token; update the DNS secret.
4. For each managed service, run a fresh issuance job. The pipeline regenerates the target
   key pair, issues under the (new) CA, stages, activates, verifies and records a new
   deployment version. The service keeps serving its old certificate until the new one is
   verified, so there is no outage during re-issuance.
5. Confirm `/health/ready`, alert delivery, and that expiry reminders resume.

## 6. Monitoring

### 6.1 Health endpoints

- `GET /health/live` — process liveness (anonymous).
- `GET /health/ready` — PostgreSQL reachable **and** no pending migrations; returns 503
  otherwise (anonymous). Use this for load-balancer readiness and upgrade gating.

There is no Prometheus `/metrics` endpoint today; monitor via the health endpoints, the
alert stream, and SQL dashboards below. Adding an OpenTelemetry/Prometheus exporter is a
future enhancement.

### 6.2 Alerts

Terminal failures and expiry reminders are durable rows in `certificate_alerts`, delivered
at least once to `CertificateJobs:Alerts:WebhookUrl` (or logged as structured events when no
webhook is set). Receivers must dedupe by alert `id`.

| Kind | Severity | Meaning |
| --- | --- | --- |
| `JobFailed` | Warning | Issuance failed before activation; old certificate still served. |
| `DeploymentRolledBack` | Warning | Activation/verify failed; rolled back to the previous release. |
| `RollbackFailed` | **Critical** | Rollback itself failed; manual intervention required. |
| `CertificateExpiring` | Warning | Active certificate inside the reminder window (no job; deduped per certificate). |
| `CertificateRevoked` | **Critical** for `KeyCompromise`/`CaCompromise`, Warning otherwise | A certificate was revoked at the CA (deduped by `revoked:{serial}`, references the issuing job). |
| `RevocationFailed` | **Critical** | Revocation give-up after `CertificateJobs:Revocation:MaxAttempts`; the CA does not list that serial. |

Delivery state machine: `Pending → Delivered`, or `Pending → Failed` after
`CertificateJobs:Alerts:MaxAttempts` bounded-exponential retries. Query
`GET /api/v1/certificate-alerts?deliveryState=Failed` for undeliverable alerts.

### 6.3 Dashboard SQL

```sql
-- Stuck / failing jobs
SELECT state, count(*) FROM certificate_jobs GROUP BY state;

-- Jobs active longer than the lease window (possible stalled worker)
SELECT id, state, worker_lease_expires_at
FROM certificate_jobs
WHERE state IN ('Queued','Connecting','GeneratingCsr','CreatingOrder','AwaitingChallenge',
                'Signing','Staging','Activating','Verifying')
  AND worker_lease_expires_at < now();

-- Certificates expiring soon (active deployments)
SELECT s.name, v.certificate_not_after
FROM managed_services s
JOIN deployment_versions v ON v.service_id = s.id AND v.status = 'Active'
WHERE v.certificate_not_after <= now() + interval '7 days'
ORDER BY v.certificate_not_after;

-- Undelivered alerts
SELECT kind, severity, delivery_state, attempt_count, last_error
FROM certificate_alerts
WHERE delivery_state <> 'Delivered'
ORDER BY occurred_at DESC;

-- Revocations: pending work, give-ups, and what the CA was told
SELECT state, reason, count(*) FROM certificate_revocations GROUP BY state, reason;
SELECT id, serial, reason, state, attempt_count, next_attempt_at, last_error
FROM certificate_revocations
WHERE state = 'Pending'
ORDER BY requested_at;

-- Transactional wake listener (LISTEN/NOTIFY); 0 rows => worker is polling-only
SELECT count(*) FROM pg_stat_activity
WHERE application_name = 'trustforge-job-listener';
```

### 6.4 Audit export

`GET /api/v1/audit/export` (PlatformAdmin / CertificateOperator / Auditor) returns a JSON
bundle `{generatedAt, filters, jobs, deploymentVersions, alerts, revocations}` with
string-serialized enums, filterable by `serviceId`, `from`, `to`, `limit`. Use it for
periodic compliance exports and incident timelines. It is read-only and reflects the durable
PostgreSQL history, including who revoked which serial and why.

### 6.5 Transactional wake (LISTEN/NOTIFY)

Job creation issues `NOTIFY trustforge_job_submitted` in the same transaction as the job
insert, and each worker holds a dedicated `LISTEN` connection
(`application_name = 'trustforge-job-listener'`, visible in `pg_stat_activity`) that wakes it
immediately. This is a latency optimization over the durable queue, not a correctness
dependency: the `certificate_jobs` row is the source of truth, and `PollInterval` polling
remains the fallback. A missed notification (restart, reconnect, DB outage) only delays a job
until the next poll. Scheduled retries (`next_attempt_at`) are picked up by polling, not by
NOTIFY. Toggle with `CertificateJobs:Worker:NotificationEnabled` (Compose
`TRUSTFORGE_WORKER_NOTIFICATION_ENABLED`, default `true`); set `false` to run polling-only.

For multi-instance deployments, NOTIFY broadcasts to every listener, but `FOR UPDATE SKIP
LOCKED` plus a fresh fencing token per claim still ensures each job is processed by exactly
one worker. If the listener count in `pg_stat_activity` is zero while workers are running,
they have fallen back to polling — expect up to one `PollInterval` of added latency per job,
not lost jobs.

## 7. Lab rehearsal reference

The disposable lab (`dev/acme-lab/`) rehearses every procedure above against the real
pipeline:

```sh
cd dev/acme-lab
./setup.sh              # build images, init CA, register services, first jobs
./drill-deployment.sh   # rollback / rollback-failure / retention
./drill-backup.sh       # pg_dump + CA/artifacts/dns volumes + target layer + secrets + manifest
./drill-restore.sh      # down -v, restore everything, assert counts, fresh issuance job
./drill-notification.sh # LISTEN/NOTIFY wake A/B (poll-bound control vs notify), restores base config
./drill-migration.sh    # real old→new schema upgrade on seeded side databases via --migrate
./drill-renewal.sh      # concurrency guard + automatic renewal
./drill-revocation.sh   # CRL precondition, RBAC, real ACME revocation, replay, CA-outage retry
./verify.sh             # asserts all Phase 4/5/6/7 completion conditions
```

Run backup/restore **before** `drill-renewal.sh`: the restore drill issues a fresh `svc1`
job to prove CA recovery, and registering the renewal-enabled service afterwards keeps the
renewal assertions free of post-restore scheduler races. Run
`drill-notification.sh` **before** `drill-renewal.sh` too: it restores the base worker config
when it finishes and leaves Keycloak ready, and its `notificationDrill` result is already in
`lab-state.json` so `verify.sh` exercises the notification section. `drill-migration.sh`
also runs **before** `drill-renewal.sh`: it upgrades disposable side databases through a
one-off `--migrate` container without recreating the app or touching the main lab database.
No step needs to be adjacent to another: the renewal-enabled service renews on every minimum
interval for the life of the lab and can take over the shared target deployment path at any
moment, so `verify.sh` derives its renewal and fingerprint assertions from live state — the
release that currently owns `/etc/trustforge-demo/current` and the measured gaps between
renewals — rather than assuming the last recorded job still owns it.
`verify.sh` includes expiry-reminder, audit-export and (when those drills
ran) backup/restore, notification and migration-upgrade sections.

These drills are container-shaped: they shell into `postgres` and `target` services with
`docker compose exec`. Against a bare-metal TrustForge they still work, because they reach the API,
the CA and the targets over the network — set `TF_API_URL=http://127.0.0.1:5000` and skip only the
steps that exec into the lab's own containers. The bare-metal equivalent of the backup/restore and
migration drills is the checklist at the end of [BAREMETAL.md](BAREMETAL.md), which is run by hand on
the host rather than asserted by a script.

### 7.1 Real CA and real target acceptance (`dev/acceptance/`)

The lab proves the pipeline on disposable containers; `dev/acceptance/` repeats §7's
issuance, deployment-verification and revocation procedures against **your** CA and **your**
targets. `preflight.sh` is read-only and validates every external input before an ACME order
exists (CA directory over TLS pinned to the root, `revokeCert` present, CRL decodable with a
future `nextUpdate`, EC P-256 account key, API readiness, token audience plus `PlatformAdmin`,
Technitium token permission on the challenge zone, SAN/zone containment, target reachability and
pinned host key). `drill.sh` then registers each inventory host, drives one real DNS-01 issuance to
`Active` + `Healthy`, compares the certificate the target is actually serving against the job's
fingerprint, revokes only the certificate it minted, replays the `Idempotency-Key` to prove no
second CA call, and waits for the serial on the CRL.

Two premises that the lab alone cannot settle:

- the target-side registration `/etc/trustforge/services/<GUID without dashes>.json` can only be
  written **after** `POST /api/v1/services` returns the GUID, and `validate` executes the registered
  health action — so `connection-test` legitimately fails before the service is serving TLS on those
  paths;
- CRL publication latency is a CA setting, not a TrustForge one: step-ca serves `/1.0/crl` only with
  a `crl` block in its provisioner JSON, and a revoked serial appears promptly only when
  `generateOnRevoke` is true. Without it, raise `TF_CRL_PROPAGATION_SECONDS` to the CA's own renewal
  interval instead of reading the timeout as a lost revocation.

Verified on 2026-11-23 against `dev/acme-lab` as the "real" environment (step-ca 0.30.2, real
Technitium DNS, real SSH target): `preflight.sh` 42 PASS / 0 FAIL of 42, `drill.sh` 12 PASS / 0 FAIL
of 12, and `dev/acme-lab/verify.sh` afterwards 111 PASS / 0 FAIL / 0 SKIP — the drill left no
background renewals and the target serving a valid certificate. See `dev/acceptance/README.md` for
the target-side and control-plane prerequisites.

<a id="nextcloud-https"></a>

## 8. Nextcloud 接入内网 HTTPS（2026-12-16）

**现场结果**　TrustForge v0.1.1 已为 Nextcloud 35.0.0 签发正式证书，管理员确认 `finish` 执行完成。已完成切换的服务器无需重新接入。日常巡检从下方“续期与巡检”开始。

仓库提供[完整操作手册](docs/nextcloud-10.0.0.13.md)和[本次现场脚本](docs/nextcloud-13.sh)。仅持有旧版安装包时，从项目源码的 `docs/` 目录取得这两个文件。脚本固定了本次服务器地址、SSH 主机指纹、Apache 站点和域名，不适合原样运行在其他环境。

### 8.1 环境与迁移范围

| 角色 | 地址 | 配置 |
|---|---|---|
| TrustForge | 10.0.0.11 | 内网 DNS、CA、中文管理后台、本机 PostgreSQL |
| Nextcloud | 10.0.0.13 | Ubuntu 26.04.1、Apache2、PHP CLI 8.5.4、/var/www/nextcloud |
| Office | 10.0.0.12 | 独立服务，沿用原部署 |

旧地址 10.0.0.38 已销毁。旧域名 nextcloud.internal.ventiwang.com 的证书已于 2026-11-10 18:58:35 UTC 到期，恢复旧配置无法恢复证书有效性。最终唯一入口为 `https://nextcloud.trustforge.internal/`。

### 8.2 首次接入顺序

1. 在 13 核对 Apache 虚拟主机、SSH ED25519 主机指纹和 `occ status`，记录原有可信域名、CLI URL 与证书有效期。后台创建 A 记录 `nextcloud.trustforge.internal → 10.0.0.13`，在 11、13 和客户机分别验证解析。
2. 将脚本上传到 11 的 venti 家目录，用 venti 执行 `bash ~/nextcloud-13.sh prepare`。脚本生成专用部署凭据，只向 13 发送公钥和安装材料，离线安装助手，备份配置，创建 Apache 新虚拟主机及两天有效的临时证书。此时不要通过新域名登录。
3. 在 **服务器管理 → 登记服务** 填写 Nextcloud、10.0.0.13、端口 22、现场主机指纹和新域名。凭据填 `secret://file//etc/trustforge/secrets/ssh-nextcloud.json`，路径填 `/etc/trustforge/tls/nextcloud/current`，动作填 `apache2-reload` 和 `nextcloud-443`，私钥权限为 root:root 0600。
4. 在 11 执行 `bash ~/nextcloud-13.sh sync`。它通过只读查询定位唯一登记记录，在 13 安装服务 JSON，并按域名检查本机 443 返回的证书。**临时证书也能通过这项检查。**
5. 在后台执行 **检查连接 → 证书管理 → 申请证书 → Nextcloud → 确认申请**。等待“签发任务”成功。11 使用内网根证书验证下方 status.php，客户端信任同一根证书后检查登录和文件读写。
6. 在 11 执行 `bash ~/nextcloud-13.sh finish`，验证正式版本、停用旧站点、收敛可信域名和 CLI URL。核对客户端、WebDAV 和 Office 回调地址。单独核查旧 DNS 与续期任务，保留其他应用共用的 CA 和定时器。

### 8.3 本次故障与处理

| 现象 | 定位与处理 |
|---|---|
| sync 提示需要唯一匹配的服务 | 查询同时匹配主机、端口、域名数组、主机指纹及凭据。先查登记记录，避免重复创建。首次失败的具体字段未留存，重试已找到唯一记录。 |
| sync 报 reloadActionId 和 healthCheckId 不匹配 | 数据库确认误用了 nginx-reload、tls-health-443。只修正目标记录为 apache2-reload、nextcloud-443，返回 UPDATE 1。重跑 sync 后通过 SNI 检查。详见操作手册第 8.1 节。 |
| finish 报 curl (60) self-signed certificate，随后 JSONDecodeError | 当时尚未完成正式签发。旧脚本把 curl 的空输出交给 JSON 解析器，切换已在停用旧站点之前中止。完成后台签发再运行 finish 成功。不要关闭 TLS 校验或改写服务 JSON。 |

### 8.4 续期与巡检

在 11 上执行，记录证书序列号、有效期及应用状态。

```bash
sudo curl -fsS --cacert /etc/trustforge/secrets/root_ca.crt \
  https://nextcloud.trustforge.internal/status.php
openssl s_client -connect 10.0.0.13:443 -servername nextcloud.trustforge.internal </dev/null 2>/dev/null |
  openssl x509 -noout -subject -issuer -serial -dates -ext subjectAltName
```

预期 installed 为 true、maintenance 和 needsDbUpgrade 为 false。后台核对服务和自动续期已启用，提前量小于实际证书寿命。首次自动续期后核实任务成功、序列号变化、到期时间延长及应用仍可访问。故障回退前先停用该服务并等待运行中任务结束，按操作手册第 8.2 节核对旧证书条件。

## 企业邮箱管理

仅平台管理员可见。管理主机与邮件主机可以分开部署。以下示例中 TrustForge 是 `192.168.77.11`，Mailnora 是 `192.168.77.15`。管理端从工作台配置读取企业域，使用 `https://mail.<企业域>/api/mailboxes`。管理服务凭据与 SMTP 告警、员工密码、SSH 证书部署凭据相互独立。

### 新装和升级

1. 新装使用一键安装包，已有一体机备份数据库、环境文件和邮件数据后使用 `sudo bash deploy/upgrade-ca.sh`。两者都包含邮箱模块。未配置接入时不会扫描或修改邮箱。单独的 v0.3.5 管理后台补丁运行 `sudo bash upgrade-mail-console.sh`，内含下述接入向导，不必重复执行。
2. 在邮件主机保留本地管理会话，确认 Mailnora 版本提供受限的 POST /api/mailboxes，启用内置目录、共享存储及门户登录。确认允许的主邮箱域、默认容量和首次登录绑定策略。仅看到 /api/sso 有返回值无法确认管理接口可用。旧版请先按 Mailnora 升级说明更新，勿用邮箱管理员密码代替服务令牌。
3. 在主服务器核对 DNS、HTTPS 信任链及发行者。托管身份客户端使用 tf-mailnora，需有应用授权门禁、S256、email 和布尔 email_verified。完整安装或升级后首次接入运行以下命令。

```bash
cd /opt/trustforge/deploy/bare-metal
sudo python3 -I setup-identity.py --repair-mail
sudo bash configure-mailnora.sh
```

4. 向导默认仅手动开通。输入 AUTO 会批量预建全部符合条件的员工邮箱。输入 YES 后仅将输出的 MAILNORA_PROVISION_HASH 整行复制到邮件主机。在邮件主机用 `sudoedit /etc/default/mailnora` 设置该行及 `MAILNORA_PROVISION_IP=192.168.77.11`，保留原 MAILNORA_SSO_CONFIG，避免同名重复项。填写邮件主机实际看到的专用管理源 IP。在维护窗口运行 `sudo systemctl restart mailnora`。重跑向导可以切换自动开通，保留凭据请回车，轮换输入 ROTATE 并同步新摘要。
5. 进入「身份与权限 → 企业邮箱管理 → 立即同步」，刷新查看扫描时间和错误。系统检查 /api/sso 的发行者和客户端 ID，再用随机地址只读检查管理 API。403 请核对来源 IP 与摘要，接口版本提示请确认服务支持该 API，限流时核查邮件端访问策略。不要关闭 HTTPS 校验。

### 员工入职、离职和验收

1. 在「统一身份管理」创建员工。仅在按人事记录确认新地址归属后勾选核验，用户名需匹配本企业邮箱前缀。给员工分配有 Mailnora 权限的组。已有未验证用户可在邮箱列表核验未占用的新地址。存量邮箱通过可信流程在身份中心确认所有权，禁止批量标记已验证。
2. 授权且已验证的员工可手工开通，启用 AUTO 后由同步任务预建。默认容量由 Mailnora 决定。已有同名邮箱不会被自动接管，先在 Mailnora 核对主地址及绑定的 subject 与 Keycloak 用户 ID，再使用「关联」。平台关联不会覆盖邮件端绑定。若邮件端启用了首次登录开户，先登录创建的邮箱也要核对并关联。
3. 用测试员工在新浏览器登录工作台，点击企业邮箱，确认邮箱归属、收发和 SSO 状态。调整容量后刷新，核对返回的 MiB 值。支持 1 至 1048576 MiB，缩容前先在 Mailnora 检查已用空间。不要用管理员、特殊权限账号或保留地址测试。
4. 员工离职时停用身份账号并撤销应用权限。后台收到平台变更后请求同步，另在每轮结束约五分钟后复查。只冻结已关联邮箱，保留邮件。手动冻结也不会因同步或重新授权被自动恢复。复职后重新启用、授权并核对邮箱，再点「恢复」。访问失败、限流或任务未完成时不得认定冻结已生效。紧急离职应在邮件端直接限制访问、撤销会话，另行处理已建立的 IMAP 等长连接。验收时用新会话验证拒绝登录和恢复。
5. 通过 `sudo journalctl -u trustforge --since today | grep -i mailbox` 检查结果。备份并加密托管主服务器的 `/etc/trustforge/mailnora.json`、`/var/lib/trustforge/mailboxes/` 及邮件端身份绑定数据。不要把令牌放入工单、浏览器或聊天。迁移前先停止旧主机写入，恢复关联记录后核对邮箱 ID 和发行者。仅支持单个活动管理实例。不要删除关联文件来重新分配邮箱。
6. 停用集成时先把管理配置移到仅 root 可读的备份目录，重启 TrustForge，移除邮件主机的两项 MAILNORA_PROVISION 配置并重启邮件服务。此操作保留既有邮箱、冻结状态、配额及单点登录配置。恢复前先核对两端身份与邮箱数据。
## 邮箱管理员授权与应急登录

本功能适用于已接入 Mailnora 的托管 Keycloak 部署。TrustForge 与邮件服务器分别升级，先备份两端配置、数据库和邮件数据。在独立窗口验证 https://mail.trustforge.internal/admin/login?local=1 ，保留本地管理员应急会话。两台主机的时钟要同步。未完成 Mailnora 端配套升级前不要开始授权验收。

1. 在 TrustForge 0.3.5 补丁目录执行 `sudo bash upgrade-mail-console.sh`。已有邮箱凭据和自动开户设置将保留。新装一体机自动注册专用客户端 tf-mail-admin。独立管理员回调路径为 /admin/oauth/callback，员工仍使用 tf-mailnora。应用更新会短暂重启 API 和 DNS。
2. 按配套邮件包文档启用管理登录，确认本地管理员主地址为 admin@trustforge.internal。管理授权与员工邮箱授权分开，无需把平台账号改名或修改邮箱。
3. trustforge-operator 进入「企业邮箱管理 → 邮箱管理员」申请自己的权限。另一位已启用的平台管理员在 24 小时内用独立账号核对申请人、用户 ID 和目标地址后批准。证书操作员不能审批。申请人可取消。禁止共用账号。没有第二人时使用独立应急入口。
4. 批准后刷新，点击「打开 Mailnora 后台」。若已有旧管理会话，退出该会话，等到批准后的下一秒再发起新登录。只有新签发的管理令牌、有效的平台管理员身份和已批准的同一用户 ID 及用户名同时满足才能通过。更名后先撤销原授权再重新申请。普通员工无需此授权。
5. 从同一面板申请撤销，另一名管理员批准前原授权仍然有效。紧急时先停用目标身份并撤销会话，再复核撤销。平台的实时检查会拒绝已停用或失去平台管理员角色的账号。恢复旧角色可能使尚未撤销的授权重新生效。独立本地登录不受影响。
6. 展开「管理员授权审计」查看最近 100 条申请、复核和撤销记录。历史文件为 /var/lib/trustforge/mailboxes/delegation.history，需要与身份库一起加密备份。查看 `sudo journalctl -u trustforge --since today | grep 'Mail admin'`。回滚程序不撤销授权，恢复历史备份可能带回旧授权，请先关闭邮件管理 SSO 并复核。管理登录失败时检查两端时间、HTTPS 信任、专用客户端、授权、服务端摘要和网络连通性，不要复制密码或令牌到日志。

## Mailnora 员工登录迁移与超级管理员交接

适用于 Ubuntu 26.04 一体机和分机部署的 Mailnora 企业版 v0.0.12。新装仍执行 `sudo bash deploy/bare-metal/install.sh --all-in-one --yes`。先备份两台虚拟机，验证本地应急登录。以下升级会短暂停止服务，两个步骤之间邮箱单点登录可能中断。保留原登录会话用于维护，迁移后用新浏览器窗口验收。

在 Windows PowerShell 上传两个配套包，路径按本机仓库填写。

```powershell
Set-Location 'D:\agsun\Documents\GitHub\TrustForge\artifacts'
scp .\trustforge-0.3.5-mailnora-linux.tar.gz .\trustforge-0.3.5-mailnora-linux.tar.gz.sha256 venti@192.168.77.11:~/
Set-Location 'D:\agsun\Documents\GitHub\Mailnora\mailnora\artifacts\permissions-0.0.13'
scp .\mailnora-v0.0.13-ubuntu-26.04-amd64-offline.tar .\mailnora-v0.0.13-ubuntu-26.04-amd64-offline.tar.sha256 venti@192.168.77.15:~/
```

在 TrustForge 主机 192.168.77.11 执行。使用全新解压目录，勿混入旧版文件。

```bash
cd ~
pkg=trustforge-0.3.5-mailnora-linux.tar.gz
sha256sum -c "$pkg.sha256" &&
work=$(mktemp -d "$HOME/tf-mail.XXXXXXXX") &&
tar -xzf "$pkg" -C "$work" &&
cd "$work/trustforge-0.3.5-linux" &&
sudo bash deploy/upgrade-ca.sh &&
sudo systemctl is-active trustforge
```

安装或升级会保留唯一的现有超级管理员。若尚未设置，则创建独立账号 admin，使用随机临时密码，首次登录必须改密。权限按 Keycloak 用户 ID 记录，操作审计中显示 local-installer。平台管理员可以有多名，原 trustforge-operator 不会自动被提升。若同名账号或邮箱被占用，已有多名超级管理员，或现有超级管理员已停用，升级会停止。请在原系统通过复核保留一名超级管理员，或由身份管理员核实冲突。不要删除权限历史。

仅由获授权的负责人在私密终端执行 `sudo cat /etc/trustforge/secrets/initial-superadmin.txt`。已有超级管理员无需读取旧文件。交接后登录工作台改密、绑定双因素并核对角色，完成后执行 `sudo rm -- /etc/trustforge/secrets/initial-superadmin.txt`。不要把临时密码发到群聊或工单。保留另一个独立平台管理员复核高风险操作。超级管理员失去登录能力时，由独立 Keycloak 应急管理员核验身份，恢复原账号密码或 MFA，保留原用户 ID。

在 Mailnora 主机 192.168.77.15 执行。

```bash
cd ~
kit=mailnora-v0.0.13-ubuntu-26.04-amd64-offline
sha256sum -c "$kit.tar.sha256" &&
tar -xf "$kit.tar" &&
sudo bash "$kit/install-ubuntu.sh" --offline --admin-domain trustforge.internal mail.trustforge.internal &&
sudo systemctl is-active mailnora &&
curl -fsS https://mail.trustforge.internal/api/sso | python3 -m json.tool
```

员工客户端与令牌受众均为 tf-mailnora。TrustForge 原地更新旧 tf-stalwart 的客户端和 mail-audience 映射，保留客户端内部 ID、原用户组 tf-stalwart、角色 tf-access-stalwart、授权流程和回调。新旧客户端并存、非托管客户端或受众映射冲突时停止。Mailnora 仅替换本地 SSO 配置的 client_id，保留 issuer、账号绑定和原文件权限。管理员仍为 tf-mail-admin。检查返回 client_id 为 tf-mailnora、admin_sso 为 true。

登录后左侧分组默认收起。配置企业邮箱管理后，“我的应用”显示企业邮箱。员工需有邮箱应用授权，并在系统中有可用邮箱或已配置自动开通。管理员可在统一身份管理中分配 Mailnora 组。接入后新建员工默认勾选企业邮箱，可取消。专用组必须仅授予邮箱登录权限。使用用户名对应的新企业邮箱，核实人事记录后另外勾选归属确认。开启自动开户时后台同步建箱，关闭时管理员需手动开通。不会按同名地址接管旧邮箱。用 xiaowang 登录，打开自己的收件箱，核对历史邮件并试收发，确认没有管理入口。未授权或冻结时按卡片提示处理。普通员工不应获得管理角色。

回滚时先核实 /var/backups/mailnora-admin.latest 属于本次升级。在邮件机执行 `sudo bash ~/mailnora-v0.0.13-ubuntu-26.04-amd64-offline/install-ubuntu.sh --rollback-admin`。若原客户端为 tf-stalwart，再在主机执行 `sudo python3 -I /opt/trustforge/deploy/bare-metal/setup-identity.py --mail-client tf-stalwart`。若主机迁移成功但邮件机尚未切换，只需还原主机客户端。重新登录核对。此操作保留新邮件和平台权限历史，完整系统回退请用升级前备份。

## 企业邮箱入组校验补丁

适用于已完成 tf-mailnora 迁移的 TrustForge 0.3.5 企业集成版和 Mailnora v0.0.13。新装继续使用一键安装。尚未迁移的分机部署请先按上一节完成两端迁移，使用本次全量包替代上一节 TrustForge 包。已迁移的服务器只升级 TrustForge 后台。先备份主机。API 和 DNS 会短暂重启。

Windows PowerShell

```powershell
Set-Location 'D:\agsun\Documents\GitHub\TrustForge\artifacts'
scp .\trustforge-0.3.5-mail-access-r4-linux.tar.gz .\trustforge-0.3.5-mail-access-r4-linux.tar.gz.sha256 venti@192.168.77.11:~/
ssh venti@192.168.77.11
```

在 192.168.77.11 执行

```bash
cd ~
pkg=trustforge-0.3.5-mail-access-r4-linux.tar.gz
sha256sum -c "$pkg.sha256" &&
work=$(mktemp -d "$HOME/tf-mail-access.XXXXXXXX") &&
tar -xzf "$pkg" -C "$work" &&
cd "$work/trustforge-0.3.5-linux" &&
sudo bash deploy/upgrade-console.sh &&
sudo systemctl is-active trustforge &&
curl -fsS http://127.0.0.1:5000/health/ready
```

按 Ctrl+F5 强制刷新。进入「统一身份管理」，按用户名查找员工。列表逐页核对 Keycloak 当前组和有效角色，邮箱业务状态来自最近同步。需要更新时到「企业邮箱管理」同步后刷新。检查不会自动给存量账号授权。

| 邮箱状态 | 处理方法 |
|---|---|
| 正常、待首次登录、同步中 | 已确认专用组及邮箱角色。让员工刷新权限并登录，核对本人收件箱 |
| 授权异常 | 检测到未完成的入组或已有绑定缺失授权。核对员工身份和在职状态后点击「一键修复」并确认 |
| 未授权 | 无法推断此前是否主动取消。确需授权的新地址点击「授权邮箱」，不会自动认领同名邮箱 |
| 其他授权来源 | 有有效角色但未加入专用组。检查其他组或直接授权，不重复添加 |
| 请核对专用组、角色未生效 | 核对受管组 tf-stalwart 仅授予 tf-access-stalwart。不要将管理角色混入邮箱组 |
| 待核实归属、待开通、待人工核对 | 在「企业邮箱管理」核实地址、绑定及邮箱 ID。核实归属后根据开户策略完成开通 |
| 已冻结、账号停用 | 核对离职及冻结记录。入组修复不能解冻邮箱或启用账号 |

新建员工时，默认勾选企业邮箱。系统按创建响应中的用户 ID 核对专用组和实际角色，最多三轮检查、两次补加入组。服务异常时弹窗会保留一次性临时密码并提示授权未确认，切勿重复创建。未返回 ID 时按「未授权」逐人核对。确认归属和授予登录权限是两项独立操作。操作日志可在主机执行 `sudo journalctl -u trustforge --since today --grep='Mailbox access'` 查看，不要发送临时密码。

### 撤销平台管理员

在「统一权限中心」选择目标账号，申请撤销平台管理员。申请人和复核人必须是不同的有效平台管理员，至少一人具有超级管理员权限。申请有效期 24 小时。超级管理员发起撤销时，可由其他平台管理员复核。现行规则允许被撤权人确认本人降权，授予权限时则受益人不得自批。只有两人时可让对方申请主动降权，再由超级管理员复核。离职人员不能参与时，须由另一名在职平台管理员复核。建议预先保留两名在职平台管理员协助唯一超级管理员。证书操作员不能代批。

### 受保护账号与告警收件人

工作台「我的应用」按有效管理授权显示「Mailnora 管理后台」，独立于员工收件箱。无个人邮箱时，超级管理员无需申请员工邮箱。若只看到「企业邮箱管理」，可打开核对授权和接入状态。完整包的 deploy/upgrade-console.sh 在服务启动成功后更新已有门户页面，回滚时使用输出的 previous-portal.js 备份恢复 /var/www/trustforge-portal/portal.js，权限设为 0644。升级后强制刷新浏览器。

全新一体机安装时初始化唯一超级管理员。接入 Mailnora 管理接口和管理员单点登录后，超级管理员默认继承管理权限，无需申请员工邮箱或另行审批。重新登录，进入「企业邮箱管理 → 邮箱管理员」，确认当前账号显示「已继承邮箱管理权限」，点击「打开 Mailnora 后台」。若显示「已单独撤销」，历史撤销继续生效，恢复该授权需另一名平台管理员复核。升级不会自动覆盖撤销决定。

「统一身份管理」中的个人邮箱状态仅反映收件箱。多名员工同时显示「同步异常」时，到「企业邮箱管理」查看顶部提示并点击「立即同步」，核对管理接口可用性和主机配置。不要反复删组、建箱或重新绑定管理员。

超级管理员账号受保护，不能通过员工邮箱授权操作入组。保留超级管理员权限，使用独立员工账号开通个人邮箱。普通平台管理员查看受保护的应用管理员时，需由超级管理员核对邮箱授权。告警投递独立于员工入组，在「告警中心 → 邮件通知设置 → 管理员邮箱」填写实际可收信的完整邮箱地址，保存并发送测试邮件。

### 证书操作员交接

trustforge-cert-operator 可登记服务、测试连接、提交证书任务、配置续期及执行证书健康修复。它没有平台管理权限。当前一体机模板与 trustforge-operator 共用 TF_OIDC_DEV_PASSWORD 作为初始密码，不得把此密码分发给证书操作员。使用有权限的 Keycloak 管理员进入 trustforge-dev 领域，选择 Users → trustforge-cert-operator → Credentials → Reset password，单独设置随机临时密码并启用 Temporary。让本人首次登录改密。若不需要该账号，可停用并为具名用户单独申请证书操作员权限。
