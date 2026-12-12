#requires -Version 5.1
<#
.SYNOPSIS
    Prepares a Seniority Factory checkout for local development on Windows.

.DESCRIPTION
    Validates prerequisites, creates the local work directories, restores,
    builds, and tests the solution. The script is idempotent: it does not
    install software, overwrite configuration, or require API credentials.

.EXAMPLE
    pwsh -NoProfile -File .\scripts\bootstrap.ps1
#>
[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$ScriptDirectory = Split-Path -Parent $PSCommandPath
$RepositoryRoot = Split-Path -Parent $ScriptDirectory
$SolutionPath = Join-Path $RepositoryRoot 'Factory.sln'
$GlobalJsonPath = Join-Path $RepositoryRoot 'global.json'

function Write-Step {
    param([Parameter(Mandatory)][string]$Message)
    Write-Host "==> $Message" -ForegroundColor Cyan
}

function Write-Ok {
    param([Parameter(Mandatory)][string]$Message)
    Write-Host "    OK  $Message" -ForegroundColor Green
}

function Write-WarningMessage {
    param([Parameter(Mandatory)][string]$Message)
    Write-Host "    WARN $Message" -ForegroundColor Yellow
}

function Stop-Bootstrap {
    param(
        [Parameter(Mandatory)][string]$Message,
        [int]$ExitCode = 1
    )

    Write-Host ''
    Write-Host "ERROR $Message" -ForegroundColor Red
    exit $ExitCode
}

function Test-CommandAvailable {
    param([Parameter(Mandatory)][string]$Name)
    return $null -ne (Get-Command $Name -ErrorAction SilentlyContinue)
}

function Invoke-Checked {
    param(
        [Parameter(Mandatory)][string]$Description,
        [Parameter(Mandatory)][string]$FilePath,
        [string[]]$Arguments = @()
    )

    Write-Step $Description
    & $FilePath @Arguments
    $exitCode = $LASTEXITCODE
    if ($exitCode -ne 0) {
        Stop-Bootstrap "$Description failed (exit code $exitCode)." $exitCode
    }
}

try {
    Set-Location -LiteralPath $RepositoryRoot
} catch {
    Stop-Bootstrap "Could not change to the repository root: $RepositoryRoot"
}

Write-Host ''
Write-Host 'Seniority Factory bootstrap'
Write-Host "Repo: $RepositoryRoot"
Write-Host ''

if (-not (Test-Path -LiteralPath $SolutionPath -PathType Leaf)) {
    Stop-Bootstrap "Factory.sln was not found at $SolutionPath."
}

if (-not (Test-Path -LiteralPath $GlobalJsonPath -PathType Leaf)) {
    Stop-Bootstrap "global.json was not found at $GlobalJsonPath."
}

$FactoryCliPath = Join-Path $RepositoryRoot 'src/Factory.CLI'
if (-not (Test-Path -LiteralPath $FactoryCliPath -PathType Container)) {
    Stop-Bootstrap "src/Factory.CLI directory was not found at $FactoryCliPath."
}

Write-Step 'Checking required prerequisites'

if (-not (Test-CommandAvailable 'dotnet')) {
    Stop-Bootstrap 'The .NET SDK is required. Install the version declared in global.json, then open a new terminal.'
}

try {
    $globalConfiguration = Get-Content -LiteralPath $GlobalJsonPath -Raw | ConvertFrom-Json
    $requiredSdk = [string]$globalConfiguration.sdk.version
} catch {
    Stop-Bootstrap "Could not read sdk.version from global.json: $($_.Exception.Message)"
}

if ([string]::IsNullOrWhiteSpace($requiredSdk)) {
    Stop-Bootstrap 'global.json does not define sdk.version.'
}

# dotnet is invoked from the repository root, so its SDK resolver enforces the
# version and rollForward policy in global.json rather than relying on a custom
# version comparison here.
$selectedSdk = & dotnet --version
$sdkExitCode = $LASTEXITCODE
if ($sdkExitCode -ne 0) {
    Stop-Bootstrap "dotnet could not resolve the SDK requested by global.json ($requiredSdk). Run 'dotnet --list-sdks' and install a compatible SDK." $sdkExitCode
}
if ([string]::IsNullOrWhiteSpace($selectedSdk)) {
    Stop-Bootstrap "dotnet returned an empty SDK version while resolving global.json ($requiredSdk)."
}
$selectedSdk = ($selectedSdk | Select-Object -First 1).Trim()
Write-Ok ".NET SDK $selectedSdk selected for global.json ($requiredSdk)"

if (-not (Test-CommandAvailable 'git')) {
    Stop-Bootstrap "Git is required. Install Git and ensure 'git' is available on PATH."
}
$gitVersion = & git --version
if ($LASTEXITCODE -ne 0) {
    Stop-Bootstrap 'Git is present but could not be executed.' $LASTEXITCODE
}
Write-Ok (($gitVersion | Select-Object -First 1).Trim())

$opaAvailable = $false
if (Test-CommandAvailable 'opa') {
    $opaVersion = & opa version 2>$null
    if ($LASTEXITCODE -eq 0) {
        $opaAvailable = $true
        Write-Ok "Optional OPA available: $(($opaVersion | Select-Object -First 1).Trim())"
    } else {
        Write-WarningMessage 'Optional OPA was found but could not be run; policy tests will be skipped.'
    }
} else {
    Write-WarningMessage 'Optional OPA is not installed; local policy tests will be skipped. CI installs OPA.'
}

if (Test-CommandAvailable 'gh') {
    $ghVersion = & gh --version 2>$null
    if ($LASTEXITCODE -eq 0) {
        Write-Ok "Optional GitHub CLI available: $(($ghVersion | Select-Object -First 1).Trim())"
    } else {
        Write-WarningMessage 'Optional GitHub CLI was found but could not be run.'
    }
} else {
    Write-WarningMessage 'Optional GitHub CLI is not installed; it is not needed for local development.'
}

Write-Step 'Creating local working directories'
foreach ($relativePath in @('data', 'docs/factory')) {
    $directory = Join-Path $RepositoryRoot $relativePath
    if (-not (Test-Path -LiteralPath $directory -PathType Container)) {
        New-Item -ItemType Directory -Path $directory -Force | Out-Null
        Write-Ok "Created $relativePath/"
    } else {
        Write-Ok "$relativePath/ is ready"
    }
}

Invoke-Checked -Description 'Restoring NuGet packages' -FilePath 'dotnet' -Arguments @('restore', $SolutionPath)
Invoke-Checked -Description 'Building Factory.sln in Release' -FilePath 'dotnet' -Arguments @('build', $SolutionPath, '-c', 'Release', '--no-restore')
Invoke-Checked -Description 'Running .NET tests' -FilePath 'dotnet' -Arguments @('test', $SolutionPath, '-c', 'Release', '--no-build', '--no-restore')

$policyDirectory = Join-Path $RepositoryRoot 'policies'
if ($opaAvailable -and (Test-Path -LiteralPath $policyDirectory -PathType Container)) {
    Invoke-Checked -Description 'Running optional OPA policy tests' -FilePath 'opa' -Arguments @('test', $policyDirectory, '-v')
}

Write-Host ''
Write-Host 'Bootstrap completed successfully.' -ForegroundColor Green
Write-Host ''
Write-Host 'Next step (offline demo):'
Write-Host '  dotnet run --project src/Factory.CLI -c Release --no-build -- demo --offline'
Write-Host ''
Write-Host 'For the full operating guide, see docs/RUNBOOK.md.'
