$ErrorActionPreference='Stop'
$script:checks=0
function Assert([bool]$Condition,[string]$Name){if(-not $Condition){throw ('FAIL: '+$Name)};$script:checks++;Write-Output ('PASS: '+$Name)}
$root=Join-Path $env:TEMP ('CCUT-PackageTest-'+[guid]::NewGuid().ToString('N'))
$null=New-Item -ItemType Directory -Path $root
$package=Join-Path $PSScriptRoot 'dist\CCUT-AutoRecover-Setup-1.3.0.exe'
$realTaskName='CCUT-AutoLogin-'+[Security.Principal.WindowsIdentity]::GetCurrent().User.Value
$realTask=Get-ScheduledTask -TaskName $realTaskName -ErrorAction SilentlyContinue
$realTaskXml=if($realTask){Export-ScheduledTask -TaskName $realTaskName}else{$null}
$realFiles=@{}
foreach($name in @('credential.xml','config.json','Campus.Controller.exe')){
    $path=Join-Path $env:LOCALAPPDATA ('CCUT-AutoLogin\'+$name)
    if(Test-Path -LiteralPath $path){$realFiles[$path]=(Get-FileHash -LiteralPath $path).Hash}
}
function Run-Gui([string]$File,[string]$Arguments,[string]$LocalData){
    $start=[Diagnostics.ProcessStartInfo]::new($File,$Arguments)
    $start.UseShellExecute=$false;$start.CreateNoWindow=$true
    if($LocalData){$start.EnvironmentVariables['LOCALAPPDATA']=$LocalData}
    $process=[Diagnostics.Process]::Start($start)
    try{if(-not $process.WaitForExit(30000)){$process.Kill();throw 'Test process timed out'};return $process.ExitCode}finally{$process.Dispose()}
}
try {
    $payload=Join-Path $root 'extracted payload'
    Assert ((Run-Gui $package ('--extract-only "'+$payload+'"') '') -eq 0) 'Single EXE extracts its embedded payload to a new directory containing spaces'
    $manifest=Get-Content -LiteralPath (Join-Path $payload 'package-manifest.json') -Raw | ConvertFrom-Json
    Assert ($manifest.Version -eq '1.3.0') 'Installer manifest has release version'
    $moduleText=[IO.File]::ReadAllText((Join-Path $payload 'Campus.Install.psm1'))
    Assert ($moduleText.Contains("DisplayVersion='$($manifest.Version)'")) 'Installed Apps display version matches release'
    foreach($file in $manifest.Files){Assert ((Get-FileHash -LiteralPath (Join-Path $payload $file.Name)).Hash -eq $file.Sha256) ('Embedded hash matches '+$file.Name)}
    $names=@(Get-ChildItem -LiteralPath $payload -Name)
    Assert (@($names | Where-Object {$_ -match 'credential|config\.json|recovery-state|runtime-status|diagnostic|\.log$|^backup'}).Count -eq 0) 'Package excludes saved credentials, machine settings and logs'
    Assert ((Run-Gui $package ('--extract-only "'+$payload+'"') '') -ne 0) 'Extraction refuses an existing destination'
    Assert ((Test-Path -LiteralPath (Join-Path $payload 'Campus.Controller.exe'))) 'Refused extraction did not remove preexisting files'
    foreach($name in @('Campus.Settings.exe','Campus.Controller.exe','Campus.Runner.exe')){
        $stream=[IO.File]::OpenRead((Join-Path $payload $name));$reader=[IO.BinaryReader]::new($stream)
        try{$stream.Position=0x3c;$offset=$reader.ReadInt32();$stream.Position=$offset+24+68;Assert ($reader.ReadUInt16() -eq 2) ($name+' uses GUI subsystem (no console)')}finally{$reader.Dispose()}
    }
    $fakeProfile=Join-Path $root 'empty-profile';$null=New-Item -ItemType Directory -Path $fakeProfile
    Assert ((Run-Gui $package '--validate-ui' $fakeProfile) -eq 0) 'Packaged settings initialize under PowerShell 5.1 without installing'
    Assert (-not (Test-Path -LiteralPath (Join-Path $fakeProfile 'CCUT-AutoLogin'))) 'UI validation does not create an installation or save credentials'
    Import-Module (Join-Path $PSScriptRoot 'Campus.Install.psm1') -Force
    $id='{11111111-2222-3333-4444-555555555555}'
    $existing=[pscustomobject]@{AdapterId=$id;Profile='CCUT-5G';Profiles=@('CCUT-5G');Networks=@(@{AddressPrefix='10.99.';Gateway='10.99.1.1'});Portal='http://222.28.211.100/';Extra='keep-me'}
    $config=Get-CampusSettingsConfig $existing $id @(' CCUT-5G ','CCUT-5G','CCUT-STU5G','实验室校园网')
    Assert ($config.Profiles.Count -eq 3) 'Settings trim and deduplicate SSID list, including Unicode'
    Assert ($existing.Profiles.Count -eq 1) 'Editing settings does not mutate the original config before save'
    Assert ($config.Extra -eq 'keep-me' -and $config.Networks[0].AddressPrefix -eq '10.99.') 'Upgrade preserves custom configuration and network ranges'
    $rejected=$false;try{$null=Get-CampusSettingsConfig $null $id @(('学'*20))}catch{$rejected=$true}
    Assert $rejected 'SSID validation measures UTF-8 bytes'
    $rejected=$false;try{$null=Get-CampusSettingsConfig $null $id @(' ','')}catch{$rejected=$true}
    Assert $rejected 'Empty campus list is rejected'
    $fresh=Get-CampusSettingsConfig $null $id @('CCUT-5G','CCUT-STU5G')
    Assert ($fresh.Networks.Count -eq 2 -and $fresh.AdapterId -eq $id) 'Offline setup supplies campus defaults and canonical interface GUID'
    $secret=[Security.SecureString]::new()
    $sentinel='Synthetic-Test-Only-密码&+%  '
    foreach($character in $sentinel.ToCharArray()){$secret.AppendChar($character)}
    $secret.MakeReadOnly()
    $path=Join-Path $root 'synthetic-credential.xml'
    Save-CampusSettingsCredential $path 'test-student' $secret
    $read=Import-Clixml -LiteralPath $path
    Assert ($read -is [Management.Automation.PSCredential] -and $read.GetNetworkCredential().Password -ceq $sentinel) 'DPAPI credential round-trip preserves Unicode, punctuation and trailing spaces'
    Assert (-not ([IO.File]::ReadAllText($path).Contains($sentinel))) 'Saved credential does not contain plaintext password'
    # Explicit fake platform: none of these callbacks can invoke Task Scheduler,
    # signal a running controller, write shortcuts or edit the registry.
    $platformState=[pscustomobject]@{Task=$null;FailNextRegister=$false;Starts=0}
    $platform=@{
        GetTask={param($name)return $platformState.Task}.GetNewClosure()
        ExportTask={param($name)return '<old-task />'}
        Stop={param($directory,$name)}
        Register={param($name,$xml)if($platformState.FailNextRegister){$platformState.FailNextRegister=$false;throw 'Simulated registration failure'};$platformState.Task=[pscustomobject]@{State='Ready'}}.GetNewClosure()
        Start={param($name)$platformState.Starts++}.GetNewClosure()
        Disable={param($name)$platformState.Task.State='Disabled'}.GetNewClosure()
        Remove={param($name)$platformState.Task=$null}.GetNewClosure()
        Shortcuts={param($directory,$desktop)}
        RegisterApp={param($directory)}
    }
    $destination=Join-Path $root 'installed'
    $installed=Install-CampusSettings -Source $payload -Directory $destination -Config $fresh -UserName 'test-student' -Password $secret -Platform $platform
    Assert ($installed.AutoStartEnabled -and (Test-Path -LiteralPath (Join-Path $destination 'Campus.Settings.exe'))) 'Fresh installation copies application and enables mocked startup'
    $credentialHash=(Get-FileHash -LiteralPath (Join-Path $destination 'credential.xml')).Hash
    @{Paused=$true;AccountBlocked=$true;CredentialErrors=1;ManualUntil='2099-01-01T00:00:00Z'} | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $destination 'recovery-state.json') -Encoding UTF8
    $platformState.Task.State='Disabled'
    $updated=Install-CampusSettings -Source $payload -Directory $destination -Config $config -UserName 'test-student' -Password $null -SettingsOnly -Platform $platform
    $state=Get-Content -LiteralPath (Join-Path $destination 'recovery-state.json') -Raw | ConvertFrom-Json
    Assert ((Get-FileHash -LiteralPath (Join-Path $destination 'credential.xml')).Hash -eq $credentialHash) 'Leaving existing password blank preserves encrypted credential bytes'
    Assert ($state.Paused -and $state.ManualUntil -eq '2099-01-01T00:00:00Z' -and -not $state.AccountBlocked) 'Credential settings preserve pause and manual grace while clearing account error'
    Assert (-not $updated.AutoStartEnabled -and $platformState.Task.State -eq 'Disabled') 'Settings preserve an explicitly disabled startup task'
    # The packaged native editor passes credentials in memory via a private PowerShell
    # runspace. Exercise its real module with a fake platform in a separate directory.
    $isolated=[string](Join-Path $root 'account editor')
    $null=New-Item -ItemType Directory -Path $isolated
    foreach($file in 'config.json','credential.xml','Campus.Core.psm1'){
        Copy-Item -LiteralPath (Join-Path $destination $file) -Destination (Join-Path $isolated $file)
    }
    Copy-Item -LiteralPath (Join-Path $payload 'Campus.Install.psm1') -Destination (Join-Path $isolated 'TestInstall.psm1')
    @'
Import-Module (Join-Path $PSScriptRoot 'TestInstall.psm1') -Force
function Update-CampusAccount {
    [CmdletBinding()]
    param([string]$Directory,[string]$AdapterId,[string]$UserName,[string[]]$Profiles,
          [Security.SecureString]$Password,[switch]$Desktop)
    $mock=@{
        GetTask={param($name) [pscustomobject]@{State='Disabled'}}
        ExportTask={param($name) '<old-task />'}
        Stop={}; Register={}; Start={throw 'Unexpected startup'}; Remove={}; Disable={}
        Shortcuts={}; RegisterApp={}
    }
    TestInstall\Update-CampusAccount @PSBoundParameters -Platform $mock
}
Export-ModuleMember -Function Update-CampusAccount
'@ | Set-Content -LiteralPath (Join-Path $isolated 'Campus.Install.psm1') -Encoding UTF8
    $binary=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes((Join-Path $payload 'Campus.Settings.exe')))
    $editor=$binary.GetType('CcutRecovery.AccountEditor',$true)
    $flags=[Reflection.BindingFlags]'Static,NonPublic'
    $readUser=$editor.GetMethod('ReadUser',$flags)
    Assert ($readUser.Invoke($null,@($isolated)) -ceq 'test-student') 'Native settings read the existing display name'
    $save=$editor.GetMethod('Save',$flags)
    $parameters=[object[]]::new(6)
    $parameters[0]=$isolated
    $parameters[1]=[guid]$id
    $parameters[2]='test-student'
    $parameters[3]=[Security.SecureString]::new()
    $parameters[4]=[string[]]@('CCUT-5G','实验室校园网')
    $parameters[5]=$false
    $reply=$save.Invoke($null,$parameters)
    $saved=Get-Content -LiteralPath (Join-Path $isolated 'config.json') -Raw -Encoding UTF8 | ConvertFrom-Json
    Assert ($reply -match '保持禁用' -and ($saved.Profiles -join ',') -ceq 'CCUT-5G,实验室校园网' -and $saved.Extra -eq 'keep-me') 'Native save preserves disabled startup and extra settings'
    Assert ((Get-FileHash -LiteralPath (Join-Path $isolated 'credential.xml')).Hash -eq $credentialHash) 'Native save preserves existing credential when password is blank'
    $parameters[2]='other-user'
    $rejected=$false;try{$null=$save.Invoke($null,$parameters)}catch{$rejected=$_.Exception.ToString().Contains('更换账号')}
    Assert $rejected 'Native save rejects changing accounts without a new password'
    $parameters[3].Dispose()
    $parameters[3]=$secret
    $null=$save.Invoke($null,$parameters)
    $changed=Import-Clixml -LiteralPath (Join-Path $isolated 'credential.xml')
    Assert ($changed.UserName -ceq 'other-user' -and $changed.GetNetworkCredential().Password -ceq $sentinel) 'Native save passes a replacement SecureString without losing characters'

    $beforeConfig=(Get-FileHash -LiteralPath (Join-Path $destination 'config.json')).Hash
    $beforeState=(Get-FileHash -LiteralPath (Join-Path $destination 'recovery-state.json')).Hash
    $platformState.FailNextRegister=$true
    $failed=$false
    try{$null=Install-CampusSettings -Source $payload -Directory $destination -Config $fresh -UserName 'changed-test-user' -Password $secret -Platform $platform}catch{$failed=$true}
    Assert $failed 'Simulated registration error is surfaced'
    Assert ((Get-FileHash -LiteralPath (Join-Path $destination 'config.json')).Hash -eq $beforeConfig -and (Get-FileHash -LiteralPath (Join-Path $destination 'credential.xml')).Hash -eq $credentialHash -and (Get-FileHash -LiteralPath (Join-Path $destination 'recovery-state.json')).Hash -eq $beforeState) 'Failed upgrade restores config, encrypted credentials and policy state'
    Assert ($platformState.Task.State -eq 'Disabled') 'Failed upgrade restores disabled task state'
    if($realTaskXml){Assert ((Export-ScheduledTask -TaskName $realTaskName) -eq $realTaskXml) 'Real installed task definition remains unchanged throughout tests'}
    foreach($path in $realFiles.Keys){Assert ((Get-FileHash -LiteralPath $path).Hash -eq $realFiles[$path]) ('Real installed '+[IO.Path]::GetFileName($path)+' remains unchanged')}
    $secret.Dispose();$read=$null
    Write-Output ('All '+$script:checks+' package checks passed; no real credentials, tasks, shortcuts or registry settings changed.')
} finally {
    $resolved=[IO.Path]::GetFullPath($root)
    $prefix=[IO.Path]::GetFullPath($env:TEMP).TrimEnd('\')+'\CCUT-PackageTest-'
    if($resolved.StartsWith($prefix,[StringComparison]::OrdinalIgnoreCase)){Remove-Item -LiteralPath $resolved -Recurse -Force}
}
