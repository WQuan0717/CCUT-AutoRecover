$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$output = Join-Path $PSScriptRoot 'Campus.Controller.exe'
$icon=Join-Path $PSScriptRoot 'assets\campus.ico'
& $compiler /nologo /codepage:65001 /target:winexe ('/win32icon:'+$icon) /optimize+ /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Web.Extensions.dll /out:$output (Join-Path $PSScriptRoot 'Campus.Art.cs') (Join-Path $PSScriptRoot 'Campus.Visuals.cs') (Join-Path $PSScriptRoot 'Campus.Policy.cs') (Join-Path $PSScriptRoot 'Campus.Configuration.cs') (Join-Path $PSScriptRoot 'Campus.Native.cs') (Join-Path $PSScriptRoot 'Campus.Controller.cs')
if ($LASTEXITCODE -ne 0) { throw 'Controller build failed.' }
Write-Output 'Built event-driven recovery controller.'
