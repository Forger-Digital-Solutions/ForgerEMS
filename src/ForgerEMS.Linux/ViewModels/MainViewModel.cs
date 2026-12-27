using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ForgerEMS.Linux.Documents;
using ForgerEMS.Linux.Platform;
using VentoyToolkitSetup.Wpf.Infrastructure;
using VentoyToolkitSetup.Wpf.Services;

namespace ForgerEMS.Linux.ViewModels;

public sealed class MainViewModel : ObservableObject, IDisposable
{
    private readonly TermsConsentStore _consent;
    private PageViewModel _currentPage;
    private bool _isConsentRequired;
    private bool _agreementChecked;
    private bool _sharingChecked;
    private bool _isLogOpen;
    private string _consentError = string.Empty;

    public MainViewModel(AppServices services)
    {
        Log = new ActivityLog(services.Paths.LogFile);
        App = new AppContextViewModel(services, Log);

        Pages = new PageViewModel[]
        {
            new OverviewPage(App),
            new DrivesPage(App),
            new StorageIntelligencePage(App),
            new BenchmarkCenterPage(App),
            new CapacityValidatorPage(App),
            new ToolkitPage(App),
            new BackupRecoveryPage(App),
            new ImageInspectorPage(App),
            new DriverHubPage(App),
            new SystemPage(App),
            new SettingsPage(App)
        };
        _currentPage = Pages[0];
        App.Navigate = title => CurrentPage = Pages.First(p => p.Title == title);

        _consent = new TermsConsentStore(services.Paths.ConfigDirectory);
        _isConsentRequired = !_consent.HasCurrentAcceptance(AppReleaseInfo.Version, AppReleaseInfo.DisplayVersion, out _);

        AcceptTermsCommand = new Command(AcceptTerms, () => AgreementChecked && SharingChecked);
        DeclineTermsCommand = new Command(() => ExitRequested?.Invoke(this, EventArgs.Empty));
        ShowTermsCommand = new Command(() => App.ShowDocument("Terms of Use", LinuxDocumentTexts.Terms()));
        ShowPrivacyCommand = new Command(() => App.ShowDocument("Privacy", LinuxDocumentTexts.Privacy()));
        ToggleLogCommand = new Command(() => IsLogOpen = !IsLogOpen);

        Log.Info($"{AppReleaseInfo.DisplayVersion} for Linux started.");
    }

    public AppContextViewModel App { get; }
    public ActivityLog Log { get; }
    public IReadOnlyList<PageViewModel> Pages { get; }
    public event EventHandler? ExitRequested;

    public PageViewModel CurrentPage
    {
        get => _currentPage;
        set
        {
            if (value is not null && SetProperty(ref _currentPage, value))
            {
                value.Activate();
            }
        }
    }

    public string Version => "v" + AppReleaseInfo.Version;

    public bool IsConsentRequired
    {
        get => _isConsentRequired;
        private set
        {
            if (SetProperty(ref _isConsentRequired, value))
            {
                OnPropertyChanged(nameof(IsReady));
            }
        }
    }

    public bool IsReady => !IsConsentRequired;
    public string AgreementText => TermsConsentStore.RequiredAgreementText;
    public string SharingText => TermsConsentStore.RequiredSharingNoticeText;
    public string TermsRevision => $"Document revision {TermsConsentStore.CurrentTermsRevisionDate}";

    public bool AgreementChecked
    {
        get => _agreementChecked;
        set
        {
            if (SetProperty(ref _agreementChecked, value))
            {
                AcceptTermsCommand.Refresh();
            }
        }
    }

    public bool SharingChecked
    {
        get => _sharingChecked;
        set
        {
            if (SetProperty(ref _sharingChecked, value))
            {
                AcceptTermsCommand.Refresh();
            }
        }
    }

    public string ConsentError
    {
        get => _consentError;
        private set => SetProperty(ref _consentError, value);
    }

    public Command AcceptTermsCommand { get; }
    public Command DeclineTermsCommand { get; }
    public Command ShowTermsCommand { get; }
    public Command ShowPrivacyCommand { get; }
    public Command ToggleLogCommand { get; }

    public bool IsLogOpen
    {
        get => _isLogOpen;
        set => SetProperty(ref _isLogOpen, value);
    }

    /// <summary>Runs the first scan. Nothing touches drives until the terms are accepted.</summary>
    public async System.Threading.Tasks.Task StartAsync()
    {
        if (IsConsentRequired)
        {
            return;
        }

        await App.RefreshDrivesAsync();
        CurrentPage.Activate();

        if (App.Services.Preferences.Current.CheckForUpdatesOnStart)
        {
            await Pages.OfType<SettingsPage>().Single().CheckForUpdatesAsync();
        }
    }

    private async void AcceptTerms()
    {
        try
        {
            _consent.SaveAccepted(AppReleaseInfo.Version, AppReleaseInfo.DisplayVersion, DateTimeOffset.UtcNow);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ConsentError = "Your acceptance could not be saved: " + ex.Message;
            return;
        }

        IsConsentRequired = false;
        try
        {
            await StartAsync();
        }
        catch (Exception ex)
        {
            App.Report(ex);
        }
    }

    public void Dispose()
    {
        foreach (var page in Pages)
        {
            if (page is IDisposable disposable)
            {
                disposable.Dispose();
            }
        }
    }
}
