#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")"
umask 077
ip=192.168.77.15
read -rp 'Mailnora ED25519 fingerprint (SHA256:...): ' fp
[[ $fp =~ ^SHA256:[A-Za-z0-9+/]{43}$ ]]
ip -4 -o address | grep -F '192.168.77.11/' >/dev/null
(cd ../.. && sha256sum --quiet -c SHA256SUMS)
tmp=$(mktemp -d)
trap 'rm -f "$tmp/host.fp" "$tmp/hosts" "$tmp/mail.pub" "$tmp/root.crt" "$tmp/root.sha256" "$tmp/mailnora-target-77.tar.gz"; rmdir "$tmp"' EXIT
ssh-keyscan -T 6 -t ed25519 "$ip" > "$tmp/hosts"
[[ $(ssh-keygen -lf "$tmp/hosts" | awk '{print $2}') == "$fp" ]] || { echo 'SSH fingerprint mismatch'; exit 1; }
sudo -v
# shellcheck disable=SC2024 # The invoking user owns the temporary directory.
sudo openssl x509 -in /etc/trustforge/secrets/root_ca.crt -outform PEM > "$tmp/root.crt"
pin=$(sudo trustforge-ca status | python3 -c 'import json,sys;print(json.load(sys.stdin)["current"])')
[[ $(openssl x509 -in "$tmp/root.crt" -outform DER | sha256sum | cut -d' ' -f1) == "$pin" ]] || { echo 'Active root mismatch'; exit 1; }
echo "$pin" > "$tmp/root.sha256"
echo "Root CA SHA256: $pin"
sudo install -d -m 700 -o trustforge -g trustforge /var/lib/trustforge/enrollment
# shellcheck disable=SC2024 # Only the public key is returned to the invoking user.
sudo -u trustforge bash <<'KEY' > "$tmp/mail.pub"
set -euo pipefail
umask 077
cd /var/lib/trustforge/enrollment
tmp=$(mktemp -d)
trap 'rm -f "$tmp/key" "$tmp/key.pub"; rmdir "$tmp"' EXIT
if [[ ! -e mailnora-77.json ]]; then
 ssh-keygen -q -t rsa -b 3072 -m PEM -N '' -f "$tmp/key"
 python3 - "$tmp/key" <<'PY'
import sys,json,pathlib
with open("mailnora-77.json","x") as out:
    json.dump(dict(username="trustforge-deployer",privateKeyPem=pathlib.Path(sys.argv[1]).read_text()),out)
PY
fi
python3 -c 'import json; d=json.load(open("mailnora-77.json")); assert d["username"]=="trustforge-deployer"; print(d["privateKeyPem"])' > "$tmp/key"
printf 'restrict,from="192.168.77.11" '
ssh-keygen -y -P '' -f "$tmp/key"
KEY
echo "$fp" > "$tmp/host.fp"
tar czf "$tmp/mailnora-target-77.tar.gz" mailnora-tls.sh setup-mail.sh verify-mail.sh connect.sh -C "$PWD/../bare-metal" install-target-helper.sh -C "$PWD/../../remote-helper" trustforge-certctl -C "$tmp" host.fp mail.pub root.crt root.sha256
scp -o "UserKnownHostsFile=$tmp/hosts" -o GlobalKnownHostsFile=/dev/null -o StrictHostKeyChecking=yes -o HostKeyAlgorithms=ssh-ed25519 \
 "$tmp/mailnora-target-77.tar.gz" "venti@$ip:~/"
sha256sum "$tmp/mailnora-target-77.tar.gz" | awk '{print $1"  mailnora-target-77.tar.gz"}'
echo 'Mailnora deployment files transferred'
