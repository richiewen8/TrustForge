#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")"
if ! python3 -I -c 'import cryptography; assert int(cryptography.__version__.split(".")[0]) >= 42'; then
    [[ ${1:-} == --install-dependencies ]] || { echo '请先离线安装 python3-cryptography >= 42'; exit 1; }
    apt-get -y install python3-cryptography
fi
test -s /etc/step-ca/config/ca.json
test -s /var/www/trustforge-ca/policy.json
install -d -m 0700 /etc/trustforge/rotation
install -d -m 0700 -o trustforge -g trustforge /var/lib/trustforge/ca
install -d -m 0750 -g trustforge /var/lib/trustforge-ca
install -d -m 0770 -g trustforge /var/lib/trustforge-ca/queue
install -m 0755 move-primary.sh /usr/local/sbin/trustforge-move-primary
install -m 0755 rotate.py /usr/local/sbin/trustforge-ca
install -d -m 0755 /etc/systemd/system/trustforge.service.d
cat >/etc/systemd/system/trustforge.service.d/ca-lifecycle.conf <<'EOF'
[Service]
ReadWritePaths=/var/lib/trustforge-ca/queue
EOF
cat >/etc/systemd/system/trustforge-ca.service <<'EOF'
[Unit]
Description=TrustForge CA lifetime and approved rotation
After=step-ca.service

[Service]
Type=oneshot
ExecStart=/usr/local/sbin/trustforge-ca tick
PrivateTmp=yes
ProtectHome=yes
UMask=0077
TimeoutStartSec=15min
EOF
cat >/etc/systemd/system/trustforge-ca.timer <<'EOF'
[Unit]
Description=Check TrustForge CA on boot and every minute
[Timer]
OnBootSec=90s
OnUnitInactiveSec=60s
AccuracySec=5s
[Install]
WantedBy=timers.target
EOF
systemctl daemon-reload
/usr/local/sbin/trustforge-ca tick
systemctl enable --now trustforge-ca.timer
systemctl restart trustforge.service
