using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Avalonia;
using ForgerEMS.Linux.Platform;
using VentoyToolkitSetup.Wpf.Infrastructure;

namespace ForgerEMS.Linux;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Contains("--version"))
        {
            Console.WriteLine(AppReleaseInfo.Version);
            return 0;
        }

        if (args.Contains("--self-test"))
        {
            return SelfTest();
        }

        if (!OpenSslCheck.IsAvailable())
        {
            Console.Error.WriteLine(OpenSslCheck.Help);
            ShowSystemDialog(OpenSslCheck.Help);
            return 3;
        }

        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY")) &&
            string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY")))
        {
            Console.Error.WriteLine("ForgerEMS needs a graphical session. No DISPLAY or WAYLAND_DISPLAY is set.");
            return 2;
        }

        try
        {
            return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("ForgerEMS could not start: " + ex.Message);
            WriteCrashReport(ex);
            return 1;
        }
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().LogToTrace();

    /// <summary>Checks an installed package without opening a window.</summary>
    private static int SelfTest()
    {
        if (!OpenSslCheck.IsAvailable())
        {
            // Everything after this hashes or connects somewhere and would abort.
            Console.WriteLine($"FAIL  OpenSSL: {OpenSslCheck.Help}");
            return 1;
        }

        Console.WriteLine("PASS  OpenSSL: available");
        var services = AppServices.CreateDefault();
        var drives = services.Drives.ScanAsync().GetAwaiter().GetResult();

        var failures = 0;
        void Check(string name, bool passed, string detail)
        {
            if (!passed) failures++;
            Console.WriteLine($"{(passed ? "PASS" : "FAIL")}  {name}: {detail}");
        }

        Check("version", AppReleaseInfo.Version != "0.0.0", AppReleaseInfo.Version);
        Check("toolkit catalog", services.Manifest is not null,
            services.Manifest is null ? services.CatalogError ?? "missing" : $"{services.Manifest.Items.Count} items");
        Check("download policy", services.Downloader is not null, services.Downloader is null ? "unavailable" : "loaded");
        Check("drive listing", drives.Error is null, drives.Error ?? $"{drives.Volumes.Count} removable volume(s)");
        Check("system information", services.SystemInfo.Read().Any(s => s.Rows.Count > 0), "readable");
        return failures == 0 ? 0 : 1;
    }

    /// <summary>A launcher from the desktop shows no terminal, so say it in a window if a helper exists.</summary>
    private static void ShowSystemDialog(string message)
    {
        foreach (var (tool, arguments) in new[]
                 {
                     ("zenity", new[] { "--error", "--no-markup", "--text=" + message }),
                     ("kdialog", new[] { "--error", message })
                 })
        {
            try
            {
                var start = new ProcessStartInfo(tool) { UseShellExecute = false };
                foreach (var argument in arguments)
                {
                    start.ArgumentList.Add(argument);
                }

                using var dialog = Process.Start(start);
                dialog?.WaitForExit();
                return;
            }
            catch (System.ComponentModel.Win32Exception)
            {
                // Not installed; try the next one.
            }
        }
    }

    private static void WriteCrashReport(Exception exception)
    {
        try
        {
            var paths = new LinuxPaths();
            Directory.CreateDirectory(paths.StateDirectory);
            File.WriteAllText(Path.Combine(paths.StateDirectory, "startup-crash.txt"), $"{DateTimeOffset.UtcNow:u}\n{exception}");
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
