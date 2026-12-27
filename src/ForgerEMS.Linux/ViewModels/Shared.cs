using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Threading.Tasks;
using VentoyToolkitSetup.Wpf.Infrastructure;
using VentoyToolkitSetup.Wpf.Models;

namespace ForgerEMS.Linux.ViewModels;

/// <summary>Things only the window can do.</summary>
public interface IDialogs
{
    Task<string?> PickFolderAsync(string title, string? startPath);
    Task CopyTextAsync(string text);
    Task<string?> PickFileAsync(string title, string? startPath, string[] patterns) => Task.FromResult<string?>(null);
}

public enum StatusKind
{
    Neutral,
    Good,
    Attention,
    Problem,
    Busy
}

/// <summary>The activity log shown in the window and written to the state directory.</summary>
public sealed class ActivityLog : ObservableObject
{
    private const int MaxEntries = 400;
    private readonly string? _file;
    private string _latest = "Ready";

    public ActivityLog(string? file = null)
    {
        _file = file;
    }

    public ObservableCollection<LogLine> Entries { get; } = new();

    public string Latest
    {
        get => _latest;
        private set => SetProperty(ref _latest, value);
    }

    public void Info(string text) => Add(text, LogSeverity.Info);
    public void Success(string text) => Add(text, LogSeverity.Success);
    public void Warning(string text) => Add(text, LogSeverity.Warning);
    public void Error(string text) => Add(text, LogSeverity.Error);

    public void Add(string text, LogSeverity severity)
    {
        var line = new LogLine(DateTimeOffset.Now, text, severity);
        Entries.Add(line);
        while (Entries.Count > MaxEntries)
        {
            Entries.RemoveAt(0);
        }

        Latest = text;

        if (_file is null)
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            var info = new FileInfo(_file);
            if (info.Exists && info.Length > 2 * 1024 * 1024)
            {
                File.Move(_file, _file + ".1", overwrite: true);
            }

            File.AppendAllText(_file, $"{line.Timestamp:u} {severity} {text}{Environment.NewLine}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Logging must never take the app down.
        }
    }
}

public abstract class PageViewModel : ObservableObject
{
    protected PageViewModel(AppContextViewModel app, string title, string summary, string iconKey)
    {
        App = app;
        Title = title;
        Summary = summary;
        IconKey = iconKey;
    }

    public AppContextViewModel App { get; }
    public string Title { get; }
    public string Summary { get; }
    public string IconKey { get; }

    /// <summary>Called when the page is opened.</summary>
    public virtual void Activate()
    {
    }
}
