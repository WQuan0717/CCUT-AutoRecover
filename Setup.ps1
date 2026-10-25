[CmdletBinding()]
param([switch]$Uninstall,[switch]$SettingsOnly,[switch]$ValidateOnly,[string]$UiSnapshot)
& (Join-Path $PSScriptRoot 'Campus.Setup.ps1') @PSBoundParameters