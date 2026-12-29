#!/usr/bin/env bash
# Supplemental installer for the published 0.4.0 build. Preserve application provenance.
set -euo pipefail
cd "$(dirname "$0")/../.."
out=$(realpath "${1:?directory with verified original release and checksum}")
revision=${2:?installer git revision}
[[ $revision =~ ^[0-9a-f]{40}$ ]]
base=trustforge-0.4.0-linux
deb=trustforge-0.4.0-debian-13-amd64.tar.gz
work=$(mktemp -d)
trap 'rm -rf -- "${work:?}"' EXIT
(cd "$out" && sha256sum -c "$base.tar.gz.sha256")
bash deploy/bare-metal/install.sh --validate-package "$out/$base.tar.gz"
tar -C "$work" -xzf "$out/$base.tar.gz"
p="$work/$base"
install -m755 deploy/bare-metal/{common,install}.sh "$p/deploy/bare-metal/"
install -m755 deploy/mailnora/*.sh "$p/deploy/mailnora/"
install -m644 docs/FRESH-040.md "$p/docs/"
python3 - "$p/MANIFEST.json" "$revision" <<'PY'
import pathlib,sys,json
path=pathlib.Path(sys.argv[1])
data=json.loads(path.read_text())
if data['gitSha'] != 'fbf708db84a249163f7c8ac5758d8f58dfdb1826':
    raise SystemExit('Unexpected application build')
data.update(installerRevision=sys.argv[2],installerPlatform='Debian 13 amd64')
path.write_text(json.dumps(data,indent=2)+'\n')
PY
(cd "$p"; find . -type f ! -name SHA256SUMS -print0 | LC_ALL=C sort -z | xargs -0 sha256sum > "$work/sums"
mv "$work/sums" SHA256SUMS
sha256sum --quiet -c SHA256SUMS)
tar --owner=0 --group=0 -C "$work" -czf "$work/$deb" "$base"
bash "$p/deploy/bare-metal/install.sh" --validate-package "$work/$deb"
install -m644 "$work/$deb" "$out/$deb"
(cd "$out"; sha256sum "$deb" > "$deb.sha256"; sha256sum -c "$deb.sha256")
