#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")"
if ! command -v restic >/dev/null || ! command -v dig >/dev/null || ! command -v rsync >/dev/null; then
    if [[ ${1:-} != --install-dependencies ]]; then
        echo '请先从内网软件源或离线介质安装 restic rsync dnsutils'
        exit 1
    fi
    DEBIAN_FRONTEND=noninteractive apt-get install -y --no-install-recommends restic rsync dnsutils
fi
install -d -m 0700 /etc/trustforge-dr
install -d -m 0750 -g trustforge /var/lib/trustforge-dr
install -m 0755 trustforge-dr.py /usr/local/sbin/trustforge-dr
cat >/etc/tmpfiles.d/trustforge-dr.conf <<'EOF'
d /run/trustforge-dr 0750 root trustforge -
d /run/trustforge-dr/queue 0730 root trustforge -
EOF
systemd-tmpfiles --create /etc/tmpfiles.d/trustforge-dr.conf
mkdir -p /etc/systemd/system/trustforge.service.d
cat >/etc/systemd/system/trustforge.service.d/backup.conf.tmp <<'EOF'
[Service]
ReadWritePaths=/run/trustforge-dr/queue
EOF
mv /etc/systemd/system/trustforge.service.d/backup.conf{.tmp,}
cat >/etc/systemd/system/trustforge-dr.service <<'EOF'
[Unit]
Description=TrustForge disaster recovery worker
After=systemd-tmpfiles-setup.service

[Service]
Type=oneshot
UMask=0077
ExecStart=/usr/local/sbin/trustforge-dr worker
ExecStopPost=/usr/local/sbin/trustforge-dr resume
TimeoutStartSec=25h
TimeoutStopSec=4min
PrivateTmp=true
ProtectHome=true
Nice=10
EOF
cat >/etc/systemd/system/trustforge-dr.timer <<'EOF'
[Unit]
Description=TrustForge maintenance queue

[Timer]
OnBootSec=60s
OnUnitInactiveSec=30s
AccuracySec=5s

[Install]
WantedBy=timers.target
EOF
/usr/local/sbin/trustforge-dr init
systemctl daemon-reload
systemctl enable --now trustforge-dr.timer
echo '请将 /etc/trustforge-dr 单独加密托管。新装默认关闭定时停服备份，升级保留原有计划。'
