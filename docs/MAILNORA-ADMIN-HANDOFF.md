# 给 Mailnora 项目的任务

请在 Mailnora 项目独立完成邮箱管理员单点登录升级、构建、验证和操作文档。TrustForge 已提供独立授权接口和 Keycloak 客户端，不需要修改 TrustForge 项目。先检查工作区已有改动，尤其是 server/crates/common/src/auth/portal.rs 和 webui/src/services/auth/oauth.ts 中尚未完成构建验证的草稿。保留其他功能和本地变更。

## 部署与身份

- Ubuntu 26.04 邮件机 venti@192.168.77.15，mail.trustforge.internal。主平台 192.168.77.11，工作台 portal.trustforge.internal。兼容已部署的 0.0.9、0.0.10 及当前工作区，保留邮件、RocksDB、服务用户、证书自动续期、SSO、现有权限和本地管理员密码。
- 企业员工继续使用 tf-mailnora 和 /account/oauth/callback。独立应急登录 /admin/login?local=1 必须在 Keycloak、TrustForge 或网络不可用时可用。正常 /admin/ 使用专用公共客户端 tf-mail-admin，标准授权码、PKCE S256，scope 为 openid profile email，回调仅 https://mail.trustforge.internal/admin/oauth/callback。issuer 为 https://id.trustforge.internal/realms/trustforge-dev。未开启时维持旧行为。不得混用两种客户端的令牌、刷新和缓存。
- 仅在签名、issuer、aud、azp、有效期、令牌用途等校验通过后使用 Keycloak sub 和 iat。管理员令牌必须包含 tf-mail-admin 受众且 azp 精确匹配。禁止根据邮箱、用户名、组或前端参数直接提升权限。避免独立管理客户端绕过授权回退到普通邮箱绑定或自动开户。不要把 tf-mail-admin 的角色检查改成要求 tf-access-stalwart。

## TrustForge 接口（已实现，请按此对接）

- 服务端 HTTPS POST https://portal.trustforge.internal/api/v1/mail-admin/check，禁止重定向，校验证书，设置超时；Content-Type 为 application/json。请求头 X-Mailnora-Proof 使用邮件机 /etc/default/mailnora 已有的 MAILNORA_PROVISION_HASH 值（64 位小写十六进制，不带变量名，不再次哈希）。该值作为机密管理。禁止进入前端、日志或命令行参数。
- JSON 示例 {"issuer":"https://id.trustforge.internal/realms/trustforge-dev","subject":"从已校验令牌读取的 UUID","issued":1798196266}，issued 必须取同一个令牌的 iat 秒值。每次受保护的管理员请求都要重新检查，禁止沿用 HTTP 认证缓存。仅 HTTP 204 且响应头 X-Mailnora-Decision 等于 approved 才允许。拒绝、异常和超时均不授予权限，不弹出 Basic 密码框。
- 审批在 TrustForge 完成。仅将已获批的不可变身份映射至本地主域 admin@trustforge.internal，确认本地账号存在且仍为管理员，不能覆盖、创建、改密或升权。保留管理员真实 sub 供操作审计，记录时间、来源、动作、目标和结果，不记录令牌。处理历史手工绑定冲突，不能让旧配置绕过审批。确保撤销后旧会话不能继续管理，防止通过创建长期凭据绕过撤销。
- 提供开关 MAILNORA_ADMIN_DOMAIN=trustforge.internal，安装升级时校验接入配置，配置不全应说明原因，保留旧入口。若需核对摘要，仅在 TrustForge 服务器本机安全核对，不传输原始令牌。

## 验收与交付

请使用独立测试环境验收 trustforge-operator 未审批拒绝、另一名平台管理员批准后重新登录可管理、撤权即拒绝、员工 xiaowang 正常收信且不能进入后台、身份平台离线时本地应急登录、HTTPS 和邮件端口。单独核对浏览器登录缓存和旧版升级回滚。集成到一键安装包，提供带 SHA256 的离线升级包、可直接复制的 Windows PowerShell scp、Ubuntu 升级及回滚命令。列明实测与未实测内容。不要自动批准或覆盖现有管理员，不要直接操作生产数据。
