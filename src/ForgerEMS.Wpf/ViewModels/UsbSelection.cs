using System;
using System.Collections.Generic;
using System.Linq;
using VentoyToolkitSetup.Wpf.Models;

namespace VentoyToolkitSetup.Wpf.ViewModels;

internal static class UsbSelection
{
    // Never switch targets implicitly when a USB is removed or a letter is reused.
    internal static UsbTargetInfo? Resolve(IEnumerable<UsbTargetInfo> targets, UsbTargetInfo? previous)
    {
        var matches = targets.Where(target => previous is null || SameDevice(previous, target)).Take(2).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    private static bool SameDevice(UsbTargetInfo previous, UsbTargetInfo current) =>
        ReferenceEquals(previous, current) ||
        ((!string.IsNullOrWhiteSpace(previous.VolumeSerialNumber) || !string.IsNullOrWhiteSpace(previous.DeviceSerialNumber)) &&
         string.Equals(previous.RootPath, current.RootPath, StringComparison.OrdinalIgnoreCase) &&
         string.Equals(previous.VolumeSerialNumber, current.VolumeSerialNumber, StringComparison.OrdinalIgnoreCase) &&
         string.Equals(previous.DeviceSerialNumber, current.DeviceSerialNumber, StringComparison.OrdinalIgnoreCase) &&
         previous.TotalBytes == current.TotalBytes);
}
