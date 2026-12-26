#!/usr/bin/env bash
set -euo pipefail
[[ $EUID == 0 ]] || { echo 'Use sudo'; exit 1; }
[[ $# == 0 || ( $# == 1 && $1 == --managed-dns ) ]] || { echo 'Usage: install-linux.sh [--managed-dns]'; exit 1; }
cd "$(dirname "$0")"
test -x /usr/sbin/update-ca-certificates
test -x /usr/bin/openssl
read -rp 'Offline signing PEM SHA256: ' pin
[[ $pin =~ ^[0-9a-fA-F]{64}$ ]]
printf '%s  signing.pem\n' "${pin,,}" | sha256sum -c -
install -d -m 0700 /etc/trustforge-agent
if [[ -f /etc/trustforge-agent/signing.pem ]]; then
    cmp signing.pem /etc/trustforge-agent/signing.pem
fi
if [[ $PWD != /etc/trustforge-agent ]]; then
    install -m 0600 config.json signing.pem /etc/trustforge-agent/
    if [[ -f network.json ]]; then install -m 0600 network.json /etc/trustforge-agent/; fi
fi
if [[ ${1:-} == --managed-dns ]]; then
    install -m 0600 /dev/null /etc/trustforge-agent/employee.enabled
fi
install -m 0755 trustforge-agent /usr/local/sbin/trustforge-agent
cat >/etc/systemd/system/trustforge-agent.service <<'EOF'
[Unit]
Description=TrustForge signed trust updates
After=network-online.target
Wants=network-online.target
StartLimitIntervalSec=0
[Service]
Type=oneshot
ExecStart=/usr/local/sbin/trustforge-agent
Restart=on-failure
RestartSec=15min
PrivateTmp=true
ProtectHome=true
EOF
cat >/etc/systemd/system/trustforge-agent.timer <<'EOF'
[Timer]
OnBootSec=1min
OnUnitInactiveSec=6h
RandomizedDelaySec=120
[Install]
WantedBy=timers.target
EOF
cat >/etc/systemd/system/trustforge-network.service <<'EOF'
[Unit]
Description=TrustForge VPN DNS and endpoint diagnostics
After=systemd-resolved.service
[Service]
Type=oneshot
ExecStart=/usr/local/sbin/trustforge-agent network
PrivateTmp=true
ProtectHome=true
EOF
cat >/etc/systemd/system/trustforge-network.timer <<'EOF'
[Timer]
OnBootSec=10s
OnUnitActiveSec=60s
AccuracySec=3s
[Install]
WantedBy=timers.target
EOF
systemctl daemon-reload
systemctl enable --now trustforge-network.timer
systemctl enable --now trustforge-agent.timer
systemctl start trustforge-agent.service
