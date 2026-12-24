ForgerEMS for Linux
===================

Requirements: 64-bit (x86-64) desktop Linux with util-linux 2.37 or newer
(Ubuntu 22.04, Debian 12, Fedora 35 or later) and these libraries, present on
normal desktop installs: ICU, OpenSSL, fontconfig, freetype, X11, libICE,
libSM. Wayland sessions run it through XWayland.
Fedora 45 or later also needs: sudo dnf install openssl3-libs
Also used: lsblk. Optional: udisksctl (udisks2) to mount drives,
xdg-open (xdg-utils) to open links and folders.

Run without installing:   ./app/forgerems
Install for your user:    ./install.sh
Remove:                   ./uninstall.sh      (add --purge to delete settings)
Check this package:       ./app/forgerems --self-test

Your data:
  Settings       ~/.config/forgerems
  Verification   ~/.local/share/forgerems
  Logs           ~/.local/state/forgerems

ForgerEMS does not need root and never formats or erases drives.
It does not install Ventoy on Linux; use Ventoy's own installer for that
(https://www.ventoy.net), then point ForgerEMS at the Ventoy data partition.
