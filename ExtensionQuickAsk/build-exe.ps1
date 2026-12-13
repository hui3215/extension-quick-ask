<#
.SYNOPSIS
    Builds unpackaged x64 and ARM64 EXE installers for ExtensionQuickAsk (AI Chat / QuickAsk).
.DESCRIPTION
    Publishes the Command Palette extension with -p:WindowsPackageType=None (Scheme A dual-mode)
    and compiles platform-specific Inno Setup installers suitable for GitHub Releases and WinGet.
#>

param(
    [string]$ExtensionName = "ExtensionQuickAsk",
    [string]$Configuration = "Release",
    [string]$Version = "0.2.0.0",
    [string[]]$Platforms = @("x64", "arm64"),
    [switch]$SkipInstaller
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

$ProjectDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$ProjectFile = Join-Path $ProjectDir "$ExtensionName.csproj"
$TemplateFile = Join-Path $ProjectDir "setup-template.iss"
$InstallerDir = Join-Path $ProjectDir "bin\$Configuration\installer"

if (-not (Test-Path $ProjectFile)) {
    throw "Project file not found: $ProjectFile"
}

if (-not (Test-Path $TemplateFile)) {
    throw "Inno Setup template not found: $TemplateFile"
}

Write-Host "Building $ExtensionName EXE installer..." -ForegroundColor Green
Write-Host "Version:       $Version" -ForegroundColor Yellow
Write-Host "Configuration: $Configuration" -ForegroundColor Yellow
Write-Host "Platforms:     $($Platforms -join ', ')" -ForegroundColor Yellow

# Clean previous installer outputs
if (Test-Path $InstallerDir) {
    Remove-Item -Path $InstallerDir -Recurse -Force
}

$InnoSetupPath = $null
if (-not $SkipInstaller) {
    $isccCmd = Get-Command "ISCC.exe" -ErrorAction SilentlyContinue
    if ($isccCmd) {
        $InnoSetupPath = $isccCmd.Source
    } elseif (Test-Path "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe") {
        $InnoSetupPath = "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe"
    } elseif (Test-Path "${env:ProgramFiles}\Inno Setup 6\ISCC.exe") {
        $InnoSetupPath = "${env:ProgramFiles}\Inno Setup 6\ISCC.exe"
    } else {
        throw "Inno Setup 6 (ISCC.exe) not found. Install Inno Setup 6 or run with -SkipInstaller to verify dotnet publish only."
    }
}

$setupTemplate = Get-Content -Path $TemplateFile -Raw -Encoding UTF8

foreach ($rawPlatform in $Platforms) {
    $platformLower = $rawPlatform.ToLowerInvariant()
    switch ($platformLower) {
        "x64" {
            $msbuildPlatform = "x64"
            $archDirective = "ArchitecturesAllowed=x64compatible`r`nArchitecturesInstallIn64BitMode=x64compatible"
        }
        "arm64" {
            $msbuildPlatform = "ARM64"
            $archDirective = "ArchitecturesAllowed=arm64`r`nArchitecturesInstallIn64BitMode=arm64"
        }
        default {
            throw "Unsupported platform '$rawPlatform'. Supported values: x64, arm64."
        }
    }

    $publishDir = Join-Path $ProjectDir "bin\$Configuration\win-$platformLower\publish"
    Write-Host "`n=== Building $platformLower (MSBuild Platform=$msbuildPlatform) ===" -ForegroundColor Cyan

    if (Test-Path $publishDir) {
        Remove-Item -Path $publishDir -Recurse -Force
    }

    Write-Host "Publishing unpackaged build for win-$platformLower..." -ForegroundColor Yellow
    & dotnet publish $ProjectFile `
        --configuration $Configuration `
        --runtime "win-$platformLower" `
        --self-contained true `
        -p:Platform=$msbuildPlatform `
        -p:WindowsPackageType=None `
        -p:Version=$Version `
        -p:AssemblyVersion=$Version `
        -p:FileVersion=$Version `
        --output $publishDir

    if ($LASTEXITCODE -ne 0) {
        throw "dotnet publish failed for win-$platformLower with exit code $LASTEXITCODE"
    }

    $exePath = Join-Path $publishDir "$ExtensionName.exe"
    $mermaidScript = Join-Path $publishDir "Assets\Mermaid\mermaid.min.js"
    $iconsDir = Join-Path $publishDir "Assets\Icons"

    if (-not (Test-Path $exePath)) {
        throw "Expected executable not found after publish: $exePath"
    }
    if (-not (Test-Path $mermaidScript)) {
        throw "Expected offline Mermaid asset not found after publish: $mermaidScript"
    }
    if (-not (Test-Path $iconsDir)) {
        throw "Expected Icons directory not found after publish: $iconsDir"
    }

    $fileCount = (Get-ChildItem -Path $publishDir -Recurse -File).Count
    Write-Host "Published $fileCount files to $publishDir" -ForegroundColor Green

    # Generate platform-specific Inno Setup script
    $setupScript = $setupTemplate
    $setupScript = $setupScript -replace '#define MyAppVersion ".*"', "#define MyAppVersion `"$Version`""
    $setupScript = $setupScript -replace 'OutputDir=bin\\Release\\installer', "OutputDir=bin\$Configuration\installer"
    $setupScript = $setupScript -replace 'OutputBaseFilename=\{#MyAppName\}-Setup-\{#MyAppVersion\}', "OutputBaseFilename={#MyAppName}-Setup-{#MyAppVersion}-$platformLower"
    $setupScript = $setupScript -replace 'Source: "bin\\Release\\win-x64\\publish\\\*"', "Source: `"bin\$Configuration\win-$platformLower\publish\*`""
    $setupScript = $setupScript -replace 'MinVersion=10\.0\.19041', "$archDirective`r`nMinVersion=10.0.19041"

    $platformIssPath = Join-Path $ProjectDir "setup-$platformLower.iss"
    [System.IO.File]::WriteAllText($platformIssPath, $setupScript, (New-Object System.Text.UTF8Encoding($false)))
    Write-Host "Generated Inno Setup script: $platformIssPath" -ForegroundColor Yellow

    if ($SkipInstaller) {
        Write-Host "Skipping ISCC compilation (-SkipInstaller specified)." -ForegroundColor Yellow
        continue
    }

    Write-Host "Compiling $platformLower installer with Inno Setup..." -ForegroundColor Yellow
    & $InnoSetupPath $platformIssPath
    if ($LASTEXITCODE -ne 0) {
        throw "Inno Setup compilation failed for $platformLower with exit code $LASTEXITCODE"
    }

    $expectedInstaller = Join-Path $InstallerDir "$ExtensionName-Setup-$Version-$platformLower.exe"
    if (-not (Test-Path $expectedInstaller)) {
        throw "Expected installer output not found: $expectedInstaller"
    }

    $installerInfo = Get-Item $expectedInstaller
    $sizeMB = [math]::Round($installerInfo.Length / 1MB, 2)
    Write-Host "Created $platformLower installer: $($installerInfo.Name) ($sizeMB MB)" -ForegroundColor Green
}

if (-not $SkipInstaller) {
    Write-Host "`nBuild completed successfully! Installers in ${InstallerDir}:" -ForegroundColor Green
    Get-ChildItem -Path $InstallerDir -Filter "*.exe" | ForEach-Object {
        Write-Host "  - $($_.Name) ($([math]::Round($_.Length / 1MB, 2)) MB)"
    }
} else {
    Write-Host "`nPublish verification completed successfully (-SkipInstaller)." -ForegroundColor Green
}
