<#
.SYNOPSIS
    One-click MSIX installer for AI Chat (QuickAsk) PowerToys Command Palette extension.
.DESCRIPTION
    1. Auto-detects CPU architecture (x64 / ARM64) and locates the matching .msix package.
    2. Cleans up any legacy unpackaged COM CLSID registry entry that would shadow MSIX activation.
    3. If the MSIX is self-signed and its certificate is not yet trusted, requests UAC elevation
       ONLY to trust the bundled public .cer certificate in LocalMachine\TrustedPeople & Root.
    4. Installs the MSIX for the current Windows user via Add-AppxPackage so PowerToys Command
       Palette immediately discovers it via AppExtensionCatalog("com.microsoft.commandpalette").
#>

param(
    [string]$MsixPath = "",
    [string]$CertPath = "",
    [switch]$SkipCertInstall
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$clsid = "{2e000230-1d0d-4623-afde-c2aafade4d6c}"

function Get-TargetArch {
    $arch = [Environment]::GetEnvironmentVariable("PROCESSOR_ARCHITECTURE")
    $wowArch = [Environment]::GetEnvironmentVariable("PROCESSOR_ARCHITEW6432")
    if (-not [string]::IsNullOrWhiteSpace($wowArch)) {
        $arch = $wowArch
    }
    switch -Regex ($arch) {
        "ARM64" { return "arm64" }
        default { return "x64" }
    }
}

function Test-IsAdministrator {
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = New-Object Security.Principal.WindowsPrincipal($identity)
    return $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

# 1. Locate .msix package
if ([string]::IsNullOrWhiteSpace($MsixPath)) {
    $arch = Get-TargetArch
    $candidate = Get-ChildItem -Path $scriptDir -Filter "ExtensionQuickAsk-*-$arch.msix" -ErrorAction SilentlyContinue |
        Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if (-not $candidate) {
        $candidate = Get-ChildItem -Path $scriptDir -Filter "*.msix" -ErrorAction SilentlyContinue |
            Sort-Object LastWriteTime -Descending | Select-Object -First 1
    }
    if (-not $candidate) {
        throw "No .msix package found in $scriptDir. Please place Install-ExtensionQuickAsk.ps1 in the same folder as the downloaded .msix file."
    }
    $MsixPath = $candidate.FullName
}

if (-not (Test-Path $MsixPath)) {
    throw "MSIX file not found: $MsixPath"
}

Write-Host "Installing AI Chat (QuickAsk) MSIX package:" -ForegroundColor Cyan
Write-Host "  Package: $MsixPath"

# 2. Clean up any legacy unpackaged Inno Setup installation & COM registry entry so it does not shadow MSIX PackagedCOM
$legacyUninstaller = Join-Path $env:LOCALAPPDATA "Programs\ExtensionQuickAsk\unins000.exe"
if (Test-Path $legacyUninstaller) {
    Write-Host "Removing legacy unpackaged EXE installation ($legacyUninstaller)..." -ForegroundColor Yellow
    Get-Process -Name "ExtensionQuickAsk" -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    Start-Process -FilePath $legacyUninstaller -ArgumentList "/VERYSILENT", "/NORESTART" -Wait -ErrorAction SilentlyContinue
}
$legacyClsidPath = "HKCU:\SOFTWARE\Classes\CLSID\$clsid"
if (Test-Path $legacyClsidPath) {
    Write-Host "Removing legacy unpackaged COM registry entry ($legacyClsidPath)..." -ForegroundColor Yellow
    Remove-Item -Path $legacyClsidPath -Recurse -Force -ErrorAction SilentlyContinue
}

# 3. Verify signature trust & trust bundled .cer if needed
$sig = Get-AuthenticodeSignature -FilePath $MsixPath
if (-not $SkipCertInstall -and $sig.Status -ne [System.Management.Automation.SignatureStatus]::Valid) {
    if ([string]::IsNullOrWhiteSpace($CertPath)) {
        $defaultCer = Join-Path (Split-Path -Parent $MsixPath) "ExtensionQuickAsk.cer"
        if (Test-Path $defaultCer) {
            $CertPath = $defaultCer
        }
    }

    $tempCer = $null
    if ([string]::IsNullOrWhiteSpace($CertPath) -and $sig.SignerCertificate) {
        $tempCer = Join-Path $env:TEMP "ExtensionQuickAsk_Signer.cer"
        Export-Certificate -Cert $sig.SignerCertificate -FilePath $tempCer -Force | Out-Null
        $CertPath = $tempCer
    }

    if (-not [string]::IsNullOrWhiteSpace($CertPath) -and (Test-Path $CertPath)) {
        $certObj = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2($CertPath)
        $thumb = $certObj.Thumbprint
        $certObj.Dispose()

        $alreadyTrusted = (Test-Path "Cert:\LocalMachine\Root\$thumb") -and (Test-Path "Cert:\LocalMachine\TrustedPeople\$thumb")
        if (-not $alreadyTrusted) {
            Write-Host "The MSIX package is self-signed. Trusting signing certificate ($thumb) in LocalMachine\Root & TrustedPeople..." -ForegroundColor Yellow

            if (Test-IsAdministrator) {
                Import-Certificate -FilePath $CertPath -CertStoreLocation "Cert:\LocalMachine\Root" | Out-Null
                Import-Certificate -FilePath $CertPath -CertStoreLocation "Cert:\LocalMachine\TrustedPeople" | Out-Null
            } else {
                $escapedCertPath = $CertPath -replace "'", "''"
                $importScript = @"
`$ErrorActionPreference = 'Stop'
Import-Certificate -FilePath '$escapedCertPath' -CertStoreLocation 'Cert:\LocalMachine\Root' | Out-Null
Import-Certificate -FilePath '$escapedCertPath' -CertStoreLocation 'Cert:\LocalMachine\TrustedPeople' | Out-Null
"@
                $encodedCmd = [Convert]::ToBase64String([System.Text.Encoding]::Unicode.GetBytes($importScript))
                Write-Host "Requesting administrator approval (UAC) to trust the signing certificate..." -ForegroundColor Yellow
                $elevated = Start-Process -FilePath "powershell.exe" `
                    -ArgumentList "-NoProfile -ExecutionPolicy Bypass -EncodedCommand $encodedCmd" `
                    -Verb RunAs -Wait -PassThru
                if ($elevated.ExitCode -ne 0) {
                    throw "Failed to import signing certificate (exit code $($elevated.ExitCode))."
                }
            }
            Write-Host "Certificate trusted successfully." -ForegroundColor Green
        }
    } else {
        throw "MSIX signature status is '$($sig.Status)' and no .cer certificate was found to trust."
    }

    if ($tempCer -and (Test-Path $tempCer)) {
        Remove-Item -Path $tempCer -Force -ErrorAction SilentlyContinue
    }
}

# 4. Stop any running ExtensionQuickAsk process and remove dev-mode / legacy identity packages if present
Add-Type -AssemblyName System.IO.Compression.FileSystem
$packageIdentityName = "Springhui.AIChatQuickAsk"
try {
    $zip = [System.IO.Compression.ZipFile]::OpenRead($MsixPath)
    try {
        $manifestEntry = $zip.GetEntry("AppxManifest.xml")
        if ($manifestEntry) {
            $reader = New-Object System.IO.StreamReader($manifestEntry.Open())
            try {
                [xml]$pkgXml = $reader.ReadToEnd()
                if ($pkgXml.Package.Identity.Name) {
                    $packageIdentityName = $pkgXml.Package.Identity.Name
                }
            } finally {
                $reader.Dispose()
            }
        }
    } finally {
        $zip.Dispose()
    }
} catch {
    # Fall back to default Store identity name
}

Get-Process -Name "ExtensionQuickAsk" -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
foreach ($pkgName in @($packageIdentityName, "ExtensionQuickAsk") | Select-Object -Unique) {
    $existingDev = @(Get-AppxPackage -Name $pkgName -ErrorAction SilentlyContinue | Where-Object { $_.IsDevelopmentMode })
    foreach ($devPkg in $existingDev) {
        Write-Host "Removing existing development-mode package ($($devPkg.PackageFullName))..." -ForegroundColor Yellow
        Remove-AppxPackage -Package $devPkg.PackageFullName
    }
}

# Remove pre-Store legacy package identity if switching to the Store identity
if ($packageIdentityName -ne "ExtensionQuickAsk") {
    $legacyPkg = @(Get-AppxPackage -Name "ExtensionQuickAsk" -ErrorAction SilentlyContinue)
    foreach ($oldPkg in $legacyPkg) {
        Write-Host "Removing legacy pre-Store package ($($oldPkg.PackageFullName))..." -ForegroundColor Yellow
        Remove-AppxPackage -Package $oldPkg.PackageFullName
    }
}

# 5. Install MSIX for the current user
Write-Host "Registering MSIX package for current user..." -ForegroundColor Yellow
Add-AppxPackage -Path $MsixPath -ForceUpdateFromAnyVersion

$installed = Get-AppxPackage -Name $packageIdentityName | Select-Object -First 1
if ($installed) {
    Write-Host "`nInstallation succeeded!" -ForegroundColor Green
    Write-Host "  Package: $($installed.PackageFullName)"
    Write-Host "  Next step: Open PowerToys Command Palette and run 'Reload' (Reload Command Palette extensions)." -ForegroundColor Cyan
} else {
    throw "Add-AppxPackage completed, but package '$packageIdentityName' was not found."
}
