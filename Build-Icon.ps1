$ErrorActionPreference='Stop'
$compiler=Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$dist=Join-Path $PSScriptRoot 'dist'
$null=New-Item -ItemType Directory -Path $dist -Force
$exe=Join-Path $dist 'BuildIcon.exe'
& $compiler /nologo /codepage:65001 /r:System.Drawing.dll ('/out:'+$exe) (Join-Path $PSScriptRoot 'Campus.Art.cs') (Join-Path $PSScriptRoot 'Build-Icon.cs')
if($LASTEXITCODE){throw 'Icon tool compilation failed.'}
& $exe (Join-Path $PSScriptRoot 'assets')
if($LASTEXITCODE){throw 'Icon generation failed.'}
Write-Output 'Built multi-resolution Windows icon and PNG preview.'
