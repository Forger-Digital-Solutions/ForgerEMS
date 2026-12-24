using System;
using System.Linq;
using System.Runtime.InteropServices;

namespace ForgerEMS.Linux.Platform;

/// <summary>
/// .NET uses the system's OpenSSL for hashing and HTTPS, and aborts the process if it
/// finds no version it knows. Checked first, so the user gets a sentence instead of a
/// core dump.
/// </summary>
public static class OpenSslCheck
{
    private static readonly string[] Supported = { "libssl.so.3", "libssl.so.1.1", "libssl.so.1.0.0", "libssl.so.1.0.2", "libssl.so.10" };

    public const string Help =
        "ForgerEMS needs OpenSSL 3, which this system does not have. On Fedora 45 or later run: sudo dnf install openssl3-libs";

    public static bool IsAvailable() =>
        IsAvailable(name => NativeLibrary.TryLoad(name, out _), Environment.GetEnvironmentVariable("CLR_OPENSSL_VERSION_OVERRIDE"));

    public static bool IsAvailable(Func<string, bool> canLoad, string? versionOverride) =>
        (!string.IsNullOrWhiteSpace(versionOverride) && canLoad("libssl.so." + versionOverride)) || Supported.Any(canLoad);
}
