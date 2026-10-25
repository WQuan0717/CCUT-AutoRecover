$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$output = Join-Path $PSScriptRoot 'Campus.Scenarios.exe'
& $compiler /nologo /target:exe /out:$output (Join-Path $PSScriptRoot 'Campus.Policy.cs') (Join-Path $PSScriptRoot 'Campus.Configuration.cs') (Join-Path $PSScriptRoot 'Campus.Scenarios.cs')
if ($LASTEXITCODE -ne 0) { throw 'Scenario compilation failed.' }
& $output
if ($LASTEXITCODE -ne 0) { throw 'Recovery scenario test failed.' }
