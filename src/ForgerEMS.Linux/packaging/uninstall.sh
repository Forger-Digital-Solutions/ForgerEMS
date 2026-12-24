#!/bin/sh
# Removes a per-user ForgerEMS install. Settings and logs are kept unless --purge is given.
set -eu
data=${XDG_DATA_HOME:-$HOME/.local/share}
target=$HOME/.local/opt/forgerems

rm -f "$HOME/.local/bin/forgerems" "$data/applications/forgerems.desktop" "$data/icons/hicolor/256x256/apps/forgerems.png"
rm -rf "$target"

if [ "${1:-}" = "--purge" ]; then
    rm -rf "${XDG_CONFIG_HOME:-$HOME/.config}/forgerems" "$data/forgerems" \
        "${XDG_STATE_HOME:-$HOME/.local/state}/forgerems" "${XDG_CACHE_HOME:-$HOME/.cache}/forgerems"
    echo "ForgerEMS and its settings, logs and cache were removed."
else
    echo "ForgerEMS removed. Settings and logs were kept (use --purge to delete them)."
fi
