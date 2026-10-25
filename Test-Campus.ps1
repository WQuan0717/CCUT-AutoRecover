$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot 'Campus.Core.psm1') -Force
function Assert-Equal($Actual, $Expected, [string]$Description) {
    if ($Actual -cne $Expected) { throw ('FAILED: ' + $Description) }
    Write-Output ('PASS: ' + $Description)
}
function New-Reply([int]$Status, [string]$Body, [string]$Location = '') {
    return [pscustomobject]@{ Status = $Status; Body = $Body; Location = $Location }
}

Assert-Equal (Get-CampusProbeState (New-Reply 200 'Microsoft Connect Test')) 'Online' 'Expected connectivity payload succeeds'
Assert-Equal (Get-CampusProbeState (New-Reply 200 'A generic page')) 'Unknown' 'Generic HTTP 200 is not connectivity proof'
Assert-Equal (Get-CampusProbeState (New-Reply 302 '' 'http://222.28.211.100/')) 'LoginRequired' 'Known campus redirect recognized'
Assert-Equal (Get-CampusProbeState (New-Reply 302 '' 'http://222.28.211.100.evil.example/')) 'Unknown' 'Lookalike portal host rejected'
Assert-Equal (Get-CampusProbeState (New-Reply 302 '' 'http://222.28.211.100:8080/')) 'Unknown' 'Unexpected portal port rejected'
Assert-Equal (Get-CampusProbeState (New-Reply 500 'Microsoft Connect Test')) 'Unknown' 'Error response cannot report online'
$page = 'Dr.COMWebLoginID_0.htm <input name="DDDDD"><input name="upass"><script>v46ip=''10.243.1.50    '';</script>'
Assert-Equal (Test-CampusLoginPage (New-Reply 200 $page) '10.243.1.50') $true 'Campus source address matches portal'
Assert-Equal (Test-CampusLoginPage (New-Reply 200 $page) '192.168.137.1') $false 'Phone-source address is rejected'
Assert-Equal (Test-CampusLoginPage (New-Reply 200 '<input name="upass">') '10.243.1.50') $false 'Unrecognized form rejected'
$fakeCredential = New-Object System.Management.Automation.PSCredential('TEST ONLY', (ConvertTo-SecureString 'a&+% 中文' -AsPlainText -Force))
Assert-Equal (New-CampusLoginBody $fakeCredential) 'DDDDD=TEST+ONLY&upass=a%26%2B%25+%D6%D0%CE%C4&0MKKey=123&v6ip=' 'Special characters and GB2312 form encoding preserved'

Add-Type -TypeDefinition @'
using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
public sealed class CampusTestServer : IDisposable {
    private TcpListener listener;
    private Thread worker;
    public int Port;
    public string Error;
    public CampusTestServer(bool redirect) {
        listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        Port = ((IPEndPoint)listener.LocalEndpoint).Port;
        worker = new Thread(delegate() {
            try {
                using (TcpClient client = listener.AcceptTcpClient()) {
                    client.ReceiveTimeout = 5000;
                    using (NetworkStream stream = client.GetStream()) {
                        int contentLength = 0;
                        StreamReader reader = new StreamReader(stream, Encoding.ASCII, false, 1024, true);
                        string method = reader.ReadLine().Split(' ')[0];
                        string line;
                        while (!String.IsNullOrEmpty(line = reader.ReadLine())) {
                            if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)) contentLength = Int32.Parse(line.Substring(15).Trim());
                        }
                        char[] data = new char[contentLength];
                        int read = 0;
                        while (read < contentLength) {
                            int count = reader.Read(data, read, contentLength - read);
                            if (count == 0) throw new IOException("Truncated body");
                            read += count;
                        }
                        string body = method + "|" + ((IPEndPoint)client.Client.RemoteEndPoint).Address.ToString() + "|" + new string(data);
                        byte[] payload = Encoding.ASCII.GetBytes(body);
                        string header = redirect ? "HTTP/1.1 302 Found\r\nLocation: http://127.0.0.1:1/\r\n" : "HTTP/1.1 200 OK\r\n";
                        byte[] headers = Encoding.ASCII.GetBytes(header + "Content-Type: text/plain; charset=utf-8\r\nContent-Length: " + payload.Length + "\r\nConnection: close\r\n\r\n");
                        stream.Write(headers, 0, headers.Length);
                        stream.Write(payload, 0, payload.Length);
                    }
                }
            } catch (Exception ex) { Error = ex.GetType().Name; }
        });
        worker.IsBackground = true;
        worker.Start();
    }
    public void Dispose() { listener.Stop(); worker.Join(6000); }
}
'@
$server = New-Object CampusTestServer($false)
try {
    $response = [CcutCampus.BoundHttp]::Send(('http://127.0.0.1:' + $server.Port + '/'), '127.0.0.2', 'fake=value%26extra')
    Assert-Equal $response.Body 'POST|127.0.0.2|fake=value%26extra' 'HTTP POST uses selected source IP and exact encoded body'
} finally { $server.Dispose() }
$redirectServer = New-Object CampusTestServer($true)
try {
    $response = [CcutCampus.BoundHttp]::Send(('http://127.0.0.1:' + $redirectServer.Port + '/'), '127.0.0.2', $null)
    Assert-Equal $response.Status 302 'Redirect is returned without following it'
    Assert-Equal $response.Body 'GET|127.0.0.2|' 'Read-only request is GET with no submitted form'
} finally { $redirectServer.Dispose() }

$sid = [System.Security.Principal.WindowsIdentity]::GetCurrent().User.Value
$xml = Get-CampusTaskXml -RunnerPath 'C:\Test path & value\Campus.Runner.exe' -UserSid $sid -AdapterId '{11111111-2222-3333-4444-555555555555}'
$document = [xml]$xml
Assert-Equal $document.Task.Principals.Principal.LogonType 'InteractiveToken' 'Task uses current signed-in user without storing Windows password'
Assert-Equal @($document.Task.Triggers.ChildNodes | Where-Object { $_.LocalName -in @('TimeTrigger','CalendarTrigger') }).Count 0 'No periodic or calendar trigger remains'
Assert-Equal @($document.Task.Triggers.EventTrigger).Count 3 'Wake, connection changes, and campus capability changes covered'
Assert-Equal $document.Task.Settings.MultipleInstancesPolicy 'IgnoreNew' 'Scheduled runs cannot overlap'
Assert-Equal $document.Task.Actions.Exec.Command 'C:\Test path & value\Campus.Runner.exe' 'Task uses GUI-subsystem launcher with escaped path'
$scheduler = New-Object -ComObject 'Schedule.Service'
$scheduler.Connect()
$definition = $scheduler.NewTask(0)
$definition.XmlText = $xml
Write-Output 'PASS: Native Task Scheduler accepts XML without registering a task'
$now = [DateTime]::UtcNow
$recent = [pscustomobject]@{ LastStatus='Online'; LastCheckUtc=$now.AddSeconds(-5).ToString('o'); LastCheckAddress='10.243.1.50' }
Assert-Equal (Test-CampusRecentCheck $recent '10.243.1.50' $now) $true 'Duplicate successful checks are merged within twenty seconds'
Assert-Equal (Test-CampusRecentCheck $recent '10.243.26.196' $now) $false 'Changed source address is checked immediately'
$recent.LastStatus = 'Unknown'
Assert-Equal (Test-CampusRecentCheck $recent '10.243.1.50' $now) $false 'Unsuccessful check cannot suppress another event'
$recent.LastStatus = 'Online'; $recent.LastCheckUtc = $now.AddSeconds(-30).ToString('o')
Assert-Equal (Test-CampusRecentCheck $recent '10.243.1.50' $now) $false 'Later genuine events are checked'
$recent.LastCheckUtc = $now.AddMinutes(1).ToString('o')
Assert-Equal (Test-CampusRecentCheck $recent '10.243.1.50' $now) $false 'Clock rollback cannot suppress checks'
Write-Output 'All tests passed. No real credentials used and no task installed.'
