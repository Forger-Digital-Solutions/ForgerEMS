using VentoyToolkitSetup.Wpf.Models;
using VentoyToolkitSetup.Wpf.Services;
using VentoyToolkitSetup.Wpf.ViewModels;
using Xunit;

namespace ForgerEMS.Wpf.Tests;

public sealed class UsbSelectionTests
{
    private static UsbTargetInfo Drive(string root, string volume = "ABC", string disk = "123") =>
        new() { RootPath = root, VolumeSerialNumber = volume, DeviceSerialNumber = disk };

    [Fact]
    public void MultipleDrivesRequireAChoiceAndRemovalNeverFallsBack()
    {
        var first = Drive(@"D:\");
        var second = Drive(@"J:\");
        Assert.Null(UsbSelection.Resolve([first, second], null));
        Assert.Same(second, UsbSelection.Resolve([first, second], Drive(@"J:\")));
        Assert.Null(UsbSelection.Resolve([first], second));
        Assert.Null(UsbSelection.Resolve([first], Drive(@"D:\", "changed")));
        Assert.Null(UsbSelection.Resolve([first], Drive(@"D:\", disk: "changed")));
        Assert.Null(UsbSelection.Resolve([Drive(@"D:\", "", "")], Drive(@"D:\", "", "")));
    }

    [Fact]
    public void BenchmarkPresentationPreservesIdentityForLiveValidation()
    {
        var target = Drive(@"J:\");
        var displayed = MainViewModel.WithBenchmarkResult(target, new UsbBenchmarkResult());
        Assert.Equal(target.VolumeSerialNumber, displayed.VolumeSerialNumber);
        Assert.Equal(target.DeviceSerialNumber, displayed.DeviceSerialNumber);
        Assert.Same(displayed, UsbSelection.Resolve([displayed], target));
    }
}
