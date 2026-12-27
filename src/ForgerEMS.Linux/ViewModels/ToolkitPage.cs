using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ForgerEMS.Core.Rebuild;
using ForgerEMS.Core.Toolkit;
using VentoyToolkitSetup.Wpf.Infrastructure;
using VentoyToolkitSetup.Wpf.Models;

namespace ForgerEMS.Linux.ViewModels;

public sealed class CategoryOption : ObservableObject
{
    private bool _isSelected;
    private readonly Action _changed;

    public CategoryOption(ToolkitCategory category, int itemCount, bool selected, Action changed)
    {
        Id = category.Id;
        Name = category.DisplayName;
        Required = category.Required;
        ItemCount = itemCount;
        _isSelected = selected || category.Required;
        _changed = changed;
    }

    public string Id { get; }
    public string Name { get; }
    public bool Required { get; }
    public bool CanChange => !Required;
    public int ItemCount { get; }
    public string CountText => ItemCount == 0 ? "folders and notes" : ItemCount == 1 ? "1 item" : $"{ItemCount} items";

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (SetProperty(ref _isSelected, value || Required))
            {
                _changed();
            }
        }
    }
}

public sealed class ToolkitRow
{
    public ToolkitRow(ToolkitItem item, ToolkitItemState? state, string detail, long size)
    {
        Item = item;
        State = state;
        Detail = detail;
        SizeText = size > 0 && item.Kind == ToolkitItemKind.ManagedFile ? UsbTargetInfo.FormatBytes(size) : string.Empty;
    }

    public ToolkitItem Item { get; }
    public ToolkitItemState? State { get; }
    public string Name => Item.Name;
    public string Detail { get; }
    public string SizeText { get; }
    public string TypeText => Item.Kind == ToolkitItemKind.ManagedFile ? "Download" : "Shortcut";
    public string Destination => Item.Destination.Replace('\\', '/');

    public string StateText => State switch
    {
        null => "Not checked",
        ToolkitItemState.Verified => "Verified",
        ToolkitItemState.Unverified => "Unverified",
        ToolkitItemState.Damaged => "Damaged",
        ToolkitItemState.Missing => "Missing",
        ToolkitItemState.ShortcutPresent => "Added",
        ToolkitItemState.ShortcutMissing => "Not added",
        _ => "Blocked"
    };

    public StatusKind Kind => State switch
    {
        ToolkitItemState.Verified or ToolkitItemState.ShortcutPresent => StatusKind.Good,
        ToolkitItemState.Unverified => StatusKind.Attention,
        ToolkitItemState.Damaged or ToolkitItemState.Blocked => StatusKind.Problem,
        _ => StatusKind.Neutral
    };
}

public sealed class ToolkitPage : PageViewModel, IDisposable
{
    private CancellationTokenSource? _operation;
    private ToolkitHealthReport? _report;
    private bool _isBusy;
    private double _progress;
    private string _operationText = string.Empty;
    private string _filter = string.Empty;
    private bool _onlyMissing;
    private bool _includeDownloadsInRebuild;
    private ToolkitRow? _selectedRow;

    public ToolkitPage(AppContextViewModel app)
        : base(app, "Toolkit", "Build a technician USB layout and check what is on it.", "IconToolkit")
    {
        var manifest = app.Services.Manifest;
        if (manifest is not null)
        {
            var saved = app.Services.Preferences.Current.Categories;
            foreach (var category in manifest.Categories.Where(c => c.Id != "forgerems-portable"))
            {
                var count = manifest.Items.Count(i => i.CategoryId == category.Id);
                var selected = saved.Length > 0 ? saved.Contains(category.Id) : category.DefaultIncluded;
                Categories.Add(new CategoryOption(category, count, selected, OnCategoriesChanged));
            }
        }

        ExportProfileCommand = new AsyncCommand(async () =>
        {
            if (!CanRun || !ValidateSafeTargetRoot(Folder)) return;
            var selected = SelectedCategories.ToArray();
            var root = Folder;
            var folder = Path.Combine(App.Services.Paths.DataDirectory, $"profile-{DateTime.UtcNow:yyyyMMdd-HHmmss}");
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, "toolkit-profile.json");
            await Task.Run(() => ToolkitProfile.Capture(App.Services.Manifest!, selected, root).Save(path));
            App.Log.Success($"Saved selection and verified file list to {path}");
            ProfileMessage = $"Saved {path}";
        }, app.Report, () => CanRun);
        ImportProfileCommand = new AsyncCommand(async () =>
        {
            if (IsBusy || App.Dialogs is null || App.Services.Manifest is not { } catalog) return;
            var source = await App.Dialogs.PickFolderAsync("Folder containing toolkit-profile.json", App.Services.Paths.DataDirectory);
            if (string.IsNullOrEmpty(source) || IsBusy) return;
            var path = Path.Combine(source, "toolkit-profile.json");
            var saved = ToolkitProfile.Read(path, catalog);
            if (!await App.ConfirmAsync("Restore toolkit selection?",
                $"Apply {saved.Categories.Length} categories from {path}? Run Full verify on the destination before downloading missing files.", "Restore selection") || IsBusy) return;
            foreach (var category in Categories)
                category.IsSelected = saved.Categories.Contains(category.Id);
            ProfileMessage = "Selection restored. Choose the destination and run Full verify.";
        }, app.Report);
        SelectedCuratedProfile = CuratedToolkitProfiles.All[0];
        ApplyCuratedProfileCommand = new Command(ApplyCuratedProfile, () => !IsBusy && App.Services.Manifest is not null);
        VerifyComponentCommand = new AsyncCommand(VerifySelectedComponentAsync, app.Report, () => CanRun && SelectedRow is not null);
        RemoveComponentCommand = new AsyncCommand(RemoveSelectedComponentAsync, app.Report, () => CanRun && SelectedRow is not null);
        ChooseFolderCommand = new AsyncCommand(ChooseFolderAsync, app.Report, () => !IsBusy);
        OpenFolderCommand = new AsyncCommand(() => app.OpenAsync(app.ToolkitFolder), app.Report, () => HasFolder);
        CheckCommand = new AsyncCommand(() => InspectAsync(fullVerify: false), app.Report, () => CanRun);
        FullVerifyCommand = new AsyncCommand(() => InspectAsync(fullVerify: true), app.Report, () => CanRun);
        BuildCommand = new AsyncCommand(BuildAsync, app.Report, () => CanRun);
        DownloadCommand = new AsyncCommand(DownloadAsync, app.Report, () => CanRun && app.Services.Downloader is not null);
        UpdateCommand = new AsyncCommand(UpdateToolkitAsync, app.Report, () => CanRun && app.Services.Downloader is not null);
        RebuildCommand = new AsyncCommand(RebuildAsync, app.Report, () => CanRun);
        OpenVendorCommand = new AsyncCommand(() => app.OpenAsync(SelectedRow!.Item.Url), app.Report, () => SelectedRow is not null);
        CancelCommand = new Command(() => _operation?.Cancel(), () => IsBusy);

        app.ToolkitFolderChanged += (_, _) => Reset();
        RebuildRows();
    }

    private CuratedToolkitProfile _selectedCuratedProfile = CuratedToolkitProfiles.All[0];
    private string _profileMessage = string.Empty;
    public string ProfileMessage
    {
        get => _profileMessage;
        private set => SetProperty(ref _profileMessage, value);
    }

    public IReadOnlyList<CuratedToolkitProfile> CuratedProfiles => CuratedToolkitProfiles.All;
    public CuratedToolkitProfile SelectedCuratedProfile
    {
        get => _selectedCuratedProfile;
        set
        {
            if (SetProperty(ref _selectedCuratedProfile, value))
            {
                OnPropertyChanged(nameof(CuratedProfileDescription));
            }
        }
    }
    public string CuratedProfileDescription => _selectedCuratedProfile?.Description ?? string.Empty;

    public string StoragePlanText
    {
        get
        {
            if (App.Services.Manifest is null) return "Catalog unavailable.";
            var items = Rows.Select(r => r.Item).ToArray();
            long? free = App.ToolkitVolume is { IsMounted: true } v ? v.FreeBytes : null;
            var plan = ToolkitComponentManager.CalculateStoragePlan(items, HasFolder ? Folder : null, free);
            var fitNote = free is null
                ? "Select a mounted drive for free-space fit check."
                : plan.FitsWithMargin ? "Fits with 256 MiB margin." : "Insufficient free space for full selection.";
            return $"{plan.SelectedItemCount} items ({plan.ManagedDownloadCount} downloads, {plan.AlreadyVerifiedCount} verified) · Est. {UsbTargetInfo.FormatBytes(plan.AdditionalNeededBytes)} additional · {fitNote}";
        }
    }

    public string CacheSummaryText
    {
        get
        {
            var (files, bytes) = App.Services.DownloadCache.GetCacheSummary();
            return $"Local verified download cache: {files} file(s) ({UsbTargetInfo.FormatBytes(bytes)})";
        }
    }

    public Command ApplyCuratedProfileCommand { get; }
    public AsyncCommand VerifyComponentCommand { get; }
    public AsyncCommand RemoveComponentCommand { get; }
    public AsyncCommand ImportProfileCommand { get; }
    public AsyncCommand ExportProfileCommand { get; }
    public AsyncCommand ChooseFolderCommand { get; }
    public AsyncCommand OpenFolderCommand { get; }
    public AsyncCommand CheckCommand { get; }
    public AsyncCommand FullVerifyCommand { get; }
    public AsyncCommand BuildCommand { get; }
    public AsyncCommand DownloadCommand { get; }
    public AsyncCommand UpdateCommand { get; }
    public AsyncCommand RebuildCommand { get; }
    public AsyncCommand OpenVendorCommand { get; }
    public Command CancelCommand { get; }

    public bool IncludeDownloadsInRebuild
    {
        get => _includeDownloadsInRebuild;
        set => SetProperty(ref _includeDownloadsInRebuild, value);
    }

    public ObservableCollection<CategoryOption> Categories { get; } = new();
    public ObservableCollection<ToolkitRow> Rows { get; } = new();

    public string Folder => App.ToolkitFolder;
    public bool HasFolder => Folder.Length > 0 && Directory.Exists(Folder);
    public string FolderText => Folder.Length == 0 ? "No folder chosen" : Folder;
    public string FolderHint =>
        Folder.Length == 0 ? "Choose a mounted USB drive or any folder to stage a toolkit."
        : !Directory.Exists(Folder) ? "This folder is not available. Reconnect the drive or choose another."
        : "Your own files are kept. Updates replace only outdated ForgerEMS downloads (moving conflicts to _forgerems/kept-files), rebuilds remove only files ForgerEMS wrote, and Linux never formats drives.";

    private bool CanRun => !IsBusy && HasFolder && App.Services.Manifest is not null;

    public string CatalogError => App.Services.CatalogError ?? string.Empty;
    public bool HasCatalogError => CatalogError.Length > 0;

    public ToolkitRow? SelectedRow
    {
        get => _selectedRow;
        set
        {
            if (SetProperty(ref _selectedRow, value))
            {
                OnPropertyChanged(nameof(HasSelectedRow));
                OpenVendorCommand.Refresh();
                VerifyComponentCommand.Refresh();
                RemoveComponentCommand.Refresh();
            }
        }
    }

    public bool HasSelectedRow => SelectedRow is not null;

    public string Filter
    {
        get => _filter;
        set
        {
            if (SetProperty(ref _filter, value ?? string.Empty))
            {
                RebuildRows();
            }
        }
    }

    public bool OnlyMissing
    {
        get => _onlyMissing;
        set
        {
            if (SetProperty(ref _onlyMissing, value))
            {
                RebuildRows();
            }
        }
    }

    public bool HasNoRows => Rows.Count == 0;
    public string EmptyText => Categories.All(c => !c.IsSelected) ? "Select at least one category."
        : OnlyMissing && _report is null ? "Run a check to see what is missing."
        : "No items match.";

    public string Verdict => _report?.Verdict ?? "Not checked";

    public StatusKind VerdictKind => _report is null ? StatusKind.Neutral
        : _report.Count(ToolkitItemState.Damaged) > 0 ? StatusKind.Problem
        : _report.Verdict == "Complete" ? StatusKind.Good : StatusKind.Attention;

    public string CountsText => _report is null
        ? $"{Rows.Count} items listed"
        : $"{_report.Count(ToolkitItemState.Verified)} verified · {_report.Count(ToolkitItemState.Unverified)} unverified · " +
          $"{_report.Count(ToolkitItemState.Missing)} downloads missing · {_report.Count(ToolkitItemState.ShortcutMissing)} shortcuts not added";

    public string LastCheckedText => _report is null
        ? string.Empty
        : $"{(_report.FullVerify ? "Full verify" : "Quick check")} at {_report.ScannedAt:t}";

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                RefreshCommands();
            }
        }
    }

    public double Progress
    {
        get => _progress;
        private set => SetProperty(ref _progress, value);
    }

    public string OperationText
    {
        get => _operationText;
        private set => SetProperty(ref _operationText, value);
    }

    public override void Activate()
    {
        OnPropertyChanged(nameof(HasFolder));
        OnPropertyChanged(nameof(FolderHint));
        RefreshCommands();
    }

    private IReadOnlyList<string> SelectedCategories => Categories.Where(c => c.IsSelected).Select(c => c.Id).ToList();

    private void OnCategoriesChanged()
    {
        App.SavePreferences(App.Services.Preferences.Current with { Categories = SelectedCategories.ToArray() });
        _report = null;
        RebuildRows();
    }

    private void Reset()
    {
        _report = null;
        RebuildRows();
        OnPropertyChanged(nameof(Folder));
        OnPropertyChanged(nameof(HasFolder));
        OnPropertyChanged(nameof(FolderText));
        OnPropertyChanged(nameof(FolderHint));
        RefreshCommands();
    }

    private void RebuildRows()
    {
        Rows.Clear();
        SelectedRow = null;
        var manifest = App.Services.Manifest;
        if (manifest is not null)
        {
            var selected = SelectedCategories;
            var health = _report?.Items.ToDictionary(h => h.Item);
            foreach (var item in manifest.Items.Where(i => selected.Contains(i.CategoryId))
                         .OrderBy(i => i.Kind).ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase))
            {
                ToolkitItemHealth? found = null;
                health?.TryGetValue(item, out found);

                if (Filter.Length > 0 && !item.Name.Contains(Filter, StringComparison.CurrentCultureIgnoreCase))
                {
                    continue;
                }

                if (OnlyMissing && found?.State is not (ToolkitItemState.Missing or ToolkitItemState.ShortcutMissing or ToolkitItemState.Damaged))
                {
                    continue;
                }

                Rows.Add(new ToolkitRow(item, found?.State, found?.Detail ?? item.Description, found?.SizeBytes ?? 0));
            }
        }

        OnPropertyChanged(nameof(HasNoRows));
        OnPropertyChanged(nameof(EmptyText));
        OnPropertyChanged(nameof(Verdict));
        OnPropertyChanged(nameof(VerdictKind));
        OnPropertyChanged(nameof(CountsText));
        OnPropertyChanged(nameof(LastCheckedText));
        OnPropertyChanged(nameof(StoragePlanText));
        OnPropertyChanged(nameof(CacheSummaryText));
    }

    private void ApplyCuratedProfile()
    {
        if (App.Services.Manifest is null || SelectedCuratedProfile is null) return;
        var targetCategories = new HashSet<string>(SelectedCuratedProfile.CategoryIds, StringComparer.OrdinalIgnoreCase);
        foreach (var category in Categories)
        {
            category.IsSelected = category.Required || targetCategories.Contains(category.Id);
        }

        var matched = CuratedToolkitProfiles.ResolveItems(App.Services.Manifest, SelectedCuratedProfile);
        ProfileMessage = $"Applied curated profile '{SelectedCuratedProfile.DisplayName}' ({matched.Count} catalog components).";
        App.Log.Info(ProfileMessage);
    }

    private async Task VerifySelectedComponentAsync()
    {
        if (!CanRun || SelectedRow is null || !ValidateSafeTargetRoot(Folder)) return;
        var item = SelectedRow.Item;
        var root = Folder;
        var detail = await Task.Run(() =>
            ToolkitComponentManager.InspectComponent(root, item, App.Services.Verification, App.Services.DownloadCache));
        ProfileMessage = $"{item.Name}: {detail.State} — {detail.StatusNote}";
        App.Log.Info(ProfileMessage);
    }

    private async Task RemoveSelectedComponentAsync()
    {
        if (!CanRun || SelectedRow is null || !ValidateSafeTargetRoot(Folder)) return;
        var item = SelectedRow.Item;
        var root = Folder;
        if (!await App.ConfirmAsync(
            $"Remove {item.Name}?",
            $"Remove {item.Destination} from {root}? Only files verified byte-for-byte in ForgerEMS's ownership ledger can be removed; user files are never deleted.",
            "Remove owned file"))
        {
            return;
        }

        if (!await VerifyTargetReadyForWriteAsync(root, default)) return;
        var result = await Task.Run(() =>
            ToolkitComponentManager.RemoveOwnedComponent(root, item, App.Services.Verification));
        ProfileMessage = result.Message;
        if (result.Removed) App.Log.Success(result.Message);
        else App.Log.Warning(result.Message);
        await InspectAsync(fullVerify: false);
    }

    private void RefreshCommands()
    {
        ApplyCuratedProfileCommand.Refresh();
        VerifyComponentCommand.Refresh();
        RemoveComponentCommand.Refresh();
        ExportProfileCommand.Refresh();
        ChooseFolderCommand.Refresh();
        OpenFolderCommand.Refresh();
        CheckCommand.Refresh();
        FullVerifyCommand.Refresh();
        BuildCommand.Refresh();
        DownloadCommand.Refresh();
        UpdateCommand.Refresh();
        RebuildCommand.Refresh();
        CancelCommand.Refresh();
    }

    private bool ValidateSafeTargetRoot(string root)
    {
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
        {
            App.Log.Error("The toolkit folder is not available. Reconnect the drive or choose another folder.");
            return false;
        }

        if (UsbTargetSafety.IsProtectedUnixMountPoint(root))
        {
            App.Log.Error($"{root} is part of the running system and cannot be a toolkit folder.");
            return false;
        }

        if (UsbTargetSafety.IsLinkOrReparsePoint(root))
        {
            App.Log.Error($"{root} is a symbolic link. Select the actual mounted drive folder instead.");
            return false;
        }

        return true;
    }

    private async Task ChooseFolderAsync()
    {
        if (App.Dialogs is null)
        {
            return;
        }

        var chosen = await App.Dialogs.PickFolderAsync("Choose the toolkit drive or folder", Folder);
        if (chosen is null)
        {
            return;
        }

        if (UsbTargetSafety.IsProtectedUnixMountPoint(chosen))
        {
            App.Log.Error($"{chosen} is part of the running system and cannot be a toolkit folder.");
            return;
        }

        if (UsbTargetSafety.IsLinkOrReparsePoint(chosen))
        {
            App.Log.Error($"{chosen} is a symbolic link. Select the actual mounted drive folder instead.");
            return;
        }

        App.ToolkitFolder = chosen;
    }

    private async Task InspectAsync(bool fullVerify)
    {
        using var operation = Begin(fullVerify ? "Verifying files" : "Checking the drive");
        var progress = new Progress<(int Done, int Total, string Name)>(update =>
        {
            Progress = update.Total == 0 ? 0 : 100.0 * update.Done / update.Total;
            OperationText = $"Checking {update.Name}";
        });
        try
        {
            var root = Folder;
            var categories = SelectedCategories;
            _report = await Task.Run(() => ToolkitInspector.InspectAsync(
                App.Services.Manifest!, root, categories, App.Services.Verification, fullVerify, progress, operation.Token));
            RebuildRows();
            App.Log.Add($"Toolkit check: {_report.Verdict}. {CountsText}",
                _report.Count(ToolkitItemState.Damaged) > 0 ? LogSeverity.Error : LogSeverity.Info);
        }
        catch (OperationCanceledException)
        {
            App.Log.Info("Toolkit check cancelled.");
        }
        finally
        {
            ClearOperation(operation);
            IsBusy = false;
        }
    }

    private async Task<bool> VerifyTargetReadyForWriteAsync(string root, CancellationToken cancellationToken)
    {
        if (!ValidateSafeTargetRoot(root))
        {
            return false;
        }

        var expected = App.ToolkitVolume;
        if (expected is null)
        {
            return Folder == root;
        }
        if (expected.MountPoint != root || Folder != root)
        {
            App.Log.Error("The selected folder changed. Select the drive again.");
            return false;
        }

        var scan = await App.Services.Drives.ScanAsync(cancellationToken);
        if (scan.Error is not null)
        {
            App.Log.Error("Could not re-check connected drives before writing. Refresh the drive list and try again.");
            return false;
        }

        if (scan.ResolveForWrite(expected) is null)
        {
            App.Log.Error($"The USB drive mounted at {root} is not the one that was selected. Refresh the drive list and select it again.");
            return false;
        }

        return true;
    }

    private async Task BuildAsync()
    {
        var root = Folder;
        if (!ValidateSafeTargetRoot(root))
        {
            return;
        }

        var categories = SelectedCategories;
        var confirmed = await App.ConfirmAsync(
            "Add the toolkit layout?",
            $"Folders, notes and official-page shortcuts for {categories.Count} categories will be added to:\n{root}\n\nExisting files are left as they are.",
            "Add layout");
        if (!confirmed)
        {
            return;
        }

        using var operation = Begin("Adding folders and shortcuts");
        var completed = false;
        try
        {
            if (!await VerifyTargetReadyForWriteAsync(root, operation.Token))
            {
                return;
            }

            var result = await Task.Run(() => ToolkitBuilder.BuildLayout(App.Services.Manifest!, root, categories, operation.Token));
            foreach (var error in result.Errors)
            {
                App.Log.Warning(error);
            }

            App.Log.Success($"Added {result.FoldersCreated} folders, {result.ReadmesWritten} notes and {result.ShortcutsWritten} shortcuts.");
            completed = true;
        }
        finally
        {
            ClearOperation(operation);
            IsBusy = false;
        }

        if (completed)
        {
            await InspectAsync(fullVerify: false);
        }
    }

    /// <summary>Removes what ForgerEMS can show it wrote, then adds the layout again.</summary>
    private async Task RebuildAsync()
    {
        var root = Folder;
        if (!ValidateSafeTargetRoot(root))
        {
            return;
        }

        var categories = SelectedCategories;
        var selectedVolume = App.ToolkitVolume;
        var includeDownloads = IncludeDownloadsInRebuild;
        var manifest = App.Services.Manifest!;
        var plan = await Task.Run(() => ToolkitRebuild.Plan(root, manifest, includeDownloads));
        var listed = string.Join("\n", plan.Items.Take(6).Select(i => i.RelativePath));
        var more = plan.Items.Count > 6 ? $"\nand {plan.Items.Count - 6} more" : string.Empty;
        var downloadsNote = includeDownloads
            ? "\n\nLedger-verified downloads written by ForgerEMS are included in this removal. Your own files and modified files stay."
            : "\n\nYour own files, and the tools and ISOs already downloaded, stay.";
        var confirmed = await App.ConfirmAsync(
            "Rebuild the toolkit?",
            (plan.Items.Count == 0
                ? $"Nothing ForgerEMS wrote was found to remove in:\n{root}\n\nThe layout will be added again."
                : $"{plan.Items.Count} files that ForgerEMS wrote will be removed and written again in:\n{root}\n\n{listed}{more}") +
            downloadsNote,
            "Rebuild");
        if (!confirmed)
        {
            return;
        }

        using var operation = Begin("Rebuilding the toolkit");
        var completed = false;
        try
        {
            if (!await VerifyTargetReadyForWriteAsync(root, operation.Token))
            {
                return;
            }

            if (Folder != root || !ReferenceEquals(selectedVolume, App.ToolkitVolume))
            {
                App.Log.Error("Selection changed. Preview the rebuild again.");
                return;
            }

            var removal = await Task.Run(() => ToolkitRebuild.Apply(root, plan, operation.Token));
            foreach (var problem in plan.Problems.Concat(removal.Failed))
            {
                App.Log.Warning(problem);
            }

            if (removal.DriveLost)
            {
                App.Log.Error("The drive was disconnected. Reconnect it and run the rebuild again.");
                return;
            }

            if (removal.Failed.Count != 0 || !await VerifyTargetReadyForWriteAsync(root, operation.Token))
            {
                App.Log.Error("Rebuild stopped before setup. Review the drive and preview again.");
                return;
            }

            if (Folder != root || !ReferenceEquals(selectedVolume, App.ToolkitVolume))
            {
                App.Log.Error("Selection changed. Preview the rebuild again.");
                return;
            }

            var result = await Task.Run(() => ToolkitBuilder.BuildLayout(manifest, root, categories, operation.Token));
            foreach (var error in result.Errors)
            {
                App.Log.Warning(error);
            }

            App.Log.Success($"Rebuilt: removed {removal.Removed} files, added {result.ReadmesWritten} notes and {result.ShortcutsWritten} shortcuts.");
            completed = true;
        }
        catch (OperationCanceledException)
        {
            App.Log.Info("Rebuild cancelled. Run it again to finish.");
        }
        finally
        {
            ClearOperation(operation);
            IsBusy = false;
        }

        if (completed)
        {
            await InspectAsync(fullVerify: false);
        }
    }

    private Func<CancellationToken, Task<bool>> CaptureWriteCheck(string root)
    {
        var expected = App.ToolkitVolume;
        return async token =>
        {
            if (expected is not null)
            {
                var scan = await App.Services.Drives.ScanAsync(token).ConfigureAwait(false);
                if (scan.ResolveForWrite(expected) is null) return false;
            }
            return Folder == root && ReferenceEquals(expected, App.ToolkitVolume);
        };
    }

    private async Task DownloadAsync()
    {
        var root = Folder;
        var checkTarget = CaptureWriteCheck(root);
        if (!ValidateSafeTargetRoot(root))
        {
            return;
        }

        var categories = SelectedCategories;
        var missing = App.Services.Manifest!.Items
            .Where(i => i.Kind == ToolkitItemKind.ManagedFile && categories.Contains(i.CategoryId))
            .Where(i => ToolkitPaths.TryResolve(root, i.Destination, out var path, out _) && !File.Exists(path))
            .ToList();
        if (missing.Count == 0)
        {
            App.Log.Info("No downloads are missing for the selected categories.");
            return;
        }

        var confirmed = await App.ConfirmAsync(
            $"Download {missing.Count} missing {(missing.Count == 1 ? "item" : "items")}?",
            "Files come from the official vendor and are kept only if their SHA-256 matches the vendor's published value. " +
            "Some are several gigabytes. Items without a verifiable source get a shortcut to the official page instead.",
            "Download");
        if (!confirmed)
        {
            return;
        }

        using var operation = Begin("Downloading");
        var done = 0;
        var failed = 0;
        var completed = false;
        try
        {
            if (!await VerifyTargetReadyForWriteAsync(root, operation.Token))
            {
                return;
            }

            foreach (var item in missing)
            {
                operation.Token.ThrowIfCancellationRequested();
                Progress = 100.0 * done / missing.Count;
                OperationText = $"Downloading {item.Name} ({done + 1} of {missing.Count})";
                var report = await Task.Run(() => App.Services.Downloader!.DownloadAsync(item, root, false, operation.Token, checkTarget));
                done++;
                switch (report.Outcome)
                {
                    case ManagedDownloadOutcome.Downloaded:
                        App.Log.Success($"{item.Name}: {report.Detail}");
                        break;
                    case ManagedDownloadOutcome.Failed:
                        failed++;
                        App.Log.Error($"{item.Name}: {report.Detail}");
                        break;
                    default:
                        App.Log.Warning($"{item.Name}: {report.Detail}");
                        break;
                }
            }

            App.Log.Add($"Downloads finished. {failed} failed.", failed == 0 ? LogSeverity.Success : LogSeverity.Warning);
            completed = true;
        }
        catch (OperationCanceledException)
        {
            App.Log.Info($"Downloads cancelled after {done} of {missing.Count}.");
        }
        finally
        {
            ClearOperation(operation);
            IsBusy = false;
        }

        if (completed)
        {
            await InspectAsync(fullVerify: false);
        }
    }

    /// <summary>Mode B — Updates outdated ForgerEMS-owned downloads, preserves user files, cleans temp files and rotates ForgerEMS logs.</summary>
    private async Task UpdateToolkitAsync()
    {
        var root = Folder;
        var checkTarget = CaptureWriteCheck(root);
        if (!ValidateSafeTargetRoot(root))
        {
            return;
        }

        var categories = SelectedCategories;
        var managedItems = App.Services.Manifest!.Items
            .Where(i => i.Kind == ToolkitItemKind.ManagedFile && categories.Contains(i.CategoryId))
            .ToList();
        if (managedItems.Count == 0)
        {
            App.Log.Info("No managed downloads are included in the selected categories.");
            return;
        }

        var confirmed = await App.ConfirmAsync(
            $"Update toolkit ({managedItems.Count} managed {(managedItems.Count == 1 ? "item" : "items")})?",
            $"ForgerEMS will check official sources for updates, verify SHA-256 checksums before replacing ForgerEMS-owned files, " +
            $"clear unfinished downloads and rotate old ForgerEMS logs in:\n{root}\n\n" +
            "Your own files are preserved. If a non-ForgerEMS file sits at a download path, it is moved aside to _forgerems/kept-files instead of overwritten.",
            "Update toolkit");
        if (!confirmed)
        {
            return;
        }

        using var operation = Begin("Updating toolkit");
        var done = 0;
        var updated = 0;
        var failed = 0;
        var completed = false;
        try
        {
            if (!await VerifyTargetReadyForWriteAsync(root, operation.Token))
            {
                return;
            }

            var maintenance = await Task.Run(() => ToolkitMaintenance.CleanTemporaryFilesAndRotateLogs(root), operation.Token);
            foreach (var warning in maintenance.Warnings)
            {
                App.Log.Warning(warning);
            }

            if (maintenance.TempItemsRemoved > 0 || maintenance.OldLogsRemoved > 0)
            {
                App.Log.Info($"Cleaned {maintenance.TempItemsRemoved} temporary file(s) and rotated {maintenance.OldLogsRemoved} old log(s).");
            }

            foreach (var item in managedItems)
            {
                operation.Token.ThrowIfCancellationRequested();
                Progress = 100.0 * done / managedItems.Count;
                OperationText = $"Checking {item.Name} ({done + 1} of {managedItems.Count})";
                var report = await Task.Run(() =>
                    App.Services.Downloader!.DownloadAsync(item, root, true, operation.Token, checkTarget));
                done++;
                switch (report.Outcome)
                {
                    case ManagedDownloadOutcome.Downloaded:
                        updated++;
                        App.Log.Success($"{item.Name}: {report.Detail}");
                        break;
                    case ManagedDownloadOutcome.AlreadyPresent:
                        App.Log.Info($"{item.Name}: {report.Detail}");
                        break;
                    case ManagedDownloadOutcome.Failed:
                        failed++;
                        App.Log.Error($"{item.Name}: {report.Detail}");
                        break;
                    default:
                        App.Log.Warning($"{item.Name}: {report.Detail}");
                        break;
                }
            }

            App.Log.Add($"Toolkit update finished. {updated} updated, {failed} failed.",
                failed == 0 ? LogSeverity.Success : LogSeverity.Warning);
            completed = true;
        }
        catch (OperationCanceledException)
        {
            App.Log.Info($"Toolkit update cancelled after {done} of {managedItems.Count}.");
        }
        finally
        {
            ClearOperation(operation);
            IsBusy = false;
        }

        if (completed)
        {
            await InspectAsync(fullVerify: false);
        }
    }

    public void Dispose()
    {
        var active = Interlocked.Exchange(ref _operation, null);
        if (active is null)
        {
            return;
        }

        try
        {
            active.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }

        active.Dispose();
    }

    private CancellationTokenSource Begin(string text)
    {
        var next = new CancellationTokenSource();
        var previous = Interlocked.Exchange(ref _operation, next);
        previous?.Dispose();
        Progress = 0;
        OperationText = text;
        IsBusy = true;
        return next;
    }

    private void ClearOperation(CancellationTokenSource operation)
    {
        Interlocked.CompareExchange(ref _operation, null, operation);
    }
}
