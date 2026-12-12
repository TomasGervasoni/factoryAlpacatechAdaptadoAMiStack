#requires -Version 5.1
<#
.SYNOPSIS
    Bootstrap idempotente de Seniority Factory en Windows.

.DESCRIPTION
    Verifica .NET 11, restaura y compila la solución, crea los directorios de
    trabajo, inicializa la CLI y corre un smoke offline. No instala software,
    no modifica claves y no requiere conexión a APIs de modelos.

.PARAMETER SkipSmoke
    Omite `factory demo --reset`. Útil para CI o para no regenerar artefactos.

.EXAMPLE
    pwsh -NoProfile -File .\bootstrap.ps1

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File .\bootstrap.ps1 -SkipSmoke
#>
[CmdletBinding()]
param(
    [switch]$SkipSmoke
)

$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest

$RepoRoot = $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($RepoRoot)) {
    $RepoRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
}
Set-Location -LiteralPath $RepoRoot

function Write-Step {
    param([Parameter(Mandatory)][string]$Message)
    Write-Host "==> $Message" -ForegroundColor Cyan
}

function Write-Ok {
    param([Parameter(Mandatory)][string]$Message)
    Write-Host "    $Message" -ForegroundColor Green
}

function Write-Warn {
    param([Parameter(Mandatory)][string]$Message)
    Write-Host "    AVISO: $Message" -ForegroundColor Yellow
}

function Stop-Bootstrap {
    param([Parameter(Mandatory)][string]$Message)
    Write-Host ""
    Write-Host "ERROR: $Message" -ForegroundColor Red
    exit 1
}

Write-Host ""
Write-Host "Seniority Factory — bootstrap (Windows)" -ForegroundColor White
Write-Host "Repo: $RepoRoot"
Write-Host ""

if ($env:OS -ne "Windows_NT") {
    Write-Warn "Este script está pensado para Windows. En Linux/macOS usá ./bootstrap.sh."
}

if (-not (Test-Path -LiteralPath (Join-Path $RepoRoot "Factory.sln"))) {
    Stop-Bootstrap "No encuentro Factory.sln. Ejecutá el script desde la raíz del repo."
}

if (-not (Test-Path -LiteralPath (Join-Path $RepoRoot "global.json"))) {
    Write-Warn "No encuentro global.json; la versión del SDK no estará fijada por el repo."
}

# --- 1. Requisitos -----------------------------------------------------------

Write-Step "Verificando requisitos"

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    Write-Host ""
    Write-Host "No se encontró el comando 'dotnet'." -ForegroundColor Red
    Write-Host "Instalá el SDK de .NET 11 y volvé a abrir la terminal:"
    Write-Host "  https://dotnet.microsoft.com/download/dotnet/11.0"
    Write-Host ""
    Write-Host "En Windows también podés usar winget, revisando antes qué instala:"
    Write-Host "  winget search Microsoft.DotNet.SDK"
    exit 1
}

$dotnetVersion = (& dotnet --version 2>$null | Select-Object -First 1)
if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($dotnetVersion)) {
    Stop-Bootstrap "No pude resolver la versión del SDK. Revisá que .NET 11 esté instalado y que global.json sea válido."
}

$dotnetVersion = $dotnetVersion.Trim()
$majorText = ($dotnetVersion -split "\.")[0]
$major = 0
if (-not [int]::TryParse($majorText, [ref]$major) -or $major -lt 11) {
    Write-Host ""
    Write-Host "Se encontró .NET $dotnetVersion, pero la Factory requiere .NET 11." -ForegroundColor Red
    Write-Host "Instalá el SDK 11 desde https://dotnet.microsoft.com/download/dotnet/11.0"
    Write-Host "Después verificá con: dotnet --list-sdks"
    exit 1
}
Write-Ok "SDK .NET $dotnetVersion"

if (Get-Command git -ErrorAction SilentlyContinue) {
    Write-Ok "git disponible"
} else {
    Write-Warn "git no está disponible. La demo offline funciona, pero ship/review de ramas lo van a necesitar."
}

# --- 2. Directorios ----------------------------------------------------------

Write-Step "Preparando directorios de trabajo"

foreach ($relative in @("data", "docs/factory")) {
    $path = Join-Path $RepoRoot $relative
    if (Test-Path -LiteralPath $path) {
        Write-Ok "Ya existe $relative/"
    } else {
        New-Item -ItemType Directory -Path $path -Force | Out-Null
        Write-Ok "Creado $relative/"
    }
}

# --- 3. Restore y build ------------------------------------------------------

Write-Step "Restaurando paquetes (dotnet restore)"
& dotnet restore Factory.sln
if ($LASTEXITCODE -ne 0) {
    Stop-Bootstrap "dotnet restore falló. Revisá la salida anterior y la conectividad con NuGet."
}

Write-Step "Compilando en Release (dotnet build -c Release)"
& dotnet build Factory.sln -c Release --no-restore
if ($LASTEXITCODE -ne 0) {
    Stop-Bootstrap "La compilación falló. Corregí los errores y volvé a ejecutar el bootstrap."
}

# --- 4. Inicialización de la Factory ----------------------------------------

Write-Step "Inicializando la Factory (init)"
& dotnet run --project src/Factory.CLI -c Release --no-build -- init
if ($LASTEXITCODE -ne 0) {
    Stop-Bootstrap "factory init falló. Revisá data/ y factory.json antes de reintentar."
}
Write-Ok "Base local y configuración inicializadas"

Write-Step "Verificando la CLI (--help)"
& dotnet run --project src/Factory.CLI -c Release --no-build -- --help
if ($LASTEXITCODE -ne 0) {
    Stop-Bootstrap "factory --help falló. La CLI no quedó operativa."
}

# --- 5. Smoke opcional -------------------------------------------------------

if ($SkipSmoke) {
    Write-Step "Smoke omitido (-SkipSmoke)"
    Write-Warn "Corré 'dotnet run --project src/Factory.CLI -c Release --no-build -- demo --reset' cuando quieras validar el pipeline."
} else {
    Write-Step "Smoke offline: demo --reset"
    & dotnet run --project src/Factory.CLI -c Release --no-build -- demo --reset
    if ($LASTEXITCODE -ne 0) {
        Stop-Bootstrap "El smoke de demo falló. Revisá docs/factory/ y volvé a intentar."
    }
    Write-Ok "Demo offline completada sin claves"
}

# --- 6. Próximos pasos -------------------------------------------------------

Write-Host ""
Write-Host "Bootstrap completado." -ForegroundColor Green
Write-Host ""
Write-Host "Próximos pasos:"
Write-Host "  1. Definí el shim para usar la CLI como 'factory':"
Write-Host "       function factory { dotnet run --project src/Factory.CLI -c Release --no-build -- @args }"
Write-Host "  2. Corré la demo completa:"
Write-Host "       factory demo --reset"
Write-Host "       factory status"
Write-Host "  3. Leé docs/RUNBOOK.md para el flujo real y la operación."
Write-Host "  4. Para el flujo con APIs, exportá NVIDIA_API_KEY, ANTHROPIC_API_KEY y OPENAI_API_KEY."
Write-Host "     No las pegues en factory.json, prompts ni artefactos."
Write-Host "  5. Revisá policies/ y ejecutá 'opa test policies/ -v' si tenés OPA instalado."
Write-Host ""
Write-Host "No se requieren claves para la demo ni para el modo --offline." -ForegroundColor DarkGray
