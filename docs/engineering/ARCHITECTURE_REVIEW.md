# Architecture review

## Layout

```text
src/ForgerEMS.Core    net10.0           rules and engines shared by both apps
src/ForgerEMS.Wpf     net10.0-windows   Windows app (WPF) + PowerShell backend
src/ForgerEMS.Linux   net10.0           Linux app (Avalonia): Platform, ViewModels, Views
backend/              PowerShell        Windows-only toolkit, Ventoy and scan scripts
manifests/            JSON              one toolkit catalog for both platforms
tests/ForgerEMS.Wpf.Tests     xUnit, needs Windows (run here under Wine)
tests/ForgerEMS.Linux.Tests   xUnit, runs on Linux
```

`ForgerEMS.sln` holds the Windows app and Core. `ForgerEMS.Linux.sln` holds Core
and the Linux app, so the Windows build and release tooling never restore
Avalonia.

## Decisions

| Decision | Why | Cost |
| --- | --- | --- |
| Native Linux UI in Avalonia; Windows stays WPF | A real Linux app without rewriting a working Windows app | Two view layers |
| Extract Core by moving files, keeping namespaces | No call-site churn; history preserved | `VentoyToolkitSetup.Wpf.*` namespaces now also live in a non-WPF library |
| Re-implement toolkit build/inspect in C# for Linux | The PowerShell backend assumes Windows paths and cmdlets | Two implementations of the same manifest rules |
| Avalonia 11.3, not 12 | Chosen when the build was on the .NET 8 SDK | Can now be upgraded |
| .NET 10 LTS | .NET 8 left support in November 2026 | `dotnet` 10 SDK needed to build |
| No dependency-injection framework | Six pages and a handful of services; a record of services is enough | - |

## Debt, in order of risk

1. **`ViewModels/MainViewModel.cs` is about 14,000 lines** and
   `MainWindow.xaml` about 3,600. Every Windows change touches them. Split by
   page (USB Builder, Toolkit, Intelligence, Driver Hub, Settings), one at a time,
   with the existing XAML load tests as the safety net.
2. **Two toolkit implementations.** `ToolkitCategories.cs` mirrors rules in
   `Update-ForgerEMS.ps1`. A manifest change must be checked against both, and no
   test compares their output. Either add that parity test on Windows or move the
   Windows app onto the C# builder.
3. **Unreachable commands** (71 of 137) left from removed features.
4. **Source-text tests.** Several Windows tests assert on XAML and source strings,
   so harmless edits fail them.
5. **Windows-only code behind runtime guards in Core** (registry read in
   `DeepSensorModeResolver`). Keep this exceptional; new platform code belongs in
   the app projects.
6. `src/ForgerEMS.Core/Configuration/ForgerEmsEnvironmentConfiguration.cs` fails
   `dotnet format whitespace --verify-no-changes`. Left as it was.

## Build notes

- Cross-building the Windows projects on Linux needs `-p:EnableWindowsTargeting=true`.
- Do not mix Linux-built `bin`/`obj` folders into a Windows release build: the
  release dry run fails with MSB4181. Delete them first.
- `tools/build-release.ps1` needs Windows path separators, so Windows packages
  cannot be produced by Linux PowerShell.
