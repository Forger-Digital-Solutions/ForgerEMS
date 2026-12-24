using ForgerEMS.Linux.Documents;
using VentoyToolkitSetup.Wpf.Infrastructure;
using Xunit;

namespace ForgerEMS.Linux.Tests;

public sealed class DocumentTests
{
    [Fact]
    public void LinuxDocuments_DoNotDescribeWindowsBehaviour()
    {
        var shown = new[]
        {
            LinuxDocumentTexts.About(), LinuxDocumentTexts.Faq(), LinuxDocumentTexts.Privacy(),
            LinuxDocumentTexts.Terms(), LinuxDocumentTexts.Legal(), LinuxDocumentTexts.ThirdPartyNotices()
        };

        foreach (var text in shown)
        {
            Assert.DoesNotContain("%LOCALAPPDATA%", text);
            Assert.DoesNotContain("LibreHardwareMonitor", text);
            Assert.DoesNotContain("drforge.exe", text);
            Assert.DoesNotContain("Windows technician", text);
        }
    }

    [Fact]
    public void SharedTerms_KeepTheWindowsWordingAndDifferOnlyInTheDescription()
    {
        var windows = InfoDocumentTexts.BuildTermsOfService().Split('\n');
        var linux = LinuxDocumentTexts.Terms().Split('\n');

        Assert.Equal(windows.Length, linux.Length);
        var different = 0;
        for (var i = 0; i < windows.Length; i++)
        {
            if (windows[i] != linux[i])
            {
                different++;
                Assert.Contains("ForgerEMS is a Windows technician utility", windows[i]);
            }
        }

        Assert.Equal(1, different);
    }

    [Fact]
    public void LinuxLegal_KeepsEverySectionExceptTheSensorProvider()
    {
        var linux = LinuxDocumentTexts.Legal();

        Assert.Contains("THIRD-PARTY TOOLS", linux);
        Assert.Contains("MANUAL DOWNLOADS", linux);
        Assert.Contains("ACCEPTABLE USE", linux);
        Assert.Contains("SUPPORT BUNDLES", linux);
        Assert.Contains("LibreHardwareMonitor", InfoDocumentTexts.BuildLegal());
    }
}
