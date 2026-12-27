using System.IO;
using VentoyToolkitSetup.Wpf.Infrastructure;
using VentoyToolkitSetup.Wpf.Services;

namespace ForgerEMS.Linux.Documents;

/// <summary>
/// Help and legal panels for the Linux app. Terms and legal wording is shared with Windows;
/// only statements about what the product does on this platform differ.
/// </summary>
public static class LinuxDocumentTexts
{
    private const string ProductDescription =
        "ForgerEMS for Linux is a technician utility: building and checking a portable USB toolkit, Driver Hub/vendor guidance, local hardware facts, and speed and capacity checks on removable drives. It is a tool that helps you work; it does not act on your behalf without your input, and it does not replace professional judgement.";

    public static string Terms() => InfoDocumentTexts.BuildTermsOfService(ProductDescription);

    public static string Legal() => InfoDocumentTexts.BuildLegal(includeSensorProvider: false);

    public static string About() => $"""
        ForgerEMS — Forger Engineering Maintenance Suite
        v{AppReleaseInfo.Version} for Linux — {AppReleaseInfo.DisplayVersion}

        Built by Forger Digital Solutions.
        {BetaSupportInfo.CopyrightNotice}

        Support: {BetaSupportInfo.SupportEmail}
        {BetaSupportInfo.BetaIssueSupportLine}

        WHAT THIS BUILD DOES
        • USB drives: detects removable and USB volumes (including unlocked LUKS volumes), mounts them, measures write and read speed, and checks capacity by writing test files into free space.
        • Toolkit: builds the folder layout and shortcuts (Mode A), checks and verifies files, downloads missing items or updates outdated ForgerEMS-owned downloads while preserving your files in _forgerems/kept-files (Mode B), and rebuilds ForgerEMS-owned toolkit files safely (Mode C1).
        • Driver Hub: official vendor driver pages, and shortcuts to them on your drive.
        • System & Settings: hardware facts read from the Linux kernel and local redacted support bundle export.

        WHAT IS ONLY IN THE WINDOWS APP
        Full Rebuild drive erase/formatting (Mode C2), Ventoy installation help, port mapping, the Drive Validator wizard, Dr. Forge intake, the Windows maintenance scan and Deep Sensor Mode.

        SAFETY
        ForgerEMS on Linux never formats or erases a drive, never needs root, refuses symbolic links, re-verifies drive identity before writing, and never lists the disk your system runs from.

        INDEPENDENCE / TRADEMARKS
        ForgerEMS is independent and is not affiliated with, sponsored by, or endorsed by Microsoft, Linux distributions, hardware vendors, driver vendors, or third-party tools referenced in the app. Names are used only to identify compatibility, official resources, or supported technician workflows.

        STATUS
        ForgerEMS is provided “as-is”. Behavior may change between builds. {BetaSupportInfo.DoNotEmailSecretsWarning}
        """;

    public static string Faq() => $"""
        {BetaSupportInfo.CopyrightNotice}
        Support: {BetaSupportInfo.SupportEmail}
        {BetaSupportInfo.DoNotEmailSecretsWarning}

        My USB drive is not listed. Why?
        Only removable and USB volumes with a filesystem are listed (including unlocked LUKS volumes). A disk that holds your system, /home or swap is left out on purpose. Press F5 to rescan.

        The drive is listed but says it is not mounted.
        Select it and choose Mount. This uses udisksctl (package udisks2); your desktop may ask for permission.

        Does ForgerEMS install Ventoy?
        Not on Linux. Use Ventoy's own installer (https://www.ventoy.net), then point ForgerEMS at the Ventoy data partition.

        Why does the speed check say the read speed is not verified?
        The system served the file from memory instead of the drive, so the number would be far too high. No read speed is shown rather than a wrong one.

        Why are some toolkit items manual?
        Licensing, vendor sign-in or a missing published checksum means ForgerEMS will not download them. It puts a shortcut to the official page on the drive instead.

        Why are some hardware readings missing?
        The kernel only reports what the firmware and drivers expose, and some values need root. ForgerEMS shows what it can read and nothing it has to guess.

        Where is my data?
        Settings and accepted terms: ~/.config/forgerems
        Verification records: ~/.local/share/forgerems
        Logs and support bundles: ~/.local/state/forgerems

        How do I report a problem?
        Use Export support bundle in Settings to create a redacted local ZIP archive, review its contents, and email {BetaSupportInfo.SupportEmail} with the version, your distribution, the steps, and what you expected.

        How do I remove ForgerEMS?
        Debian package: sudo apt remove forgerems. Portable archive: ./uninstall.sh. AppImage: delete the file.
        """;

    public static string Privacy() => $"""
        {BetaSupportInfo.CopyrightNotice}
        {BetaSupportInfo.BetaIssueSupportLine}
        Support: {BetaSupportInfo.SupportEmail}
        {BetaSupportInfo.DoNotEmailSecretsWarning}

        LOCAL STORAGE
        Settings and your acceptance of the terms are kept in ~/.config/forgerems, file verification records in ~/.local/share/forgerems, and logs in ~/.local/state/forgerems (the XDG_*_HOME variables are respected). Nothing is uploaded to Forger Digital Solutions.

        HARDWARE FACTS
        Read on your computer from the Linux kernel (/proc, /sys) and lsblk, and shown on screen. They are not sent anywhere.

        WHEN THE APP USES THE NETWORK
        • Checking for updates asks GitHub for the list of releases. This happens when you press Check now, or at start if you turn that on.
        • Downloading toolkit items fetches them from the vendor hosts listed for each item, after you confirm.
        • Opening a link hands it to your web browser.
        Those services see your IP address, as with any download or web page.

        LOGS
        Logs can contain folder paths and device names. Read them before sharing.

        THIRD PARTIES
        Third-party tools you install or download separately are governed by their own privacy policies and terms.

        STABILITY
        Privacy-related behavior may change between builds.
        """;

    public static string ThirdPartyNotices()
    {
        using var stream = typeof(LinuxDocumentTexts).Assembly.GetManifestResourceStream("THIRD-PARTY-NOTICES.txt")!;
        using var reader = new StreamReader(stream);
        return $"{BetaSupportInfo.CopyrightNotice}\n\n{reader.ReadToEnd()}";
    }
}
