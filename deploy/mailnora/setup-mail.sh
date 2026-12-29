#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")"
[[ $EUID == 0 ]]
read -rp 'TrustForge service ID: ' sid
sid=$(echo "$sid" | tr -d '-')
[[ $sid =~ ^[0-9a-f]{32}$ ]] || { echo 'Invalid service ID'; exit 1; }
systemctl is-active --quiet mailnora.service
[[ $(ssh-keygen -lf /etc/ssh/ssh_host_ed25519_key.pub | awk '{print $2}') == "$(cat host.fp)" ]]
[[ $(grep -c 'BEGIN CERTIFICATE' root.crt) == 1 ]]
pin=$(openssl x509 -in root.crt -outform DER | sha256sum | cut -d' ' -f1)
[[ $pin == "$(cat root.sha256)" ]]
echo "Root CA SHA256: $pin"
read -rp 'Compare with TrustForge. Type YES to trust: ' agree
[[ $agree == YES ]]
openssl verify -CAfile root.crt root.crt
target=/usr/local/share/ca-certificates/trustforge-root-ca.crt
if [[ -e $target ]]; then cmp root.crt "$target"; else install -m 644 root.crt "$target"; fi
update-ca-certificates
openssl verify -CAfile /etc/ssl/certs/ca-certificates.crt root.crt
bash install-target-helper.sh --offline --helper-path "$PWD/trustforge-certctl" --authorized-key-file "$PWD/mail.pub" \
 --reload-action-id mailnora-preflight --reload-cmd "/usr/bin/systemctl is-active mailnora.service"
bash mailnora-tls.sh install "$sid" mailnora.service mailnora mail.trustforge.internal 443
printf '{"operation":"validate","serviceId":"%s"}\n' "$sid" | /usr/local/sbin/trustforge-certctl
