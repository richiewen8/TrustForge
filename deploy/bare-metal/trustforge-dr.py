#!/usr/bin/python3 -I
"""Fixed-purpose maintenance worker and offline recovery CLI. Never runs web-supplied commands."""
import argparse
import datetime as dt
import fcntl
import getpass
import ipaddress
import json
import os
from pathlib import Path
import re
import secrets
import shutil
import subprocess as sp
import sys
import time
from urllib import parse, request

BASE = Path('/var/lib/trustforge-dr')
KEY = Path('/etc/trustforge-dr/password')
NAS = Path('/mnt/trustforge-backup')
QUEUE = Path('/run/trustforge-dr/queue')
STATE = BASE/'status.json'
PAUSED = BASE/'paused'
PEER = KEY.parent/'replica.json'
STAGE = BASE/'private'
SERVICES = ['trustforge', 'keycloak', 'step-ca']
FILES = ['/etc/trustforge', '/var/lib/trustforge', '/etc/step-ca', '/opt/keycloak/data',
         '/etc/nginx', '/opt/trustforge/deploy', '/etc/systemd/system', '/opt/keycloak/themes',
         '/var/www/trustforge-ca', '/var/www/trustforge-portal', '/usr/local/share/ca-certificates',
         '/etc/sudoers.d', '/usr/local/sbin/trustforge-certctl', '/usr/local/libexec/trustforge']
ACTIONS = ['backup', 'verify', 'nas', 'check-nas', 'sync', 'probe', 'disable'] + [
    f'daily-{h:02}' for h in range(24)]


def require(ok, msg):
    if not ok:
        raise RuntimeError(msg)


def run(*args, timeout=1800, **kw):
    return sp.run(args, check=True, timeout=timeout, **kw)


def out(*args, **kw):
    return run(*args, stdout=sp.PIPE, text=True, **kw).stdout.strip()


def save(path, data, public=False):
    tmp = path.with_suffix('.new')
    tmp.write_text(json.dumps(data, ensure_ascii=False))
    if public:
        tmp.chmod(0o640)
        shutil.chown(tmp, group='trustforge')
    tmp.replace(path)


def now():
    return dt.datetime.now(dt.timezone.utc).isoformat(timespec='seconds')


def repo(dest, init=False):
    if dest == 'nas':
        require(NAS.is_mount() and not NAS.is_symlink(), 'NAS 未挂载')
        kind = out('findmnt', '-n', '-o', 'FSTYPE', '--mountpoint', NAS)
        require(kind in ('nfs', 'nfs4', 'cifs', 'smb3'), '仅支持 NFS 或 SMB 挂载')
        os.chdir(NAS)  # hold mount throughout the operation
        path = Path('trustforge-restic')
    else:
        path = BASE/'repository'
    require(not path.is_symlink(), '拒绝仓库软链接')
    require(KEY.is_file() and KEY.stat().st_uid == 0 and not KEY.stat().st_mode & 0o077
            and KEY.stat().st_size >= 32, '请核对恢复密钥及权限')
    cmd = ['restic', '--password-file', str(KEY), '-r', str(path)]
    pin = KEY.parent/(dest+'.id')
    if init and not (path/'config').exists():
        require(not pin.exists(), '已绑定的仓库丢失，拒绝重新初始化')
        require(not path.exists() or not any(path.iterdir()), '目标非空，禁止重新初始化')
        run(*cmd, 'init')
    info = json.loads(out(*cmd, 'cat', 'config', timeout=60))
    if init and not pin.exists():
        pin.write_text(info['id'])
    require(pin.is_file() and pin.read_text().strip() == info['id'], '备份仓库标识不匹配')
    return cmd


def resume():
    if PAUSED.exists():
        units = json.loads(PAUSED.read_text())
        require(units == SERVICES, '异常的服务清单')
        run('systemctl', 'start', *reversed(units), timeout=180)
        PAUSED.unlink()


def capture():
    # Only support the packaged all-in-one data layout. Never follow application-owned symlinks.
    for name in FILES[:5]:
        require(Path(name).is_dir() and Path(name).resolve() == Path(name), '缺少本地目录 '+name)
    databases = ['trustforge']
    if Path('/etc/trustforge/secrets/keycloak.pg').is_file():
        databases.append('keycloak')
    else:
        require(any(Path('/opt/keycloak/data/h2').glob('*.mv.db')), '未找到 Keycloak 数据库')
    ca = json.loads(Path('/etc/step-ca/config/ca.json').read_text())['db']
    if ca['type']=='postgresql':
        url=parse.urlsplit(ca['dataSource'])
        require(url.hostname=='127.0.0.1' and url.port==5432 and url.path=='/stepca','仅支持本机 stepca')
        databases.append('stepca')
    else:
        db = Path(ca['dataSource']).resolve()
        require(db.is_dir() and db.is_relative_to('/etc/step-ca') and ca['type'].startswith('badger'),
                'CA 数据库不在支持范围')
    for unit in SERVICES:
        run('systemctl', 'is-active', '--quiet', unit)
    busy = out('runuser', '-u', 'postgres', '--', 'psql', '-XAtq', '-d', 'trustforge',
               '-c', "SELECT count(*) FROM certificate_jobs WHERE finished_at IS NULL AND state <> 'Queued'",
               cwd='/', timeout=15)
    require(busy == '0', '有证书任务进行中，未停服')
    size = sum(int(out('du', '-sb', f).split()[0]) for f in FILES if Path(f).exists())
    for name in databases:
        size += int(out('runuser', '-u', 'postgres', '--', 'psql', '-XAtq', '-d', name,
                        '-c', 'SELECT pg_database_size(current_database())', cwd='/'))
    require(shutil.disk_usage(BASE).free > size*2 + 512*1024*1024, '本地暂存空间不足，未停服')
    # Short maintenance window. NAS access and encryption happen only after restart.
    save(PAUSED, SERVICES)
    try:
        run('systemctl', 'stop', *SERVICES, timeout=120)
        for name in databases:
            with (STAGE/(name+'.dump')).open('xb') as stream:
                run('runuser', '-u', 'postgres', '--', 'pg_dump', '-Fc', name,
                    stdout=stream, timeout=300, cwd='/')
            run('pg_restore', '--list', STAGE/(name+'.dump'), stdout=sp.DEVNULL)
        run('rsync', '-aHR', '--numeric-ids', *[f for f in FILES if Path(f).exists()],
            STAGE, timeout=300)
        save(STAGE/'manifest.json', {'format': 1, 'time': now(), 'database': 'trustforge','databases':databases})
    finally:
        resume()


def backup(cmd):
    STAGE.mkdir(mode=0o700)
    try:
        capture()
        run(*cmd, 'backup', '--tag', 'trustforge-v1', STAGE)
    finally:
        shutil.rmtree(STAGE)
    run(*cmd, 'check')
    return latest(cmd)


def latest(cmd):
    snapshots = json.loads(out(*cmd, 'snapshots', '--json', '--tag', 'trustforge-v1', '--latest', '1'))
    require(snapshots, '仓库尚无 TrustForge 备份')
    item = max(snapshots, key=lambda entry: dt.datetime.fromisoformat(entry['time']))
    return dict(snapshot=item['id'][:12], captured=item['time'])


def verify(cmd):
    snapshot = latest(cmd)
    run(*cmd, 'check', '--read-data', timeout=86400)
    return snapshot


def restore(cmd, snapshot, target):
    require(re.fullmatch('[0-9a-f]{8,64}', snapshot), '请明确指定快照 ID')
    require(target.is_absolute() and not target.exists() and target.parent.resolve() == target.parent
            and target.parent.stat().st_uid == 0 and not target.parent.stat().st_mode & 0o022,
            '请使用 root 专用目录下不存在的绝对路径')
    target.mkdir(mode=0o700)
    run(*cmd, 'restore', snapshot, '--verify', '--target', target)
    # Some restic versions preserve the source directory prefix.
    root = target if (target/'manifest.json').exists() else target/STAGE.relative_to('/')
    require(json.loads((root/'manifest.json').read_text())['format'] == 1, '备份格式不匹配')
    databases=json.loads((root/'manifest.json').read_text()).get('databases',['trustforge'])
    require('trustforge' in databases and set(databases)<=set(['trustforge','keycloak','stepca']), '恢复清单无效')
    for name in databases:
        run('pg_restore', '--list', root/(name+'.dump'), stdout=sp.DEVNULL)
    print('隔离恢复完成，未修改运行系统', root)


class NoRedirect(request.HTTPRedirectHandler):
    def redirect_request(self, *args, **kwargs):
        return None


def api(path, token=None, **fields):
    headers = {'Authorization': 'Bearer '+token} if token else {}
    req = request.Request('http://127.0.0.1:5380/api/'+path, parse.urlencode(fields).encode(), headers)
    with request.build_opener(request.ProxyHandler({}), NoRedirect()).open(req, timeout=10) as res:
        data = json.load(res)
    require(data['status'] == 'ok', 'Technitium 拒绝操作 '+path)
    return data.get('response', data)


def validate_peer(zone, address, key):
    for name in (zone, key):
        require(len(name) <= 253 and all(re.fullmatch('[a-z0-9][a-z0-9-]{0,62}', s)
                                        for s in name.split('.')), '非法域名或 TSIG 名称')
    ip = ipaddress.IPv4Address(address)
    require(any(ip in ipaddress.ip_network(n) for n in ('10.0.0.0/8','172.16.0.0/12','192.168.0.0/16')),
            '仅接受内网辅助机')


def secondary(zone, address, key):
    validate_peer(zone, address, key)
    password = getpass.getpass('本机 Technitium admin 密码: ')
    token = api('user/login', user='admin', **{'pass': password})['token']
    try:
        zones = api('zones/list', token)['zones']
        match = next((z for z in zones if z['name'].lower() == zone), None)
        if match:
            require(match['type'] == 'Secondary', '同名区域不是辅助区，拒绝覆盖')
            print('已有辅助区，保留原配置，按原配置重新传送')
            api('zones/resync', token, zone=zone)
        else:
            require(key in api('settings/getTsigKeyNames', token)['tsigKeyNames'],
                    '缺少辅助区 TSIG 密钥')
            api('zones/create', token, zone=zone, type='Secondary', zoneTransferProtocol='Tcp',
                primaryNameServerAddresses=address, tsigKeyName=key)
    finally:
        api('user/logout', token)


def sync(zone, address, key):
    password = Path('/etc/trustforge/secrets/dns-admin-password').read_text().strip()
    token = api('user/login', user='admin', **{'pass': password})['token']
    try:
        require(not api('settings/get', token).get('zoneTransferAllowedNetworks'),
                '全局传送白名单会绕过区域策略，请先人工核对')
        opt = api('zones/options/get', token, zone=zone, includeAvailableTsigKeyNames='true')
        require(opt['type'] == 'Primary' and not opt.get('catalog') and key in opt['availableTsigKeyNames'],
                '请核对独立主区和 TSIG 密钥名')
        require((opt['zoneTransfer'] in ('Deny','AllowOnlyZoneNameServers') and
                 opt.get('zoneTransferTsigKeyNames', []) in ([], [key]) and not opt.get('zoneTransferNetworkACL')) or
                (opt['zoneTransfer'] == 'UseSpecifiedNetworkACL' and
                 opt.get('zoneTransferNetworkACL') in ([address], [address+'/32']) and
                 opt.get('zoneTransferTsigKeyNames') == [key]), '已有传送策略，请人工核对')
        require(opt['notify'] in ('None','ZoneNameServers') or
                (opt['notify'] == 'BothZoneAndSpecifiedNameServers' and
                 opt.get('notifyNameServers') == [address]), '已有通知策略，请人工核对')
        if not opt.get('zoneTransferTsigKeyNames'):
            api('zones/options/set', token, zone=zone, zoneTransferTsigKeyNames=key)
        api('zones/options/set', token, zone=zone, zoneTransfer='UseSpecifiedNetworkACL',
            zoneTransferNetworkACL=address, zoneTransferTsigKeyNames=key,
            notify='BothZoneAndSpecifiedNameServers', notifyNameServers=address)
    finally:
        api('user/logout', token)


def serial(addr, zone):
    text = out('dig', '@'+addr, zone+'.', 'SOA', '+norecurse', '+time=2', '+tries=1',
               '+noall', '+comments', '+answer', timeout=6)
    require(re.search(r'flags: [^;]*\baa\b', text), '未收到权威应答')
    for line in text.splitlines():
        fields = line.split()
        if len(fields) >= 11 and fields[0].lower() == zone+'.' and fields[3] == 'SOA':
            return int(fields[6])
    raise RuntimeError('缺少 SOA 记录')


def worker():
    state = json.loads(STATE.read_text()) if STATE.exists() else {}
    peer = json.loads(PEER.read_text()) if PEER.exists() else None
    if peer != state.get('peer'):
        state.update(peer=peer, probeTime=0)
        state.pop('dns', None)
        save(STATE, state, True)
    today = dt.datetime.now()
    age = None
    action = next((a for a in ACTIONS if (QUEUE/a).is_file() and not (QUEUE/a).is_symlink()), None)
    if action:
        age = time.time() - (QUEUE/action).lstat().st_mtime
        (QUEUE/action).unlink()
    elif state.get('hour') == today.hour and state.get('lastDay') != str(today.date()):
        action = 'nas'
        state['lastDay'] = str(today.date())
    elif PEER.exists() and time.time()-state.get('probeTime', 0) >= 300:
        action = 'probe'
    if not action:
        return
    event = dict(action=action, started=now(), result='运行中')
    state['current'] = event
    save(STATE, state, True)
    try:
        if action in ('backup','nas') and age is not None:
            require(0 <= age < 180, '备份请求已过期，未停服')
        if action.startswith('daily-'):
            repo('nas')
            state['hour'] = int(action[-2:])
        elif action == 'disable':
            state.pop('hour', None)
        elif action in ('sync','probe'):
            state['probeTime'] = time.time()
            peer = state.get('peer')
            require(peer, '请先通过 CLI 绑定辅助机')
            if action == 'sync':
                sync(**peer)
            event['primary'] = serial('127.0.0.1', peer['zone'])
            event['secondary'] = serial(peer['address'], peer['zone'])
            require(event['primary'] == event['secondary'], 'SOA 序列号不同，等待同步或检查传送日志')
        else:
            dest = 'nas' if action in ('nas','check-nas') else 'local'
            cmd = repo(dest)
            if action in ('backup','nas'):
                event.update(backup(cmd))
                state.setdefault('lastSuccess', {})[action] = now()
            else:
                event.update(verify(cmd))
        event['result'] = '成功'
    except Exception as exc:
        event['result'] = str(exc) if isinstance(exc, RuntimeError) else '失败，请检查 systemd 日志'
        raise
    finally:
        event['finished'] = now()
        state[action] = event
        if action in ('sync','probe'):
            state['dns'] = event
        save(STATE, state, True)


def main():
    os.umask(0o077)
    require(os.geteuid() == 0, '需要 root')
    parser = argparse.ArgumentParser()
    parser.add_argument('action', choices=['init','list','restore','verify','backup','worker','resume','peer','secondary'])
    parser.add_argument('args', nargs='*')
    parser.add_argument('--nas', action='store_true')
    a = parser.parse_args()
    if a.action in ('peer','secondary'):
        if len(a.args) != 3:
            parser.error('需要 zone address tsig-key-name')
        if a.action == 'secondary':
            return secondary(*a.args)
        validate_peer(*a.args)
        return save(PEER, dict(zip(('zone','address','key'), a.args)))
    if a.action == 'restore' and len(a.args) != 2:
        parser.error('需要 snapshot-id /absolute/empty-target')
    BASE.mkdir(mode=0o750, exist_ok=True)
    with (BASE/'lock').open('a') as lock:
        fcntl.flock(lock, fcntl.LOCK_EX | fcntl.LOCK_NB)
        if a.action == 'resume':
            return resume()
        if a.action == 'worker':
            resume()
            return worker()
        if a.action == 'init' and not a.nas and not KEY.exists():
            require(not (BASE/'repository').exists(), '缺少原始密钥')
            KEY.write_text(secrets.token_hex(32)+'\n')
        cmd = repo('nas' if a.nas else 'local', a.action == 'init')
        if a.action == 'list':
            run(*cmd, 'snapshots', '--tag', 'trustforge-v1')
        elif a.action == 'restore':
            restore(cmd, a.args[0], Path(a.args[1]))
        elif a.action == 'verify':
            print(verify(cmd))
        elif a.action == 'backup':
            print(backup(cmd))


if __name__ == '__main__':
    main()
