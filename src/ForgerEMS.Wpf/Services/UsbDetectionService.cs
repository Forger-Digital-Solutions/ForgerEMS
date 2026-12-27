using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using VentoyToolkitSetup.Wpf.Models;

namespace VentoyToolkitSetup.Wpf.Services;

public interface IUsbDetectionService
{
    Task<UsbDetectionResult> GetUsbTargetsAsync(CancellationToken cancellationToken = default);
}

public sealed class UsbDetectionResult
{
    public IReadOnlyList<UsbTargetInfo> Targets { get; init; } = Array.Empty<UsbTargetInfo>();

    public IReadOnlyList<string> Diagnostics { get; init; } = Array.Empty<string>();
}

public sealed class UsbDetectionService : IUsbDetectionService
{
    private readonly IPowerShellRunnerService _powerShellRunnerService;

    public UsbDetectionService(IPowerShellRunnerService powerShellRunnerService)
    {
        _powerShellRunnerService = powerShellRunnerService;
    }

    public async Task<UsbDetectionResult> GetUsbTargetsAsync(CancellationToken cancellationToken = default)
    {
        if (OperatingSystem.IsWindows() &&
            _powerShellRunnerService is PowerShellRunnerService &&
            App.CompatibilityEnvironment is not { IsWine: true })
        {
            var nativeResult = await Task.Run(() => TryEnumerateViaNativeWmi(cancellationToken), cancellationToken)
                .ConfigureAwait(false);
            if (nativeResult is not null)
            {
                return nativeResult;
            }
        }

        try
        {
            var request = new PowerShellRunRequest
            {
                DisplayName = "USB detection",
                WorkingDirectory = AppContext.BaseDirectory,
                InlineCommand = """
                    $ErrorActionPreference = 'Stop'
                    function Get-LogicalDiskByLetter {
                        param(
                            [object[]]$LogicalDisks,
                            [string]$DriveLetter
                        )

                        if ([string]::IsNullOrWhiteSpace($DriveLetter)) {
                            return $null
                        }

                        return $LogicalDisks |
                            Where-Object { $_.DeviceID -and $_.DeviceID.TrimEnd(':') -ieq $DriveLetter.TrimEnd(':') } |
                            Select-Object -First 1
                    }

                    function Format-SizeBytes {
                        param([int64]$Bytes)

                        if ($Bytes -le 0) {
                            return '0 B'
                        }

                        $units = @('B', 'KB', 'MB', 'GB', 'TB')
                        $value = [double]$Bytes
                        $unitIndex = 0
                        while ($value -ge 1024 -and $unitIndex -lt ($units.Count - 1)) {
                            $value /= 1024
                            $unitIndex++
                        }

                        return ('{0:0.#} {1}' -f $value, $units[$unitIndex])
                    }

                    function Get-PartitionTypeSignature {
                        param($Partition)

                        if ($null -eq $Partition) {
                            return ''
                        }

                        $typeParts = @(
                            [string]$Partition.Type,
                            [string]$Partition.GptType,
                            [string]$Partition.MbrType
                        ) | Where-Object { -not [string]::IsNullOrWhiteSpace($_) }

                        if ($typeParts.Count -eq 0) {
                            return ''
                        }

                        return ($typeParts -join ' | ')
                    }

                    function Test-UsbPartitionClassification {
                        param(
                            $Partition,
                            [string]$VolumeLabel,
                            [string]$FileSystem,
                            [int64]$SizeBytes
                        )

                        $partitionType = Get-PartitionTypeSignature -Partition $Partition
                        $normalizedType = if ([string]::IsNullOrWhiteSpace($partitionType)) { '' } else { $partitionType.ToUpperInvariant() }
                        $normalizedLabel = if ([string]::IsNullOrWhiteSpace($VolumeLabel)) { '' } else { $VolumeLabel.ToUpperInvariant() }
                        $normalizedFileSystem = if ([string]::IsNullOrWhiteSpace($FileSystem)) { '' } else { $FileSystem.ToUpperInvariant() }
                        $isUndersized = $SizeBytes -gt 0 -and $SizeBytes -lt 1GB
                        $hasVentoyEfiLabel = $normalizedLabel.Contains('VTOYEFI')
                        $matchesEfiType = ($null -ne $Partition -and $Partition.MbrType -eq 239) -or ($normalizedType -match 'EFI SYSTEM PARTITION|\bEFI\b|\bESP\b|C12A7328-F81F-11D2-BA4B-00A0C93EC93B')
                        $isFatLike = $normalizedFileSystem -match '^FAT'
                        $isEfiSystemPartition = $hasVentoyEfiLabel -or $matchesEfiType -or ($isUndersized -and $isFatLike)

                        [pscustomobject]@{
                            PartitionType         = $partitionType
                            IsUndersized          = $isUndersized
                            HasVentoyEfiLabel     = $hasVentoyEfiLabel
                            MatchesEfiType        = $matchesEfiType
                            IsEfiSystemPartition  = $isEfiSystemPartition
                        }
                    }

                    $items = New-Object System.Collections.Generic.List[object]
                    $diagnostics = New-Object System.Collections.Generic.List[string]
                    $logicalDisks = @(Get-CimInstance Win32_LogicalDisk -ErrorAction SilentlyContinue | Where-Object { $_.DeviceID -and $_.DriveType -in 2, 3 })
                    $systemDriveLetter = ([string]$env:SystemDrive).TrimEnd(':')

                    # Batch-fetch disk/partition metadata ONCE up front so cloud/virtual mounts (Google DriveFS, etc.)
                    # are skipped cleanly in memory without per-drive WMI/Storage round-trips.
                    $diskByNumber = @{}
                    foreach ($d in @(Get-Disk -ErrorAction SilentlyContinue)) {
                        $diskByNumber[[int]$d.Number] = $d
                    }

                    $diskDriveByIndex = @{}
                    foreach ($dd in @(Get-CimInstance Win32_DiskDrive -ErrorAction SilentlyContinue)) {
                        if ($null -ne $dd.Index) {
                            $diskDriveByIndex[[int]$dd.Index] = $dd
                        }
                    }

                    $partitionByLetter = @{}
                    $partitionsByDisk = @{}
                    foreach ($p in @(Get-Partition -ErrorAction SilentlyContinue)) {
                        $dn = [int]$p.DiskNumber
                        if (-not $partitionsByDisk.ContainsKey($dn)) {
                            $partitionsByDisk[$dn] = New-Object System.Collections.Generic.List[object]
                        }
                        $partitionsByDisk[$dn].Add($p)
                        $pl = ([string]$p.DriveLetter).Trim()
                        if ($pl.Length -eq 1 -and [char]::IsLetter($pl[0])) {
                            $partitionByLetter[$pl.ToUpperInvariant()] = $p
                        }
                    }

                    foreach ($logicalDisk in $logicalDisks) {
                        $driveLetter = $logicalDisk.DeviceID.TrimEnd(':')
                        $busType = 'Unknown'
                        $deviceBrand = ''
                        $deviceModel = ''
                        $volumeSerialNumber = ([string]$logicalDisk.VolumeSerialNumber).Trim()
                        $deviceSerialNumber = ''
                        $pnpDeviceId = ''
                        $partitionType = ''
                        $isSystemDrive = ($driveLetter -ieq $systemDriveLetter)
                        $isBootDrive = $false
                        $verifiedStorage = $false
                        $isSelectable = $true
                        $warning = ''
                        $isRemovableMedia = ($logicalDisk.DriveType -eq 2)
                        $isEfiSystemPartition = $false
                        $isUndersizedPartition = $false
                        $isLargeDataPartition = $false
                        $isPreferredUsbTarget = $false
                        $hasVentoyCompanionEfiPartition = $false
                        $diskHasLargeDataPartition = $false
                        $volumeLabel = [string]$logicalDisk.VolumeName
                        $fileSystem = [string]$logicalDisk.FileSystem
                        $partitionSizeBytes = if ($logicalDisk.Size) { [int64]$logicalDisk.Size } else { 0 }
                        $classificationDetails = ''

                        $partition = $partitionByLetter[$driveLetter.ToUpperInvariant()]
                        $disk = if ($partition -and $diskByNumber.ContainsKey([int]$partition.DiskNumber)) { $diskByNumber[[int]$partition.DiskNumber] } else { $null }
                        $diskDrive = if ($partition -and $diskDriveByIndex.ContainsKey([int]$partition.DiskNumber)) { $diskDriveByIndex[[int]$partition.DiskNumber] } else { $null }

                        if ($diskDrive) {
                            $deviceBrand = [string]$diskDrive.Manufacturer
                            $deviceModel = [string]$diskDrive.Model
                            $pnpDeviceId = [string]$diskDrive.PNPDeviceID
                            if (-not [string]::IsNullOrWhiteSpace([string]$diskDrive.SerialNumber)) {
                                $deviceSerialNumber = ([string]$diskDrive.SerialNumber).Trim()
                            }

                            $interfaceType = [string]$diskDrive.InterfaceType
                            if (-not [string]::IsNullOrWhiteSpace($interfaceType)) {
                                $busType = $interfaceType.Trim()
                            }

                            if ([string]::IsNullOrWhiteSpace($deviceModel) -and $diskDrive.Caption) {
                                $deviceModel = [string]$diskDrive.Caption
                            }
                        }

                        if ($null -ne $partition -and $null -ne $disk) {
                            $verifiedStorage = $disk.BusType -eq 'USB' -and
                                !$disk.IsSystem -and !$disk.IsBoot -and !$disk.IsOffline -and !$disk.IsReadOnly -and
                                !$partition.IsSystem -and !$partition.IsBoot -and !$partition.IsReadOnly -and
                                $partition.Type -notin 'Recovery','System','Reserved' -and $partition.MbrType -notin 39,239 -and
                                ([string]$partition.GptType).Trim('{}') -notin 'de94bba4-06d1-4d40-a16a-bfd50179d6ac','c12a7328-f81f-11d2-ba4b-00a0c93ec93b' -and
                                ![string]::IsNullOrWhiteSpace($volumeSerialNumber) -and
                                ![string]::IsNullOrWhiteSpace(([string]$disk.UniqueId).Trim())
                            if ($partition.Size) {
                                $partitionSizeBytes = [int64]$partition.Size
                            }

                            $isSystemDrive = $isSystemDrive -or [bool]$partition.IsSystem -or [bool]$disk.IsSystem
                            $isBootDrive = [bool]$partition.IsBoot -or [bool]$disk.IsBoot

                            $partitionAssessment = Test-UsbPartitionClassification -Partition $partition -VolumeLabel $volumeLabel -FileSystem $fileSystem -SizeBytes $partitionSizeBytes
                            $partitionType = [string]$partitionAssessment.PartitionType
                            $isUndersizedPartition = [bool]$partitionAssessment.IsUndersized
                            $isEfiSystemPartition = [bool]$partitionAssessment.IsEfiSystemPartition

                            if (-not [string]::IsNullOrWhiteSpace([string]$disk.BusType) -and [string]$disk.BusType -ne 'Unknown') {
                                $busType = [string]$disk.BusType
                            }

                            if (-not [string]::IsNullOrWhiteSpace([string]$disk.FriendlyName) -and [string]::IsNullOrWhiteSpace($deviceModel)) {
                                $deviceModel = [string]$disk.FriendlyName
                            }

                            if (-not [string]::IsNullOrWhiteSpace([string]$disk.SerialNumber)) {
                                $deviceSerialNumber = ([string]$disk.SerialNumber).Trim()
                            }

                            $diskPartitions = if ($partitionsByDisk.ContainsKey([int]$disk.Number)) { $partitionsByDisk[[int]$disk.Number] } else { @() }
                            foreach ($diskPartition in $diskPartitions) {
                                $diskPartitionSizeBytes = if ($diskPartition.Size) { [int64]$diskPartition.Size } else { 0 }
                                $diskPartitionLetter = [string]$diskPartition.DriveLetter
                                $diskPartitionLogicalDisk = Get-LogicalDiskByLetter -LogicalDisks $logicalDisks -DriveLetter $diskPartitionLetter
                                $diskPartitionLabel = if ($diskPartitionLogicalDisk) { [string]$diskPartitionLogicalDisk.VolumeName } else { '' }
                                $diskPartitionFileSystem = if ($diskPartitionLogicalDisk) { [string]$diskPartitionLogicalDisk.FileSystem } else { '' }
                                $diskPartitionAssessment = Test-UsbPartitionClassification -Partition $diskPartition -VolumeLabel $diskPartitionLabel -FileSystem $diskPartitionFileSystem -SizeBytes $diskPartitionSizeBytes

                                if ([bool]$diskPartitionAssessment.IsEfiSystemPartition) {
                                    $hasVentoyCompanionEfiPartition = $true
                                }
                                elseif ($diskPartitionSizeBytes -ge 10GB) {
                                    $diskHasLargeDataPartition = $true
                                }
                            }
                        }
                        else {
                            $verifiedStorage = $false
                            $partitionAssessment = Test-UsbPartitionClassification -Partition $null -VolumeLabel $volumeLabel -FileSystem $fileSystem -SizeBytes $partitionSizeBytes
                            $partitionType = [string]$partitionAssessment.PartitionType
                            $isUndersizedPartition = [bool]$partitionAssessment.IsUndersized
                            $isEfiSystemPartition = [bool]$partitionAssessment.IsEfiSystemPartition
                        }

                        if ($deviceBrand -eq '(Standard disk drives)') {
                            $deviceBrand = ''
                        }

                        if ([string]::IsNullOrWhiteSpace($busType) -or $busType -eq 'Unknown') {
                            if ($pnpDeviceId -match 'USBSTOR|VID_[0-9A-F]{4}') {
                                $busType = 'USB'
                            }
                        }

                        if (-not [string]::IsNullOrWhiteSpace($deviceModel)) {
                            $deviceModel = ($deviceModel -replace '\s*USB Device\s*$', '').Trim()
                        }

                        $isSupportedDataFileSystem = $fileSystem -match '^(?i:exFAT|NTFS)$'
                        $isLargeDataPartition = -not $isEfiSystemPartition -and $partitionSizeBytes -ge 4GB -and $isSupportedDataFileSystem
                        $isPreferredUsbTarget = $hasVentoyCompanionEfiPartition -and $diskHasLargeDataPartition -and -not $isEfiSystemPartition -and $partitionSizeBytes -ge 10GB

                        $isLikelyUsb = ($logicalDisk.DriveType -eq 2) -or ($busType -eq 'USB') -or ($pnpDeviceId -match 'USBSTOR|VID_[0-9A-F]{4}')
                        $isProtectedSystemDrive = ($driveLetter -ieq 'C') -or ($driveLetter -ieq ([string]$env:SystemDrive).TrimEnd(':'))
                        if (-not $isLikelyUsb) {
                            continue
                        }

                        if ($isProtectedSystemDrive) {
                            $isSelectable = $false
                            $warning = 'Blocked protected Windows system drive. It can never be used by ForgerEMS.'
                        }
                        elseif ($isEfiSystemPartition -or $isUndersizedPartition) {
                            $isSelectable = $false
                            $warning = 'Blocked EFI/boot partition excluded from targeting.'
                        }
                        elseif (!$verifiedStorage) {
                            $isSelectable = $false
                            $warning = 'Protected, read-only or unverified USB storage. Reconnect the device and refresh before writing.'
                        }
                        elseif ($isPreferredUsbTarget) {
                            $warning = 'Preferred Ventoy data partition detected. Storage provider checks passed.'
                        }
                        elseif ($isLargeDataPartition) {
                            $warning = 'Large non-EFI USB data partition detected. Storage provider checks passed.'
                        }
                        elseif ($logicalDisk.DriveType -eq 3) {
                            $warning = 'USB fixed disk detected. Double-check the drive letter before running Setup, Update, or Ventoy install actions.'
                        }
                        else {
                            $warning = 'USB target detected from live device metadata. Confirm the drive letter before destructive actions.'
                        }

                        $labelForDiagnostics = if ([string]::IsNullOrWhiteSpace($volumeLabel)) { '(no label)' } else { $volumeLabel }
                        $partitionTypeDisplay = if ([string]::IsNullOrWhiteSpace($partitionType)) { 'Unknown' } else { $partitionType }
                        $fileSystemDisplay = if ([string]::IsNullOrWhiteSpace($fileSystem)) { 'Unknown' } else { $fileSystem }
                        $classificationReason =
                            if (-not $isSelectable) {
                                $warning
                            }
                            elseif ($isPreferredUsbTarget) {
                                'Ventoy data partition preferred'
                            }
                            elseif ($isLargeDataPartition) {
                                'large non-EFI data partition'
                            }
                            elseif ($logicalDisk.DriveType -eq 3) {
                                'USB fixed disk allowed with caution'
                            }
                            else {
                                'USB target allowed'
                            }

                        $classificationDetails =
                            ('size={0}; filesystem={1}; IsBoot={2}; IsSystem={3}; partitionType={4}; companionEfi={5}' -f
                                (Format-SizeBytes -Bytes $partitionSizeBytes),
                                $fileSystemDisplay,
                                $isBootDrive,
                                $isSystemDrive,
                                $partitionTypeDisplay,
                                $hasVentoyCompanionEfiPartition)

                        $diagnostics.Add(
                            ('USB target {0}: {1}:\ ({2}) -> {3}; {4}' -f
                                ($(if ($isSelectable) { 'allowed' } else { 'excluded' })),
                                $driveLetter,
                                $labelForDiagnostics,
                                $classificationReason,
                                $classificationDetails))

                        if ($isSelectable) {
                            $items.Add([pscustomobject]@{
                                DriveLetter      = $driveLetter
                                RootPath         = ($driveLetter + ':\')
                                Label            = [string]$logicalDisk.VolumeName
                                FileSystem       = $fileSystem
                                TotalBytes       = if ($logicalDisk.Size) { [int64]$logicalDisk.Size } else { 0 }
                                FreeBytes        = if ($logicalDisk.FreeSpace) { [int64]$logicalDisk.FreeSpace } else { 0 }
                                DriveType        = if ($logicalDisk.DriveType -eq 2) { 'Removable USB' } else { 'Fixed USB' }
                                BusType          = if ([string]::IsNullOrWhiteSpace($busType)) { 'Unknown' } else { $busType }
                                IsLikelyUsb      = $true
                                DeviceBrand      = $deviceBrand
                                DeviceModel      = $deviceModel
                                VolumeSerialNumber = $volumeSerialNumber
                                DeviceSerialNumber = $deviceSerialNumber
                                ReadSpeedDisplay = 'Not tested'
                                WriteSpeedDisplay = 'Not tested'
                                BenchmarkStatus = 'Queued'
                                BenchmarkTestSizeMb = 0
                                BenchmarkLastTestedAt = $null
                                PartitionType    = $partitionType
                                IsSystemDrive    = $isSystemDrive
                                IsBootDrive      = $isBootDrive
                                IsRemovableMedia = $isRemovableMedia
                                IsEfiSystemPartition = $isEfiSystemPartition
                                IsUndersizedPartition = $isUndersizedPartition
                                HasVentoyCompanionEfiPartition = $hasVentoyCompanionEfiPartition
                                IsLargeDataPartition = $isLargeDataPartition
                                IsPreferredUsbTarget = $isPreferredUsbTarget
                                IsSelectable     = $isSelectable
                                SelectionWarning = $warning
                                ClassificationDetails = $classificationDetails
                            })
                        }
                    }

                    [Console]::OutputEncoding = [System.Text.Encoding]::UTF8
                    $resultObject = [pscustomobject]@{
                        targets = @($items.ToArray())
                        diagnostics = @($diagnostics.ToArray())
                    }
                    ConvertTo-Json -InputObject $resultObject -Depth 5 -Compress
                    """
            };

            var result = await _powerShellRunnerService.RunAsync(request, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (!result.Succeeded || string.IsNullOrWhiteSpace(result.StandardOutputText))
            {
                return GetFallbackTargets();
            }

            var parsedTargets = ParseDetectionResult(result.StandardOutputText);
            return parsedTargets.Targets.Count > 0 || parsedTargets.Diagnostics.Count > 0
                ? parsedTargets
                : GetFallbackTargets();
        }
        catch
        {
            return GetFallbackTargets();
        }
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static UsbDetectionResult? TryEnumerateViaNativeWmi(CancellationToken cancellationToken)
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            var logicalDisks = new List<NativeLogicalDisk>();
            using (var ldSearcher = new ManagementObjectSearcher(
                "SELECT DeviceID, DriveType, VolumeName, FileSystem, Size, FreeSpace, VolumeSerialNumber FROM Win32_LogicalDisk WHERE DriveType = 2 OR DriveType = 3"))
            {
                foreach (ManagementObject obj in ldSearcher.Get())
                {
                    using (obj)
                    {
                        var devId = $"{obj["DeviceID"]}".Trim();
                        if (string.IsNullOrWhiteSpace(devId))
                        {
                            continue;
                        }

                        var letter = devId.TrimEnd(':').ToUpperInvariant();
                        if (letter.Length != 1 || !char.IsAsciiLetter(letter[0]))
                        {
                            continue;
                        }

                        logicalDisks.Add(new NativeLogicalDisk(
                            DriveLetter: letter,
                            DriveType: TryReadInt32(obj["DriveType"]),
                            VolumeName: $"{obj["VolumeName"]}".Trim(),
                            FileSystem: $"{obj["FileSystem"]}".Trim(),
                            Size: TryReadInt64(obj["Size"]),
                            FreeSpace: TryReadInt64(obj["FreeSpace"]),
                            VolumeSerialNumber: $"{obj["VolumeSerialNumber"]}".Trim()));
                    }
                }
            }

            var diskDriveByIndex = new Dictionary<int, NativeDiskDrive>();
            using (var ddSearcher = new ManagementObjectSearcher(
                "SELECT Index, Manufacturer, Model, Caption, PNPDeviceID, SerialNumber, InterfaceType FROM Win32_DiskDrive"))
            {
                foreach (ManagementObject obj in ddSearcher.Get())
                {
                    using (obj)
                    {
                        if (obj["Index"] is null)
                        {
                            continue;
                        }

                        var index = TryReadInt32(obj["Index"]);
                        diskDriveByIndex[index] = new NativeDiskDrive(
                            Manufacturer: $"{obj["Manufacturer"]}".Trim(),
                            Model: $"{obj["Model"]}".Trim(),
                            Caption: $"{obj["Caption"]}".Trim(),
                            PnpDeviceId: $"{obj["PNPDeviceID"]}".Trim(),
                            SerialNumber: $"{obj["SerialNumber"]}".Trim(),
                            InterfaceType: $"{obj["InterfaceType"]}".Trim());
                    }
                }
            }

            var storageScope = new ManagementScope(@"\\.\ROOT\Microsoft\Windows\Storage");
            storageScope.Connect();

            var diskByNumber = new Dictionary<int, NativeMsftDisk>();
            using (var diskSearcher = new ManagementObjectSearcher(
                storageScope,
                new ObjectQuery("SELECT Number, BusType, FriendlyName, SerialNumber, UniqueId, IsSystem, IsBoot, IsOffline, IsReadOnly FROM MSFT_Disk")))
            {
                foreach (ManagementObject obj in diskSearcher.Get())
                {
                    using (obj)
                    {
                        if (obj["Number"] is null)
                        {
                            continue;
                        }

                        var number = TryReadInt32(obj["Number"]);
                        diskByNumber[number] = new NativeMsftDisk(
                            Number: number,
                            BusTypeCode: TryReadInt32(obj["BusType"]),
                            FriendlyName: $"{obj["FriendlyName"]}".Trim(),
                            SerialNumber: $"{obj["SerialNumber"]}".Trim(),
                            UniqueId: $"{obj["UniqueId"]}".Trim(),
                            IsSystem: TryReadBool(obj["IsSystem"]),
                            IsBoot: TryReadBool(obj["IsBoot"]),
                            IsOffline: TryReadBool(obj["IsOffline"]),
                            IsReadOnly: TryReadBool(obj["IsReadOnly"]));
                    }
                }
            }

            var partitionByLetter = new Dictionary<string, NativeMsftPartition>(StringComparer.OrdinalIgnoreCase);
            var partitionsByDisk = new Dictionary<int, List<NativeMsftPartition>>();
            using (var partSearcher = new ManagementObjectSearcher(
                storageScope,
                new ObjectQuery("SELECT DiskNumber, DriveLetter, Size, MbrType, GptType, IsSystem, IsBoot, IsReadOnly FROM MSFT_Partition")))
            {
                foreach (ManagementObject obj in partSearcher.Get())
                {
                    using (obj)
                    {
                        if (obj["DiskNumber"] is null)
                        {
                            continue;
                        }

                        var diskNumber = TryReadInt32(obj["DiskNumber"]);
                        var letterChar = ReadDriveLetterChar(obj["DriveLetter"]);
                        var letter = char.IsAsciiLetter(letterChar) ? char.ToUpperInvariant(letterChar).ToString() : string.Empty;
                        var part = new NativeMsftPartition(
                            DiskNumber: diskNumber,
                            DriveLetter: letter,
                            Size: TryReadInt64(obj["Size"]),
                            MbrType: obj["MbrType"] is null ? null : TryReadInt32(obj["MbrType"]),
                            GptType: $"{obj["GptType"]}".Trim(),
                            IsSystem: TryReadBool(obj["IsSystem"]),
                            IsBoot: TryReadBool(obj["IsBoot"]),
                            IsReadOnly: TryReadBool(obj["IsReadOnly"]));

                        if (!partitionsByDisk.TryGetValue(diskNumber, out var list))
                        {
                            list = new List<NativeMsftPartition>();
                            partitionsByDisk[diskNumber] = list;
                        }

                        list.Add(part);
                        if (!string.IsNullOrEmpty(letter))
                        {
                            partitionByLetter[letter] = part;
                        }
                    }
                }
            }

            var logicalByLetter = logicalDisks.ToDictionary(item => item.DriveLetter, StringComparer.OrdinalIgnoreCase);
            var systemDriveLetter = (Environment.GetEnvironmentVariable("SystemDrive") ?? "C:").Trim().TrimEnd(':');

            var items = new List<UsbTargetInfo>();
            var diagnostics = new List<string>();

            foreach (var ld in logicalDisks)
            {
                var driveLetter = ld.DriveLetter;
                var volumeLabel = ld.VolumeName;
                var fileSystem = ld.FileSystem;
                var volumeSerialNumber = ld.VolumeSerialNumber;
                var partitionSizeBytes = ld.Size;
                var isRemovableMedia = ld.DriveType == 2;
                var isSystemDrive = driveLetter.Equals(systemDriveLetter, StringComparison.OrdinalIgnoreCase);
                var isBootDrive = false;
                var verifiedStorage = false;
                var isSelectable = true;
                var busType = "Unknown";
                var deviceBrand = string.Empty;
                var deviceModel = string.Empty;
                var deviceSerialNumber = string.Empty;
                var pnpDeviceId = string.Empty;
                var hasVentoyCompanionEfiPartition = false;
                var diskHasLargeDataPartition = false;

                partitionByLetter.TryGetValue(driveLetter, out var partition);
                NativeMsftDisk? disk = partition is not null && diskByNumber.TryGetValue(partition.DiskNumber, out var d) ? d : null;
                NativeDiskDrive? diskDrive = partition is not null && diskDriveByIndex.TryGetValue(partition.DiskNumber, out var dd) ? dd : null;

                if (diskDrive is not null)
                {
                    deviceBrand = diskDrive.Manufacturer;
                    deviceModel = string.IsNullOrWhiteSpace(diskDrive.Model) ? diskDrive.Caption : diskDrive.Model;
                    pnpDeviceId = diskDrive.PnpDeviceId;
                    if (!string.IsNullOrWhiteSpace(diskDrive.SerialNumber))
                    {
                        deviceSerialNumber = diskDrive.SerialNumber;
                    }

                    if (!string.IsNullOrWhiteSpace(diskDrive.InterfaceType))
                    {
                        busType = diskDrive.InterfaceType;
                    }
                }

                string partitionType;
                bool isUndersizedPartition;
                bool isEfiSystemPartition;

                if (partition is not null && disk is not null)
                {
                    var gptNormalized = partition.GptType.Trim('{', '}');
                    var isProtectedGpt =
                        gptNormalized.Equals("de94bba4-06d1-4d40-a16a-bfd50179d6ac", StringComparison.OrdinalIgnoreCase) ||
                        gptNormalized.Equals("c12a7328-f81f-11d2-ba4b-00a0c93ec93b", StringComparison.OrdinalIgnoreCase) ||
                        gptNormalized.Equals("e3c9e316-0b5c-4db8-817d-f92df00215ae", StringComparison.OrdinalIgnoreCase);

                    // BusType 7 = USB in MSFT_Disk (covers both USBSTOR and UASP SCSI\DISK USB 3.x drives).
                    verifiedStorage =
                        disk.BusTypeCode == 7 &&
                        !disk.IsSystem && !disk.IsBoot && !disk.IsOffline && !disk.IsReadOnly &&
                        !partition.IsSystem && !partition.IsBoot && !partition.IsReadOnly &&
                        partition.MbrType is not (39 or 239) &&
                        !isProtectedGpt &&
                        !string.IsNullOrWhiteSpace(volumeSerialNumber) &&
                        !string.IsNullOrWhiteSpace(disk.UniqueId);

                    if (partition.Size > 0)
                    {
                        partitionSizeBytes = partition.Size;
                    }

                    isSystemDrive = isSystemDrive || partition.IsSystem || disk.IsSystem;
                    isBootDrive = partition.IsBoot || disk.IsBoot;

                    (partitionType, isUndersizedPartition, isEfiSystemPartition) =
                        ClassifyPartition(partition, volumeLabel, fileSystem, partitionSizeBytes);

                    var msftBusName = MapMsftBusType(disk.BusTypeCode);
                    if (!string.IsNullOrEmpty(msftBusName))
                    {
                        busType = msftBusName;
                    }

                    if (!string.IsNullOrWhiteSpace(disk.FriendlyName) && string.IsNullOrWhiteSpace(deviceModel))
                    {
                        deviceModel = disk.FriendlyName;
                    }

                    if (!string.IsNullOrWhiteSpace(disk.SerialNumber))
                    {
                        deviceSerialNumber = disk.SerialNumber;
                    }

                    if (partitionsByDisk.TryGetValue(disk.Number, out var diskParts))
                    {
                        foreach (var dp in diskParts)
                        {
                            logicalByLetter.TryGetValue(dp.DriveLetter, out var dpLd);
                            var (_, _, dpIsEfi) = ClassifyPartition(
                                dp,
                                dpLd?.VolumeName ?? string.Empty,
                                dpLd?.FileSystem ?? string.Empty,
                                dp.Size);
                            if (dpIsEfi)
                            {
                                hasVentoyCompanionEfiPartition = true;
                            }
                            else if (dp.Size >= 10L * 1024L * 1024L * 1024L)
                            {
                                diskHasLargeDataPartition = true;
                            }
                        }
                    }
                }
                else
                {
                    (partitionType, isUndersizedPartition, isEfiSystemPartition) =
                        ClassifyPartition(null, volumeLabel, fileSystem, partitionSizeBytes);
                }

                if (string.Equals(deviceBrand, "(Standard disk drives)", StringComparison.OrdinalIgnoreCase))
                {
                    deviceBrand = string.Empty;
                }

                if ((string.IsNullOrWhiteSpace(busType) || busType.Equals("Unknown", StringComparison.OrdinalIgnoreCase)) &&
                    (pnpDeviceId.Contains("USBSTOR", StringComparison.OrdinalIgnoreCase) || pnpDeviceId.Contains("VID_", StringComparison.OrdinalIgnoreCase)))
                {
                    busType = "USB";
                }

                if (!string.IsNullOrWhiteSpace(deviceModel) &&
                    deviceModel.EndsWith("USB Device", StringComparison.OrdinalIgnoreCase))
                {
                    deviceModel = deviceModel[..^"USB Device".Length].Trim();
                }

                var isLikelyUsb =
                    ld.DriveType == 2 ||
                    busType.Equals("USB", StringComparison.OrdinalIgnoreCase) ||
                    pnpDeviceId.Contains("USBSTOR", StringComparison.OrdinalIgnoreCase) ||
                    pnpDeviceId.Contains("VID_", StringComparison.OrdinalIgnoreCase);

                if (!isLikelyUsb)
                {
                    continue;
                }

                var isSupportedDataFileSystem =
                    fileSystem.Equals("exFAT", StringComparison.OrdinalIgnoreCase) ||
                    fileSystem.Equals("NTFS", StringComparison.OrdinalIgnoreCase);
                var isLargeDataPartition =
                    !isEfiSystemPartition &&
                    partitionSizeBytes >= UsbTargetInfo.LargeDataPartitionBytes &&
                    isSupportedDataFileSystem;
                var isPreferredUsbTarget =
                    hasVentoyCompanionEfiPartition &&
                    diskHasLargeDataPartition &&
                    !isEfiSystemPartition &&
                    partitionSizeBytes >= 10L * 1024L * 1024L * 1024L;

                var isProtectedSystemDrive =
                    driveLetter.Equals("C", StringComparison.OrdinalIgnoreCase) ||
                    driveLetter.Equals(systemDriveLetter, StringComparison.OrdinalIgnoreCase);

                string warning;
                if (isProtectedSystemDrive)
                {
                    isSelectable = false;
                    warning = "Blocked protected Windows system drive. It can never be used by ForgerEMS.";
                }
                else if (isEfiSystemPartition || isUndersizedPartition)
                {
                    isSelectable = false;
                    warning = "Blocked EFI/boot partition excluded from targeting.";
                }
                else if (!verifiedStorage)
                {
                    isSelectable = false;
                    warning = "Protected, read-only or unverified USB storage. Reconnect the device and refresh before writing.";
                }
                else if (isPreferredUsbTarget)
                {
                    warning = "Preferred Ventoy data partition detected. Storage provider checks passed.";
                }
                else if (isLargeDataPartition)
                {
                    warning = "Large non-EFI USB data partition detected. Storage provider checks passed.";
                }
                else if (ld.DriveType == 3)
                {
                    warning = "USB fixed disk detected. Double-check the drive letter before running Setup, Update, or Ventoy install actions.";
                }
                else
                {
                    warning = "USB target detected from live device metadata. Confirm the drive letter before destructive actions.";
                }

                var labelForDiagnostics = string.IsNullOrWhiteSpace(volumeLabel) ? "(no label)" : volumeLabel;
                var partitionTypeDisplay = string.IsNullOrWhiteSpace(partitionType) ? "Unknown" : partitionType;
                var fileSystemDisplay = string.IsNullOrWhiteSpace(fileSystem) ? "Unknown" : fileSystem;
                var classificationReason = !isSelectable
                    ? warning
                    : isPreferredUsbTarget
                        ? "Ventoy data partition preferred"
                        : isLargeDataPartition
                            ? "large non-EFI data partition"
                            : ld.DriveType == 3
                                ? "USB fixed disk allowed with caution"
                                : "USB target allowed";

                var classificationDetails =
                    $"size={UsbTargetInfo.FormatBytes(partitionSizeBytes)}; filesystem={fileSystemDisplay}; IsBoot={isBootDrive}; IsSystem={isSystemDrive}; partitionType={partitionTypeDisplay}; companionEfi={hasVentoyCompanionEfiPartition}";

                diagnostics.Add(
                    $"USB target {(isSelectable ? "allowed" : "excluded")}: {driveLetter}:\\ ({labelForDiagnostics}) -> {classificationReason}; {classificationDetails}");

                if (isSelectable)
                {
                    items.Add(new UsbTargetInfo
                    {
                        DriveLetter = driveLetter,
                        RootPath = driveLetter + ":\\",
                        Label = volumeLabel,
                        FileSystem = fileSystem,
                        TotalBytes = ld.Size,
                        FreeBytes = ld.FreeSpace,
                        DriveType = ld.DriveType == 2 ? "Removable USB" : "Fixed USB",
                        BusType = string.IsNullOrWhiteSpace(busType) ? "Unknown" : busType,
                        IsLikelyUsb = true,
                        DeviceBrand = deviceBrand,
                        DeviceModel = deviceModel,
                        VolumeSerialNumber = volumeSerialNumber,
                        DeviceSerialNumber = deviceSerialNumber,
                        ReadSpeedDisplay = "Not tested",
                        WriteSpeedDisplay = "Not tested",
                        BenchmarkStatus = "Queued",
                        BenchmarkTestSizeMb = 0,
                        BenchmarkLastTestedAt = null,
                        PartitionType = partitionType,
                        IsSystemDrive = isSystemDrive,
                        IsBootDrive = isBootDrive,
                        IsRemovableMedia = isRemovableMedia,
                        IsEfiSystemPartition = isEfiSystemPartition,
                        IsUndersizedPartition = isUndersizedPartition,
                        HasVentoyCompanionEfiPartition = hasVentoyCompanionEfiPartition,
                        IsLargeDataPartition = isLargeDataPartition,
                        IsPreferredUsbTarget = isPreferredUsbTarget,
                        IsSelectable = isSelectable,
                        SelectionWarning = warning,
                        ClassificationDetails = classificationDetails
                    });
                }
            }

            return new UsbDetectionResult
            {
                Targets = items
                    .OrderByDescending(item => item.IsSelectable)
                    .ThenByDescending(item => item.IsPreferredUsbTarget)
                    .ThenByDescending(item => item.HasVentoyCompanionEfiPartition)
                    .ThenByDescending(item => item.IsRemovableMedia)
                    .ThenByDescending(item => item.TotalBytes)
                    .ThenBy(item => item.RootPath, StringComparer.OrdinalIgnoreCase)
                    .ToArray(),
                Diagnostics = diagnostics.ToArray()
            };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    private static (string PartitionType, bool IsUndersized, bool IsEfiSystemPartition) ClassifyPartition(
        NativeMsftPartition? partition,
        string volumeLabel,
        string fileSystem,
        long sizeBytes)
    {
        var typeParts = new List<string>();
        if (partition is not null)
        {
            var friendly = MapPartitionFriendlyType(partition.MbrType, partition.GptType);
            if (!string.IsNullOrEmpty(friendly))
            {
                typeParts.Add(friendly);
            }

            if (!string.IsNullOrWhiteSpace(partition.GptType))
            {
                typeParts.Add(partition.GptType);
            }

            if (partition.MbrType.HasValue)
            {
                typeParts.Add(partition.MbrType.Value.ToString(CultureInfo.InvariantCulture));
            }
        }

        var partitionType = string.Join(" | ", typeParts);
        var normalizedType = partitionType.ToUpperInvariant();
        var normalizedLabel = volumeLabel.ToUpperInvariant();
        var normalizedFs = fileSystem.ToUpperInvariant();
        var isUndersized = sizeBytes > 0 && sizeBytes < UsbTargetInfo.MinimumTargetBytes;
        var hasVentoyEfiLabel = normalizedLabel.Contains("VTOYEFI", StringComparison.Ordinal);
        var matchesEfiType =
            (partition?.MbrType == 239) ||
            normalizedType.Contains("C12A7328-F81F-11D2-BA4B-00A0C93EC93B", StringComparison.Ordinal) ||
            normalizedType.Contains("EFI SYSTEM PARTITION", StringComparison.Ordinal);
        var isFatLike = normalizedFs.StartsWith("FAT", StringComparison.Ordinal);
        var isEfi = hasVentoyEfiLabel || matchesEfiType || (isUndersized && isFatLike);
        return (partitionType, isUndersized, isEfi);
    }

    private static string MapPartitionFriendlyType(int? mbrType, string gptType)
    {
        var g = gptType.Trim('{', '}');
        if (g.Equals("c12a7328-f81f-11d2-ba4b-00a0c93ec93b", StringComparison.OrdinalIgnoreCase))
        {
            return "System";
        }

        if (g.Equals("de94bba4-06d1-4d40-a16a-bfd50179d6ac", StringComparison.OrdinalIgnoreCase))
        {
            return "Recovery";
        }

        if (g.Equals("e3c9e316-0b5c-4db8-817d-f92df00215ae", StringComparison.OrdinalIgnoreCase))
        {
            return "Reserved";
        }

        if (g.Equals("ebd0a0a2-b9e5-4433-87c0-68b6b72699c7", StringComparison.OrdinalIgnoreCase))
        {
            return "Basic";
        }

        return mbrType switch
        {
            7 => "IFS",
            11 or 12 => "FAT32",
            239 => "Unknown",
            39 => "Recovery",
            _ => string.Empty
        };
    }

    private static string MapMsftBusType(int busTypeCode) =>
        busTypeCode switch
        {
            1 => "SCSI",
            2 => "ATAPI",
            3 => "ATA",
            4 => "1394",
            5 => "SSA",
            6 => "Fibre Channel",
            7 => "USB",
            8 => "RAID",
            9 => "iSCSI",
            10 => "SAS",
            11 => "SATA",
            12 => "SD",
            13 => "MMC",
            15 => "File Backed Virtual",
            16 => "Storage Spaces",
            17 => "NVMe",
            _ => string.Empty
        };

    private static char ReadDriveLetterChar(object? raw) =>
        raw switch
        {
            char c => c,
            ushort u => (char)u,
            string s when s.Length > 0 => s[0],
            _ => '\0'
        };

    private static int TryReadInt32(object? raw) =>
        raw is null ? 0 : (int.TryParse(Convert.ToString(raw, CultureInfo.InvariantCulture), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : 0);

    private static long TryReadInt64(object? raw) =>
        raw is null ? 0L : (long.TryParse(Convert.ToString(raw, CultureInfo.InvariantCulture), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : 0L);

    private static bool TryReadBool(object? raw) =>
        raw is bool b ? b : (raw is not null && bool.TryParse(Convert.ToString(raw, CultureInfo.InvariantCulture), out var parsed) && parsed);

    private sealed record NativeLogicalDisk(
        string DriveLetter,
        int DriveType,
        string VolumeName,
        string FileSystem,
        long Size,
        long FreeSpace,
        string VolumeSerialNumber);

    private sealed record NativeDiskDrive(
        string Manufacturer,
        string Model,
        string Caption,
        string PnpDeviceId,
        string SerialNumber,
        string InterfaceType);

    private sealed record NativeMsftDisk(
        int Number,
        int BusTypeCode,
        string FriendlyName,
        string SerialNumber,
        string UniqueId,
        bool IsSystem,
        bool IsBoot,
        bool IsOffline,
        bool IsReadOnly);

    private sealed record NativeMsftPartition(
        int DiskNumber,
        string DriveLetter,
        long Size,
        int? MbrType,
        string GptType,
        bool IsSystem,
        bool IsBoot,
        bool IsReadOnly);

    /// <summary>
    /// Reads the live filesystem volume serial number on Windows via GetVolumeInformationW
    /// (8-character uppercase hex matching Win32_LogicalDisk.VolumeSerialNumber), or null when unavailable.
    /// </summary>
    public static string? TryGetVolumeSerialNumber(string? rootPath)
    {
        if (string.IsNullOrWhiteSpace(rootPath) || !OperatingSystem.IsWindows())
        {
            return null;
        }

        try
        {
            var normalizedRoot = Path.GetPathRoot(Path.GetFullPath(rootPath));
            if (string.IsNullOrWhiteSpace(normalizedRoot))
            {
                return null;
            }

            if (!normalizedRoot.EndsWith('\\'))
            {
                normalizedRoot += "\\";
            }

            if (GetVolumeInformation(
                    normalizedRoot,
                    IntPtr.Zero,
                    0,
                    out var serialNumber,
                    out _,
                    out _,
                    IntPtr.Zero,
                    0) && serialNumber != 0)
            {
                return serialNumber.ToString("X8", CultureInfo.InvariantCulture);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or ExternalException)
        {
            // Unavailable volume serial falls back cleanly to label + capacity verification.
        }

        return null;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "GetVolumeInformationW")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetVolumeInformation(
        string rootPathName,
        IntPtr volumeNameBuffer,
        int volumeNameSize,
        out uint volumeSerialNumber,
        out uint maximumComponentLength,
        out uint fileSystemFlags,
        IntPtr fileSystemNameBuffer,
        int fileSystemNameSize);

    private static UsbDetectionResult ParseDetectionResult(string json)
    {
        using var document = JsonDocument.Parse(json);
        var items = new List<UsbTargetInfo>();
        var diagnostics = new List<string>();

        if (document.RootElement.ValueKind == JsonValueKind.Array)
        {
            items.AddRange(document.RootElement.EnumerateArray().Select(ToUsbTarget));
        }
        else if (document.RootElement.ValueKind == JsonValueKind.Object)
        {
            if (document.RootElement.TryGetProperty("targets", out var targetsElement))
            {
                if (targetsElement.ValueKind == JsonValueKind.Array)
                {
                    items.AddRange(targetsElement.EnumerateArray().Select(ToUsbTarget));
                }
                else if (targetsElement.ValueKind == JsonValueKind.Object)
                {
                    items.Add(ToUsbTarget(targetsElement));
                }
            }
            else
            {
                items.Add(ToUsbTarget(document.RootElement));
            }

            if (document.RootElement.TryGetProperty("diagnostics", out var diagnosticsElement) &&
                diagnosticsElement.ValueKind == JsonValueKind.Array)
            {
                diagnostics.AddRange(
                    diagnosticsElement
                        .EnumerateArray()
                        .Where(item => item.ValueKind == JsonValueKind.String)
                        .Select(item => item.GetString())
                        .Where(item => !string.IsNullOrWhiteSpace(item))!
                        .Cast<string>());
            }
        }

        return new UsbDetectionResult
        {
            Targets = items
                .OrderByDescending(item => item.IsSelectable)
                .ThenByDescending(item => item.IsPreferredUsbTarget)
                .ThenByDescending(item => item.HasVentoyCompanionEfiPartition)
                .ThenByDescending(item => item.IsRemovableMedia)
                .ThenByDescending(item => item.TotalBytes)
                .ThenBy(item => item.RootPath, StringComparer.OrdinalIgnoreCase)
                .ToArray(),
            Diagnostics = diagnostics.ToArray()
        };
    }

    private static UsbTargetInfo ToUsbTarget(JsonElement element)
    {
        return new UsbTargetInfo
        {
            DriveLetter = GetString(element, "DriveLetter"),
            RootPath = GetString(element, "RootPath"),
            Label = GetString(element, "Label"),
            FileSystem = GetString(element, "FileSystem"),
            TotalBytes = GetInt64(element, "TotalBytes"),
            FreeBytes = GetInt64(element, "FreeBytes"),
            DriveType = GetString(element, "DriveType"),
            BusType = GetString(element, "BusType"),
            IsLikelyUsb = GetBoolean(element, "IsLikelyUsb"),
            DeviceBrand = GetString(element, "DeviceBrand"),
            DeviceModel = GetString(element, "DeviceModel"),
            VolumeSerialNumber = GetString(element, "VolumeSerialNumber"),
            DeviceSerialNumber = GetString(element, "DeviceSerialNumber"),
            ReadSpeedDisplay = GetString(element, "ReadSpeedDisplay", "Not tested"),
            WriteSpeedDisplay = GetString(element, "WriteSpeedDisplay", "Not tested"),
            BenchmarkStatus = GetString(element, "BenchmarkStatus", "Queued"),
            BenchmarkTestSizeMb = GetInt32(element, "BenchmarkTestSizeMb"),
            BenchmarkLastTestedAt = GetDateTimeOffset(element, "BenchmarkLastTestedAt"),
            PartitionType = GetString(element, "PartitionType"),
            IsSystemDrive = GetBoolean(element, "IsSystemDrive"),
            IsBootDrive = GetBoolean(element, "IsBootDrive"),
            IsRemovableMedia = GetBoolean(element, "IsRemovableMedia"),
            IsEfiSystemPartition = GetBoolean(element, "IsEfiSystemPartition"),
            IsUndersizedPartition = GetBoolean(element, "IsUndersizedPartition"),
            HasVentoyCompanionEfiPartition = GetBoolean(element, "HasVentoyCompanionEfiPartition"),
            IsLargeDataPartition = GetBoolean(element, "IsLargeDataPartition"),
            IsPreferredUsbTarget = GetBoolean(element, "IsPreferredUsbTarget"),
            IsSelectable = GetBoolean(element, "IsSelectable", defaultValue: true),
            SelectionWarning = GetString(element, "SelectionWarning"),
            ClassificationDetails = GetString(element, "ClassificationDetails")
        };
    }

    private static UsbDetectionResult GetFallbackTargets()
    {
        var targets = new List<UsbTargetInfo>();
        var diagnostics = new List<string>();

        foreach (var drive in DriveInfo.GetDrives().Where(drive => drive.IsReady && drive.DriveType == DriveType.Removable))
        {
            var isEfiLikeLabel = drive.VolumeLabel.Contains("VTOYEFI", StringComparison.OrdinalIgnoreCase);
            var isUndersized = drive.TotalSize > 0 && drive.TotalSize < UsbTargetInfo.MinimumTargetBytes;
            var isLargeDataPartition = !isEfiLikeLabel &&
                                       drive.TotalSize >= UsbTargetInfo.LargeDataPartitionBytes &&
                                       (drive.DriveFormat.Equals("exFAT", StringComparison.OrdinalIgnoreCase) ||
                                        drive.DriveFormat.Equals("NTFS", StringComparison.OrdinalIgnoreCase));
            var isSelectable = !isEfiLikeLabel && !isUndersized;
            var classificationDetails =
                $"size={UsbTargetInfo.FormatBytes(drive.TotalSize)}; filesystem={drive.DriveFormat}; IsBoot=False; IsSystem=False; partitionType=Unknown; companionEfi=Unknown";

            diagnostics.Add(
                $"USB target {(isSelectable ? "read-only fallback" : "excluded")}: {drive.Name} ({(string.IsNullOrWhiteSpace(drive.VolumeLabel) ? "(no label)" : drive.VolumeLabel)}) -> " +
                $"{(isSelectable ? (isLargeDataPartition ? "large non-EFI data partition" : "USB target allowed") : "EFI/system partition")}; {classificationDetails}");

            if (!isSelectable)
            {
                continue;
            }

            targets.Add(new UsbTargetInfo
            {
                DriveLetter = drive.Name[..1],
                RootPath = drive.RootDirectory.FullName,
                Label = drive.VolumeLabel,
                FileSystem = drive.DriveFormat,
                TotalBytes = drive.TotalSize,
                FreeBytes = drive.AvailableFreeSpace,
                DriveType = drive.DriveType.ToString(),
                BusType = "Unknown",
                IsLikelyUsb = true,
                DeviceBrand = string.Empty,
                DeviceModel = string.Empty,
                VolumeSerialNumber = TryGetVolumeSerialNumber(drive.RootDirectory.FullName) ?? string.Empty,
                DeviceSerialNumber = string.Empty,
                ReadSpeedDisplay = "Not tested",
                WriteSpeedDisplay = "Not tested",
                BenchmarkStatus = "Queued",
                BenchmarkTestSizeMb = 0,
                BenchmarkLastTestedAt = null,
                PartitionType = string.Empty,
                IsSystemDrive = false,
                IsBootDrive = false,
                IsRemovableMedia = true,
                IsEfiSystemPartition = isEfiLikeLabel,
                IsUndersizedPartition = isUndersized,
                HasVentoyCompanionEfiPartition = false,
                IsLargeDataPartition = isLargeDataPartition,
                IsPreferredUsbTarget = false,
                IsSelectable = false,
                SelectionWarning = "Read-only fallback. Physical USB identity could not be verified. Reconnect the drive and refresh.",
                ClassificationDetails = classificationDetails
            });
        }

        return new UsbDetectionResult
        {
            Targets = targets
                .OrderByDescending(item => item.IsSelectable)
                .ThenByDescending(item => item.IsPreferredUsbTarget)
                .ThenByDescending(item => item.HasVentoyCompanionEfiPartition)
                .ThenByDescending(item => item.IsRemovableMedia)
                .ThenByDescending(item => item.TotalBytes)
                .ThenBy(item => item.RootPath, StringComparer.OrdinalIgnoreCase)
                .ToArray(),
            Diagnostics = diagnostics.ToArray()
        };
    }

    private static string GetString(JsonElement element, string propertyName, string defaultValue = "")
    {
        return element.TryGetProperty(propertyName, out var property) && property.ValueKind != JsonValueKind.Null
            ? property.GetString() ?? defaultValue
            : defaultValue;
    }

    private static long GetInt64(JsonElement element, string propertyName, long defaultValue = 0)
    {
        return element.TryGetProperty(propertyName, out var property) && property.TryGetInt64(out var value)
            ? value
            : defaultValue;
    }

    private static int GetInt32(JsonElement element, string propertyName, int defaultValue = 0)
    {
        return element.TryGetProperty(propertyName, out var property) && property.TryGetInt32(out var value)
            ? value
            : defaultValue;
    }

    private static DateTimeOffset? GetDateTimeOffset(JsonElement element, string propertyName)
    {
        return element.TryGetProperty(propertyName, out var property) &&
               property.ValueKind == JsonValueKind.String &&
               DateTimeOffset.TryParse(property.GetString(), out var value)
            ? value
            : null;
    }

    private static bool GetBoolean(JsonElement element, string propertyName, bool defaultValue = false)
    {
        return element.TryGetProperty(propertyName, out var property) && property.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? property.GetBoolean()
            : defaultValue;
    }
}
