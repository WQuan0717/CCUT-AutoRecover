param([Parameter(Mandatory=$true)][string]$Address, [Parameter(Mandatory=$true)][string]$Ticket)
$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot 'Campus.Core.psm1') -Force
$credential = $null
$body = $null
try {
    # Recheck source interface and portal immediately before submitting.
    $config = Get-Content -LiteralPath (Join-Path $env:LOCALAPPDATA 'CCUT-AutoLogin\config.json') -Raw | ConvertFrom-Json
    $campusNetworks = @()
    if ($config.PSObject.Properties['Networks']) { $campusNetworks = @($config.Networks) }
    $adapter = Get-CampusAdapter -AdapterId $config.AdapterId -Networks $campusNetworks
    if ($null -eq $adapter -or $adapter.Address -ne $Address) { Write-Output 'SourceChanged'; exit 0 }
    $page = [CcutCampus.BoundHttp]::Send('http://222.28.211.100/', $Address, $null)
    if (-not (Test-CampusLoginPage $page $Address)) { Write-Output 'TemporaryFailure'; exit 0 }
    $credentialPath = Join-Path $env:LOCALAPPDATA 'CCUT-AutoLogin\credential.xml'
    if (-not (Test-Path -LiteralPath $credentialPath)) { Write-Output 'MissingCredential'; exit 0 }
    $credential = Import-Clixml -LiteralPath $credentialPath
    $body = New-CampusLoginBody $credential
    $ticketPath = Join-Path $env:LOCALAPPDATA 'CCUT-AutoLogin\auth-ticket.txt'
    if (-not (Test-Path -LiteralPath $ticketPath) -or (Get-Content -LiteralPath $ticketPath -Raw).Trim() -ne $Ticket) { Write-Output 'SourceChanged'; exit 0 }
    $reply = [CcutCampus.BoundHttp]::Send('http://222.28.211.100/', $Address, $body)
    if ($reply.Body -match '密码错误|密码不正确|账号不存在|账户不存在|账号已停用|账户已停用|账号欠费|账户欠费|验证码|(?i)incorrect password|invalid password|account disabled') {
        Write-Output 'AccountError'; exit 0
    }
    Start-Sleep -Seconds 2
    $check = [CcutCampus.BoundHttp]::Send('http://www.msftconnecttest.com/connecttest.txt', $Address, $null)
    if ((Get-CampusProbeState $check) -eq 'Online') { Write-Output 'Online' } else { Write-Output 'TemporaryFailure' }
} catch { Write-Output 'TemporaryFailure' }
finally { $credential = $null; $body = $null }
