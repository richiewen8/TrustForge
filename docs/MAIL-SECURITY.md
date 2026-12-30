# 邮件安全管理中心

Debian 13.8 单机版，TrustForge v0.4.4 与独立部署的 Mailnora v0.0.16。新装按 docs/BAREMETAL.md 安装并接入企业邮箱，沿用原来的 DNS、证书和统一登录。无需迁移 Mailnora 数据库。

## 从 v0.4.3 升级

先确认原系统服务正常并保留可用备份。在 Windows PowerShell 的下载目录执行

```powershell
scp .\trustforge-0.4.4-linux.tar.gz .\trustforge-0.4.4-linux.tar.gz.sha256 venti@192.168.77.11:~/
```

在 TrustForge 主机执行，API 和 DNS 会短暂重启。保留解压目录用于回滚。

```bash
cd ~ &&
sha256sum -c trustforge-0.4.4-linux.tar.gz.sha256 &&
tar -xzf trustforge-0.4.4-linux.tar.gz &&
cd trustforge-0.4.4-linux &&
sudo bash deploy/mailnora/upgrade-security.sh &&
sudo systemctl is-active trustforge
```

管理员刷新工作台，进入邮件安全管理中心，执行一次巡检。未配置企业邮箱时先按照企业邮箱管理页面提示完成接入。平台管理员、邮箱管理员可查看和触发检查。首次升级默认保留手工 DNS，无需改 OIDC、邮箱账号或 CA。

## 巡检与告警

每 5 分钟检查本机权威区域，忽略已禁用记录。核对 mail 主机 A、MX、唯一 SPF 和 DMARC 策略、DKIM 选择器和公钥。SPF 针对单机 IPv4、mx、a:mail.域名及 ~all 或 -all 做基础检查，复杂机制请另行核验。DMARC 的 p=none 为观察策略。双签基线为 RSA 至少 2048 位和 Ed25519 32 字节，允许不同选择器重叠。DNS 检查无法证明某封邮件验签通过，也无法发现所有格式合法但与私钥不匹配的记录。

检查 HTTPS 443、SMTPS 465、IMAPS 993 的证书链、主机名和有效期，提前 14 天预警。检查 SMTP 和 IMAP 欢迎语及 HTTPS /api/sso 的客户端标识。续签仍由原证书管理任务执行。巡检不登录邮箱，不读取邮件。

告警中心显示当前异常。设置原有管理员 SMTP 告警收件人并发送测试邮件，注意仅严重告警选项会过滤普通提醒。异常变化时通知，同一异常持续 6 小时再提醒，发送异常后约 15 分钟重试。最近结果和去重状态保存在内存中，重启后重建。邮箱服务自身不可用时请查看告警中心和 journalctl -u trustforge，或使用独立 SMTP 通道。

## 启用自动同步与轮换

1. 确认本机主管 trustforge.internal 主区域，Mailnora 使用该内网 DNS 解析，两个主机时间同步，Mailnora 能通过 TCP 53 访问主机。备份原区域和选择器。已有其他动态更新策略时先人工核对，勿覆盖。只在 TrustForge 主机上执行

```bash
sudo bash /opt/trustforge/deploy/mailnora/dkim.sh enable 192.168.77.12
```

2. 在管理中心执行巡检。确认 DKIM · TSIG 正常后在可信的本地终端查看共享密钥

```bash
sudo bash /opt/trustforge/deploy/mailnora/dkim.sh show
```

3. 在 Mailnora 管理后台添加 RFC 2136 / TSIG DNS 服务器，地址 192.168.77.11，TCP 53，密钥名 tf-dkim.trustforge.internal，算法 HMAC-SHA256，将上一步 Base64 密钥直接填入。不得转发密钥或截图。保护 /etc/trustforge/mail-dkim.json、DNS 配置及备份。DKIM 私钥留在 Mailnora。
4. 编辑 trustforge.internal 域，选择自动 DNS 管理并指定此服务器，仅发布 DKIM，建议 TTL 300 秒。不开启 MX 等其他记录更新。TrustForge 只允许指定来源 IPv4 和密钥更新该域 *._domainkey 的 TXT。若当前界面不能限制到 DKIM，保留手工管理并检查版本。
5. 在域的 DKIM 设置中启用自动密钥管理，保留 RSA SHA-256 和 Ed25519 SHA-256 双签。建议按组织策略设置 90 天轮换、旧公钥至少保留 7 天。由 Mailnora 生成新密钥、推送公钥、检查传播并切换签名。不要手工删除正在使用的选择器。TSIG 正常仅代表服务器策略就绪。
6. 核对 Mailnora 后台的选择器，在 DNS 服务器验证每条 TXT。以下为示例，轮换后替换选择器。长 RSA 数据可在同一条 TXT 内分段，不能拆为多条记录。

```bash
dig @192.168.77.11 +short TXT v1-rsa-20261230._domainkey.trustforge.internal
dig @192.168.77.11 +short TXT v1-ed25519-20261230._domainkey.trustforge.internal
```

确认新选择器发布、旧公钥仍可查，再用新邮件核对 DKIM-Signature 的 s= 与收件端验签结果。同域本地投递可能没有认证结果。如更新失败检查来源地址、时钟、策略冲突和 TCP 53。更换来源前先停用旧配对并核对策略。

## 回滚

未启用配对可直接执行最后一组。已配对时，先在 Mailnora 停止自动轮换和 DNS 写入，保留当前签名与公钥，然后在 TrustForge 执行

```bash
sudo bash /opt/trustforge/deploy/mailnora/dkim.sh disable
```

再次巡检确认手工模式，核实区域更新已拒绝且专用 TSIG 密钥已移除。若存在冲突，先由 DNS 管理员核实，不要直接删除配置。确认后归档

```bash
sudo mv /etc/trustforge/mail-dkim.json "/root/mail-dkim.disabled.$(date +%s)"
```

在原解压目录恢复升级前的应用、工作台和安装元数据。不会回退 DNS 记录、邮件或数据库。

```bash
cd ~/trustforge-0.4.4-linux &&
sudo bash deploy/mailnora/upgrade-security.sh --rollback &&
sudo systemctl is-active trustforge
```
