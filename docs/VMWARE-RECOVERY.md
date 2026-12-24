# TrustForge 主机故障与 VMware 迁移操作卡

适用环境为 Ubuntu、systemd、主机 10.0.0.11、内网域 trustforge.internal。请将本页和恢复介质一起离线保存，密码及恢复密钥另行保管。

## 1. 先判断影响范围

在同网段 Windows 上运行下列只读检查。演练时使用同一隔离网络内的测试机，避免误测生产主机。

```powershell
foreach ($tcp in @($false,$true)) {
    foreach ($name in 'dns','api','id','portal','ca') {
        Resolve-DnsName -Name "$name.trustforge.internal" -Type A -Server 10.0.0.11 -DnsOnly -NoHostsFile -TcpOnly:$tcp |
            Select-Object Name,IPAddress,@{Name='TcpOnly';Expression={$tcp}}
    }
}
```

这五个名称应在常规查询和强制 TCP 查询中都返回 10.0.0.11。另查一条已知业务记录，例如 office.trustforge.internal 应为 10.0.0.12。

| 现象 | 首先处理 |
| --- | --- |
| 解析正常，只有 DNS 控制台登录失败 | 从 [OpenID Connect](https://dns.trustforge.internal/sso/login) 进入，检查 trustforge-dev 中的 tf-technitium 组和授权。若身份服务故障，在新无痕窗口通过[本地应急入口](https://dns.trustforge.internal/?local=1) 使用 Technitium 本地账号。登录后核对可见区域和读写权限。 |
| 多个系统登录失败，解析正常 | 核对两端时间、证书、Nginx 和 Keycloak。检查 [身份服务发现文档](https://id.trustforge.internal/realms/trustforge-dev/.well-known/openid-configuration) 和 [平台就绪状态](https://api.trustforge.internal/health/ready)。 |
| 直查正常，普通访问解析失败 | 检查客户端 DNS、DHCP、VPN 和网络路由。 |
| 多台机器直查都失败 | 从 VMware 控制台检查网卡、IP、53 端口和 trustforge 服务。主机或存储确实无法快速恢复时再切换。 |

Ubuntu 控制台只读检查

```bash
date -u
ip -br addr
systemctl --failed --no-pager
systemctl is-active trustforge nginx postgresql keycloak step-ca
sudo -u postgres pg_isready -d trustforge
sudo ss -lntup | grep -E ':(53|443|5380)[[:space:]]'
sudo bash /opt/trustforge/deploy/bare-metal/recover-login-tls.sh status
sudo openssl x509 -in /etc/trustforge/secrets/root_ca.crt -noout -fingerprint -sha256
sudo ssh-keygen -lf /etc/ssh/ssh_host_ed25519_key.pub
```

登录恢复脚本仅检查 API 和身份入口的证书。另在浏览器核对 DNS 和门户证书。不要为排障向用户网络开放 5380、关闭 TLS 校验或删除 auth.config。应急账号应独立于单点登录，定期在受控环境验证可用性。

## 2. 故障前准备

1. 记录 VMware 版本、虚拟机固件、网卡网络、MAC、IP 或 DHCP 保留、网关、数据盘、外部存储、加密密钥位置、根 CA 及 SSH 指纹。保留离线安装包和可用的 VMware 目标宿主机。恢复过程不要依赖故障主机提供的 DNS 或登录。
2. 资源有限时优先做关机冷备。维护窗口正常关闭 Ubuntu，确认虚拟机已关机，暂停或挂起不算关机。Workstation 复制完整虚拟机目录和目录外依赖的磁盘，检查是否依赖父盘。vSphere 使用能独立恢复全部磁盘的备份或完整克隆。在线备份须保证跨盘和应用一致性。快照不能单独用于宿主机丢失后的恢复。
3. 建议每日做一致性备份，重要变更前后追加备份。至少一份加密副本保存在另一台物理设备，限制删除权限并定期离线。记录时间、校验值和恢复实测结果。每日一份仍可能损失近一天变更。不要直接复制运行中的数据库文件，参见 [PostgreSQL 文件备份要求](https://www.postgresql.org/docs/17/backup-file.html)。
4. 对照下表检查备份覆盖范围。外置数据库、挂载盘和远端业务主机须另备份。先确认运行配置，再使用默认路径。

| 组件 | 要保留的数据 |
| --- | --- |
| TrustForge 与内嵌 DNS | /etc/trustforge 全目录，含 dns、secrets、服务配置和凭据，/var/lib/trustforge、/opt/trustforge |
| PostgreSQL | trustforge 库及角色，另存逻辑备份，见[操作手册第 3 节](../OPERATIONS.md)。单独恢复数据库无法恢复完整平台。 |
| Keycloak | /opt/keycloak 和实际数据库，包括本地 H2 部署的 data/h2 或独立数据库。保留域、用户、客户端、密钥与主题。 |
| step-ca | /etc/step-ca、ca.json 中 db.dataSource 指向的数据、签发与吊销记录、证书链及受保护的密钥和密码文件 |
| 系统 | /etc/nginx、证书链接及真实目标、门户静态文件、systemd 单元、SSH 身份、部署助手、sudoers、系统信任库及属主权限 |
| 子服务器 | 每台机器的服务配置、部署助手、证书版本及授权。主机虚拟机备份不包含这些机器。 |

## 3. 同 IP 恢复或迁移

1. 计划迁移先冻结变更并完成最终一致性备份。突发故障记录最后可信恢复点。怀疑入侵或 CA 密钥泄漏时隔离现场，改走安全事件处置，不能直接恢复旧信任。
2. **先隔离旧机**，断开生产网卡并禁止自动启动。宿主机失联时先确保它无法重新接入生产网。确认同一时刻只有一台机器可写生产数据。
3. 新宿主机先恢复到无上行链路的隔离虚拟网络，开机前确认无法连接生产子服务器、共享数据库和 CA。保留原域名、IP 和 Keycloak issuer。核对网卡名、MAC、DHCP 保留及时间。演练副本产生的数据不得回写生产。
4. 执行第 1 节。与离线记录比对根 CA 和主机指纹。检查备份后新增的吊销、禁用账号、权限变更、密钥轮换与待执行任务。恢复点过旧时先补齐状态，未确认前禁止开放签发和自动下发。不要重新初始化 CA 或身份域。
5. 确认旧机已隔离后将唯一恢复机接入原网络。再次从真实客户端检查解析、平台就绪、门户登录、DNS 只读区域、证书链、续期和失败重试。先验收再开放业务写入。记录停机时长、数据缺口和异常，保留旧机离线。
6. 若验收失败，先断开恢复机。确认没有新写入或签发且原机可信可用时才可接回原机。已有新写入时先核对差异并确定唯一权威副本，避免直接回退。

## 4. 降低解析中断风险

在独立物理设备运行轻量内网辅助 DNS。为业务区域配置只读辅助区，限制区域传送来源并使用 TSIG。核对 SOA 序列号、过期时间与内网解析策略，确认第二台可独立回答，再通过 DHCP 和静态网络配置分发两台内网 DNS。不要混入公网解析器。辅助区可能在主机长时间离线后过期，需监控传送失败和剩余时间。

每次重大升级后和至少每季度在隔离网络演练一次。记录备份时间、恢复耗时、业务记录抽查、权限、CA 指纹和回退结果。辅助 DNS 仅保障解析，门户、登录、签发及管理后台仍需恢复主机。
