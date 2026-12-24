#!/bin/sh
# Installs ForgerEMS for the current user. No root needed. Run uninstall.sh to remove it.
set -eu
here=$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)
data=${XDG_DATA_HOME:-$HOME/.local/share}
target=$HOME/.local/opt/forgerems

mkdir -p "$target" "$HOME/.local/bin" "$data/applications" "$data/icons/hicolor/256x256/apps"
cp -R "$here/app/." "$target/"
cp "$here/uninstall.sh" "$target/uninstall.sh"
chmod 755 "$target/forgerems" "$target/uninstall.sh"
ln -sf "$target/forgerems" "$HOME/.local/bin/forgerems"
cp "$here/forgerems.png" "$data/icons/hicolor/256x256/apps/forgerems.png"
sed "s|^Exec=.*|Exec=\"$target/forgerems\"|" "$here/forgerems.desktop" > "$data/applications/forgerems.desktop"

echo "ForgerEMS installed to $target"
if ! "$target/forgerems" --self-test >/dev/null 2>&1; then
    echo "Warning: the self-test failed. See why with: $target/forgerems --self-test" >&2
fi
echo "Start it from your application menu, or run: $HOME/.local/bin/forgerems"
