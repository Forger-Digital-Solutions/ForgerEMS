#!/usr/bin/env bash
# Tests the Linux drive features against virtual removable disks from the kernel's scsi_debug
# module: an honest one, then one that claims more capacity than it has (a counterfeit stick).
#
# Loads a kernel module, formats and mounts the disk it creates. Run only on a disposable
# CI machine, after `dotnet build ForgerEMS.Linux.sln -c Release`.
set -euo pipefail

repo=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/../.." && pwd)
mount_point=$(mktemp -d)

say() { echo "[$(date -u +%H:%M:%S)] $*"; }

cleanup() {
  sudo umount "$mount_point" 2>/dev/null || sudo umount -l "$mount_point" 2>/dev/null || true
  sudo modprobe -r scsi_debug 2>/dev/null || true
}
trap cleanup EXIT

if ! sudo modprobe -n scsi_debug 2>/dev/null; then
  sudo apt-get update -qq
  sudo apt-get install -y -qq "linux-modules-extra-$(uname -r)" >/dev/null
fi

run_on() { # kind, scsi_debug parameters...
  local kind=$1 device="" try
  shift
  # delay=0: by default every command waits a timer tick, and the validator syncs each write.
  sudo modprobe scsi_debug removable=1 delay=0 "$@"
  for try in $(seq 30); do
    device=$(lsblk -dn -o PATH,MODEL | awk '/scsi_debug/ {print $1; exit}')
    [ -n "$device" ] && break
    sleep 1
  done
  [ -n "$device" ] || { echo "The virtual disk did not appear" >&2; exit 1; }
  sudo udevadm settle
  # Only ever format the disk scsi_debug itself reports.
  [ "$(lsblk -dn -o MODEL "$device" | tr -d ' ')" = scsi_debug ]
  say "== $kind drive: $(lsblk -dn -o PATH,SIZE,RM,MODEL "$device")"
  sudo mkfs.vfat -F 32 -n FEMSTEST "$device" >/dev/null
  sudo mount -o "uid=$(id -u),gid=$(id -g)" "$device" "$mount_point"
  say "running the tests on it"
  FORGEREMS_VIRTUAL_DRIVE=$mount_point FORGEREMS_VIRTUAL_DRIVE_KIND=$kind \
    timeout 480 dotnet test "$repo/tests/ForgerEMS.Linux.Tests" -c Release --no-build \
    --filter FullyQualifiedName~VirtualDriveTests --logger "console;verbosity=detailed" |
    grep -E 'Passed|Failed|Skipped|Total|Assert|Expected|Actual|: ' | grep -v '^ *at '
  say "$kind drive done"
  sudo umount "$mount_point"
  sudo modprobe -r scsi_debug
}

# The app treats volumes under 1 GiB as boot partitions, so both disks report more.
run_on honest dev_size_mb=1200
# 2 GiB reported, 96 MiB real: writes past the real size wrap onto earlier ones.
run_on counterfeit dev_size_mb=96 virtual_gb=2

# A volume with less room than listed must read as "less room", not as a failing drive.
sudo modprobe scsi_debug removable=1 delay=0 dev_size_mb=300
for try in $(seq 30); do
  device=$(lsblk -dn -o PATH,MODEL | awk '/scsi_debug/ {print $1; exit}')
  [ -n "$device" ] && break
  sleep 1
done
sudo udevadm settle
[ "$(lsblk -dn -o MODEL "$device" | tr -d ' ')" = scsi_debug ]
sudo mkfs.vfat -F 32 -n FEMSSMALL "$device" >/dev/null
sudo mount -o "uid=$(id -u),gid=$(id -g)" "$device" "$mount_point"
say "== small volume: running the tests on it"
FORGEREMS_SMALL_VOLUME=$mount_point timeout 300 dotnet test "$repo/tests/ForgerEMS.Linux.Tests" -c Release --no-build \
  --filter FullyQualifiedName~SmallVolumeTests --logger "console;verbosity=normal" |
  grep -E 'Passed|Failed|Skipped|Total|Error Message|: ' | grep -v '^ *at '
sudo umount "$mount_point"
sudo modprobe -r scsi_debug
