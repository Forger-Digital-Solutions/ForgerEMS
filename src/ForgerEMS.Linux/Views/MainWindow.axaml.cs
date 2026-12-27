using System;
using System.ComponentModel;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using ForgerEMS.Linux.Platform;
using ForgerEMS.Linux.ViewModels;

namespace ForgerEMS.Linux.Views;

public partial class MainWindow : Window, IDialogs
{
    private readonly DispatcherTimer _driveWatch;
    private IInputElement? _focusBeforeOverlay;

    public MainWindow()
    {
        InitializeComponent();

        // Block devices and mounts are cheap to compare, so hot-plug is picked up by polling.
        _driveWatch = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _driveWatch.Tick += async (_, _) =>
        {
            if (DataContext is MainViewModel { IsReady: true } model)
            {
                try
                {
                    await model.App.RefreshIfChangedAsync();
                }
                catch (Exception ex)
                {
                    model.App.Report(ex);
                }
            }
        };
    }

    public MainWindow(MainViewModel model) : this()
    {
        DataContext = model;
        model.App.Dialogs = this;
        model.ExitRequested += (_, _) => Close();
        model.App.PropertyChanged += OnAppPropertyChanged;
        model.Log.Entries.CollectionChanged += (_, _) =>
            Dispatcher.UIThread.Post(() => this.FindControl<ScrollViewer>("LogScroll")?.ScrollToEnd());

        Opened += async (_, _) =>
        {
            FitToWorkingArea();
            Dispatcher.UIThread.Post(FitToWorkingArea, DispatcherPriority.Loaded);

            try
            {
                await model.StartAsync();
            }
            catch (Exception ex)
            {
                model.App.Report(ex);
            }

            _driveWatch.Start();
        };
        Closed += (_, _) =>
        {
            _driveWatch.Stop();
            model.Dispose();
        };
    }

    private void FitToWorkingArea()
    {
        var screens = Screens;
        var screen = screens?.ScreenFromWindow(this) ?? screens?.Primary;
        if (screen is null && screens is { All.Count: > 0 })
        {
            screen = screens.All[0];
        }

        if (screen is null)
        {
            return;
        }

        var area = screen.WorkingArea is { Width: > 0, Height: > 0 }
            ? screen.WorkingArea
            : screen.Bounds;
        if (area.Width <= 0 || area.Height <= 0)
        {
            return;
        }

        var scaling = Math.Max(DesktopScaling, Math.Max(RenderScaling, screen.Scaling));
        var fit = WindowBoundsCalculator.FitToWorkingArea(
            Width,
            Height,
            MinWidth,
            MinHeight,
            area.X,
            area.Y,
            area.Width,
            area.Height,
            scaling,
            Position.X,
            Position.Y);

        MinWidth = fit.MinWidth;
        MinHeight = fit.MinHeight;
        if (fit.Resized)
        {
            Width = fit.Width;
            Height = fit.Height;
        }

        if (fit.Repositioned)
        {
            Position = new PixelPoint(fit.X, fit.Y);
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (DataContext is not MainViewModel model || e.Handled)
        {
            return;
        }

        if (e.Key == Key.Escape)
        {
            if (model.App.IsDocumentOpen)
            {
                model.App.IsDocumentOpen = false;
                e.Handled = true;
            }
            else if (model.App.IsConfirmOpen)
            {
                model.App.CancelConfirmCommand.Execute(null);
                e.Handled = true;
            }

            return;
        }

        // Nothing behind a dialog reacts to shortcuts.
        if (model.App.IsDocumentOpen || model.App.IsConfirmOpen)
        {
            return;
        }

        // Ctrl+1..9, Ctrl+0, and Ctrl+, switch pages; Ctrl+L shows the activity log; F5 rescans drives.
        if (e.KeyModifiers == KeyModifiers.Control && model.IsReady)
        {
            var index = MapPageShortcutIndex(e.Key, model.Pages.Count);
            if (index >= 0)
            {
                model.CurrentPage = model.Pages[index];
                e.Handled = true;
            }
            else if (e.Key == Key.L)
            {
                model.IsLogOpen = !model.IsLogOpen;
                e.Handled = true;
            }
        }
        else if (e.Key == Key.F5 && model.IsReady)
        {
            _ = model.App.RefreshDrivesAsync();
            e.Handled = true;
        }
    }

    internal static int MapPageShortcutIndex(Key key, int pageCount)
    {
        int index;
        if (key is >= Key.D1 and <= Key.D9)
        {
            index = key - Key.D1;
        }
        else if (key == Key.D0)
        {
            index = 9;
        }
        else if (key == Key.OemComma && pageCount > 0)
        {
            index = pageCount - 1;
        }
        else
        {
            return -1;
        }

        return index >= 0 && index < pageCount ? index : -1;
    }

    public async Task<string?> PickFolderAsync(string title, string? startPath)
    {
        var options = new FolderPickerOpenOptions { Title = title, AllowMultiple = false };
        if (!string.IsNullOrEmpty(startPath) && System.IO.Directory.Exists(startPath))
        {
            options.SuggestedStartLocation = await StorageProvider.TryGetFolderFromPathAsync(startPath);
        }

        var folders = await StorageProvider.OpenFolderPickerAsync(options);
        return folders.Count == 0 ? null : folders[0].TryGetLocalPath();
    }

    public async Task<string?> PickFileAsync(string title, string? startPath, string[] patterns)
    {
        var options = new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            FileTypeFilter = patterns.Length > 0
                ? new[] { new FilePickerFileType("Supported files") { Patterns = patterns } }
                : null
        };
        if (!string.IsNullOrEmpty(startPath) && System.IO.Directory.Exists(startPath))
        {
            options.SuggestedStartLocation = await StorageProvider.TryGetFolderFromPathAsync(startPath);
        }

        var files = await StorageProvider.OpenFilePickerAsync(options);
        return files.Count == 0 ? null : files[0].TryGetLocalPath();
    }

    public async Task CopyTextAsync(string text)
    {
        if (Clipboard is not null)
        {
            await Clipboard.SetTextAsync(text);
        }
    }

    private void OnAppPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (DataContext is not MainViewModel model)
        {
            return;
        }

        // Move keyboard focus into an overlay when it opens, onto the safe choice,
        // and hand it back to where it was when the last overlay closes.
        var confirm = e.PropertyName == nameof(AppContextViewModel.IsConfirmOpen);
        if (!confirm && e.PropertyName != nameof(AppContextViewModel.IsDocumentOpen))
        {
            return;
        }

        if (confirm ? model.App.IsConfirmOpen : model.App.IsDocumentOpen)
        {
            _focusBeforeOverlay ??= FocusManager?.GetFocusedElement();
            var target = confirm ? "ConfirmCancelButton" : "DocumentCloseButton";
            Dispatcher.UIThread.Post(() => this.FindControl<Button>(target)?.Focus(NavigationMethod.Tab));
        }
        else if (!model.App.IsConfirmOpen && !model.App.IsDocumentOpen && _focusBeforeOverlay is { } previous)
        {
            _focusBeforeOverlay = null;
            Dispatcher.UIThread.Post(() => previous.Focus(NavigationMethod.Tab));
        }
    }
}
