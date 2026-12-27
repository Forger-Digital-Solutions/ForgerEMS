# Read-only. No volume contents, serials, labels or mount paths are exported.
[CmdletBinding()]
param([ValidateRange(0,300)][int]$ObserveSeconds = 0)
$ErrorActionPreference = 'Stop'
function Get-Inventory {
    $disks = @(Get-Disk -ErrorAction Stop)
    foreach ($disk in $disks) {
        if ($disk.BusType -ne 'USB') { continue }
        $id = ([string]$disk.UniqueId).Trim()
        $serial = ([string]$disk.SerialNumber).Trim()
        $parts = @(Get-Partition -DiskNumber $disk.Number -ErrorAction Stop)
        $blocked = @(
            if ($disk.IsBoot -or $disk.IsSystem) { 'System disk' }
            if ($disk.IsReadOnly -or $disk.IsOffline) { 'Read-only or offline' }
            if (-not $id -or @($disks | Where-Object { ([string]$_.UniqueId).Trim() -eq $id }).Count -ne 1) { 'Ambiguous identity' }
            if ($parts.Count -ne $disk.NumberOfPartitions) { 'Incomplete inventory' }
            foreach ($part in $parts) {
                if ($part.IsBoot -or $part.IsSystem -or $part.DriveLetter -in 'C','K','Z' -or
                    $part.Type -match 'Recovery|System' -or $part.MbrType -in 39,239 -or
                    ([string]$part.GptType).Trim('{}') -in 'de94bba4-06d1-4d40-a16a-bfd50179d6ac','c12a7328-f81f-11d2-ba4b-00a0c93ec93b') { 'Protected partition' }
            }
        )
        $key = [Convert]::ToBase64String($mac.ComputeHash([Text.Encoding]::UTF8.GetBytes("$id|$serial|$($disk.Size)"))).Substring(0,16)
        [pscustomobject]@{ Token=$key; Number=$disk.Number; Model=$disk.FriendlyName; Bytes=$disk.Size
            Letters=(@($parts.DriveLetter | Where-Object { $_ -match '^[A-Za-z]$' }) -join ',')
            Blocks=($blocked -join ', '); WriteAuthorization='NONE' }
    }
}
# Random session key makes reconnect comparisons possible without exposing persistent identifiers.
$mac = [Security.Cryptography.HMACSHA256]::new()
try {
    $end = [DateTime]::UtcNow.AddSeconds($ObserveSeconds)
    $last = $null
    do {
        $rows = @(Get-Inventory)
        $current = ConvertTo-Json -InputObject $rows -Compress
        if ($last -ne $current) {
            [pscustomobject]@{Utc=[DateTime]::UtcNow; UsbCount=$rows.Count; Devices=$rows}
            $last = $current
        }
        if ([DateTime]::UtcNow -ge $end) { break }
        Start-Sleep -Seconds 1
    } while ($true)
} finally { $mac.Dispose() }
