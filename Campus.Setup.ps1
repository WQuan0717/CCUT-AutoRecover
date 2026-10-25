[CmdletBinding()]
param([switch]$Uninstall,[switch]$SettingsOnly,[switch]$ValidateOnly,[string]$UiSnapshot)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
Import-Module ScheduledTasks -ErrorAction Stop
Import-Module (Join-Path $PSScriptRoot 'Campus.Install.psm1') -Force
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
if(Test-Path -LiteralPath $configPath){$existingConfig=Get-Content -LiteralPath $configPath -Raw | ConvertFrom-Json}
$credentialPath=Join-Path $installDirectory 'credential.xml'
if(Test-Path -LiteralPath $credentialPath){
    try{$existingCredential=Import-Clixml -LiteralPath $credentialPath;if($existingCredential -is [Management.Automation.PSCredential]){$existingUser=$existingCredential.UserName}else{$existingCredential=$null}}catch{$existingCredential=$null}
}
$form=[Windows.Forms.Form]::new()
$form.Text=if($SettingsOnly){'CCUT 自动恢复 — 账号与设置'}else{'CCUT 自动恢复 — 安装与配置'}
$form.ClientSize=[Drawing.Size]::new(570,600)
$form.StartPosition='CenterScreen';$form.FormBorderStyle='FixedDialog';$form.MaximizeBox=$false
$form.Font=[Drawing.Font]::new('Microsoft YaHei UI',10);$form.AutoScaleMode='Dpi'
$form.BackColor=[Drawing.Color]::FromArgb(248,250,253);$form.Icon=[Drawing.SystemIcons]::Application
function Add-Label([string]$Text,[int]$X,[int]$Y,[int]$Width,[int]$Height){
    $label=[Windows.Forms.Label]::new();$label.Text=$Text;$label.Location=[Drawing.Point]::new($X,$Y);$label.Size=[Drawing.Size]::new($Width,$Height);$form.Controls.Add($label);return $label
}
$heading=Add-Label 'CCUT 校园网自动恢复' 24 20 520 34
$heading.Font=[Drawing.Font]::new('Microsoft YaHei UI',18,[Drawing.FontStyle]::Bold);$heading.ForeColor=[Drawing.Color]::FromArgb(25,67,135)
$null=Add-Label "连接校园网后自动认证，断网时等待恢复。`r`n正常联网时等待系统通知；手动切换网络时保留你的选择。" 25 65 520 50
$null=Add-Label '学号 / 校园网账号' 25 130 150 25
$userBox=[Windows.Forms.TextBox]::new();$userBox.SetBounds(185,126,355,28);$userBox.Text=$existingUser;$form.Controls.Add($userBox)
$null=Add-Label '校园网密码' 25 178 150 25
$passwordBox=[Windows.Forms.TextBox]::new();$passwordBox.SetBounds(185,174,355,28);$passwordBox.UseSystemPasswordChar=$true;$form.Controls.Add($passwordBox)
$help=Add-Label $(if($existingCredential){'已保存密码；留空可保留，更换账号时请同时填写新密码。'}else{'请输入校园网认证密码，不是 Windows 登录密码。'}) 185 207 355 37
$help.ForeColor=[Drawing.Color]::DimGray
$null=Add-Label '无线网卡' 25 252 150 25
$adapterBox=[Windows.Forms.ComboBox]::new();$adapterBox.SetBounds(185,248,355,30);$adapterBox.DropDownStyle='DropDownList';$adapterBox.DisplayMember='Label';$form.Controls.Add($adapterBox)
$selectedIndex=-1
$physicalIds=@(Get-NetAdapter -Physical -ErrorAction SilentlyContinue | ForEach-Object {([guid]$_.InterfaceGuid).ToString('B')})
foreach($adapter in [Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces()){
    if($adapter.NetworkInterfaceType -ne [Net.NetworkInformation.NetworkInterfaceType]::Wireless80211){continue}
    if($physicalIds -notcontains $adapter.Id){continue}
    $index=$adapterBox.Items.Add([pscustomobject]@{Id=$adapter.Id;Label=($adapter.Name+' — '+$adapter.Description)})
    if($existingConfig -and ([guid]$adapter.Id -eq [guid]$existingConfig.AdapterId)){$selectedIndex=$index}
}
if($selectedIndex -ge 0){$adapterBox.SelectedIndex=$selectedIndex}elseif($adapterBox.Items.Count -gt 0){$adapterBox.SelectedIndex=0}
$null=Add-Label '校园网 Wi-Fi 名称' 25 303 150 25
$profilesBox=[Windows.Forms.TextBox]::new();$profilesBox.SetBounds(185,299,355,88);$profilesBox.Multiline=$true;$profilesBox.ScrollBars='Vertical';$form.Controls.Add($profilesBox)
$profiles=@('CCUT-5G','CCUT-STU5G')
if($existingConfig){if($existingConfig.PSObject.Properties['Profiles']){$profiles=@($existingConfig.Profiles)}elseif($existingConfig.PSObject.Properties['Profile']){$profiles=@($existingConfig.Profile)}}
$profilesBox.Text=$profiles -join "`r`n"
$help=Add-Label "每行一个名称，可继续添加。首次使用某个 Wi-Fi 时，`r`n请先在 Windows 连接一次并保存它的无线配置。" 185 393 355 48
$help.ForeColor=[Drawing.Color]::DimGray
$desktopBox=[Windows.Forms.CheckBox]::new();$desktopBox.Text='创建桌面设置快捷方式';$desktopBox.SetBounds(25,452,400,26);$desktopBox.Checked=(-not $existingConfig -and -not $SettingsOnly);$form.Controls.Add($desktopBox)
$statusLabel=Add-Label "现在不在校园网也能安装或修改设置。`r`n账号密码仅保存在此电脑，密码由 Windows 当前用户加密。" 25 490 515 48
$statusLabel.ForeColor=[Drawing.Color]::FromArgb(70,85,105)
$save=[Windows.Forms.Button]::new();$save.Text=if($SettingsOnly){'保存设置'}else{'安装并启用'};$save.SetBounds(285,552,125,34);$form.Controls.Add($save)
$cancel=[Windows.Forms.Button]::new();$cancel.Text='取消';$cancel.SetBounds(425,552,115,34);$cancel.DialogResult='Cancel';$form.Controls.Add($cancel)
$form.AcceptButton=$save;$form.CancelButton=$cancel;$script:busy=$false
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
$reveal=[Windows.Forms.Timer]::new();$reveal.Interval=250
$reveal.Add_Tick({$reveal.Stop();$form.Visible=$true;$form.Activate();$userBox.Focus()})
try {
    if($ValidateOnly){
        if(-not $passwordBox.UseSystemPasswordChar -or -not $profilesBox.Multiline -or $form.AcceptButton -ne $save){throw 'Settings UI validation failed'}
        if($UiSnapshot){$form.Show();[Windows.Forms.Application]::DoEvents();$bitmap=[Drawing.Bitmap]::new($form.Width,$form.Height);try{$form.DrawToBitmap($bitmap,[Drawing.Rectangle]::new(0,0,$form.Width,$form.Height));$bitmap.Save($UiSnapshot,[Drawing.Imaging.ImageFormat]::Png)}finally{$bitmap.Dispose()}}
        Write-Output 'PASS: Account/password/Wi-Fi settings initialized; password masked; no installation performed.'
    }else{$reveal.Start();$null=$form.ShowDialog()}
} finally {$passwordBox.Clear();$existingCredential=$null;$reveal.Dispose();$form.Dispose()}
