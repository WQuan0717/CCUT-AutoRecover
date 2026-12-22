[CmdletBinding()]
param()
$ErrorActionPreference='Stop'
if($PSVersionTable.PSEdition -eq 'Core'){throw 'Build with Windows PowerShell 5.1.'}
$compiler=Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
# These sources contain Chinese text and must remain readable by PowerShell 5.1.
foreach($name in @('Campus.Setup.ps1','Campus.Install.psm1','Setup.ps1','Test-Package.ps1')){
    $path=Join-Path $PSScriptRoot $name
    $text=[IO.File]::ReadAllText($path,[Text.Encoding]::UTF8)
    [IO.File]::WriteAllText($path,$text,[Text.UTF8Encoding]::new($true))
}
& (Join-Path $PSScriptRoot 'Build-Runner.ps1')
& (Join-Path $PSScriptRoot 'Build-Controller.ps1')
$outputDirectory=Join-Path $PSScriptRoot 'dist'
$null=New-Item -ItemType Directory -Path $outputDirectory -Force
$stage=Join-Path $env:TEMP ('CCUT-PackageBuild-'+[guid]::NewGuid().ToString('N'))
$null=New-Item -ItemType Directory -Path $stage
try {
    # Explicit allowlist: never collect installed config, credentials, logs or diagnostics.
    $names=@('Campus.Core.psm1','Campus.Install.psm1','Campus.Setup.ps1','Campus.AutoLogin.ps1','Campus.Auth.ps1','Campus.Http.dll','Campus.Controller.exe','Campus.Runner.exe','Setup.ps1','Setup.cmd','Uninstall.cmd','Check.cmd','Retry.cmd','README.md')
    $entries=@()
    foreach($name in $names){
        $source=Join-Path $PSScriptRoot $name
        Copy-Item -LiteralPath $source -Destination (Join-Path $stage $name)
        $entries+=@{Name=$name;Sha256=(Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash.ToLowerInvariant()}
    }
    $manifest=@{Version='1.3.0';Files=$entries}
    $manifest | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $stage 'package-manifest.json') -Encoding UTF8
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip=Join-Path $stage 'payload.zip'
    $content=Join-Path $stage 'payload'
    $null=New-Item -ItemType Directory -Path $content
    foreach($name in @($names)+@('package-manifest.json')){Move-Item -LiteralPath (Join-Path $stage $name) -Destination (Join-Path $content $name)}
    [IO.Compression.ZipFile]::CreateFromDirectory($content,$zip,[IO.Compression.CompressionLevel]::Optimal,$false)
    $output=Join-Path $outputDirectory 'CCUT-AutoRecover-Setup-1.3.0.exe'
    $automation=[System.Management.Automation.PowerShell].Assembly.Location
    & $compiler /nologo /codepage:65001 ('/reference:'+$automation) /reference:System.Management.dll /reference:System.Drawing.dll /define:SETTINGS_ONLY /target:winexe ('/win32icon:'+(Join-Path $PSScriptRoot 'assets\campus.ico')) /platform:anycpu /optimize+ /reference:System.Windows.Forms.dll /reference:System.IO.Compression.dll /reference:System.IO.Compression.FileSystem.dll /reference:System.Web.Extensions.dll ('/resource:'+$zip+',Campus.Payload.zip') ('/out:'+$output) (Join-Path $PSScriptRoot 'Campus.Package.cs') (Join-Path $PSScriptRoot 'Campus.Editor.cs') (Join-Path $PSScriptRoot 'Campus.Art.cs') (Join-Path $PSScriptRoot 'Campus.Visuals.cs') (Join-Path $PSScriptRoot 'Campus.Configuration.cs')
    if($LASTEXITCODE -ne 0){throw 'Installer compilation failed'}
    Copy-Item -LiteralPath $output -Destination (Join-Path $PSScriptRoot 'Campus.Settings.exe') -Force
    Copy-Item -LiteralPath (Join-Path $content 'package-manifest.json') -Destination (Join-Path $PSScriptRoot 'package-manifest.json') -Force
    $digest=(Get-FileHash -LiteralPath $output -Algorithm SHA256).Hash.ToLowerInvariant()
    ($digest+'  '+[IO.Path]::GetFileName($output)) | Set-Content -LiteralPath ($output+'.sha256') -Encoding ASCII
    Write-Output ('Built installer: '+$output)
    Write-Output ('SHA256: '+$digest)
}finally{
    $resolved=[IO.Path]::GetFullPath($stage)
    $prefix=[IO.Path]::GetFullPath($env:TEMP).TrimEnd('\')+'\CCUT-PackageBuild-'
    if($resolved.StartsWith($prefix,[StringComparison]::OrdinalIgnoreCase)){Remove-Item -LiteralPath $resolved -Recurse -Force}
}
