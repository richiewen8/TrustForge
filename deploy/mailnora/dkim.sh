#!/usr/bin/env bash
# Provision only the DNS side. The operator enters the generated secret into Mailnora locally.
set -euo pipefail
[[ $EUID == 0 ]] || { echo 'Run with sudo' >&2; exit 1; }
umask 077
exec 9>/run/trustforge-dkim.lock
flock -n 9
python3 -I - "$@" <<'PY'
import grp, ipaddress, json, os, pathlib, secrets, base64, sys, tempfile, socket
root=pathlib.Path('/etc/trustforge')
p=root/'mail-dkim.json'
domain=json.loads((root/'mailnora.json').read_text())['Domain']
args=sys.argv[1:]
cfg=json.loads(p.read_bytes()) if p.exists() else None
if cfg and cfg['Domain']!=domain:
    sys.exit('Domain changed. Review old DNS policy before pairing.')
if len(args)==2 and args[0]=='enable':
    ip=ipaddress.IPv4Address(args[1])
    if ip.is_loopback or ip.is_multicast or ip.is_unspecified or str(ip) not in socket.gethostbyname_ex('mail.'+domain+'.')[2]:
        sys.exit('Provide the IPv4 address of mail.'+domain)
    if cfg and cfg['Address']!=str(ip):
        sys.exit('Source changed. Disable and review previous policy first.')
    if not cfg:
        cfg=dict(Domain=domain,Address=str(ip),Secret=base64.b64encode(secrets.token_bytes(32)).decode('ascii'))
    cfg['Enabled']=True
elif args==['disable'] and cfg:
    cfg['Enabled']=False
elif args==['show'] and cfg and cfg['Enabled']:
    with open('/dev/tty','w') as tty:
        print('Key name: tf-dkim.'+domain+'   HMAC-SHA256\nSecret: '+cfg['Secret'],file=tty)
    sys.exit()
else:
    sys.exit('Usage: enable MAIL_IPV4 | show | disable')
with tempfile.NamedTemporaryFile(dir=root,delete=False) as f:
    f.write(json.dumps(cfg).encode())
    os.fchown(f.fileno(),0,grp.getgrnam('trustforge').gr_gid)
    os.fchmod(f.fileno(),0o640)
os.replace(f.name,p)
print('Requested DNS pairing:',cfg['Enabled'],'for',domain,'from',cfg['Address'])
print('Check the TSIG row after the next scan. Resolve conflicts before proceeding.')
PY
