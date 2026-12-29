#!/usr/bin/env bash
set -euo pipefail
host=mail.trustforge.internal
file=/etc/mailnora-trustforge/current/chain.pem
openssl x509 -in "$file" -noout -issuer -dates -ext subjectAltName
expected=$(openssl x509 -in "$file" -noout -fingerprint -sha256)
for port in 443 465 993; do
    echo "Checking $host:$port"
    actual=$(timeout 12 openssl s_client -connect "127.0.0.1:$port" -servername "$host" -verify_hostname "$host" -verify_return_error -CAfile /etc/ssl/certs/ca-certificates.crt </dev/null | openssl x509 -noout -fingerprint -sha256)
    [[ "$expected" == "$actual" ]] || { echo "Certificate mismatch on $port"; exit 1; }
    echo "$port OK"
    if [[ $port == 443 ]]; then /usr/local/libexec/trustforge/mailnora-tls enable; echo 'HTTPS reload and verification enabled'; fi
done
