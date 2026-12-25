#!/usr/bin/python3 -I
"""Local, root-only maintenance of TrustForge's bundled Keycloak."""
import argparse
import fcntl
import getpass
import os
from pathlib import Path
import re
import runpy
import secrets
import subprocess
import sys
from urllib.error import HTTPError

identity = runpy.run_path(str(Path(__file__).resolve().with_name('setup-identity.py')))
Keycloak = identity['Keycloak']
read_env = identity['read_env']
atomic = identity['atomic']
root = Path('/etc/trustforge')
credentials = root/'secrets/oidc-credentials.env'
environment = root/'keycloak.env'
secret_key = 'TF_KC_PROVISIONER_SECRET'
username_key = 'KC_BOOTSTRAP_ADMIN_USERNAME'
password_key = 'KC_BOOTSTRAP_ADMIN_PASSWORD'
roles = {'manage-clients', 'manage-users', 'manage-realm'}
client = 'tf-provisioner'


def require(ok, message):
    if not ok:
        raise SystemExit(message)


def write_env(path, values):
    require(not path.is_symlink() and path.stat().st_uid == 0, '配置文件必须由 root 持有。')
    atomic(path, ''.join(f'{k}={v}\n' for k, v in values.items()))


def user(kc, name):
    require(re.fullmatch('[a-z0-9][a-z0-9._-]{0,63}', name), '请使用小写字母、数字、点、横线或下划线。')
    found = kc.call('users?exact=true&username='+name)
    if not found:
        return None
    require(len(found) == 1 and found[0]['username'] == name, '无法唯一识别账号。')
    return kc.call('users/'+found[0]['id'])


def check_service(port, values):
    require(values.get(secret_key), '尚未创建维护账号，请运行 prepare。')
    api = Keycloak(port, {secret_key: values[secret_key]})
    for path in ('users?max=1', 'clients?max=1', 'authentication/flows', 'roles/Auditor'):
        api.call(path)
    found = api.call('clients?clientId='+client)
    require(len(found)==1, '维护客户端不唯一。')
    cid = found[0]['id']
    validate_client(api.call('clients/'+cid))
    uid = api.call('clients/'+cid+'/service-account-user')['id']
    mgmt = api.call('clients?clientId=realm-management')[0]['id']
    assigned = api.call(f'users/{uid}/role-mappings/clients/{mgmt}')
    require({r['name'] for r in assigned} == roles, '维护账号授权不符合预期。')
    print('PASS  tf-provisioner 已验证，仅用于 trustforge-dev 维护。')


def validate_client(obj):
    require(obj['clientId']==client and obj.get('attributes',{}).get('trustforge.provisioner')=='v1'
            and obj.get('enabled') and obj.get('protocol')=='openid-connect'
            and obj.get('serviceAccountsEnabled') and not any(obj.get(k) for k in
            ('publicClient','standardFlowEnabled','directAccessGrantsEnabled','implicitFlowEnabled')),
            '维护客户端配置异常，停止授权。')


def provision(port, values):
    if secret_key in values:
        check_service(port, values)
        return
    api = Keycloak(port, values)
    found = api.call('clients?clientId='+client)
    if 'TF_KC_PROVISIONER_ID' not in values:
        require(not found, '发现未登记的同名客户端，拒绝接管。')
        values['TF_KC_PROVISIONER_ID'] = secrets.token_hex(16)
        write_env(credentials, values)
    if not found:
        api.call('clients', dict(clientId=client, enabled=True, protocol='openid-connect',
            publicClient=False, serviceAccountsEnabled=True, standardFlowEnabled=False,
            directAccessGrantsEnabled=False, implicitFlowEnabled=False, fullScopeAllowed=True,
            attributes={'trustforge.provisioner':'v1','trustforge.installation':values['TF_KC_PROVISIONER_ID']},
            protocolMappers=[dict(name='realm management', protocol='openid-connect',
                protocolMapper='oidc-usermodel-client-role-mapper', config={
                    'usermodel.clientRoleMapping.clientId':'realm-management',
                    'claim.name':'resource_access.realm-management.roles','jsonType.label':'String',
                    'multivalued':'true','access.token.claim':'true','id.token.claim':'false'})]))
        found = api.call('clients?clientId='+client)
    require(len(found)==1, '维护客户端不唯一。')
    path = 'clients/'+found[0]['id']
    obj = api.call(path)
    validate_client(obj)
    require(obj['attributes'].get('trustforge.installation')==values['TF_KC_PROVISIONER_ID'],
            '同名客户端不属于本次安装。')
    scope = next((s for s in api.call('client-scopes') if s['name']=='kc-admin-api'), None)
    require(scope, '请先完成控制台用户初始化。')
    api.call(path+'/default-client-scopes/'+scope['id'], method='PUT')
    uid = api.call(path+'/service-account-user')['id']
    mgmt = api.call('clients?clientId=realm-management')[0]['id']
    grant = f'users/{uid}/role-mappings/clients/{mgmt}'
    existing = {r['name'] for r in api.call(grant)}
    require(existing <= roles, '维护客户端存在额外授权，停止迁移。')
    if roles-existing:
        api.call(grant, [api.call(f'clients/{mgmt}/roles/{r}') for r in sorted(roles-existing)])
    values[secret_key] = api.call(path+'/client-secret')['value']
    check_service(port, values)
    write_env(credentials, values)


def password():
    value = getpass.getpass('新密码（至少 16 位）: ')
    require(len(value)>=16 and value==getpass.getpass('重复新密码: '), '密码过短或两次输入不一致。')
    return value


def prepare(port, values, interactive):
    provision(port, values)
    if username_key not in values:
        print('已移除安装凭据。')
        return
    master = Keycloak(port, {k:values[k] for k in (username_key,password_key)}, 'master')
    old = user(master,values[username_key])
    require(old and old.get('attributes',{}).get('is_temporary_admin')==['true'],
            '原账号未标记为临时管理员，请人工核实，拒绝自动替换。')
    if not interactive:
        print('待完成管理员迁移，请在服务器终端运行 sudo trustforge-identity prepare')
        return
    if 'TF_KC_PENDING_ADMIN' not in values:
        name = input('永久 Keycloak 管理员用户名（回车稍后配置）: ').strip()
        if not name:
            print('尚未完成，请稍后运行 sudo trustforge-identity prepare')
            return
        pwd = password()
        # Refresh the short-lived token after the interactive password prompt.
        master = Keycloak(port, {k:values[k] for k in (username_key,password_key)}, 'master')
        require(not user(master,name), '账号已存在，拒绝覆盖。请选择新名称。')
        uid = master.call('users', dict(username=name, enabled=True, requiredActions=['CONFIGURE_TOTP'],
            credentials=[dict(type='password',value=pwd,temporary=False)]))
        values.update(TF_KC_PENDING_ADMIN=name, TF_KC_PENDING_ID=uid)
        write_env(credentials, values)
    account = user(master,values['TF_KC_PENDING_ADMIN'])
    require(account and account['id']==values['TF_KC_PENDING_ID'], '待迁移账号 ID 不匹配。')
    path = 'users/'+account['id']+'/role-mappings/realm'
    if not any(r['name']=='admin' for r in master.call(path)):
        master.call(path, [master.call('roles/admin')])
    print('请用',account['username'],'登录 /admin/master/console/，绑定动态验证码后运行 sudo trustforge-identity finalize')


def verified(port, name):
    auth = {username_key:name, password_key:getpass.getpass('永久管理员密码: '),
            'totp':getpass.getpass('新的动态验证码: ')}
    require(auth['totp'].isdigit(), '需要动态验证码。')
    master = Keycloak(port, auth, 'master')
    account = user(master,name)
    require(account and account.get('enabled') and account.get('totp')
            and not account.get('attributes',{}).get('is_temporary_admin')
            and not account.get('requiredActions'), '未完成永久管理员 MFA 设置。')
    path = 'users/'+account['id']
    require(any(r['name']=='admin' for r in master.call(path+'/role-mappings/realm')),
            '未验证 master 管理员角色。')
    require(any('security-admin-console' in s.get('clients',{}).values()
                for s in master.call(path+'/sessions')), '请先完成浏览器登录并保持管理控制台打开。')
    return master, account


def remove_temporary(master, name):
    old = user(master,name)
    if old:
        require(old.get('attributes',{}).get('is_temporary_admin')==['true'],
                '此账号不是 Keycloak 临时管理员，拒绝删除。')
        master.call('users/'+old['id'], method='DELETE')
        require(not user(master,name), '临时账号仍存在。')


def finalize(port, values):
    check_service(port, values)
    require('TF_KC_PENDING_ADMIN' in values, '没有待确认账号。')
    master, account = verified(port, values['TF_KC_PENDING_ADMIN'])
    require(account['id']==values['TF_KC_PENDING_ID'], '账号 ID 不匹配。')
    settings = read_env(environment)
    require(settings.get(username_key,values[username_key])==values[username_key], '临时管理员配置不一致。')
    remove_temporary(master, values[username_key])
    for key in (username_key,password_key):
        settings.pop(key,None)
        values.pop(key,None)
    write_env(environment, settings)
    subprocess.run(['systemctl','restart','keycloak.service'],check=True)
    for key in ('TF_KC_PENDING_ADMIN','TF_KC_PENDING_ID'):
        values.pop(key)
    write_env(credentials, values)
    print('临时管理员已移除，Keycloak 正在重启。就绪后运行 sudo trustforge-identity status。')


def recover():
    require(input('将短暂停止本机单节点 Keycloak，确认已备份并输入 RECOVER: ')=='RECOVER','已取消。')
    name = 'tf-recovery-'+secrets.token_hex(6)
    pwd = password()
    print('应急账号',name,flush=True)
    subprocess.run(['systemctl','stop','keycloak.service'],check=True)
    try:
        subprocess.run(['/opt/keycloak/bin/kc.sh','bootstrap-admin','user','--username',name,
                        '--password:env','TF_RECOVERY_PASSWORD','--no-prompt'],
                       cwd='/opt/keycloak',user='keycloak',group='keycloak',extra_groups=[],
                       env={'PATH':'/usr/bin:/bin','HOME':'/opt/keycloak','TF_RECOVERY_PASSWORD':pwd},
                       check=True)
    finally:
        subprocess.run(['systemctl','start','keycloak.service'],check=True)
    print('恢复永久账号及 OTP 后运行 sudo trustforge-identity cleanup',name)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('command', choices=['prepare','finalize','status','recover','cleanup'])
    parser.add_argument('temporary',nargs='?')
    args = parser.parse_args()
    require(os.geteuid()==0,'请使用 sudo。')
    os.umask(0o077)
    lock = open('/run/trustforge-identity.lock','a')
    fcntl.flock(lock,fcntl.LOCK_EX|fcntl.LOCK_NB)
    terminal = sys.stdin.isatty()
    require(terminal or args.command in ('prepare','status'), '请在交互终端执行。')
    if args.command=='recover':
        return recover()
    port = int(read_env(environment)['KC_HTTP_PORT'])
    if args.command=='cleanup':
        require(re.fullmatch('tf-recovery-[a-f0-9]{12}',args.temporary or ''),'请指定应急账号。')
        master,_ = verified(port,input('永久管理员用户名: ').strip())
        return remove_temporary(master,args.temporary)
    values = read_env(credentials)
    if args.command=='prepare':
        prepare(port,values,terminal)
    elif args.command=='finalize':
        finalize(port,values)
    else:
        check_service(port,values)
        if username_key in values:
            raise SystemExit('待迁移，请执行 sudo trustforge-identity '+('finalize' if 'TF_KC_PENDING_ID' in values else 'prepare'))
        print('本地安装凭据已清理。')


if __name__=='__main__':
    try:
        main()
    except HTTPError as exc:
        sys.exit(f'Keycloak HTTP {exc.code}，请核对账号、验证码及服务授权。')
    except (OSError, KeyError, ValueError, subprocess.CalledProcessError, EOFError) as exc:
        sys.exit('操作未完成，请检查本地配置及服务状态。'+type(exc).__name__)
