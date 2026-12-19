[CmdletBinding()]
param([switch]$Uninstall,[switch]$SettingsOnly,[switch]$ValidateOnly,[string]$UiSnapshot)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
Import-Module ScheduledTasks -ErrorAction Stop
Import-Module (Join-Path $PSScriptRoot 'Campus.Install.psm1') -Force
# Load a memory copy so setup never locks the controller being replaced.
$null=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes((Join-Path $PSScriptRoot 'Campus.Controller.exe')))
[CcutRecovery.CampusWindow]::EnableDpi()
[Windows.Forms.Application]::EnableVisualStyles()
$installDirectory=Join-Path $env:LOCALAPPDATA 'CCUT-AutoLogin'
if($Uninstall){
    if([Windows.Forms.MessageBox]::Show("停用自动恢复，并删除本机保存的校园网账号、密码和程序？`r`n不会删除 Windows 保存的 Wi-Fi，也不会断开当前网络。",'卸载 CCUT 自动恢复','YesNo','Question') -eq 'Yes'){
        try{Uninstall-CampusSettings $installDirectory;[Windows.Forms.MessageBox]::Show('CCUT 自动恢复已卸载。','卸载完成','OK','Information') | Out-Null}
        catch{[Windows.Forms.MessageBox]::Show(('卸载未完成（'+$_.Exception.GetType().Name+'），请检查任务权限或安装目录占用。'),'CCUT 自动恢复','OK','Error') | Out-Null;exit 1}
    }
    exit 0
}
$existingConfig=$null;$existingCredential=$null;$existingUser=''
$configPath=Join-Path $installDirectory 'config.json'
if(-not $ValidateOnly -and (Test-Path -LiteralPath $configPath)){$existingConfig=Get-Content -LiteralPath $configPath -Raw | ConvertFrom-Json}
$credentialPath=Join-Path $installDirectory 'credential.xml'
if(-not $ValidateOnly -and (Test-Path -LiteralPath $credentialPath)){
    try{$existingCredential=Import-Clixml -LiteralPath $credentialPath;if($existingCredential -is [Management.Automation.PSCredential]){$existingUser=$existingCredential.UserName}else{$existingCredential=$null}}catch{$existingCredential=$null}
}
$form=[CcutRecovery.SettingsWindow]::new([bool]$SettingsOnly,[bool]$existingCredential)
$userBox=$form.UserBox
$userBox.Text=$existingUser
$passwordBox=$form.PasswordBox
$adapterBox=$form.AdapterBox
$profilesBox=$form.ProfilesBox
$desktopBox=$form.DesktopBox
$desktopBox.Checked=(-not $existingConfig -and -not $SettingsOnly)
$statusLabel=$form.Feedback
$save=$form.SaveAction
$cancel=$form.CancelAction
$selectedIndex=-1
if($ValidateOnly){
    $null=$adapterBox.Items.Add([pscustomobject]@{Id='{11111111-2222-3333-4444-555555555555}';Label='Wi-Fi  ·  Wireless 802.11ax'})
}else{
    $physicalIds=@(Get-NetAdapter -Physical -ErrorAction SilentlyContinue | ForEach-Object {([guid]$_.InterfaceGuid).ToString('B')})
    foreach($adapter in [Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces()){
        if($adapter.NetworkInterfaceType -ne [Net.NetworkInformation.NetworkInterfaceType]::Wireless80211){continue}
        if($physicalIds -notcontains $adapter.Id){continue}
        $index=$adapterBox.Items.Add([pscustomobject]@{Id=$adapter.Id;Label=($adapter.Name+' — '+$adapter.Description)})
        if($existingConfig -and ([guid]$adapter.Id -eq [guid]$existingConfig.AdapterId)){$selectedIndex=$index}
    }
}
if($selectedIndex -ge 0){$adapterBox.SelectedIndex=$selectedIndex}elseif($adapterBox.Items.Count -gt 0){$adapterBox.SelectedIndex=0}
$profiles=@('CCUT-5G','CCUT-STU5G')
if($existingConfig){if($existingConfig.PSObject.Properties['Profiles']){$profiles=@($existingConfig.Profiles)}elseif($existingConfig.PSObject.Properties['Profile']){$profiles=@($existingConfig.Profile)}}
$profilesBox.Text=$profiles -join "`r`n"
$script:busy=$false
$form.Add_FormClosing({param($sender,$eventArgs)if($script:busy){$eventArgs.Cancel=$true}})
$save.Add_Click({
    $secret=$null
    try {
        if(-not $userBox.Text.Trim()){throw '请填写学号或校园网账号。'}
        if(-not $adapterBox.SelectedItem){throw '未找到无线网卡，请启用或接入 Wi-Fi 网卡后重新打开设置。'}
        if(-not $passwordBox.Text -and (-not $existingCredential -or $userBox.Text.Trim() -cne $existingUser)){throw '请填写校园网密码；更换账号时不能沿用旧密码。'}
        $newConfig=Get-CampusSettingsConfig $existingConfig $adapterBox.SelectedItem.Id ([regex]::Split($profilesBox.Text,'\r\n|\n|\r'))
        if($passwordBox.Text){$secret=[Security.SecureString]::new();foreach($character in $passwordBox.Text.ToCharArray()){$secret.AppendChar($character)};$secret.MakeReadOnly();$passwordBox.Clear()}
        $script:busy=$true;$save.Enabled=$false;$cancel.Enabled=$false;$statusLabel.Text='正在保存本机设置并配置自动启动，请稍候……';[Windows.Forms.Application]::DoEvents()
        $result=Install-CampusSettings -Source $PSScriptRoot -Directory $installDirectory -Config $newConfig -UserName $userBox.Text.Trim() -Password $secret -SettingsOnly:$SettingsOnly -Desktop:$desktopBox.Checked
        $message="设置已保存。`r`n之后可右键托盘图标 → 账号与设置。"
        if(-not $result.AutoStartEnabled){$message+="`r`n原自动启动任务处于禁用状态，已保持禁用。"}
        if($result.Warnings.Count){$message+="`r`n"+($result.Warnings -join "`r`n")}
        [Windows.Forms.MessageBox]::Show($message,'CCUT 自动恢复','OK','Information') | Out-Null
        $script:busy=$false;$form.Close()
    } catch {
        $statusLabel.Text='保存未完成，请检查填写内容或任务计划权限后重试。'
        $safeMessage=if($_.Exception -is [UnauthorizedAccessException]){'当前用户没有修改原自动启动任务的权限。请使用同一个 Windows 用户以管理员身份运行安装包。'}else{'未能完成配置（'+$_.Exception.GetType().Name+'）。新输入的密码已清空，原配置会尝试恢复。'}
        if(-not $script:busy){$safeMessage=$_.Exception.Message}
        [Windows.Forms.MessageBox]::Show($safeMessage,'CCUT 自动恢复','OK','Warning') | Out-Null
    } finally {$passwordBox.Clear();if($secret){$secret.Dispose()};$script:busy=$false;$save.Enabled=$true;$cancel.Enabled=$true}
})
# The launcher starts PowerShell hidden. Bring only the settings dialog forward.
$reveal=[Windows.Forms.Timer]::new()
$reveal.Interval=250
$reveal.Add_Tick({$reveal.Stop();$form.Visible=$true;$form.Activate();$null=$userBox.Focus()})
try {
    if($ValidateOnly){
        if(-not $passwordBox.UseSystemPasswordChar -or -not $profilesBox.Multiline -or $form.AcceptButton -ne $save){throw 'Settings UI validation failed'}
        if($UiSnapshot){
            $form.ShowInTaskbar=$false
            $form.StartPosition='Manual'
            $form.Location=[Drawing.Point]::new(-20000,-20000)
            $form.Show()
            [Windows.Forms.Application]::DoEvents()
            $page=$form.Controls[0]
            $bitmap=[Drawing.Bitmap]::new($page.Width,$page.Height)
            try{$page.DrawToBitmap($bitmap,[Drawing.Rectangle]::new(0,0,$page.Width,$page.Height));$bitmap.Save($UiSnapshot,[Drawing.Imaging.ImageFormat]::Png)}finally{$bitmap.Dispose()}
        }
        Write-Output 'PASS: Account/password/Wi-Fi settings initialized; password masked; no installation performed.'
    }else{$reveal.Start();$null=$form.ShowDialog()}
} finally {$passwordBox.Clear();$existingCredential=$null;$reveal.Dispose();$form.Dispose()}
