[CmdletBinding()]
param([Parameter(Mandatory=$true)][string]$Payload)
$ErrorActionPreference='Stop'
Import-Module ScheduledTasks -ErrorAction Stop
$directory=Join-Path $env:LOCALAPPDATA 'CCUT-AutoLogin'
$source=[IO.Path]::GetFullPath($Payload)
$manifestPath=Join-Path $source 'package-manifest.json'
$manifest=Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
foreach($entry in $manifest.Files){
    if($entry.Name -ne [IO.Path]::GetFileName($entry.Name)){throw 'Invalid manifest filename'}
    if((Get-FileHash -LiteralPath (Join-Path $source $entry.Name)).Hash -ne $entry.Sha256){throw 'Payload checksum mismatch'}
}
$files=@($manifest.Files | ForEach-Object {$_.Name})+@('package-manifest.json','Campus.Settings.exe')
foreach($name in $files){if(-not (Test-Path -LiteralPath (Join-Path $source $name))){throw ('Missing application file: '+$name)}}
$protected=@('credential.xml','config.json')
$hashes=@{}
foreach($name in $protected){$hashes[$name]=(Get-FileHash -LiteralPath (Join-Path $directory $name)).Hash}
$credential=Import-Clixml -LiteralPath (Join-Path $directory 'credential.xml')
if($credential -isnot [Management.Automation.PSCredential]){throw 'Existing credential format is invalid'}
$credential=$null
$sid=[Security.Principal.WindowsIdentity]::GetCurrent().User.Value
$taskName='CCUT-AutoLogin-'+$sid
$task=Get-ScheduledTask -TaskName $taskName -ErrorAction Stop
$enabled=$task.State -ne 'Disabled'
$taskXml=Export-ScheduledTask -TaskName $taskName
$controllerPath=Join-Path $directory 'Campus.Controller.exe'
if($task.Actions.Execute -ne $controllerPath){throw 'Existing startup task has an unexpected executable'}
$backup=Join-Path $directory ('backup-upgrade-'+(Get-Date).ToString('yyyyMMdd-HHmmss')+'-'+[guid]::NewGuid().ToString('N').Substring(0,6))
$null=New-Item -ItemType Directory -Path $backup
$tracked=@($files)+$protected+@('recovery-state.json','runtime-status.json','auth-ticket.txt')
$old=@{}
foreach($name in $tracked){
    $path=Join-Path $directory $name
    $old[$name]=Test-Path -LiteralPath $path
    if($old[$name]){Copy-Item -LiteralPath $path -Destination (Join-Path $backup $name)}
}
[IO.File]::WriteAllText((Join-Path $backup 'task.xml'),$taskXml,[Text.Encoding]::Unicode)
$statusPath=Join-Path (Split-Path -Parent $source) 'upgrade-result.json'
@{phase='backed_up';backup=$backup;updated=(Get-Date).ToString('o')} | ConvertTo-Json | Set-Content -LiteralPath $statusPath -Encoding UTF8
Import-Module (Join-Path $source 'Campus.Install.psm1') -Force
$module=Get-Module Campus.Install
try {
    Disable-ScheduledTask -TaskName $taskName | Out-Null
    & $module {param($d,$n)Stop-CampusInstalledController $d $n} $directory $taskName
    # Snapshot the final policy only after the previous process has stopped.
    $statePath=Join-Path $directory 'recovery-state.json'
    $state=$null
    if(Test-Path -LiteralPath $statePath){
        Copy-Item -LiteralPath $statePath -Destination (Join-Path $backup 'recovery-state.json') -Force
        $state=Get-Content -LiteralPath $statePath -Raw | ConvertFrom-Json
    }
    $policyHash=if(Test-Path -LiteralPath $statePath){(Get-FileHash -LiteralPath $statePath).Hash}else{$null}
    foreach($name in $files){Copy-Item -LiteralPath (Join-Path $source $name) -Destination (Join-Path $directory $name) -Force}
    foreach($name in $protected){if((Get-FileHash -LiteralPath (Join-Path $directory $name)).Hash -ne $hashes[$name]){throw ('Protected settings changed: '+$name)}}
    if($policyHash -and (Get-FileHash -LiteralPath $statePath).Hash -ne $policyHash){throw 'Recovery policy changed during file upgrade'}
    foreach($entry in $manifest.Files){if((Get-FileHash -LiteralPath (Join-Path $directory $entry.Name)).Hash -ne $entry.Sha256){throw 'Installed application checksum mismatch'}}
    $start=[Diagnostics.ProcessStartInfo]::new((Join-Path $directory 'Campus.Settings.exe'),'--validate-ui')
    $start.UseShellExecute=$false;$start.CreateNoWindow=$true
    $check=[Diagnostics.Process]::Start($start)
    try{if(-not $check.WaitForExit(25000)){$check.Kill();throw 'Settings validation timed out'};if($check.ExitCode -ne 0){throw 'Installed settings UI failed validation'}}finally{$check.Dispose()}
    & $module {param($d)Set-CampusShortcuts -Directory $d;Set-CampusAppRegistration -Directory $d} $directory
    if($enabled){Enable-ScheduledTask -TaskName $taskName | Out-Null;Start-ScheduledTask -TaskName $taskName}
    $result=@{phase='completed';version=$manifest.Version;backup=$backup;credentialsUnchanged=$true;configurationUnchanged=$true;policyUnchangedBeforeRestart=$true;startupEnabled=$enabled;updated=(Get-Date).ToString('o')}
    $result | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $statusPath -Encoding UTF8
    $result | ConvertTo-Json -Depth 5 -Compress
}catch{
    $failureType=$_.Exception.GetType().Name
    $rollbackErrors=@()
    try{Stop-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue}catch{}
    foreach($name in $tracked){
        try{
            $path=Join-Path $directory $name
            if($old[$name]){Copy-Item -LiteralPath (Join-Path $backup $name) -Destination $path -Force}
            elseif(Test-Path -LiteralPath $path){Remove-Item -LiteralPath $path -Force}
        }catch{$rollbackErrors+=($name+': '+$_.Exception.GetType().Name)}
    }
    try{Register-ScheduledTask -TaskName $taskName -Xml $taskXml -Force | Out-Null;if($enabled){Start-ScheduledTask -TaskName $taskName}else{Disable-ScheduledTask -TaskName $taskName | Out-Null}}catch{$rollbackErrors+='task: '+$_.Exception.GetType().Name}
    @{phase='failed';failureType=$failureType;backup=$backup;rollbackErrors=$rollbackErrors;updated=(Get-Date).ToString('o')} | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $statusPath -Encoding UTF8
    throw
}
