#!/usr/bin/env bash
# Installs the published Linux preview, then the packages in release/linux over it, and checks
# that the version changes and the user's files survive both the upgrade and the removal.
#
# Installs and removes a system package. Run only on a disposable machine.
# Usage: tools/ci/test-linux-upgrade.sh [DIR with the new packages]
set -euo pipefail

repo=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/../.." && pwd)
new=$(cd -- "${1:-$repo/release/linux}" && pwd)
# A preview build passes its label in LABEL, as it did to the build script.
version=$(tr -d '[:space:]' < "$repo/VERSION")${LABEL:+-$LABEL}
sudo=$([ "$(id -u)" = 0 ] || echo sudo)
work=$(mktemp -d)
chmod 755 "$work"
trap 'rm -rf "$work"' EXIT

published=https://github.com/Forger-Digital-Solutions/ForgerEMS/releases/download/v1.3.0-preview.1
fetch() { # name, sha256
  curl --fail --silent --show-error --location --proto '=https' --proto-redir '=https' -o "$work/$1" "$published/$1"
  echo "$2  $work/$1" | sha256sum --check --quiet -
}
fetch forgerems_1.3.0_amd64.deb 997d83faadc5bb9eb836bb3a5d6ec14e673628e226fc86483611ff43e8895aee
fetch ForgerEMS-v1.3.0-linux-x64.tar.gz ac4ab9d86835245851157a54034c1f5b85b59643bfd02111dc6d01899aa4182e

export HOME="$work/home"
mkdir -p "$HOME"
unset XDG_CONFIG_HOME XDG_DATA_HOME XDG_STATE_HOME
files=("$HOME/.config/forgerems/ci-setting.txt" "$HOME/.local/share/forgerems/ci-record.txt")
plant() { for f in "${files[@]}"; do mkdir -p "$(dirname "$f")"; echo kept > "$f"; done; }
intact() { for f in "${files[@]}"; do [ "$(cat "$f")" = kept ] || { echo "FAIL  lost $f after $1"; exit 1; }; done; echo "PASS  user files kept after $1"; }
reports() { [ "$("$1" --version)" = "$2" ] && echo "PASS  $3 reports $2" || { echo "FAIL  $3 reports $("$1" --version), not $2"; exit 1; }; }

echo "== Debian package: published preview, then this build over it"
$sudo apt-get install -y -qq "$work/forgerems_1.3.0_amd64.deb" >/dev/null
reports /usr/bin/forgerems 1.3.0 "the published preview"
plant
$sudo apt-get install -y -qq "$new"/forgerems_*_amd64.deb >/dev/null
reports /usr/bin/forgerems "$version" "the upgraded package"
/usr/bin/forgerems --self-test >/dev/null && echo "PASS  self-test after the upgrade"
intact "the upgrade"
$sudo apt-get remove -y -qq forgerems >/dev/null
[ ! -e /opt/forgerems ] && echo "PASS  program removed"
intact "removing the package"

echo "== Roll back: the published preview again, on the data this build leaves behind"
$sudo apt-get install -y -qq "$work/forgerems_1.3.0_amd64.deb" >/dev/null
reports /usr/bin/forgerems 1.3.0 "the rolled-back package"
/usr/bin/forgerems --self-test >/dev/null && echo "PASS  the previous release still runs"
intact "rolling back"
$sudo apt-get remove -y -qq forgerems >/dev/null

echo "== Portable install: published preview, then this build over it"
mkdir "$work/old" "$work/new"
tar -xzf "$work/ForgerEMS-v1.3.0-linux-x64.tar.gz" -C "$work/old"
tar -xzf "$new"/ForgerEMS-v*-linux-x64.tar.gz -C "$work/new"
"$work"/old/*/install.sh >/dev/null
reports "$HOME/.local/bin/forgerems" 1.3.0 "the preview installed with install.sh"
"$work"/new/*/install.sh >/dev/null
reports "$HOME/.local/bin/forgerems" "$version" "after installing over it"
intact "the portable upgrade"
"$HOME/.local/opt/forgerems/uninstall.sh" >/dev/null
[ ! -e "$HOME/.local/opt/forgerems" ] && echo "PASS  program removed"
intact "uninstall.sh"
"$work"/old/*/install.sh >/dev/null
reports "$HOME/.local/bin/forgerems" 1.3.0 "the preview reinstalled after uninstalling"
intact "rolling back the portable install"
"$HOME/.local/opt/forgerems/uninstall.sh" >/dev/null
echo "All Linux upgrade checks passed."
