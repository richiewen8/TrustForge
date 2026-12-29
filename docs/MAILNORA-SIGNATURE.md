# TrustForge 企业签名资料同步

适用于 192.168.77.11 当前的 TrustForge v0.3.5 邮箱管理员补丁和已启用管理接口的 Mailnora v0.0.11。签名功能默认不发送任何资料。独立补丁不运行 Keycloak 配置脚本，不接触 Mailnora 主机，不更改 OIDC 客户端、角色、邮箱归属和管理员审批接口。

## 上线和回退

先备份 /etc/trustforge 和 /var/lib/trustforge/mailboxes（如已存在），妥善加密保管。安排维护窗口，API 和 DNS 会随 TrustForge 服务短暂重启。复制包和校验文件到主机。

```powershell
Set-Location 'D:\agsun\Documents\GitHub\TrustForge\artifacts'
scp .\trustforge-0.3.5-signatures.tar.gz .\trustforge-0.3.5-signatures.tar.gz.sha256 venti@192.168.77.11:~/
ssh venti@192.168.77.11
```

```bash
cd ~ &&
sha256sum -c trustforge-0.3.5-signatures.tar.gz.sha256 &&
tar -xzf trustforge-0.3.5-signatures.tar.gz &&
cd trustforge-0.3.5-signatures &&
sudo bash upgrade-signatures.sh install
```

脚本只接受已核对的主机基线 38af8e76e68bf5a5bbbc54d6eb00dee8f4c4972c5c976c8dfed6b116d35fe77c。其他版本请重新核对构建，不要跳过校验。脚本为 trustforge 服务创建 0700 专用目录，避免因上级目录不可写导致管理员申请失败。已有目录的内容保留。验证时以普通平台管理员登录，强制刷新浏览器。

需要回退时执行以下命令。脚本只在当前版本与补丁一致且前一版符合基线时切换。

```bash
cd ~/trustforge-0.3.5-signatures &&
sudo bash upgrade-signatures.sh rollback &&
curl -fsS http://127.0.0.1:5000/health/ready
```

回退保留本地签名资料、授权记录和目录权限，停止该版本新增的同步。已经推送到 Mailnora 的资料不会自动恢复。需要恢复原内容时请在回退前经授权重新同步原四项。

## 首次使用

1. 在「企业邮箱管理」核对员工身份、邮件应用权限、已验证的主邮箱和历史邮箱 ID。员工先通过工作台进入邮箱。首次登录建箱但没有已保存关联的地址必须先人工核实同一员工的身份与邮箱归属。仅有同名地址或 bound=true 不足以认领历史邮箱。无法核对时保持未关联。
2. 由另一位有权限的平台管理员打开该员工的「签名资料」。以核实后的公开办公资料为准。当前资料源为 TrustForge 单独保存的四项授权资料，不读取个人手机号，不猜测姓名，不导入 Logo 或模板。姓名、部门、职务、可公开办公电话四项必须同时提供，禁止控制字符，每项最多 256 个 UTF-8 字节。空白输入框生成空字符串，会清除相应字段。资料不齐时取消操作，勿确认覆盖。
3. 勾选核对和授权声明，选择「授权并同步」。刷新查看结果。「停止同步」删除本地签名授权资料，保留邮件端已有内容。签名资料仅保存在 /var/lib/trustforge/mailboxes/*.signature，权限 0600，不进入普通邮箱列表。禁止在工单中粘贴文件或机器凭据。
4. 保存资料、邮件授权调整和「立即同步」触发复核。工作台访问会唤醒待处理的签名任务。建箱和身份绑定在邮件机异步完成，TrustForge 每五分钟复查待建箱、待绑定任务。已授权且已关联的普通邮箱才允许写入。手动「立即同步」同时保留原有邮箱管理流程，原先启用的自动开户策略仍会独立运行。签名任务本身不建箱、不授予权限、不更改绑定。
5. 登录名改变而员工 ID、主邮箱和邮箱 ID 不变时可以继续同步。主地址、归属或 ID 改变时停止写入。离职先停用或撤权，按原有流程冻结。在人工核实和恢复后重新授权签名。遇到 409 不得通过删除关联文件或按同名重绑来绕过检查。

## 排错

- 404 等待邮箱建立。409 核查冻结、暂停与 ID 冲突。400 核对四项资料和接口版本。403 核对固定来源 IP、服务密钥和普通员工权限。禁止关闭证书验证。
- 503 和网络异常等待 0.5 秒、1 秒各重试一次，每次重查当前权限和邮箱。重试耗尽后人工排查，再点「立即同步」。HTTP 200 还需 saved 为布尔真且返回相同的数值 ID。
- 查看服务日志 `sudo journalctl -u trustforge --since today --no-pager | grep 'Mail signature'`。时间、操作人 ID（或 system）、邮箱、结果用于审计。不要开启 HTTP 请求体或授权头调试日志。
- 管理员权限申请若仍返回 500，检查 `sudo -u trustforge test -w /var/lib/trustforge/mailboxes && echo OK`。无需扩大 /var/lib/trustforge 或其他目录权限。
