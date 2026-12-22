<#
.SYNOPSIS
    Builds LAN Transfer Buddy into easy-to-share downloads in .\release.

.DESCRIPTION
    1. Runs the loopback test suite (unless -SkipTests).
    2. Publishes a self-contained single-file LanTransfer.exe (no .NET needed on
       the target PC) and copies it to .\release\LanTransfer.exe.
    3. Zips the portable exe.
    4. Publishes the self-contained Linux CLI to .\release\ltb-linux-x64 and
       .\release\ltb-linux-x64.tar.gz (cross-published from Windows).
    5. If Inno Setup 6 (ISCC.exe) is installed, also compiles
       .\release\LanTransferBuddy-Setup.exe. Pass -Installer to make a missing
       Inno Setup installation an error instead of a skipped step.

.EXAMPLE
    .\build-release.ps1
    .\build-release.ps1 -SkipTests
    .\build-release.ps1 -Installer
#>
[CmdletBinding()]
param(
    [switch]$SkipTests,
    [switch]$Installer
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
Push-Location $root

try {
    $csproj = Join-Path $root 'src\lan-transfer-source\LanTransfer.csproj'
    $projectXml = Get-Content $csproj -Raw
    $version = [regex]::Match($projectXml, '<Version>([^<]+)</Version>').Groups[1].Value
    if (-not $version) { throw 'Could not read <Version> from LanTransfer.csproj.' }

    $releaseDir = Join-Path $root 'release'
    $publishDir = Join-Path $releaseDir 'publish'
    if (Test-Path $publishDir) { Remove-Item $publishDir -Recurse -Force }
    New-Item -ItemType Directory -Force -Path $publishDir | Out-Null

    if (-not $SkipTests) {
        Write-Host '==> Running core loopback tests' -ForegroundColor Cyan
        & dotnet run --project (Join-Path $root 'tests\LanTransfer.Tests\LanTransfer.Tests.csproj') -c Release
        if ($LASTEXITCODE -ne 0) { throw 'Core tests failed.' }
    }

    Write-Host "==> Publishing self-contained single-file app (win-x64, v$version)" -ForegroundColor Cyan
    & dotnet publish $csproj -c Release -r win-x64 -o $publishDir
    if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed.' }

    $builtExe = Join-Path $publishDir 'LanTransfer.exe'
    if (-not (Test-Path $builtExe)) { throw 'dotnet publish did not produce LanTransfer.exe.' }

    $portableExe = Join-Path $releaseDir 'LanTransfer.exe'
    Copy-Item $builtExe $portableExe -Force

    $zipPath = Join-Path $releaseDir 'LanTransferBuddy-portable-win-x64.zip'
    if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
    Compress-Archive -Path $portableExe -DestinationPath $zipPath -CompressionLevel Optimal

    Write-Host "==> Publishing self-contained single-file Linux CLI (linux-x64, v$version)" -ForegroundColor Cyan
    $linuxPublishDir = Join-Path $releaseDir 'publish-linux'
    if (Test-Path $linuxPublishDir) { Remove-Item $linuxPublishDir -Recurse -Force }
    & dotnet publish (Join-Path $root 'src\LanTransfer.Cli\LanTransfer.Cli.csproj') -c Release -r linux-x64 -o $linuxPublishDir
    if ($LASTEXITCODE -ne 0) { throw 'dotnet publish (Linux CLI) failed.' }
    $builtLtb = Join-Path $linuxPublishDir 'ltb'
    if (-not (Test-Path $builtLtb)) { throw 'dotnet publish did not produce the Linux ltb binary.' }
    $linuxBinary = Join-Path $releaseDir 'ltb-linux-x64'
    Copy-Item $builtLtb $linuxBinary -Force

    $linuxTar = Join-Path $releaseDir 'ltb-linux-x64.tar.gz'
    if (Test-Path $linuxTar) { Remove-Item $linuxTar -Force }
    $linuxPkgDir = Join-Path $releaseDir 'linux-cli-pkg'
    if (Test-Path $linuxPkgDir) { Remove-Item $linuxPkgDir -Recurse -Force }
    New-Item -ItemType Directory -Force -Path $linuxPkgDir | Out-Null
    Copy-Item $builtLtb (Join-Path $linuxPkgDir 'ltb') -Force
    & tar -czf $linuxTar -C $linuxPkgDir ltb
    if ($LASTEXITCODE -ne 0) { throw 'Creating ltb-linux-x64.tar.gz failed.' }
    Remove-Item $linuxPkgDir -Recurse -Force

    $setupPath = Join-Path $releaseDir 'LanTransferBuddy-Setup.exe'
    if (Test-Path $setupPath) { Remove-Item $setupPath -Force }

    $iscc = @(
        (Get-Command ISCC.exe -ErrorAction SilentlyContinue | ForEach-Object { $_.Source }),
        (Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe'),
        (Join-Path $env:ProgramFiles 'Inno Setup 6\ISCC.exe')
    ) | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1

    if ($iscc) {
        Write-Host '==> Building installer with Inno Setup 6' -ForegroundColor Cyan
        & $iscc (Join-Path $root 'installer\LanTransferBuddy.iss') "/DAppVersion=$version"
        if ($LASTEXITCODE -ne 0) { throw 'Inno Setup failed.' }
        if (-not (Test-Path $setupPath)) { throw 'Inno Setup finished but LanTransferBuddy-Setup.exe was not created.' }
    } elseif ($Installer) {
        throw 'Inno Setup 6 (ISCC.exe) was not found. Install it from https://jrsoftware.org/isdl.php and run this script again.'
    } else {
        Write-Host '==> Skipping installer: Inno Setup 6 is not installed. Get it at https://jrsoftware.org/isdl.php and re-run (or use the portable exe).' -ForegroundColor Yellow
    }

    Write-Host ''
    Write-Host 'Done. Files in .\release:' -ForegroundColor Green
    Get-ChildItem $releaseDir -File | Sort-Object Name | ForEach-Object {
        '  {0,-40} {1,7:N1} MB' -f $_.Name, ($_.Length / 1MB)
    }
} finally {
    Pop-Location
}
