using System;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using ForgerEMS.Linux.Platform;
using ForgerEMS.Linux.ViewModels;
using ForgerEMS.Linux.Views;

namespace ForgerEMS.Linux;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var model = new MainViewModel(AppServices.CreateDefault());

            // A failure in one action is logged and the window stays open.
            Dispatcher.UIThread.UnhandledException += (_, args) =>
            {
                model.Log.Error("Unexpected error: " + args.Exception.Message);
                args.Handled = true;
            };

            desktop.MainWindow = new MainWindow(model);
        }

        base.OnFrameworkInitializationCompleted();
    }
}
