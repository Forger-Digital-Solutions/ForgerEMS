using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using ForgerEMS.Core.Rebuild;
using ForgerEMS.Core.Toolkit;
using VentoyToolkitSetup.Wpf.Infrastructure;
using VentoyToolkitSetup.Wpf.Models;
using VentoyToolkitSetup.Wpf.Services;

namespace VentoyToolkitSetup.Wpf.ViewModels;

public sealed partial class MainViewModel
{
    public AsyncRelayCommand FullRebuildCommand { get; private set; } = null!;

    // Not tied to a selected drive: an erased or unformatted stick has no volume to select.
    private bool CanOpenFullRebuild() =>
        _compatibilityEnvironment?.IsCompatibilityMode != true && !_isBusy && _backendContext.IsAvailable;

    private async Task OpenFullRebuildAsync()
    {
        var target = SelectedUsbTarget is not null && UsbTargetSafety.GetExecutionBlockReason(SelectedUsbTarget) is null
            ? SelectedUsbTarget
            : null;
        var window = new FullRebuildWindow(
            new FullRebuildViewModel(new FullRebuildOperations(this, target), target?.RootPath, target?.LabelDisplay ?? string.Empty))
        {
            Owner = Application.Current?.MainWindow
        };
        window.ShowDialog();
        await RefreshUsbTargetsAsync();
    }

    private sealed class FullRebuildOperations(MainViewModel app, UsbTargetInfo? rebuildTarget) : IFullRebuildOperations
    {
        private static readonly string[] FreshEntries = { "System Volume Information", "$RECYCLE.BIN", "ventoy" };

        public bool IsElevated => ProcessElevationHelper.IsRunningElevated();
        public string? SystemDrive => Environment.GetEnvironmentVariable("SystemDrive");
        public string ApplicationPath => AppContext.BaseDirectory;

        public long RequiredToolkitBytes =>
            UsbBuilderProfileEstimateCalculator.CalculateTotals(app.UsbBuilderProfileOptions).MinimumBytes;

        private string BackendFile(string name)
        {
            var path = Path.Combine(Path.GetDirectoryName(app._backendContext.SetupScriptPath) ?? string.Empty, name);
            return File.Exists(path)
                ? path
                : throw new InvalidOperationException($"{name} is missing from this installation.");
        }

        private async Task<string> RunDiskScriptAsync(string displayName, params string[] arguments)
        {
            var resultPath = Path.Combine(Path.GetTempPath(), $"forgerems-disk-{Guid.NewGuid():N}.json");
            try
            {
                var run = await app._powerShellRunnerService.RunAsync(
                    new PowerShellRunRequest
                    {
                        DisplayName = displayName,
                        WorkingDirectory = app._backendContext.WorkingDirectory,
                        ScriptPath = BackendFile("Invoke-ForgerEMSUsbDisk.ps1"),
                        Arguments = arguments.Concat(new[] { "-ResultPath", resultPath }).ToArray()
                    },
                    app.AppendLog);
                return File.Exists(resultPath)
                    ? await File.ReadAllTextAsync(resultPath)
                    : throw new InvalidOperationException($"{displayName} failed (exit code {run.ExitCode}). See the log.");
            }
            finally
            {
                File.Delete(resultPath);
            }
        }

        public async Task<IReadOnlyList<UsbDisk>> ListDisksAsync() =>
            DiskErase.Parse(await RunDiskScriptAsync("List drives", "-List"));

        public async Task<EraseOutcome> EraseAsync(UsbDisk disk, string confirmation)
        {
            var args = new System.Collections.Generic.List<string>
            {
                "-Erase",
                "-DiskNumber", disk.Number.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "-UniqueId", disk.UniqueId,
                "-CheckSerial",
                "-SizeBytes", disk.SizeBytes.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "-Confirmation", confirmation.Trim()
            };

            if (!string.IsNullOrWhiteSpace(disk.SerialNumber))
            {
                args.Add("-SerialNumber");
                args.Add(disk.SerialNumber);
            }

            if (ApplicationPath is { Length: >= 2 } && ApplicationPath[1] == ':')
            {
                args.Add("-ApplicationDrive");
                args.Add(ApplicationPath[..1]);
            }

            var json = await RunDiskScriptAsync("Erase USB drive", args.ToArray());
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            return new EraseOutcome(
                root.GetProperty("ok").GetBoolean(),
                root.GetProperty("driveLetter").GetString() ?? string.Empty,
                root.GetProperty("message").GetString() ?? string.Empty);
        }

        public bool VerifyTargetUnchanged(string root) =>
            rebuildTarget is not null &&
            rebuildTarget.RootPath.Equals(root, StringComparison.OrdinalIgnoreCase) &&
            UsbTargetSafety.GetExecutionBlockReason(rebuildTarget) is null &&
            app.IsStillTheListedDrive("Rebuild toolkit", rebuildTarget);

        public async Task<EraseOutcome> LaunchVentoyAsync()
        {
            var launch = await app._ventoyIntegrationService.InstallOrUpdateAsync(
                app._backendContext, new UsbTargetInfo { RootPath = "the drive you confirmed" }, app.AppendLog);
            return new EraseOutcome(launch.Succeeded, string.Empty, launch.Succeeded ? string.Empty : launch.Details);
        }

        public Task<RebuildPlan> PlanRebuildAsync(string root, bool includeDownloads)
        {
            var manifest = ToolkitManifest.Load(app.ResolveManifestPath());
            return Task.Run(() => ToolkitRebuild.Plan(root, manifest, includeDownloads));
        }

        public Task<RebuildResult> ApplyRebuildAsync(string root, RebuildPlan plan) =>
            Task.Run(() => ToolkitRebuild.Apply(root, plan));

        public bool LooksFreshlyFormatted(string root) =>
            Directory.Exists(root) &&
            Directory.EnumerateFileSystemEntries(root)
                .All(entry => FreshEntries.Contains(Path.GetFileName(entry), StringComparer.OrdinalIgnoreCase));

        public async Task SetupToolkitAsync(string root, UsbDisk? confirmedDisk = null)
        {
            UsbTargetInfo? target = null;
            // A new volume can take a moment to appear in the list.
            for (var attempt = 0; attempt < 5 && target is null; attempt++)
            {
                if (attempt > 0)
                {
                    await Task.Delay(TimeSpan.FromSeconds(2));
                }

                await app.RefreshUsbTargetsAsync();
                target = app.UsbTargets.FirstOrDefault(t => t.RootPath.Equals(root, StringComparison.OrdinalIgnoreCase));
            }

            if (target is null)
            {
                throw new InvalidOperationException($"{root} is not listed yet. Select it in USB Builder and run Setup USB.");
            }

            if (UsbTargetSafety.GetExecutionBlockReason(target) is { } reason)
            {
                throw new InvalidOperationException(reason);
            }

            // The target list may have changed while waiting for the new volume.
            if (confirmedDisk is not null &&
                !DiskErase.IsConfirmedVolume(confirmedDisk, await ListDisksAsync(), root[..1], SystemDrive, ApplicationPath))
            {
                throw new InvalidOperationException("The confirmed disk no longer owns the target volume. Setup stopped.");
            }

            if (!app.IsStillTheListedDrive("Rebuild toolkit", target))
            {
                throw new InvalidOperationException("The selected volume changed. Setup stopped.");
            }

            app.SelectedUsbTarget = target;
            app._lastCommandExitCode = null;
            await app.RunSetupScriptAsync(target);
            if (app._lastCommandExitCode != 0)
            {
                throw new InvalidOperationException("Setup did not finish. See the log, then run Setup USB.");
            }
        }

        public bool Confirm(string title, string message) => app._userPromptService.Confirm(title, message);

        public void RestartAsAdministrator()
        {
            var executable = ResolveCurrentExecutablePath();
            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = executable,
                WorkingDirectory = Path.GetDirectoryName(executable) ?? AppContext.BaseDirectory,
                UseShellExecute = true,
                Verb = "runas"
            });
            Application.Current?.Shutdown();
        }
    }
}
