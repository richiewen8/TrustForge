#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/../.."
stage=$(mktemp -d)
trap 'rm -rf -- "$stage"' EXIT
bin=TrustForge.Api/bin/Release/net10.0
install -m 0644 "$bin/TrustForge.dll" "$bin/TrustForge.Persistence.dll" deploy/CONSOLE.md "$stage/"
install -m 0755 deploy/upgrade-{health,console}.sh deploy/bare-metal/{common,redirect-console,recover-login-tls}.sh \
    deploy/bare-metal/{setup-identity,enroll-server}.py "$stage/"
mkdir -p artifacts
out="$PWD/artifacts/trustforge-health-0.1.1.tar.gz"
(
    cd "$stage"
    for f in *.sh; do bash -n "$f"; done
    sha256sum -- *.md *.sh *.py *.dll > SHA256SUMS
    tar -czf "$out" .
)
mkdir "$stage/unpacked"
tar -xzf "$out" -C "$stage/unpacked"
(cd "$stage/unpacked" && sha256sum -c --quiet SHA256SUMS)
sha256sum "$out"
