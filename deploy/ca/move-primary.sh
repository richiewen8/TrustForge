#!/usr/bin/env bash
# Local recovery for the five platform records when browser login is unavailable.
set -euo pipefail
[[ $EUID == 0 && $# == 2 ]] || { echo 'sudo trustforge-move-primary OLD_IPV4 NEW_IPV4'; exit 1; }
python3 -I - "$1" "$2" <<'PY'
import ipaddress,sys
for arg in sys.argv[1:]:
    ip=ipaddress.IPv4Address(arg)
    if not any(ip in ipaddress.ip_network(n) for n in ('10.0.0.0/8','172.16.0.0/12','192.168.0.0/16')):
        sys.exit('Private IPv4 required')
PY
app=/opt/trustforge/app/current
systemd-run --quiet --wait --pipe --collect --uid=trustforge \
    --property=EnvironmentFile=/etc/trustforge/trustforge.env --working-directory="$app" \
    /opt/dotnet/dotnet "$app/TrustForge.dll" --move-primary "$1" "$2"
echo 'Check portal login, then repeat the migration in the console to sync endpoint policy. Review VPN DNS and Nginx management CIDR.'
