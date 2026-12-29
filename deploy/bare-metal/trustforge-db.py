#!/usr/bin/python3 -I
"""PostgreSQL 17, local appliance only. No network listener or SQL from the portal."""
import argparse
import datetime as dt
import fcntl
import grp
import hashlib
import json
import os
from pathlib import Path
import re
import secrets
import shutil
import subprocess as sp
import tempfile
import time

ROOT = Path('/var/lib/trustforge-db')
VAULT = ROOT/'private'
SECRETS = Path('/etc/trustforge/secrets')
DBS = ('trustforge', 'keycloak', 'stepca')
PG = Path('/usr/lib/postgresql/17/bin')
STAMP = r'[0-9]{8}T[0-9]{6}Z'
UNITS = ['trustforge', 'keycloak', 'step-ca']

def pg(tool, *args, **kw):
    cmd = ['runuser', '-u', 'postgres', '--', str(PG/tool), '-h', '/var/run/postgresql', '-p', '5432']
    return sp.run(cmd+list(args), check=True, cwd='/', stderr=sp.DEVNULL,
                  timeout=kw.pop('timeout', 3600), **kw)

def sql(statement, db='postgres'):
    return pg('psql', '-XAtq', '-v', 'ON_ERROR_STOP=1', '-d', db, timeout=15,
              input=(statement+';\n').encode(), stdout=sp.PIPE).stdout.decode().strip()

def provision():
    if sql('SHOW server_version_num')[:2] != '17':
        raise SystemExit('Expected PostgreSQL 17 on local port 5432')
    if list(Path('/opt/keycloak/data/h2').glob('*.mv.db')):
        raise SystemExit('Existing Keycloak H2 installation. Offline migration required.')
    if Path('/etc/step-ca/config/ca.json').exists() and not (SECRETS/'stepca.pg').is_file():
        raise SystemExit('Existing CA detected. Do not change its database in place.')
    for db in DBS:
        if db != 'trustforge':
            key = SECRETS/(db+'.pg')
            if not key.exists():
                if sql(f"SELECT 1 FROM pg_roles WHERE rolname='{db}'") or sql(f"SELECT 1 FROM pg_database WHERE datname='{db}'"):
                    raise SystemExit('Unmanaged database or role: '+db)
                with key.open('x') as f:
                    f.write(secrets.token_hex(32))
            password = key.read_text().strip()
            if not re.fullmatch('[0-9a-f]{64}', password):
                raise SystemExit('Invalid credential for '+db)
            if not sql(f"SELECT 1 FROM pg_roles WHERE rolname='{db}'"):
                sql(f"CREATE ROLE {db} LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE PASSWORD '{password}'")
            if not sql(f"SELECT 1 FROM pg_database WHERE datname='{db}'"):
                sql(f"CREATE DATABASE {db} OWNER {db} ENCODING 'UTF8' TEMPLATE template0")
        if sql(f"SELECT pg_get_userbyid(datdba) FROM pg_database WHERE datname='{db}'") != db:
            raise SystemExit('Unexpected database owner: '+db)
        sql(f'REVOKE ALL ON DATABASE {db} FROM PUBLIC')

def save(path, value, public=False):
    with tempfile.NamedTemporaryFile(dir=path.parent, delete=False) as f:
        f.write(json.dumps(value).encode())
        if public:
            os.fchown(f.fileno(), 0, grp.getgrnam('trustforge').gr_gid)
            os.fchmod(f.fileno(), 0o640)
    os.replace(f.name, path)

def digest(path):
    with path.open('rb') as f:
        return hashlib.file_digest(f, 'sha256').hexdigest()

def restore(db, path, keep=False):
    scratch = 'tfcheck_'+secrets.token_hex(8)
    sql(f'CREATE DATABASE {scratch} OWNER {db} TEMPLATE template0')
    try:
        sql(f'REVOKE ALL ON DATABASE {scratch} FROM PUBLIC')
        with path.open('rb') as stream:
            pg('pg_restore', '-e', '--no-owner', '--no-acl', '--role='+db,
               '-d', scratch, stdin=stream, stdout=sp.DEVNULL)
        if int(sql("SELECT count(*) FROM pg_tables WHERE schemaname='public'",scratch)) == 0:
            raise ValueError('No application tables')
        if keep:
            return scratch
    except BaseException:
        sql(f'DROP DATABASE {scratch} WITH (FORCE)')
        raise
    sql(f'DROP DATABASE {scratch} WITH (FORCE)')

def snapshots():
    return sorted(p for p in VAULT.iterdir() if re.fullmatch(STAMP,p.name) and (p/'verified.json').is_file())

def backup():
    stamp = dt.datetime.now(dt.timezone.utc).strftime('%Y%m%dT%H%M%SZ')
    with tempfile.TemporaryDirectory(dir=VAULT) as tmp:
        folder = Path(tmp)
        sums = {}
        for db in DBS:
            path = folder/(db+'.dump')
            with path.open('xb') as stream:
                pg('pg_dump', '-Fc', '--role='+db, db, stdout=stream)
            restore(db,path)
            sums[db] = digest(path)
        save(folder/'verified.json',dict(time=int(time.time()),sha256=sums))
        folder.rename(VAULT/stamp)
    for old in snapshots()[:-7]:
        shutil.rmtree(old)
    print('Verified',stamp)

def recover(db,stamp):
    if not re.fullmatch(STAMP,stamp) or db not in DBS or VAULT/stamp not in snapshots():
        raise SystemExit('Invalid snapshot or database')
    path = VAULT/stamp/(db+'.dump')
    if digest(path) != json.loads((path.parent/'verified.json').read_text())['sha256'][db]:
        raise SystemExit('Checksum mismatch')
    if input(f'Type {db}@{stamp} to stop services and restore: ') != db+'@'+stamp:
        raise SystemExit('Cancelled')
    scratch = restore(db,path,True)
    old = db+'_old_'+secrets.token_hex(6)
    print('Rollback database:',old,flush=True)
    sp.run(['systemctl','stop',*UNITS],check=True)
    # Atomic rename. A new connection causes a safe failure rather than a partial swap.
    sql(f'BEGIN; ALTER DATABASE {db} RENAME TO {old}; ALTER DATABASE {scratch} RENAME TO {db}; ALTER DATABASE {old} ALLOW_CONNECTIONS false; COMMIT')
    sp.run(['systemctl','start',*UNITS],check=True)

def report():
    rows = []
    for db in DBS:
        try:
            size,used,limit,version = map(int,sql("SELECT pg_database_size(current_database()),(SELECT count(*) FROM pg_stat_activity WHERE datname=current_database()),current_setting('max_connections'),current_setting('server_version_num')",db).split('|'))
            rows.append(dict(name=db,online=True,size=size,connections=used,limit=limit,version=version))
        except (OSError,sp.SubprocessError,ValueError):
            rows.append(dict(name=db,online=False))
    history = [dict(id=p.name,verified=json.loads((p/'verified.json').read_text())['time'],
                    size=sum(f.stat().st_size for f in p.glob('*.dump'))) for p in reversed(snapshots())]
    save(ROOT/'status.json',dict(updated=int(time.time()),databases=rows,history=history,
        failed=(VAULT/'failure').exists(),free=shutil.disk_usage(ROOT).free),True)

def main():
    os.umask(0o077)
    parser=argparse.ArgumentParser()
    parser.add_argument('action',choices=['init','backup','status','list','restore'])
    parser.add_argument('args',nargs='*')
    a=parser.parse_args()
    if a.action=='status':
        return report()
    if a.action=='list':
        for p in snapshots():
            print(p.name)
        return
    with (VAULT/'lock').open('a') as lock:
        fcntl.flock(lock,fcntl.LOCK_EX|fcntl.LOCK_NB)
        if a.action=='init':
            return provision()
        if a.action=='restore':
            return recover(*a.args)
        try:
            backup()
            (VAULT/'failure').unlink(missing_ok=True)
        except BaseException:
            (VAULT/'failure').touch()
            raise
        finally:
            report()

if __name__=='__main__':
    main()
