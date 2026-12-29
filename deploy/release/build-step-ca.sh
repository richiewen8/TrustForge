#!/usr/bin/env bash
set -euo pipefail
out=$(realpath "$1")
work=$(mktemp -d)
trap 'rm -rf -- "$work"' EXIT
revision=6e8ec61405239cf3f37b2bbf260a587b7d2e4e31
git clone --quiet --depth 1 --branch v0.30.2 https://github.com/smallstep/certificates.git "$work/src"
[[ $(git -C "$work/src" rev-parse HEAD) == "$revision" ]]
python3 -c '
import pathlib, sys
p = pathlib.Path(sys.argv[1]) / "acme/db/nosql/order.go"
text = p.read_text(encoding="utf-8")
if text.count("_new = nil") != 1 or text.count("_old = nil") != 1:
    sys.exit("unexpected acme/db/nosql/order.go layout; cannot safely apply orderIDs fix")
text = text.replace("_new = nil", "_new = pendOids", 1)
text = text.replace("_old = nil", "if oldOids == nil { _old = nil }", 1)
p.write_text(text, encoding="utf-8")
' "$work/src"

cd "$work/src"
CGO_ENABLED=0 GOOS=linux GOARCH=amd64 go build -mod=readonly -buildvcs=false -trimpath \
    -ldflags="-s -w -X main.Version=0.30.2-trustforge" -o "$out/step-ca" ./cmd/step-ca
go mod verify
"$out/step-ca" --version | grep -F '0.30.2-trustforge'
install -m 0644 LICENSE "$out/step-ca.LICENSE"
cd "$out"
sha256sum step-ca >step-ca.sha256
