using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using ForgerEMS.Core.Rebuild;
using VentoyToolkitSetup.Wpf.ViewModels;
using Xunit;

namespace ForgerEMS.Wpf.Tests;

/// <summary>The Full Rebuild window: what it takes before anything destructive happens.</summary>
public sealed class FullRebuildViewModelTests
{
    private static UsbDisk Disk(int number, string id, string letter = "E", string label = "STICK", bool system = false) =>
        new(number, id, id, $"Acme {id}", 32_000_000_000, "USB", system, false, false,
            new[] { new UsbVolume(letter, label, "exFAT", 31_000_000_000) });

    internal sealed class Fake : IFullRebuildOperations
    {
        public List<UsbDisk> Disks = new() { Disk(2, "AAA", "E"), Disk(3, "BBB", "F") };
        public List<string> Log = new();
        public bool Elevated = true;
        public bool ConfirmAnswer = true;
        public Action? AfterErase;
        public bool TargetUnchanged = true;
        public bool Fresh = true;
        public EraseOutcome EraseResult = new(true, "E", "");
        public RebuildPlan Plan = new(new[] { new RebuildItem("README.html", "Page ForgerEMS generated", 1, false) }, Array.Empty<string>());

        public bool IsElevated => Elevated;
        public string? SystemDrive => "C:";
        public string ApplicationPath => @"C:\Program Files\ForgerEMS";
        public long RequiredToolkitBytes { get; set; }
        public Task<IReadOnlyList<UsbDisk>> ListDisksAsync() => Task.FromResult<IReadOnlyList<UsbDisk>>(Disks.ToList());

        public Task<EraseOutcome> EraseAsync(UsbDisk disk, string confirmation)
        {
            Log.Add($"erase {disk.Number} '{confirmation}'");
            AfterErase?.Invoke();
            return Task.FromResult(EraseResult);
        }

        public Task<EraseOutcome> LaunchVentoyAsync()
        {
            Log.Add("ventoy");
            return Task.FromResult(new EraseOutcome(true, "", ""));
        }

        public Task<RebuildPlan> PlanRebuildAsync(string root, bool includeDownloads) => Task.FromResult(Plan);

        public Task<RebuildResult> ApplyRebuildAsync(string root, RebuildPlan plan)
        {
            Log.Add($"remove {plan.Items.Count} on {root}");
            return Task.FromResult(new RebuildResult(plan.Items.Count, Array.Empty<string>(), false));
        }

        public bool LooksFreshlyFormatted(string root) => Fresh;

        public Task SetupToolkitAsync(string root, UsbDisk? confirmedDisk = null)
        {
            Log.Add($"setup {root}");
            return Task.CompletedTask;
        }

        public Action? DuringConfirmation;
        public bool Confirm(string title, string message)
        {
            DuringConfirmation?.Invoke();
            return ConfirmAnswer;
        }
        public bool DisconnectAfterRemoval;
        public bool VerifyTargetUnchanged(string root) => TargetUnchanged && (!DisconnectAfterRemoval || Log.Count == 0);
        public void RestartAsAdministrator() => Log.Add("restart");
    }

    private static FullRebuildViewModel EraseModel(Fake fake, bool ventoy = false)
    {
        var model = new FullRebuildViewModel(fake, @"E:\", "STICK") { IsEraseMode = true, InstallVentoy = ventoy };
        model.RefreshDisksCommand.Execute(null);
        return model;
    }

    private static void Choose(FullRebuildViewModel model, int number, string? typed = null)
    {
        model.SelectedDisk = model.Disks.Single(row => row.Disk.Number == number);
        model.ConfirmationText = typed ?? $"ERASE DISK {number}";
    }

    [Fact]
    public void DriveChangeAfterRemovalStopsSetup()
    {
        var fake = new Fake { DisconnectAfterRemoval = true };
        var model = new FullRebuildViewModel(fake, @"E:\", "STICK") { IsToolkitMode = true };
        model.PreviewCommand.Execute(null);
        model.RebuildCommand.Execute(null);
        Assert.Single(fake.Log);
        Assert.Contains("disconnected", model.Status);
    }

    [Fact]
    public void NothingIsChosenForTheUser()
    {
        var model = new FullRebuildViewModel(new Fake(), @"E:\", "STICK");

        Assert.False(model.IsToolkitMode);
        Assert.False(model.IsEraseMode);
        Assert.False(model.EraseCommand.CanExecute(null));
        Assert.False(model.RebuildCommand.CanExecute(null));

        model.IsEraseMode = true;
        model.RefreshDisksCommand.Execute(null);

        Assert.Equal(2, model.Disks.Count);
        Assert.Null(model.SelectedDisk);
        Assert.False(model.CanEnterConfirmation);
        Assert.Contains("Select", model.ConfirmationPrompt);
        Assert.False(model.EraseCommand.CanExecute(null));
    }

    [Fact]
    public void Erasing_NeedsTheExactPhraseForTheChosenDrive()
    {
        var model = EraseModel(new Fake());

        Choose(model, 2, "ERASE DISK 3");
        Assert.True(model.CanEnterConfirmation);
        Assert.False(model.EraseCommand.CanExecute(null));
        model.ConfirmationText = "ERASE DISK 2";
        Assert.True(model.EraseCommand.CanExecute(null));

        // Choosing another drive withdraws the confirmation.
        model.SelectedDisk = model.Disks[1];
        Assert.Equal(string.Empty, model.ConfirmationText);
        Assert.False(model.EraseCommand.CanExecute(null));
    }

    [Fact]
    public void ADriveThatMayNotBeErased_SaysWhy_AndCannotBeConfirmed()
    {
        var fake = new Fake();
        fake.Disks = new() { Disk(0, "SYS", "D", system: true) };
        var model = EraseModel(fake);

        Choose(model, 0);

        Assert.Contains("starts or runs from", model.BlockReason);
        Assert.False(model.CanEnterConfirmation);
        Assert.False(model.EraseCommand.CanExecute(null));
        Assert.Empty(fake.Log);
    }

    [Fact]
    public void WithoutAdministratorRights_NothingCanBeErased()
    {
        var fake = new Fake { Elevated = false };
        var model = EraseModel(fake);

        Assert.Empty(model.Disks);
        Assert.False(model.RefreshDisksCommand.CanExecute(null));
        Assert.False(model.EraseCommand.CanExecute(null));
        Assert.True(model.NeedsAdministrator);

        model.RestartCommand.Execute(null);
        Assert.Equal(new[] { "restart" }, fake.Log);
    }

    [Fact]
    public void SayingNoToTheLastQuestion_ErasesNothing()
    {
        var fake = new Fake { ConfirmAnswer = false };
        var model = EraseModel(fake);
        Choose(model, 2);

        model.EraseCommand.Execute(null);

        Assert.Empty(fake.Log);
        Assert.Equal("Nothing was erased.", model.Status);
    }

    [Fact]
    public void DecliningTheFinalDialogDoesNotLaunchVentoy()
    {
        var fake = new Fake { ConfirmAnswer = false };
        var model = EraseModel(fake, ventoy: true);
        Choose(model, 2);

        model.EraseCommand.Execute(null);

        Assert.Empty(fake.Log);
        Assert.False(model.WaitingForVentoy);
        Assert.Equal(string.Empty, model.ConfirmationText);
    }

    [Fact]
    public void TwoDrivesThatLookAlikeInVentoy_MustBeReducedToOne()
    {
        var fake = new Fake();
        var model = EraseModel(fake, ventoy: true);
        fake.Disks[1] = fake.Disks[1] with { Model = fake.Disks[0].Model };
        model.RefreshDisksCommand.Execute(null);
        Choose(model, 2);

        Assert.Contains("looks the same", model.BlockReason);
        Assert.False(model.EraseCommand.CanExecute(null));

        // Changing the method invalidates the previous confirmation.
        model.InstallVentoy = false;
        Assert.False(model.EraseCommand.CanExecute(null));
        model.ConfirmationText = "ERASE DISK 2";
        Assert.True(model.EraseCommand.CanExecute(null));
    }

    [Fact]
    public void ChoosingAnotherDriveWhileVentoyIsOpen_StartsAgain()
    {
        var model = EraseModel(new Fake(), ventoy: true);
        Choose(model, 2);
        model.EraseCommand.Execute(null);

        model.SelectedDisk = model.Disks[1];

        Assert.False(model.WaitingForVentoy);
        Assert.False(model.ContinueAfterVentoyCommand.CanExecute(null));
    }

    [Fact]
    public void ConfirmedErase_ErasesThatDisk_ThenBuildsTheToolkit()
    {
        var fake = new Fake();
        var model = EraseModel(fake);
        Choose(model, 2);

        model.EraseCommand.Execute(null);

        Assert.Equal(new[] { "erase 2 'ERASE DISK 2'", @"setup E:\" }, fake.Log);
    }

    [Fact]
    public void AReassignedDriveLetterAfterEraseStopsSetup()
    {
        var fake = new Fake();
        var model = EraseModel(fake);
        Choose(model, 2);
        fake.AfterErase = () => fake.Disks[0] = Disk(2, "Replacement", "E");

        model.EraseCommand.Execute(null);

        Assert.Equal(new[] { "erase 2 'ERASE DISK 2'" }, fake.Log);
        Assert.Contains("Toolkit setup stopped", model.Status);
    }

    [Fact]
    public void ChangingModeRequiresNewConsent()
    {
        var model = EraseModel(new Fake());
        Choose(model, 2);
        model.IsToolkitMode = true;
        model.IsEraseMode = true;

        Assert.Equal(string.Empty, model.ConfirmationText);
        Assert.False(model.EraseCommand.CanExecute(null));
    }

    [Fact]
    public void DriveReplacedDuringFinalDialogNeverReachesErase()
    {
        var fake = new Fake();
        var model = EraseModel(fake);
        Choose(model, 2);
        fake.DuringConfirmation = () => fake.Disks[0] = Disk(2, "ZZZ", "E");
        model.EraseCommand.Execute(null);
        Assert.Empty(fake.Log);
        Assert.Empty(model.ConfirmationText);
        Assert.Contains("changed", model.Status);
    }

    [Fact]
    public void ADriveSwappedAfterItWasChosen_IsNotErased()
    {
        var fake = new Fake();
        var model = EraseModel(fake);
        Choose(model, 2);
        fake.Disks[0] = Disk(2, "ZZZ", "E");

        model.EraseCommand.Execute(null);

        Assert.Empty(fake.Log);
        Assert.Contains("Nothing was erased", model.Status);
    }

    [Fact]
    public void AFailedErase_DoesNotGoOnToSetup()
    {
        var fake = new Fake { EraseResult = new(false, "", "The disk was disconnected.") };
        var model = EraseModel(fake);
        Choose(model, 2);

        model.EraseCommand.Execute(null);

        Assert.Equal(new[] { "erase 2 'ERASE DISK 2'" }, fake.Log);
        Assert.Equal("The disk was disconnected.", model.Status);
    }

    [Fact]
    public void WithVentoy_TheToolkitIsBuiltOnlyIfTheChosenDriveGotVentoy()
    {
        var fake = new Fake();
        var model = EraseModel(fake, ventoy: true);
        Choose(model, 2);
        model.EraseCommand.Execute(null);
        Assert.True(model.WaitingForVentoy);

        // Ventoy was put on the other stick instead.
        fake.Disks[1] = Disk(3, "BBB", "F", "Ventoy");
        model.ContinueAfterVentoyCommand.Execute(null);
        Assert.Equal(new[] { "ventoy" }, fake.Log);

        fake.Disks[0] = Disk(2, "AAA", "G", "Ventoy");
        model.ContinueAfterVentoyCommand.Execute(null);
        Assert.Equal(new[] { "ventoy", @"setup G:\" }, fake.Log);
    }

    [Fact]
    public void WithVentoy_ADriveThatStillHoldsFiles_IsNotTreatedAsNew()
    {
        var fake = new Fake { Fresh = false };
        fake.Disks[0] = Disk(2, "AAA", "E", "Ventoy");
        var model = EraseModel(fake, ventoy: true);
        Choose(model, 2);
        model.EraseCommand.Execute(null);

        model.ContinueAfterVentoyCommand.Execute(null);

        Assert.Equal(new[] { "ventoy" }, fake.Log);
    }

    [Fact]
    public void ToolkitOnly_ShowsWhatWillGo_AndAsksBeforeRemovingIt()
    {
        var fake = new Fake { ConfirmAnswer = false };
        var model = new FullRebuildViewModel(fake, @"E:\", "STICK") { IsToolkitMode = true };
        Assert.False(model.RebuildCommand.CanExecute(null));

        model.PreviewCommand.Execute(null);
        Assert.Single(model.PlannedFiles);
        model.RebuildCommand.Execute(null);
        Assert.Empty(fake.Log);

        fake.ConfirmAnswer = true;
        model.RebuildCommand.Execute(null);
        Assert.Equal(new[] { @"remove 1 on E:\", @"setup E:\" }, fake.Log);
    }

    [Fact]
    public void ChangingWhatIsIncluded_NeedsANewPreview()
    {
        var model = new FullRebuildViewModel(new Fake(), @"E:\", "STICK") { IsToolkitMode = true };
        model.PreviewCommand.Execute(null);

        model.IncludeDownloads = true;

        Assert.Empty(model.PlannedFiles);
        Assert.False(model.RebuildCommand.CanExecute(null));
    }

    [Fact]
    public void ToolkitOnly_RefusesRebuildWhenTargetDriveSwapped()
    {
        var fake = new Fake { TargetUnchanged = false };
        var model = new FullRebuildViewModel(fake, @"E:\", "STICK") { IsToolkitMode = true };
        model.PreviewCommand.Execute(null);

        model.RebuildCommand.Execute(null);

        Assert.Empty(fake.Log);
        Assert.Contains("changed or been removed", model.Status, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void WithVentoy_RefusesToContinueWhenDiskSerialChanged()
    {
        var fake = new Fake();
        var model = EraseModel(fake, ventoy: true);
        Choose(model, 2);
        model.EraseCommand.Execute(null);
        Assert.True(model.WaitingForVentoy);

        fake.Disks[0] = fake.Disks[0] with
        {
            SerialNumber = "DIFFERENT-SERIAL",
            Volumes = new[] { new UsbVolume("G", "Ventoy", "exFAT", 31_000_000_000) }
        };
        model.ContinueAfterVentoyCommand.Execute(null);

        Assert.Equal(new[] { "ventoy" }, fake.Log);
        Assert.True(model.WaitingForVentoy);
    }
}
