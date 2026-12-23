#!/usr/bin/env bash
set -euo pipefail
work=$(mktemp -d)
trap 'rm -rf -- "$work"' EXIT
sed -e "s|/etc/|$work/etc/|g;s|/usr/local/|$work/usr/local/|g" \
    -e '/^\[\[ \$EUID/d;s/-o root -g "\$group" //g' deploy/bare-metal/stalwart-tls.sh > "$work/run"
cd "$work"
mkdir -p etc/trustforge/services usr/local/libexec/trustforge bin
export PATH="$work/bin:$PATH" SSL_CERT_FILE="$work/ca.crt"
echo '{}' > etc/trustforge/actions.json
echo 'echo stalwart' > bin/ps
echo 'echo stalwart' > bin/id
echo 'echo "$1" >> calls' > bin/systemctl
echo 'test -f live' > usr/local/libexec/trustforge/check-tls
chmod +x bin/* usr/local/libexec/trustforge/check-tls
sid=aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa
host=mail.trustforge.internal
bash run install "$sid" stalwart.service stalwart "$host" 993
mv "etc/trustforge/services/$sid.json" original
bash run install "$sid" stalwart.service stalwart "$host" 993
cmp original "etc/trustforge/services/$sid.json"
bash run install "$sid" stalwart.service stalwart "$host" 993
if bash run install "$sid" stalwart.service stalwart "$host" 465; then exit 1; fi
echo '{}' > "etc/trustforge/services/$sid.json"
if bash run install "$sid" stalwart.service stalwart "$host" 993; then exit 1; fi
cp original "etc/trustforge/services/$sid.json"
bash run check "$sid"
mkdir "$sid"
ln -s "$work/$sid" etc/trustforge/tls/mail/current
openssl req -x509 -newkey ec -pkeyopt ec_paramgen_curve:P-256 -nodes -days 1 \
    -subj "/CN=$host" -addext "subjectAltName=DNS:$host" -keyout "$sid/private-key.pem" -out ca.crt
cp ca.crt "$sid/chain.pem"
cp ca.crt "$sid/certificate.pem"
bash run publish "$sid"
bash run check "$sid"
if grep -Eq 'reload|restart' calls; then exit 1; fi
if bash run enable; then exit 1; fi
touch live
bash run enable
bash run publish "$sid"
grep -qx reload-or-restart calls
openssl genrsa -out "$sid/private-key.pem" 2048 2>/dev/null
if bash run publish "$sid"; then exit 1; fi
echo 'Stalwart staging, activation, renewal and mismatched key checks passed'
