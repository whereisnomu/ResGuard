param(
    [string]$Msix = "artifacts\msix\ResGuard.msix",
    [string]$Certificate = "artifacts\signing\resguard-dev.cer",
    [switch]$Uninstall
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot

function Test-Administrator {
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = New-Object Security.Principal.WindowsPrincipal($identity)
    return $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

function Resolve-RepoPath([string]$path) {
    if (Test-Path $path) {
        return (Resolve-Path $path).Path
    }

    $fromRoot = Join-Path $root $path
    if (Test-Path $fromRoot) {
        return (Resolve-Path $fromRoot).Path
    }

    throw "Path not found: $path"
}

if (-not (Test-Administrator)) {
    throw "Run this script in an elevated PowerShell (Run as administrator): trusting the certificate in LocalMachine requires elevation."
}

if ($Uninstall) {
    $installed = Get-AppxPackage -Name whereisnomu.ResGuard
    if ($installed) {
        Remove-AppxPackage -Package $installed.PackageFullName
        Write-Host "Removed: $($installed.PackageFullName)"
    } else {
        Write-Host "ResGuard is not installed."
    }
    return
}

$msixPath = Resolve-RepoPath $Msix
$certificatePath = Resolve-RepoPath $Certificate

Import-Certificate -FilePath $certificatePath -CertStoreLocation Cert:\LocalMachine\TrustedPeople | Out-Null
Write-Host "Certificate trusted: $certificatePath"

Add-AppxPackage -Path $msixPath
$package = Get-AppxPackage -Name whereisnomu.ResGuard
Write-Host "Installed : $($package.PackageFullName)"
Write-Host "Location  : $($package.InstallLocation)"
Write-Host "Launch    : explorer.exe shell:AppsFolder\$($package.PackageFamilyName)!ResGuard"
