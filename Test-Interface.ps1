$ErrorActionPreference='Stop'
$compiler=Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$dist=Join-Path $PSScriptRoot 'dist'
$null=New-Item -ItemType Directory -Path $dist -Force
$exe=Join-Path $dist 'InterfaceTests.exe'
$automation=if($PSVersionTable.PSEdition -eq 'Core'){
    powershell.exe -NoProfile -Command '[System.Management.Automation.PowerShell].Assembly.Location'
}else{[System.Management.Automation.PowerShell].Assembly.Location}
& $compiler /nologo ('/r:'+$automation) /r:System.Management.dll /r:System.Web.Extensions.dll /codepage:65001 /r:System.Drawing.dll /r:System.Windows.Forms.dll ('/out:'+$exe) (Join-Path $PSScriptRoot 'Campus.Art.cs') (Join-Path $PSScriptRoot 'Campus.Visuals.cs') (Join-Path $PSScriptRoot 'Campus.Configuration.cs') (Join-Path $PSScriptRoot 'Campus.Editor.cs') (Join-Path $PSScriptRoot 'Campus.InterfaceTests.cs')
if($LASTEXITCODE){throw 'Interface test compilation failed.'}
& $exe (Join-Path $dist 'preview')
if($LASTEXITCODE){throw 'Standard interface test failed.'}
& $exe (Join-Path $dist 'preview-native') native
if($LASTEXITCODE){throw 'Native-DPI interface test failed.'}
