$ErrorActionPreference = 'Stop'
$runnerPath = Join-Path $PSScriptRoot 'Campus.Runner.exe'
$stream = [IO.File]::OpenRead($runnerPath)
$reader = New-Object IO.BinaryReader($stream)
try {
    $stream.Position = 0x3c
    $peOffset = $reader.ReadInt32()
    $stream.Position = $peOffset + 24 + 68
    if ($reader.ReadUInt16() -ne 2) { throw 'Runner must use Windows GUI subsystem.' }
    Write-Output 'PASS: Runner executable uses GUI subsystem, not console subsystem.'
} finally { $reader.Dispose(); $stream.Dispose() }

$testDirectory = Join-Path $PSScriptRoot ('runner-test-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $testDirectory | Out-Null
$testRunner = Join-Path $testDirectory 'Campus.Runner.exe'
$testScript = Join-Path $testDirectory 'Campus.AutoLogin.ps1'
$resultPath = Join-Path $testDirectory 'result.json'
try {
    Copy-Item -LiteralPath $runnerPath -Destination $testRunner
    $script = @'
param([switch]$ProbeOnly)
Add-Type -TypeDefinition 'using System; using System.Runtime.InteropServices; public static class ConsoleProbe { [DllImport("kernel32.dll")] public static extern IntPtr GetConsoleWindow(); }'
@{ ConsoleHandle = [ConsoleProbe]::GetConsoleWindow().ToInt64(); ProbeOnly = [bool]$ProbeOnly } | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $PSScriptRoot 'result.json') -Encoding UTF8
exit 0
'@
    [IO.File]::WriteAllText($testScript, $script, (New-Object Text.UTF8Encoding($true)))
    $start = New-Object Diagnostics.ProcessStartInfo($testRunner, '--probe-only')
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.WindowStyle = 'Hidden'
    $process = [Diagnostics.Process]::Start($start)
    if (-not $process.WaitForExit(15000)) { $process.Kill(); throw 'Runner test timed out.' }
    if ($process.ExitCode -ne 0) { throw 'Runner child failed.' }
    $process.Dispose()
    $result = Get-Content -LiteralPath $resultPath -Raw | ConvertFrom-Json
    if ($result.ConsoleHandle -ne 0 -or -not $result.ProbeOnly) { throw 'Runner created a console or did not forward diagnostic switch.' }
    Write-Output 'PASS: Real launched PowerShell process has no console window and receives diagnostic switch.'
    Write-Output 'Windowless launcher tests passed; no campus request or credentials used.'
} finally {
    foreach ($path in @($testRunner, $testScript, $resultPath)) {
        if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path -Force }
    }
    Remove-Item -LiteralPath $testDirectory
}
