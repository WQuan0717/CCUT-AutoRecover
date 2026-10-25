$ErrorActionPreference = 'Stop'
if ($PSVersionTable.PSEdition -eq 'Core') { throw 'Build with Windows PowerShell 5.1, not PowerShell 7.' }
$runnerPath = Join-Path $PSScriptRoot 'Campus.Runner.exe'
$libraryPath = Join-Path $PSScriptRoot 'Campus.Http.dll'
foreach ($path in @($runnerPath, $libraryPath)) {
    if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path -Force }
}
Add-Type -Path (Join-Path $PSScriptRoot 'Campus.Runner.cs') -OutputAssembly $runnerPath -OutputType WindowsApplication
$source = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'Campus.Core.psm1') -Raw
$match = [regex]::Match($source, '(?s)-TypeDefinition @''\r?\n(.*?)\r?\n''@')
if (-not $match.Success) { throw 'HTTP helper source was not found.' }
Add-Type -TypeDefinition $match.Groups[1].Value -OutputAssembly $libraryPath -OutputType Library
Write-Output 'Built windowless runner and precompiled HTTP helper.'
