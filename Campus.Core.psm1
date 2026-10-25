Set-StrictMode -Version 2.0

if (-not ('CcutCampus.BoundHttp' -as [type])) {
    $helperAssembly = Join-Path $PSScriptRoot 'Campus.Http.dll'
    if (Test-Path -LiteralPath $helperAssembly) {
        Add-Type -Path $helperAssembly
    } else {
    Add-Type -IgnoreWarnings -WarningAction SilentlyContinue -TypeDefinition @'
using System;
using System.IO;
using System.Net;
using System.Text;
using System.Diagnostics;
using System.Threading.Tasks;

namespace CcutCampus {
    public sealed class Reply {
        public int Status;
        public string Location;
        public string Body;
    }
    public static class BoundHttp {
        public static Reply Send(string url, string localAddress, object requestBody) {
            string body = requestBody == null ? null : (string)requestBody;
            Uri uri = new Uri(url);
            if (uri.Scheme != "http") throw new ArgumentException("HTTP endpoint required.");
            IPAddress local = IPAddress.Parse(localAddress);
            if (local.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork) throw new ArgumentException("IPv4 required.");
            string curl = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "curl.exe");
            if (!File.Exists(curl)) throw new FileNotFoundException("Windows curl.exe is required.");
            string arguments = "--noproxy \"*\" --interface " + local.ToString() + " --max-time 8 --connect-timeout 5 --max-filesize 131072 --silent --show-error --dump-header - --url \"" + uri.AbsoluteUri + "\"";
            // POST data is passed through stdin, never through a command line or file.
            if (body != null) arguments += " --header \"Expect:\" --header \"Content-Type: application/x-www-form-urlencoded\" --data-binary @-";
            ProcessStartInfo start = new ProcessStartInfo(curl, arguments);
            start.UseShellExecute = false;
            start.CreateNoWindow = true;
            start.RedirectStandardOutput = true;
            start.RedirectStandardError = true;
            start.RedirectStandardInput = true;
            start.StandardOutputEncoding = Encoding.GetEncoding(936);
            using (Process process = Process.Start(start)) {
                Task<string> outputTask = process.StandardOutput.ReadToEndAsync();
                Task<string> errorTask = process.StandardError.ReadToEndAsync();
                if (body != null) process.StandardInput.Write(body);
                process.StandardInput.Close();
                if (!process.WaitForExit(12000)) { process.Kill(); process.WaitForExit(); throw new IOException("Campus request timed out."); }
                string output = outputTask.Result;
                string ignoredError = errorTask.Result;
                if (process.ExitCode != 0) throw new IOException("Campus request failed.");
                if (output.Length > 131072) throw new IOException("Response exceeded size limit.");
                int offset = 0;
                while (true) {
                    int end = output.IndexOf("\r\n\r\n", offset, StringComparison.Ordinal);
                    if (end < 0) throw new IOException("Invalid HTTP response.");
                    string[] headers = output.Substring(offset, end - offset).Split(new string[] { "\r\n" }, StringSplitOptions.None);
                    string[] statusParts = headers[0].Split(' ');
                    int status = Int32.Parse(statusParts[1]);
                    offset = end + 4;
                    if (status >= 100 && status < 200) continue;
                    string location = null;
                    foreach (string header in headers) {
                        if (header.StartsWith("Location:", StringComparison.OrdinalIgnoreCase)) location = header.Substring(9).Trim();
                    }
                    return new Reply { Status = status, Location = location, Body = output.Substring(offset) };
                }
            }
        }
        public static string FormEncode(string value) {
            byte[] bytes = Encoding.GetEncoding(936).GetBytes(value);
            StringBuilder result = new StringBuilder();
            foreach (byte b in bytes) {
                if ((b >= 65 && b <= 90) || (b >= 97 && b <= 122) || (b >= 48 && b <= 57) || b == 45 || b == 46 || b == 95 || b == 42) result.Append((char)b);
                else if (b == 32) result.Append('+');
                else result.Append('%').Append(b.ToString("X2"));
            }
            Array.Clear(bytes, 0, bytes.Length);
            return result.ToString();
        }
    }
}
'@
    }
}

function Get-CampusAdapter {
    param([string]$AdapterId, [string]$Gateway = '', [object[]]$Networks)
    if (-not $Networks -or $Networks.Count -eq 0) {
        $Networks = @(
            @{ AddressPrefix = '10.243.'; Gateway = '10.243.255.254' },
            @{ AddressPrefix = '10.73.'; Gateway = '10.73.127.254' }
        )
    }
    foreach ($adapter in [System.Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces()) {
        if ($adapter.OperationalStatus -ne 'Up' -or $adapter.NetworkInterfaceType -ne 'Wireless80211') { continue }
        if ($AdapterId -and $adapter.Id -ne $AdapterId) { continue }
        $properties = $adapter.GetIPProperties()
        $gateways = @($properties.GatewayAddresses | ForEach-Object { $_.Address.ToString() })
        if ($Gateway -and $gateways -notcontains $Gateway) { continue }
        foreach ($address in $properties.UnicastAddresses) {
            if ($address.Address.AddressFamily -ne 'InterNetwork') { continue }
            foreach ($network in $Networks) {
                if ($gateways -contains $network.Gateway -and $address.Address.ToString().StartsWith($network.AddressPrefix, [StringComparison]::Ordinal)) {
                    return [pscustomobject]@{ Id = $adapter.Id; Name = $adapter.Name; Address = $address.Address.ToString(); Gateway = $network.Gateway }
                }
            }
        }
    }
    return $null
}

function Get-CampusProbeState {
    param($Reply)
    if ($Reply.Status -eq 200 -and $Reply.Body.Trim() -eq 'Microsoft Connect Test') { return 'Online' }
    if ($Reply.Status -ge 300 -and $Reply.Status -lt 400 -and $Reply.Location) {
        try {
            $target = [Uri]::new([Uri]'http://www.msftconnecttest.com/connecttest.txt', $Reply.Location)
            if ($target.Scheme -eq 'http' -and $target.Host -eq '222.28.211.100' -and $target.Port -eq 80) { return 'LoginRequired' }
        } catch {}
    }
    if ($Reply.Body -match 'Dr\.COMWebLoginID' -and $Reply.Body -match 'name=["'']DDDDD["'']') { return 'LoginRequired' }
    return 'Unknown'
}

function Test-CampusLoginPage {
    param($Reply, [string]$LocalAddress)
    if ($Reply.Status -ne 200) { return $false }
    if ($Reply.Body -notmatch 'Dr\.COMWebLoginID' -or $Reply.Body -notmatch 'name=["'']DDDDD["'']' -or $Reply.Body -notmatch 'name=["'']upass["'']') { return $false }
    $match = [regex]::Match($Reply.Body, 'v46ip\s*=\s*[''"]\s*([^''"]+)[''"]')
    return ($match.Success -and $match.Groups[1].Value.Trim() -eq $LocalAddress)
}

function New-CampusLoginBody {
    param([System.Management.Automation.PSCredential]$Credential)
    $plainPassword = $Credential.GetNetworkCredential().Password
    try {
        return 'DDDDD=' + [CcutCampus.BoundHttp]::FormEncode($Credential.UserName) + '&upass=' + [CcutCampus.BoundHttp]::FormEncode($plainPassword) + '&0MKKey=123&v6ip='
    } finally { $plainPassword = $null }
}

function Test-CampusRecentCheck {
    param($State, [string]$Address, [DateTime]$Now = [DateTime]::UtcNow)
    if ($State.LastStatus -ne 'Online' -or $State.LastCheckAddress -ne $Address -or -not $State.LastCheckUtc) { return $false }
    $previous = [DateTime]::MinValue
    if (-not [DateTime]::TryParse([string]$State.LastCheckUtc, [ref]$previous)) { return $false }
    $elapsed = ($Now.ToUniversalTime() - $previous.ToUniversalTime()).TotalSeconds
    return ($elapsed -ge 0 -and $elapsed -lt 20)
}

function Get-CampusTaskXml {
    param([string]$RunnerPath, [string]$UserSid, [string]$AdapterId)
    $escape = { param($text) [System.Security.SecurityElement]::Escape($text) }
    $command = & $escape $RunnerPath
    $sid = & $escape $UserSid
    $adapterGuid = ([Guid]$AdapterId).ToString('B')
    return @"
<?xml version="1.0" encoding="UTF-16"?>
<Task version="1.3" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
  <RegistrationInfo><Description>CCUT 智能联网恢复：正常联网时等待事件，持续离线时退避重试，尊重手动切换。</Description></RegistrationInfo>
  <Triggers>
    <LogonTrigger><Enabled>true</Enabled><Delay>PT15S</Delay><UserId>$sid</UserId></LogonTrigger>
    <EventTrigger><Enabled>true</Enabled><Subscription>&lt;QueryList&gt;&lt;Query Id="0" Path="System"&gt;&lt;Select Path="System"&gt;*[System[Provider[@Name='Microsoft-Windows-Power-Troubleshooter'] and EventID=1]]&lt;/Select&gt;&lt;/Query&gt;&lt;/QueryList&gt;</Subscription><Delay>PT15S</Delay></EventTrigger>
    <EventTrigger><Enabled>true</Enabled><Subscription>&lt;QueryList&gt;&lt;Query Id="0" Path="Microsoft-Windows-NetworkProfile/Operational"&gt;&lt;Select Path="Microsoft-Windows-NetworkProfile/Operational"&gt;*[System[(EventID=10000 or EventID=10001)]]&lt;/Select&gt;&lt;/Query&gt;&lt;/QueryList&gt;</Subscription><Delay>PT15S</Delay></EventTrigger>
    <EventTrigger><Enabled>true</Enabled><Subscription>&lt;QueryList&gt;&lt;Query Id="0" Path="Microsoft-Windows-NCSI/Operational"&gt;&lt;Select Path="Microsoft-Windows-NCSI/Operational"&gt;*[System[EventID=4042] and EventData[Data[@Name='InterfaceGuid']='$adapterGuid'] and EventData[Data[@Name='Family']='0'] and EventData[(Data[@Name='Capability']='0' or Data[@Name='Capability']='1')]]&lt;/Select&gt;&lt;/Query&gt;&lt;/QueryList&gt;</Subscription><Delay>PT15S</Delay></EventTrigger>
  </Triggers>
  <Principals><Principal id="User"><UserId>$sid</UserId><LogonType>InteractiveToken</LogonType><RunLevel>LeastPrivilege</RunLevel></Principal></Principals>
  <Settings><MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy><DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries><StopIfGoingOnBatteries>false</StopIfGoingOnBatteries><StartWhenAvailable>true</StartWhenAvailable><ExecutionTimeLimit>PT0S</ExecutionTimeLimit><RestartOnFailure><Interval>PT1M</Interval><Count>3</Count></RestartOnFailure><Enabled>true</Enabled></Settings>
  <Actions Context="User"><Exec><Command>$command</Command></Exec></Actions>
</Task>
"@
}

Export-ModuleMember -Function Get-CampusAdapter, Get-CampusProbeState, Test-CampusLoginPage, New-CampusLoginBody, Test-CampusRecentCheck, Get-CampusTaskXml
