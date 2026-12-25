<#
.SYNOPSIS
    Builds and signs x64 and ARM64 MSIX packages for ExtensionQuickAsk (AI Chat / QuickAsk).
.DESCRIPTION
    Builds self-contained MSIX packages that declare the Windows AppExtension contract
    'com.microsoft.commandpalette' required for PowerToys Command Palette discovery.
    Supports signing with a provided PFX certificate (for trusted/commercial certs via CI secrets)
    or generating an automatic self-signed code-signing certificate (.cer exported alongside .msix).
#>

param(
    [string]$ExtensionName = "ExtensionQuickAsk",
    [string]$Configuration = "Release",
    [string]$Version = "0.5.0.0",
    [string[]]$Platforms = @("x64", "arm64"),
    [string]$CertPath = "",
    [string]$CertPassword = "",
    [string]$Publisher = "",
    [string]$TimestampUrl = "",
    [switch]$SkipSign,
    [switch]$SkipStoreBundle
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

function Normalize-MsixVersion([string]$raw) {
    $clean = $raw.Trim() -replace '^v', ''
    $parts = $clean.Split('.')
    if ($parts.Count -eq 3) {
        return "$clean.0"
    }
    if ($parts.Count -eq 4) {
        return $clean
    }
    throw "Invalid MSIX version format: '$raw' (expected Major.Minor.Build.Revision, e.g. 0.2.0.0)"
}

function Find-WindowsSdkTool([string]$ToolName) {
    $cmd = Get-Command $ToolName -ErrorAction SilentlyContinue
    if ($cmd) {
        return $cmd.Source
    }

    $candidates = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\$ToolName" -ErrorAction SilentlyContinue |
        Sort-Object FullName -Descending
    if ($candidates) {
        return $candidates[0].FullName
    }

    throw "$ToolName not found. Please install the Windows 10/11 SDK."
}

$NormalizedPlatforms = @(
    $Platforms |
        ForEach-Object { $_ -split ',' } |
        ForEach-Object { $_.Trim() } |
        Where-Object { -not [string]::IsNullOrWhiteSpace($_) }
)
if ($NormalizedPlatforms.Count -eq 0) {
    throw "At least one target platform must be specified (x64, arm64)."
}

$NormalizedVersion = Normalize-MsixVersion $Version
$ProjectDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$ProjectFile = Join-Path $ProjectDir "$ExtensionName.csproj"
$ManifestFile = Join-Path $ProjectDir "Package.appxmanifest"
$InstallerScriptSource = Join-Path $ProjectDir "Install-ExtensionQuickAsk.ps1"
$OutputDir = Join-Path $ProjectDir "bin\$Configuration\msix"
$StagingRoot = Join-Path $ProjectDir "bin\$Configuration\msix-staging"

if (-not (Test-Path $ProjectFile)) {
    throw "Project file not found: $ProjectFile"
}
if (-not (Test-Path $ManifestFile)) {
    throw "Manifest file not found: $ManifestFile"
}

# Read current identity & publisher from Package.appxmanifest
$originalManifestRaw = [System.IO.File]::ReadAllText($ManifestFile, [System.Text.Encoding]::UTF8)
[xml]$manifestXml = $originalManifestRaw
$manifestIdentityName = $manifestXml.Package.Identity.Name
$manifestPublisher = $manifestXml.Package.Identity.Publisher

# If a custom PFX is supplied and Publisher wasn't explicitly set, match the certificate's Subject
$effectivePublisher = if (-not [string]::IsNullOrWhiteSpace($Publisher)) { $Publisher.Trim() } else { $manifestPublisher }
if (-not $SkipSign -and -not [string]::IsNullOrWhiteSpace($CertPath)) {
    if (-not (Test-Path $CertPath)) {
        throw "Certificate file not found: $CertPath"
    }
    if ([string]::IsNullOrWhiteSpace($Publisher)) {
        $certFlags = [System.Security.Cryptography.X509Certificates.X509KeyStorageFlags]::Exportable
        $pfxCert = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2($CertPath, $CertPassword, $certFlags)
        try {
            $effectivePublisher = $pfxCert.Subject
        } finally {
            $pfxCert.Dispose()
        }
    }
}

Write-Host "Building $ExtensionName MSIX packages..." -ForegroundColor Green
Write-Host "Identity:      $manifestIdentityName" -ForegroundColor Yellow
Write-Host "Version:       $NormalizedVersion" -ForegroundColor Yellow
Write-Host "Publisher:     $effectivePublisher" -ForegroundColor Yellow
Write-Host "Configuration: $Configuration" -ForegroundColor Yellow
Write-Host "Platforms:     $($NormalizedPlatforms -join ', ')" -ForegroundColor Yellow
Write-Host "Signing:       $(if ($SkipSign) { 'Skipped (-SkipSign)' } elseif ($CertPath) { "PFX ($CertPath)" } else { 'Auto Self-Signed (.cer exported)' })" -ForegroundColor Yellow

if (Test-Path $OutputDir) {
    Remove-Item -Path $OutputDir -Recurse -Force
}
if (Test-Path $StagingRoot) {
    Remove-Item -Path $StagingRoot -Recurse -Force
}
New-Item -ItemType Directory -Path $OutputDir -Force | Out-Null

$tempCert = $null
$builtMsixFiles = @()

try {
    # Temporarily sync Package.appxmanifest Identity Version & Publisher if needed
    $updatedManifestRaw = $originalManifestRaw
    $updatedManifestRaw = [System.Text.RegularExpressions.Regex]::Replace(
        $updatedManifestRaw,
        '(<Identity\b[^>]*\bVersion=")[^"]*(")',
        ('${1}' + $NormalizedVersion + '${2}'))
    $updatedManifestRaw = [System.Text.RegularExpressions.Regex]::Replace(
        $updatedManifestRaw,
        '(<Identity\b[^>]*\bPublisher=")[^"]*(")',
        ('${1}' + $effectivePublisher + '${2}'))

    if ($updatedManifestRaw -ne $originalManifestRaw) {
        [System.IO.File]::WriteAllText($ManifestFile, $updatedManifestRaw, (New-Object System.Text.UTF8Encoding($false)))
    }

    foreach ($rawPlatform in $NormalizedPlatforms) {
        $platformLower = $rawPlatform.ToLowerInvariant()
        switch ($platformLower) {
            "x64"   { $msbuildPlatform = "x64" }
            "arm64" { $msbuildPlatform = "ARM64" }
            default { throw "Unsupported platform '$rawPlatform'. Supported values: x64, arm64." }
        }

        $archStageDir = Join-Path $StagingRoot $platformLower
        New-Item -ItemType Directory -Path $archStageDir -Force | Out-Null

        Write-Host "`n=== Building MSIX for $platformLower (Platform=$msbuildPlatform) ===" -ForegroundColor Cyan
        & dotnet build $ProjectFile `
            --configuration $Configuration `
            -p:Platform=$msbuildPlatform `
            -p:GenerateAppxPackageOnBuild=true `
            -p:AppxPackageSigningEnabled=false `
            -p:UapAppxPackageBuildMode=SideloadOnly `
            -p:AppxBundle=Never `
            -p:AppxSymbolPackageEnabled=false `
            -p:Version=$NormalizedVersion `
            -p:AppxPackageVersion=$NormalizedVersion `
            -p:AssemblyVersion=$NormalizedVersion `
            -p:FileVersion=$NormalizedVersion `
            -p:AppxPackageDir="$archStageDir\"

        if ($LASTEXITCODE -ne 0) {
            throw "dotnet build MSIX failed for $platformLower with exit code $LASTEXITCODE"
        }

        $msixFound = Get-ChildItem -Path $archStageDir -Recurse -Filter "*.msix" | Select-Object -First 1
        if (-not $msixFound) {
            throw "No .msix file produced under $archStageDir"
        }

        $destMsix = Join-Path $OutputDir "$ExtensionName-$NormalizedVersion-$platformLower.msix"
        Copy-Item -Path $msixFound.FullName -Destination $destMsix -Force

        # Verify critical payload inside MSIX archive
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        $zip = [System.IO.Compression.ZipFile]::OpenRead($destMsix)
        try {
            $entryNames = @($zip.Entries | ForEach-Object { $_.FullName })
            $requiredEntries = @(
                "AppxManifest.xml",
                "resources.pri",
                "$ExtensionName.exe",
                "coreclr.dll",
                "e_sqlite3.dll",
                "Assets/Mermaid/mermaid.min.js",
                "Assets/Icons/ai-chat-dark.svg"
            )
            foreach ($req in $requiredEntries) {
                if ($entryNames -notcontains $req) {
                    throw "Required payload entry '$req' is missing from $destMsix"
                }
            }
        } finally {
            $zip.Dispose()
        }

        $builtMsixFiles += $destMsix
        $sizeMB = [math]::Round((Get-Item $destMsix).Length / 1MB, 2)
        Write-Host "Built MSIX: $(Split-Path -Leaf $destMsix) ($sizeMB MB)" -ForegroundColor Green
    }

    # Build unsigned multi-architecture .msixbundle for Microsoft Store submission before sideload signing
    if (-not $SkipStoreBundle -and $builtMsixFiles.Count -ge 1) {
        $makeAppx = Find-WindowsSdkTool "makeappx.exe"
        $bundleStageDir = Join-Path $StagingRoot "bundle-input"
        New-Item -ItemType Directory -Path $bundleStageDir -Force | Out-Null

        foreach ($msixFile in $builtMsixFiles) {
            Copy-Item -Path $msixFile -Destination (Join-Path $bundleStageDir (Split-Path -Leaf $msixFile)) -Force
        }

        $storeBundleName = "$manifestIdentityName-$NormalizedVersion-Store.msixbundle"
        $storeBundlePath = Join-Path $OutputDir $storeBundleName
        Write-Host "`n=== Creating Microsoft Store MSIX Bundle ($storeBundleName) ===" -ForegroundColor Cyan

        if ($NormalizedVersion.Split('.')[3] -ne "0") {
            Write-Warning "Microsoft Store reserves the 4th version segment (must be 0, e.g. 0.2.1.0); current version is $NormalizedVersion."
        }

        & $makeAppx bundle /v /bv $NormalizedVersion /d $bundleStageDir /p $storeBundlePath /o
        if ($LASTEXITCODE -ne 0) {
            throw "makeappx.exe bundle failed with exit code $LASTEXITCODE"
        }

        $bundleSizeMB = [math]::Round((Get-Item $storeBundlePath).Length / 1MB, 2)
        Write-Host "Created Store bundle: $storeBundleName ($bundleSizeMB MB, unsigned for Partner Center upload)" -ForegroundColor Green
    }

    if (-not $SkipSign) {
        $signTool = Find-WindowsSdkTool "signtool.exe"
        Write-Host "`n=== Signing MSIX packages ===" -ForegroundColor Cyan
        $cerPath = Join-Path $OutputDir "$ExtensionName.cer"

        if (-not [string]::IsNullOrWhiteSpace($CertPath)) {
            $certFlags = [System.Security.Cryptography.X509Certificates.X509KeyStorageFlags]::Exportable
            $pfxCert = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2($CertPath, $CertPassword, $certFlags)
            try {
                [System.IO.File]::WriteAllBytes($cerPath, $pfxCert.Export([System.Security.Cryptography.X509Certificates.X509ContentType]::Cert))
            } finally {
                $pfxCert.Dispose()
            }

            foreach ($msixFile in $builtMsixFiles) {
                $signArgs = @("sign", "/fd", "SHA256", "/f", $CertPath)
                if (-not [string]::IsNullOrEmpty($CertPassword)) {
                    $signArgs += @("/p", $CertPassword)
                }
                if (-not [string]::IsNullOrWhiteSpace($TimestampUrl)) {
                    $signArgs += @("/tr", $TimestampUrl, "/td", "SHA256")
                }
                $signArgs += $msixFile

                & $signTool @signArgs
                if ($LASTEXITCODE -ne 0) {
                    throw "signtool failed for $msixFile with exit code $LASTEXITCODE"
                }
            }
        } else {
            Write-Host "Generating self-signed code-signing certificate for '$effectivePublisher'..." -ForegroundColor Yellow
            $tempCert = New-SelfSignedCertificate `
                -Type Custom `
                -Subject $effectivePublisher `
                -KeyUsage DigitalSignature `
                -FriendlyName "$ExtensionName Self-Signed Code Signing" `
                -CertStoreLocation "Cert:\CurrentUser\My" `
                -TextExtension @("2.5.29.37={text}1.3.6.1.5.5.7.3.3", "2.5.29.19={text}") `
                -NotAfter (Get-Date).AddYears(3)

            Export-Certificate -Cert $tempCert -FilePath $cerPath -Force | Out-Null
            Write-Host "Exported public certificate: $cerPath" -ForegroundColor Green

            foreach ($msixFile in $builtMsixFiles) {
                & $signTool sign /fd SHA256 /sha1 $tempCert.Thumbprint $msixFile
                if ($LASTEXITCODE -ne 0) {
                    throw "signtool failed for $msixFile with exit code $LASTEXITCODE"
                }
            }
        }
    }

    if (Test-Path $InstallerScriptSource) {
        Copy-Item -Path $InstallerScriptSource -Destination (Join-Path $OutputDir "Install-ExtensionQuickAsk.ps1") -Force
    }

    # Generate SHA256SUMS.txt for GitHub Release sideload assets
    $hashTargets = Get-ChildItem -Path $OutputDir -File | Where-Object { $_.Name -ne "SHA256SUMS.txt" -and $_.Name -notlike "*-Store.msixbundle" } | Sort-Object Name
    $hashLines = foreach ($f in $hashTargets) {
        $hash = (Get-FileHash -Path $f.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
        "$hash  $($f.Name)"
    }
    [System.IO.File]::WriteAllLines(
        (Join-Path $OutputDir "SHA256SUMS.txt"),
        [string[]]$hashLines,
        (New-Object System.Text.UTF8Encoding($false))
    )

    Write-Host "`nMSIX build completed! Outputs in ${OutputDir}:" -ForegroundColor Green
    Get-ChildItem -Path $OutputDir -File | Sort-Object Name | ForEach-Object {
        $sz = [math]::Round($_.Length / 1MB, 2)
        Write-Host "  - $($_.Name) ($sz MB)"
    }
} finally {
    # Always restore Package.appxmanifest and remove temporary self-signed private key
    if ([System.IO.File]::ReadAllText($ManifestFile, [System.Text.Encoding]::UTF8) -ne $originalManifestRaw) {
        [System.IO.File]::WriteAllText($ManifestFile, $originalManifestRaw, (New-Object System.Text.UTF8Encoding($false)))
    }
    if ($tempCert -and (Test-Path "Cert:\CurrentUser\My\$($tempCert.Thumbprint)")) {
        Remove-Item "Cert:\CurrentUser\My\$($tempCert.Thumbprint)" -Force -ErrorAction SilentlyContinue
    }
    if (Test-Path $StagingRoot) {
        Remove-Item -Path $StagingRoot -Recurse -Force -ErrorAction SilentlyContinue
    }
}
