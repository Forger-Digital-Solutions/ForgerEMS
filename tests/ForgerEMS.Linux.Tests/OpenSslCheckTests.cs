using ForgerEMS.Linux.Platform;

namespace ForgerEMS.Linux.Tests;

public sealed class OpenSslCheckTests
{
    [Fact]
    public void Missing_WhenNoVersionDotNetKnowsCanBeLoaded()
    {
        // Fedora 45 ships only libssl.so.4, which the runtime does not load.
        Assert.False(OpenSslCheck.IsAvailable(name => name == "libssl.so.4", versionOverride: null));
    }

    [Theory]
    [InlineData("libssl.so.3")]
    [InlineData("libssl.so.1.1")]
    public void Present_WhenASupportedVersionLoads(string library)
    {
        Assert.True(OpenSslCheck.IsAvailable(name => name == library, versionOverride: null));
    }

    [Fact]
    public void Present_WhenTheRuntimeOverrideNamesALoadableVersion()
    {
        Assert.True(OpenSslCheck.IsAvailable(name => name == "libssl.so.4", versionOverride: "4"));
    }
}
