using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using VentoyToolkitSetup.Wpf.Models;
using VentoyToolkitSetup.Wpf.Services;

namespace ForgerEMS.Linux.ViewModels;

public sealed record DriverFilter(string Name, DriverHubCategory? Category);

public sealed class DriverHubPage : PageViewModel
{
    private string _search = string.Empty;
    private DriverFilter _filter;
    private DriverHubEntry? _selected;

    public DriverHubPage(AppContextViewModel app)
        : base(app, "Driver Hub", "Official vendor pages for drivers and firmware. Nothing is installed automatically.", "IconChip")
    {
        Filters = new[]
        {
            new DriverFilter("All sources", null),
            new DriverFilter("Linux drivers", DriverHubCategory.LinuxDrivers),
            new DriverFilter("Graphics", DriverHubCategory.Gpu),
            new DriverFilter("Computer makers", DriverHubCategory.OemSupport),
            new DriverFilter("Chipset, storage, network", DriverHubCategory.ChipsetStorageNetwork),
            new DriverFilter("BIOS and firmware", DriverHubCategory.BiosFirmware),
            new DriverFilter("Vendor portals", DriverHubCategory.ManualVendorPortals)
        };
        _filter = Filters[0];

        OpenCommand = new AsyncCommand(() => app.OpenAsync(Selected!.EffectiveOfficialPageUrl), app.Report, () => Selected is not null);
        CopyCommand = new AsyncCommand(CopyAsync, app.Report, () => Selected is not null);
        AddShortcutCommand = new Command(AddShortcut, () => Selected is { CanAddShortcutToUsb: true } && HasFolder);
        app.ToolkitFolderChanged += (_, _) => RefreshFolder();
        Rebuild();
    }

    public IReadOnlyList<DriverFilter> Filters { get; }
    public ObservableCollection<DriverHubEntry> Entries { get; } = new();

    public AsyncCommand OpenCommand { get; }
    public AsyncCommand CopyCommand { get; }
    public Command AddShortcutCommand { get; }

    public string Search
    {
        get => _search;
        set
        {
            if (SetProperty(ref _search, value ?? string.Empty))
            {
                Rebuild();
            }
        }
    }

    public DriverFilter Filter
    {
        get => _filter;
        set
        {
            if (value is not null && SetProperty(ref _filter, value))
            {
                Rebuild();
            }
        }
    }

    public DriverHubEntry? Selected
    {
        get => _selected;
        set
        {
            if (SetProperty(ref _selected, value))
            {
                OnPropertyChanged(nameof(HasSelection));
                OpenCommand.Refresh();
                CopyCommand.Refresh();
                AddShortcutCommand.Refresh();
            }
        }
    }

    public bool HasSelection => Selected is not null;
    public bool HasNoEntries => Entries.Count == 0;
    public string CountText => Entries.Count == 1 ? "1 source" : $"{Entries.Count} sources";
    public bool HasFolder => Directory.Exists(App.ToolkitFolder);

    public string ShortcutHint => HasFolder
        ? $"Shortcuts are added to {App.ToolkitFolder}"
        : "Choose a toolkit folder on the Toolkit page to add shortcuts to a drive.";

    public override void Activate() => RefreshFolder();

    private void RefreshFolder()
    {
        OnPropertyChanged(nameof(HasFolder));
        OnPropertyChanged(nameof(ShortcutHint));
        AddShortcutCommand.Refresh();
    }

    private void Rebuild()
    {
        var keep = Selected?.Id;
        Entries.Clear();
        var terms = Search.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        foreach (var entry in DriverHubCatalog.All
                     .Where(e => Filter.Category is null || e.Category == Filter.Category)
                     .Where(e => terms.All(term => Matches(e, term)))
                     .OrderByDescending(e => e.IsLinuxGuidance)
                     .ThenBy(e => e.Vendor, StringComparer.CurrentCultureIgnoreCase)
                     .ThenBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            Entries.Add(entry);
        }

        Selected = Entries.FirstOrDefault(e => e.Id == keep) ?? Entries.FirstOrDefault();
        OnPropertyChanged(nameof(HasNoEntries));
        OnPropertyChanged(nameof(CountText));
    }

    private static bool Matches(DriverHubEntry entry, string term) =>
        entry.Name.Contains(term, StringComparison.CurrentCultureIgnoreCase) ||
        entry.Vendor.Contains(term, StringComparison.CurrentCultureIgnoreCase) ||
        entry.Description.Contains(term, StringComparison.CurrentCultureIgnoreCase) ||
        entry.Tags.Any(tag => tag.Contains(term, StringComparison.CurrentCultureIgnoreCase));

    private async Task CopyAsync()
    {
        if (App.Dialogs is null || Selected is null)
        {
            return;
        }

        await App.Dialogs.CopyTextAsync(Selected.EffectiveOfficialPageUrl);
        App.Log.Info($"Copied link: {Selected.Name}");
    }

    private void AddShortcut()
    {
        var result = DriverHubUsbShortcutService.CreateShortcut(App.ToolkitFolder, Selected);
        if (result.Succeeded)
        {
            App.Log.Success($"{result.Message} {result.RelativePath}");
        }
        else
        {
            App.Log.Warning(result.Message);
        }
    }
}
