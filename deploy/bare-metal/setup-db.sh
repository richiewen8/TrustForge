#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")"
if [[ ${1:-} == init ]]; then
    install -d -m 0750 -o root -g trustforge /var/lib/trustforge-db
    install -d -m 0700 /var/lib/trustforge-db/private
    install -m 0700 trustforge-db.py /usr/local/sbin/trustforge-db
    exec /usr/local/sbin/trustforge-db init
fi
[[ ${1:-} == enable ]]
for task in status backup; do
    if [[ $task == status ]]; then
        schedule=$'OnBootSec=45s\nOnUnitActiveSec=1min'
    else
        schedule=$'OnCalendar=*-*-* 02:15:00\nPersistent=true'
    fi
    cat >"/etc/systemd/system/trustforge-db-$task.service" <<EOF
[Unit]
Description=TrustForge PostgreSQL $task
After=postgresql@17-main.service
[Service]
Type=oneshot
UMask=0077
ExecStart=/usr/local/sbin/trustforge-db $task
PrivateTmp=true
ProtectHome=true
EOF
    cat >"/etc/systemd/system/trustforge-db-$task.timer" <<EOF
[Unit]
Description=TrustForge PostgreSQL $task schedule
[Timer]
$schedule
AccuracySec=5s
[Install]
WantedBy=timers.target
EOF
done
systemctl daemon-reload
systemctl start trustforge-db-backup.service
systemctl enable --now trustforge-db-{status,backup}.timer
