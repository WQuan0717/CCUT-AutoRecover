$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot 'Campus.Core.psm1') -Force

function Get-CampusSettingsConfig {
    param($Existing, [string]$AdapterId, [string[]]$Profiles)
    $validId=[guid]::Parse($AdapterId)
    $names=[Collections.Generic.List[string]]::new()
    foreach($name in $Profiles){
        $name=$name.Trim()
        if(-not $name){continue}
        if([Text.Encoding]::UTF8.GetByteCount($name) -gt 32 -or $name -match '[\x00-\x1f]'){throw '无线配置名称必须为 1–32 个 UTF-8 字节，且不能含控制字符。'}
        if(-not $names.Contains($name)){$names.Add($name)}
    }
    if($names.Count -eq 0){throw '至少填写一个校园网 Wi-Fi 名称。'}
    if($null -eq $Existing){$Existing=[pscustomobject]@{}}
    $result=$Existing | ConvertTo-Json -Depth 12 | ConvertFrom-Json
    $result | Add-Member -NotePropertyName AdapterId -NotePropertyValue $validId.ToString('B').ToUpperInvariant() -Force
    $result | Add-Member -NotePropertyName Profiles -NotePropertyValue @($names.ToArray()) -Force
    if(-not $result.PSObject.Properties['Profile'] -or $result.Profile -notin $names){$result | Add-Member -NotePropertyName Profile -NotePropertyValue $names[0] -Force}
    if(-not $result.PSObject.Properties['Portal']){$result | Add-Member -NotePropertyName Portal -NotePropertyValue 'http://222.28.211.100/'}
    if(-not $result.PSObject.Properties['Networks'] -or @($result.Networks).Count -eq 0){
        $result | Add-Member -NotePropertyName Networks -NotePropertyValue @(@{AddressPrefix='10.243.';Gateway='10.243.255.254'},@{AddressPrefix='10.73.';Gateway='10.73.127.254'}) -Force
    }
    return $result
}

function Save-CampusSettingsCredential {
    param([string]$Path,[string]$UserName,[Security.SecureString]$Password)
    if(-not $UserName.Trim() -or $null -eq $Password -or $Password.Length -eq 0){throw '请输入校园网账号和密码。'}
    $credential=[Management.Automation.PSCredential]::new($UserName.Trim(),$Password)
    $pending=$Path+'.new'
    try {
        $credential | Export-Clixml -LiteralPath $pending
        # PowerShell 5.1 coerces $null to an invalid empty backup path for File.Replace.
        if(Test-Path -LiteralPath $Path){
            [IO.File]::Replace($pending,$Path,[Management.Automation.Language.NullString]::Value)
        }else{[IO.File]::Move($pending,$Path)}
    } finally {if(Test-Path -LiteralPath $pending){Remove-Item -LiteralPath $pending -Force};$credential=$null}
}

function Stop-CampusInstalledController {
    param([string]$Directory,[string]$TaskName)
    $ticket=Join-Path $Directory 'auth-ticket.txt'
    if(Test-Path -LiteralPath $ticket){[IO.File]::WriteAllText($ticket,[guid]::NewGuid().ToString('N'))}
    try {
        $signal=[Threading.EventWaitHandle]::OpenExisting('Local\CCUT-Recovery-Stop-'+[Security.Principal.WindowsIdentity]::GetCurrent().User.Value)
        try{$null=$signal.Set()}finally{$signal.Dispose()}
    } catch [Threading.WaitHandleCannotBeOpenedException] {}
    $task=Get-ScheduledTask -TaskName $TaskName -ErrorAction SilentlyContinue
    if($task){Stop-ScheduledTask -TaskName $TaskName -ErrorAction Stop}
    $expected=[IO.Path]::GetFullPath((Join-Path $Directory 'Campus.Controller.exe'))
    for($round=0;$round -lt 30;$round++){
        $running=@(Get-Process -Name 'Campus.Controller' -ErrorAction SilentlyContinue | Where-Object {try{$_.Path -eq $expected}catch{$false}})
        if($running.Count -eq 0){return}
        if($round -eq 29){foreach($p in $running){Stop-Process -Id $p.Id -ErrorAction Stop};return}
        Start-Sleep -Milliseconds 100
    }
}

function Set-CampusShortcuts {
    param([string]$Directory,[switch]$Desktop)
    $folder=Join-Path ([Environment]::GetFolderPath('Programs')) 'CCUT 校园网自动恢复'
    $null=New-Item -ItemType Directory -Path $folder -Force
    $shell=New-Object -ComObject WScript.Shell
    $links=@(@{Name='账号与设置';Exe='Campus.Settings.exe';Args='--settings'},@{Name='立即尝试校园网';Exe='Campus.Controller.exe';Args='--retry'},@{Name='卸载';Exe='Campus.Settings.exe';Args='--uninstall'})
    foreach($item in $links){
        $link=$shell.CreateShortcut((Join-Path $folder ($item.Name+'.lnk')))
        $link.TargetPath=Join-Path $Directory $item.Exe;$link.Arguments=$item.Args;$link.WorkingDirectory=$Directory;$link.Save()
    }
    if($Desktop){
        $link=$shell.CreateShortcut((Join-Path ([Environment]::GetFolderPath('DesktopDirectory')) 'CCUT 校园网自动恢复.lnk'))
        $link.TargetPath=Join-Path $Directory 'Campus.Settings.exe';$link.Arguments='--settings';$link.WorkingDirectory=$Directory;$link.Save()
    }
}

function Set-CampusAppRegistration {
    param([string]$Directory)
    $key='HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\CCUT-AutoLogin'
    $null=New-Item -Path $key -Force
    $values=@{DisplayName='CCUT 校园网自动恢复';DisplayVersion='1.2.2';Publisher='CCUT AutoLogin';InstallLocation=$Directory;DisplayIcon=(Join-Path $Directory 'Campus.Settings.exe');UninstallString=('"'+(Join-Path $Directory 'Campus.Settings.exe')+'" --uninstall')}
    foreach($pair in $values.GetEnumerator()){Set-ItemProperty -LiteralPath $key -Name $pair.Key -Value $pair.Value}
    New-ItemProperty -LiteralPath $key -Name NoModify -Value 1 -PropertyType DWord -Force | Out-Null
    New-ItemProperty -LiteralPath $key -Name NoRepair -Value 1 -PropertyType DWord -Force | Out-Null
}

function Get-CampusInstallPlatform {
    Import-Module ScheduledTasks -ErrorAction Stop
    return @{
        GetTask={param($name)Get-ScheduledTask -TaskName $name -ErrorAction SilentlyContinue}
        ExportTask={param($name)Export-ScheduledTask -TaskName $name}
        Stop={param($directory,$name)Stop-CampusInstalledController $directory $name}
        Register={param($name,$xml)Register-ScheduledTask -TaskName $name -Xml $xml -Force -ErrorAction Stop | Out-Null}
        Start={param($name)Start-ScheduledTask -TaskName $name}
        Disable={param($name)Disable-ScheduledTask -TaskName $name | Out-Null}
        Remove={param($name)Unregister-ScheduledTask -TaskName $name -Confirm:$false}
        Shortcuts={param($directory,$desktop)Set-CampusShortcuts $directory -Desktop:$desktop}
        RegisterApp={param($directory)Set-CampusAppRegistration $directory}
    }
}

function Install-CampusSettings {
    param([string]$Source,[string]$Directory,$Config,[string]$UserName,[Security.SecureString]$Password,[switch]$SettingsOnly,[switch]$Desktop,[hashtable]$Platform)
    if($null -eq $Platform){$Platform=Get-CampusInstallPlatform}
    $taskName='CCUT-AutoLogin-'+[Security.Principal.WindowsIdentity]::GetCurrent().User.Value
    $oldTask=& ($Platform.GetTask) $taskName
    $oldXml=if($oldTask){& ($Platform.ExportTask) $taskName}else{$null}
    $oldEnabled=$oldTask -and $oldTask.State -ne 'Disabled'
    $files=@('Campus.Core.psm1','Campus.Install.psm1','Campus.Setup.ps1','Campus.AutoLogin.ps1','Campus.Auth.ps1','Campus.Http.dll','Campus.Controller.exe','Campus.Runner.exe','Campus.Settings.exe','Setup.ps1','Setup.cmd','Uninstall.cmd','Check.cmd','Retry.cmd','README.md','package-manifest.json')
    if($SettingsOnly){$files=@()}
    $mutated=@($files)+@('config.json','credential.xml','recovery-state.json')
    foreach($name in $files){if(-not (Test-Path -LiteralPath (Join-Path $Source $name))){throw ('安装文件不完整：'+$name)}}
    $null=New-Item -ItemType Directory -Path $Directory -Force
    $backup=Join-Path $Directory ('backup-'+(Get-Date).ToString('yyyyMMdd-HHmmss')+'-'+[guid]::NewGuid().ToString('N').Substring(0,6))
    $null=New-Item -ItemType Directory -Path $backup
    foreach($name in $mutated){$p=Join-Path $Directory $name;if(Test-Path -LiteralPath $p){Copy-Item -LiteralPath $p -Destination (Join-Path $backup $name)}}
    $existed=@{};foreach($name in $mutated){$existed[$name]=Test-Path -LiteralPath (Join-Path $Directory $name)}
    if($oldXml){[IO.File]::WriteAllText((Join-Path $backup 'task.xml'),$oldXml,[Text.Encoding]::Unicode)}
    $registered=$false
    try {
        & ($Platform.Stop) $Directory $taskName
        foreach($name in $files){
            $src=Join-Path $Source $name;$dst=Join-Path $Directory $name
            if([IO.Path]::GetFullPath($src) -ne [IO.Path]::GetFullPath($dst)){Copy-Item -LiteralPath $src -Destination $dst -Force}
        }
        if($null -ne $Password){Save-CampusSettingsCredential (Join-Path $Directory 'credential.xml') $UserName $Password}
        $Config | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath (Join-Path $Directory 'config.json') -Encoding UTF8
        $statePath=Join-Path $Directory 'recovery-state.json'
        if(Test-Path -LiteralPath $statePath){
            $state=Get-Content -LiteralPath $statePath -Raw | ConvertFrom-Json
            $state | Add-Member -NotePropertyName AccountBlocked -NotePropertyValue $false -Force
            $state | Add-Member -NotePropertyName CredentialErrors -NotePropertyValue 0 -Force
            $state | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $statePath -Encoding UTF8
        }
        $sid=[Security.Principal.WindowsIdentity]::GetCurrent().User.Value
        $xml=Get-CampusTaskXml -RunnerPath (Join-Path $Directory 'Campus.Controller.exe') -UserSid $sid -AdapterId $Config.AdapterId
        & ($Platform.Register) $taskName $xml
        $registered=$true
        if($oldTask -and -not $oldEnabled){& ($Platform.Disable) $taskName}else{& ($Platform.Start) $taskName}
    } catch {
        foreach($name in $mutated){
            $dst=Join-Path $Directory $name;$old=Join-Path $backup $name
            if($existed[$name]){Copy-Item -LiteralPath $old -Destination $dst -Force}elseif(Test-Path -LiteralPath $dst){Remove-Item -LiteralPath $dst -Force}
        }
        if($oldXml){
            & ($Platform.Register) $taskName $oldXml
            if($oldEnabled){& ($Platform.Start) $taskName}else{& ($Platform.Disable) $taskName}
        }elseif($registered){& ($Platform.Remove) $taskName}
        throw
    }
    # Optional integration cannot invalidate a successfully installed recovery task.
    $warnings=@()
    try{& ($Platform.Shortcuts) $Directory ([bool]$Desktop)}catch{$warnings+='开始菜单快捷方式未能创建；可直接运行安装目录的 Campus.Settings.exe。'}
    try {& ($Platform.RegisterApp) $Directory}catch{$warnings+='系统应用列表未能添加卸载入口；仍可从开始菜单卸载。'}
    return @{Backup=$backup;Warnings=$warnings;AutoStartEnabled=(-not $oldTask -or $oldEnabled)}
}

# Used by the native editor on Save only. Reload settings to keep unrelated changes.
function Update-CampusAccount {
    [CmdletBinding()]
    param([string]$Directory,[string]$AdapterId,[string]$UserName,[string[]]$Profiles,
          [Security.SecureString]$Password,[switch]$Desktop,[hashtable]$Platform)
    if(-not $UserName.Trim()){throw '请填写校园网账号。'}
    if($null -eq $Password){
        $saved=Import-Clixml -LiteralPath (Join-Path $Directory 'credential.xml') -ErrorAction Stop
        if($saved -isnot [Management.Automation.PSCredential] -or $UserName.Trim() -cne $saved.UserName){
            throw '更换账号时请重新填写密码。'
        }
    }
    $existing=Get-Content -LiteralPath (Join-Path $Directory 'config.json') -Raw -Encoding UTF8 | ConvertFrom-Json
    $config=Get-CampusSettingsConfig $existing $AdapterId $Profiles
    $result=Install-CampusSettings -Source $Directory -Directory $Directory -Config $config -UserName $UserName.Trim() -Password $Password -SettingsOnly -Desktop:$Desktop -Platform $Platform
    $message=@('设置已保存。')
    if(-not $result.AutoStartEnabled){$message+='原自动启动任务处于禁用状态，已保持禁用。'}
    if($result.Warnings.Count){$message+=$result.Warnings}
    return ($message -join [Environment]::NewLine)
}

function Uninstall-CampusSettings {
    param([string]$Directory)
    Import-Module ScheduledTasks -ErrorAction Stop
    $expected=[IO.Path]::GetFullPath((Join-Path $env:LOCALAPPDATA 'CCUT-AutoLogin')).TrimEnd('\')
    if([IO.Path]::GetFullPath($Directory).TrimEnd('\') -ne $expected){throw '拒绝卸载非标准安装目录。'}
    if(Test-Path -LiteralPath $Directory){
        $tree=@(Get-Item -LiteralPath $Directory)+@(Get-ChildItem -LiteralPath $Directory -Recurse -Force)
        foreach($item in $tree){if(($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0){throw '安装目录包含链接，请先人工检查；没有删除文件。'}}
    }
    $taskName='CCUT-AutoLogin-'+[Security.Principal.WindowsIdentity]::GetCurrent().User.Value
    Stop-CampusInstalledController $Directory $taskName
    if(Get-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue){Unregister-ScheduledTask -TaskName $taskName -Confirm:$false}
    $folder=Join-Path ([Environment]::GetFolderPath('Programs')) 'CCUT 校园网自动恢复'
    foreach($name in @('账号与设置','立即尝试校园网','卸载')){$link=Join-Path $folder ($name+'.lnk');if(Test-Path -LiteralPath $link){Remove-Item -LiteralPath $link -Force}}
    if((Test-Path -LiteralPath $folder) -and @(Get-ChildItem -LiteralPath $folder -Force).Count -eq 0){Remove-Item -LiteralPath $folder}
    $desktop=Join-Path ([Environment]::GetFolderPath('DesktopDirectory')) 'CCUT 校园网自动恢复.lnk'
    if(Test-Path -LiteralPath $desktop){Remove-Item -LiteralPath $desktop -Force}
    $key='HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\CCUT-AutoLogin'
    if(Test-Path -LiteralPath $key){Remove-Item -LiteralPath $key -Recurse}
    if(Test-Path -LiteralPath $Directory){Remove-Item -LiteralPath $Directory -Recurse -Force}
}

Export-ModuleMember -Function Get-CampusSettingsConfig,Save-CampusSettingsCredential,Install-CampusSettings,Update-CampusAccount,Uninstall-CampusSettings
