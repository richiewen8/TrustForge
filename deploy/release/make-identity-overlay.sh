#!/usr/bin/env bash
# Run after dotnet build TrustForge.Api/TrustForge.Api.csproj -c Release.
set -euo pipefail
cd "$(dirname "$0")/../.."
stage=$(mktemp -d)
trap 'rm -rf -- "$stage"' EXIT
mkdir -p "$stage/keycloak" artifacts
bin=TrustForge.Api/bin/Release/net10.0
install -m 644 "$bin/TrustForge.dll" "$bin/TrustForge.Persistence.dll" IDENTITY.md deploy/CONSOLE.md "$stage/"
install -m 644 TrustForge.Api/keycloak/trustforge-web.json "$stage/keycloak/"
install -m 755 deploy/upgrade-{console,identity}.sh deploy/bare-metal/{common.sh,setup-identity.py,connect-dns-sso.py} "$stage/"
out="$PWD/artifacts/trustforge-identity-0.1.1.tar.gz"
(
    cd "$stage"
    for f in *.sh; do bash -n "$f"; done
    for f in *.py; do python3 -c 'import sys; compile(open(sys.argv[1]).read(),sys.argv[1],"exec")' "$f"; done
    sha256sum *.md *.dll *.sh *.py keycloak/*.json > SHA256SUMS
    tar -czf "$out" .
)
mkdir "$stage/test"
tar -xzf "$out" -C "$stage/test"
(cd "$stage/test" && sha256sum --check --quiet SHA256SUMS)
sha256sum "$out"
