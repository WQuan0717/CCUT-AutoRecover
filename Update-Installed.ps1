$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot 'Campus.Core.psm1') -Force
$installDirectory = Join-Path $env:LOCALAPPDATA 'CCUT-AutoLogin'
$taskName = 'CCUT-AutoLogin-' + [System.Security.Principal.WindowsIdentity]::GetCurrent().User.Value
$task = Get-ScheduledTask -TaskName $taskName
$configPath = Join-Path $installDirectory 'config.json'
$config = Get-Content -LiteralPath $configPath -Raw | ConvertFrom-Json
$wasEnabled = $task.State -ne 'Disabled'
$previousXml = Export-ScheduledTask -TaskName $taskName
$backupDirectory = Join-Path $installDirectory ('backup-' + (Get-Date).ToString('yyyyMMdd-HHmmss'))
New-Item -ItemType Directory -Path $backupDirectory | Out-Null
$previousXml | Set-Content -LiteralPath (Join-Path $backupDirectory 'task.xml') -Encoding Unicode
Copy-Item -LiteralPath $configPath -Destination $backupDirectory
$files = @('Campus.Core.psm1','Campus.Install.psm1','Campus.Setup.ps1','Campus.AutoLogin.ps1','Campus.Controller.exe','Campus.Settings.exe','Campus.Auth.ps1','Campus.Http.dll','Setup.ps1','Setup.cmd','Uninstall.cmd','Retry.cmd','README.md','package-manifest.json')
foreach ($name in $files) {
    $old = Join-Path $installDirectory $name
    if (Test-Path -LiteralPath $old) { Copy-Item -LiteralPath $old -Destination $backupDirectory }
}
$sid = [System.Security.Principal.WindowsIdentity]::GetCurrent().User.Value
$newXml = Get-CampusTaskXml -RunnerPath (Join-Path $installDirectory 'Campus.Controller.exe') -UserSid $sid -AdapterId $config.AdapterId
try {
    Disable-ScheduledTask -TaskName $taskName | Out-Null
    Stop-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue
    $deadline = (Get-Date).AddSeconds(15)
    do { $running = (Get-ScheduledTask -TaskName $taskName).State -eq 'Running'; if ($running) { Start-Sleep -Milliseconds 200 } } while ($running -and (Get-Date) -lt $deadline)
    if ($running) { throw 'Existing task has not stopped.' }
    foreach ($name in $files) { Copy-Item -LiteralPath (Join-Path $PSScriptRoot $name) -Destination $installDirectory -Force }
    $campusProfiles = [System.Collections.Generic.List[string]]::new()
    foreach ($name in @('CCUT-5G','CCUT-STU5G')) { $campusProfiles.Add($name) }
    if ($config.PSObject.Properties['Profiles']) {
        foreach ($name in @($config.Profiles)) { if ($name -and -not $campusProfiles.Contains([string]$name)) { $campusProfiles.Add([string]$name) } }
    }
    if ($config.PSObject.Properties['Profile'] -and $config.Profile -and -not $campusProfiles.Contains([string]$config.Profile)) { $campusProfiles.Add([string]$config.Profile) }
    $config | Add-Member -NotePropertyName Profiles -NotePropertyValue @($campusProfiles.ToArray()) -Force
    $campusNetworks = [System.Collections.Generic.List[object]]::new()
    if ($config.PSObject.Properties['Networks']) { foreach ($network in @($config.Networks)) { $campusNetworks.Add($network) } }
    foreach ($network in @(@{AddressPrefix='10.243.';Gateway='10.243.255.254'},@{AddressPrefix='10.73.';Gateway='10.73.127.254'})) {
        if (-not @($campusNetworks | Where-Object {$_.AddressPrefix -eq $network.AddressPrefix -and $_.Gateway -eq $network.Gateway}).Count) { $campusNetworks.Add($network) }
    }
    $config | Add-Member -NotePropertyName Networks -NotePropertyValue @($campusNetworks.ToArray()) -Force
    $config | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $configPath -Encoding UTF8
    Register-ScheduledTask -TaskName $taskName -Xml $newXml -Force | Out-Null
    if (-not $wasEnabled) { Disable-ScheduledTask -TaskName $taskName | Out-Null }
    else { Start-ScheduledTask -TaskName $taskName }
} catch {
    foreach ($name in $files) { $old = Join-Path $backupDirectory $name; if (Test-Path -LiteralPath $old) { Copy-Item -LiteralPath $old -Destination $installDirectory -Force } }
    Copy-Item -LiteralPath (Join-Path $backupDirectory 'config.json') -Destination $configPath -Force
    Register-ScheduledTask -TaskName $taskName -Xml $previousXml -Force | Out-Null
    if ($wasEnabled) { Start-ScheduledTask -TaskName $taskName }
    throw
}
Write-Output 'Updated installed task to intelligent event-driven controller. Saved credentials preserved; prior version backed up.'
