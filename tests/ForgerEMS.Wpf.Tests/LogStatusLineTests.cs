using VentoyToolkitSetup.Wpf.ViewModels;

namespace ForgerEMS.Wpf.Tests;

public sealed class LogStatusLineTests
{
    [Fact]
    public void NoErrors_DoesNotMentionErrors()
    {
        var line = MainViewModel.BuildLogStatusLine("Backend not found", null, 0);

        Assert.Equal("Backend not found · No USB drive selected", line);
    }

    [Theory]
    [InlineData(1, "1 error in the log")]
    [InlineData(3, "3 errors in the log")]
    public void Errors_AreCountedInWords(int count, string expected)
    {
        Assert.EndsWith(expected, MainViewModel.BuildLogStatusLine("Idle", @"E:\", count));
    }
}
