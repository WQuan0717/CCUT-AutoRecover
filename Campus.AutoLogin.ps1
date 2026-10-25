[CmdletBinding()]
param([switch]$ProbeOnly, [switch]$ResetFailures)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2.0
Import-Module (Join-Path $PSScriptRoot 'Campus.Core.psm1') -Force
$dataDirectory = Join-Path $env:LOCALAPPDATA 'CCUT-AutoLogin'
$configurationPath = Join-Path $dataDirectory 'config.json'
$statePath = Join-Path $dataDirectory 'state.json'
$logPath = Join-Path $dataDirectory 'activity.log'
$credentialPath = Join-Path $dataDirectory 'credential.xml'

function Write-Activity {
    param([string]$Message)
    if ($ProbeOnly) { Write-Output $Message; return }
    if (-not (Test-Path -LiteralPath $dataDirectory)) { return }
    if ((Test-Path -LiteralPath $logPath) -and (Get-Item -LiteralPath $logPath).Length -gt 262144) {
        Move-Item -LiteralPath $logPath -Destination ($logPath + '.previous') -Force
    }
    Add-Content -LiteralPath $logPath -Value ((Get-Date).ToString('yyyy-MM-dd HH:mm:ss') + ' ' + $Message) -Encoding UTF8
}

function Save-RunState {
    param($State)
    $State | ConvertTo-Json | Set-Content -LiteralPath $statePath -Encoding UTF8
}

$mutexName = 'Local\CCUT-AutoLogin-' + [System.Security.Principal.WindowsIdentity]::GetCurrent().User.Value
$mutex = [System.Threading.Mutex]::new($false, $mutexName)
$ownsMutex = $false
$state = $null
try {
    try { $ownsMutex = $mutex.WaitOne(0) } catch [System.Threading.AbandonedMutexException] { $ownsMutex = $true }
    if (-not $ownsMutex) { exit 0 }

    $adapterId = ''
    $campusNetworks = @()
    if (Test-Path -LiteralPath $configurationPath) {
        $config = Get-Content -LiteralPath $configurationPath -Raw | ConvertFrom-Json
        $adapterId = [string]$config.AdapterId
        if ($config.PSObject.Properties['Networks']) { $campusNetworks = @($config.Networks) }
    } elseif (-not $ProbeOnly) { exit 0 }

    $adapter = Get-CampusAdapter -AdapterId $adapterId -Networks $campusNetworks
    if ($null -eq $adapter) {
        if ($ProbeOnly) { Write-Activity '未找到连接 CCUT 网关的无线网卡；不提交认证。' }
        exit 0
    }
    if ($ProbeOnly) { Write-Activity ('校园网接口：' + $adapter.Name + '；本机地址：' + $adapter.Address) }

    $state = [pscustomobject]@{ Failures = 0; LastAttemptUtc = ''; LastStatus = ''; LastCheckUtc = ''; LastCheckAddress = '' }
    if ((-not $ProbeOnly) -and (Test-Path -LiteralPath $statePath)) {
        $state = Get-Content -LiteralPath $statePath -Raw | ConvertFrom-Json
        foreach ($name in @('LastCheckUtc','LastCheckAddress')) {
            if (-not $state.PSObject.Properties[$name]) { $state | Add-Member -MemberType NoteProperty -Name $name -Value '' }
        }
    }
    if ($ResetFailures) { $state.Failures = 0; $state.LastAttemptUtc = ''; $state.LastCheckUtc = '' }
    if (-not $ProbeOnly) {
        if (Test-CampusRecentCheck $state $adapter.Address) { exit 0 }
        $state.LastCheckUtc = [DateTime]::UtcNow.ToString('o')
        $state.LastCheckAddress = $adapter.Address
        Save-RunState $state
    }

    $probe = [CcutCampus.BoundHttp]::Send('http://www.msftconnecttest.com/connecttest.txt', $adapter.Address, $null)
    $status = Get-CampusProbeState $probe
    if ($ProbeOnly) { Write-Activity ('校园网检测结果：' + $status) }

    if ($status -eq 'Online') {
        if (-not $ProbeOnly) {
            if ($state.LastStatus -ne 'Online') { Write-Activity '校园网已认证，可访问外网。' }
            $state.Failures = 0; $state.LastStatus = 'Online'; Save-RunState $state
        }
        exit 0
    }
    if ($status -ne 'LoginRequired') {
        if ($ProbeOnly) { Write-Activity '未确认需要认证；不会因普通网络故障提交账号密码。' }
        else { $state.LastStatus = 'Unknown'; Save-RunState $state }
        exit 0
    }

    $page = [CcutCampus.BoundHttp]::Send('http://222.28.211.100/', $adapter.Address, $null)
    if (-not (Test-CampusLoginPage $page $adapter.Address)) {
        Write-Activity '认证页面或来源地址不符合预期；停止提交。'
        exit 2
    }
    if ($ProbeOnly) { Write-Activity '已确认 Dr.COM 账号密码表单，服务器识别的 IP 与校园网网卡一致。只读检查完成，未提交登录。'; exit 0 }

    if ([int]$state.Failures -ge 3) {
        if ($ResetFailures) { Save-RunState $state }
        exit 3
    }
    if ($state.LastAttemptUtc) {
        $lastAttempt = [DateTime]::Parse($state.LastAttemptUtc).ToUniversalTime()
        if (([DateTime]::UtcNow - $lastAttempt).TotalSeconds -lt 300) { exit 0 }
    }
    if (-not (Test-Path -LiteralPath $credentialPath)) { Write-Activity '未配置本机账号；请运行安装入口。'; exit 4 }

    $credential = Import-Clixml -LiteralPath $credentialPath
    if ($credential -isnot [System.Management.Automation.PSCredential]) { throw 'Invalid credential file.' }
    $state.LastAttemptUtc = [DateTime]::UtcNow.ToString('o')
    $state.Failures = [int]$state.Failures + 1
    $state.LastStatus = 'Authenticating'
    Save-RunState $state
    $body = New-CampusLoginBody $credential
    try { $null = [CcutCampus.BoundHttp]::Send('http://222.28.211.100/', $adapter.Address, $body) }
    finally { $body = $null; $credential = $null }

    Start-Sleep -Seconds 2
    $verified = [CcutCampus.BoundHttp]::Send('http://www.msftconnecttest.com/connecttest.txt', $adapter.Address, $null)
    if ((Get-CampusProbeState $verified) -eq 'Online') {
        $state.Failures = 0; $state.LastStatus = 'Online'; Save-RunState $state
        Write-Activity '自动认证成功，已通过校园网验证外网访问。'
        exit 0
    }
    $state.LastStatus = 'LoginFailed'; Save-RunState $state
    if ([int]$state.Failures -ge 3) {
        Write-Activity '连续 3 次认证未成功，已停止自动提交。检查账号密码后重新运行安装入口，或运行 Retry.cmd。'
    } else { Write-Activity '认证后仍未通过校园网联网检测；至少 5 分钟后才会再次提交。' }
    exit 3
} catch {
    # 不记录响应正文或异常详情，避免认证参数进入日志。
    if ($null -ne $state -and -not $ProbeOnly) { $state.LastStatus = 'Unknown'; Save-RunState $state }
    if ($null -ne $state -and [int]$state.Failures -ge 3) {
        Write-Activity '连续 3 次认证未成功，已停止自动提交。检查账号密码后重新运行安装入口，或运行 Retry.cmd。'
    } else {
        Write-Activity ('检查或认证未完成（' + $_.Exception.GetType().Name + '）；等待下次检查。')
    }
    exit 2
} finally {
    if ($ownsMutex) { $mutex.ReleaseMutex() }
    $mutex.Dispose()
}
