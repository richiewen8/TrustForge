#!/usr/bin/env bash
set -euo pipefail
[[ $EUID == 0 ]] || { echo 'Use sudo'; exit 1; }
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
install -m 0600 config.json signing.pem /etc/trustforge-agent/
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
systemctl daemon-reload
systemctl enable --now trustforge-agent.timer
systemctl start trustforge-agent.service
