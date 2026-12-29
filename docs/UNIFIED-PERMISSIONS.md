# TrustForge v0.3.5 统一权限增强包

## 适用范围

单节点、托管 Keycloak 的 Ubuntu 26.04 一体机。独立补丁仅接受已核验的 v0.3.5 邮箱管理员版或签名同步版 DLL。其他构建遇到 Unknown baseline 时停止，记录当前 DLL 的 SHA256 并核实版本，勿删除检查。升级前确认两名不同人员各自持有可用的平台管理员账号，验证本地应急登录，备份 Keycloak 数据库、/etc/trustforge、/var/lib/trustforge、门户及当前应用。切换会短暂重启 API 和 DNS。

Windows PowerShell 在仓库根目录运行

```powershell
Set-Location .\artifacts
scp .\trustforge-0.3.5-permissions.tar.gz .\trustforge-0.3.5-permissions.tar.gz.sha256 venti@192.168.77.11:~/
ssh venti@192.168.77.11
```

在服务器执行

```bash
cd ~ &&
sha256sum -c trustforge-0.3.5-permissions.tar.gz.sha256 &&
tar -xzf trustforge-0.3.5-permissions.tar.gz &&
cd trustforge-0.3.5-permissions &&
sudo bash upgrade-permissions.sh install &&
curl -fsS http://127.0.0.1:5000/health/ready
```

全新环境使用 permissions-linux 完整包，解压后从 trustforge-0.3.5-linux 目录按 BAREMETAL.md 配置，运行 `sudo bash deploy/bare-metal/install.sh --all-in-one --yes`。保留原安装流程的应急账号。仅有一位管理员时，由独立 Keycloak 管理员在业务 realm 的 Users 中为第二位实名人员分配 PlatformAdmin realm role，记录操作并启用 MFA。不要共用账号。此流程也适用于首次初始化，不能用证书操作员代替。

## 初始化与授权

新装和配套升级由安装程序创建唯一超级管理员 admin。已有唯一超级管理员时沿用，不再创建。首次交接、升级和应急恢复见操作手册。只有旧版尚未初始化的实例保留两名平台管理员复核首位超级管理员的入口。

|角色|范围|
|---|---|
|超级管理员|平台权限、跨应用管理、授权复核、普通员工密码恢复|
|平台管理员|原平台管理能力。新批准者自动继承跨应用管理。老账号需单独申请“跨应用继承”以获得新增的 Mailnora 后台继承权限|
|应用管理员|按需选择邮箱管理、DNS 记录管理、Nextcloud 登录组、原证书操作员，可组合。邮箱管理限开通、配额、冻结和恢复|
|审计员|查阅证书、任务和权限审计，无授权写入权限|
|普通员工|按原用户组登录获准应用，使用个人中心|

在权限中心查询用户，选择“调整权限”。平台管理员可以有多个，不能新增第二名超级管理员。后续角色授予和撤销都要求两人参与，至少一人是超级管理员。申请人不可自批，受益人不能批准自己的授权。授权与撤销后重新登录核对。角色来自多个来源时应逐项核对；旧组继承的审计员权限需在原组移除。原有应用登录组维护及日常业务操作没有逐项改为双人审批。云盘管理仅控制专用 tf-nextcloud 登录组，DNS 管理仅操作平台授权区域中的非保护记录，不自动创建第三方本地超级管理员。

邮箱独立授权和撤销优先于继承。曾手动撤销的账号要重新申请并复核。离职时先撤销独立授权和直接角色，确认继承已消失，冻结邮箱并注销设备，再停用账号。独立 Mailnora 后台依赖原 tf-mail-admin 和每次访问的在线授权校验。改名后若原授权中的名称不匹配，请撤销并重新复核。不要给员工 OIDC 客户端加管理权限。

## 忘记密码

由超级管理员或平台管理员通过公司规定的渠道核实本人，再到「统一权限中心」搜索员工，点“初始化密码”，输入准确用户名并确认。只展示一次新临时密码，私发本人后立即关闭。员工从 HTTPS 工作台登录并按提示设置自己的密码。已有 Keycloak 会话在重置前注销，已签发令牌和第三方本地会话可能保留至到期。不会清除 MFA 或重绑设备。密码丢失可再次生成。后续不能再走入职重发。

停用、外部联合账号、服务账号、当前账号、特权账号、待审授权账号不可走普通员工重置。对有特权的账号使用独立身份管理应急流程，双人核实并留存记录。不要把密码写入工单或日志。

## 验收与回退

用测试员工验证原密码失败、新临时密码必须改密、改密后临时密码失效。授权单个应用验证无其他菜单且越权接口返回 403，再撤销并刷新。复核人检查申请、决定、账号和时间；权限中心展示最近 200 条，完整记录位于 /var/lib/trustforge/mailboxes/permissions.history，务必连同原邮箱授权文件加密备份。状态 verify 需人工对照 Keycloak 实际角色、会话及审计日志，不要盲目重复提交。操作日志使用 `sudo journalctl -u trustforge.service --since today` 查看。

仅用于独立补丁回退。在回退前暂停授权操作、复核新增 Keycloak 角色并撤销不需要的授权。旧版恢复原授权入口，新增的本地权限不生效，密码、Keycloak 变更、第三方会话和历史审计不会回退。不要删除权限文件。回退后刷新浏览器。

```bash
cd ~/trustforge-0.3.5-permissions &&
sudo bash upgrade-permissions.sh rollback &&
curl -fsS http://127.0.0.1:5000/health/ready
```

### 撤销平台管理员

在「统一权限中心」选择目标账号，申请撤销平台管理员。申请人和复核人必须是不同的有效平台管理员，至少一人具有超级管理员权限。申请有效期 24 小时。超级管理员发起撤销时，可由其他平台管理员复核。现行规则允许被撤权人确认本人降权，授予权限时则受益人不得自批。只有两人时可让对方申请主动降权，再由超级管理员复核。离职人员不能参与时，须由另一名在职平台管理员复核。建议预先保留两名在职平台管理员协助唯一超级管理员。证书操作员不能代批。

### 证书操作员交接

trustforge-cert-operator 可登记服务、测试连接、提交证书任务、配置续期及执行证书健康修复。它没有平台管理权限。当前一体机模板与 trustforge-operator 共用 TF_OIDC_DEV_PASSWORD 作为初始密码，不得把此密码分发给证书操作员。使用有权限的 Keycloak 管理员进入 trustforge-dev 领域，选择 Users → trustforge-cert-operator → Credentials → Reset password，单独设置随机临时密码并启用 Temporary。让本人首次登录改密。若不需要该账号，可停用并为具名用户单独申请证书操作员权限。
