#!/usr/bin/env bash
# Only the SHA-256 digest is copied to Mailnora. The bearer token stays on TrustForge.
set -euo pipefail
[[ $EUID = 0 && -t 0 ]] || { echo 'Run with sudo from an interactive terminal'; exit 1; }
umask 077
python3 -I - <<'PY'
import hashlib, grp, json, os, pathlib, re, secrets, tempfile
root=pathlib.Path('/etc/trustforge')
target=root/'mailnora.json'
domain=json.loads(pathlib.Path('/var/www/trustforge-portal/config.json').read_text())['zone'].lower()
if not re.fullmatch(r'[a-z0-9-]+(?:\.[a-z0-9-]+)+', domain):
    raise SystemExit('Invalid portal domain')
print('Mailnora https://mail.'+domain+'   主邮箱域名 '+domain)
previous=json.loads(target.read_text()) if target.exists() else {}
if previous and previous['Domain']!=domain:
    raise SystemExit('Domain changed. Review existing mailbox links before migration.')
with open('/dev/tty','r') as tty:
    def ask(prompt):
        print(prompt, end=' ', flush=True)
        return tty.readline().strip()
    token=previous.get('Token') or secrets.token_hex(32)
    if previous and ask('保留当前接入凭据请回车，轮换请输入 ROTATE')=='ROTATE':
        token=secrets.token_hex(32)
    auto=ask('为所有已授权、邮箱已验证的员工自动开户？输入 AUTO 开启，回车仅手动开通')=='AUTO'
    if ask('停用或撤权会冻结已关联邮箱。输入 YES 保存')!='YES':
        raise SystemExit('Cancelled')
with tempfile.NamedTemporaryFile(mode='w',dir=root,delete=False) as f:
    json.dump(dict(Domain=domain,Token=token,Automatic=auto),f)
    f.flush()
    os.fchown(f.fileno(),0,grp.getgrnam('trustforge').gr_gid)
    os.fchmod(f.fileno(),0o640)
os.replace(f.name,target)
print('邮件主机 /etc/default/mailnora 需要以下摘要以及 MAILNORA_PROVISION_IP（TrustForge 来源地址）')
print('MAILNORA_PROVISION_HASH='+hashlib.sha256(token.encode()).hexdigest())
print('邮件主机生效后，在企业邮箱管理中立即同步。')
PY
