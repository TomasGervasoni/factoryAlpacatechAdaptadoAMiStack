# panel-cerrar.ps1 - Cierra el panel Seniority Factory
# Compatible con PowerShell 5.1

$root = Split-Path $PSScriptRoot -Parent
$pidFile = "$root\.artifacts\panel\panel.pid"

if (-not (Test-Path $pidFile)) {
    Write-Host "El panel no estaba abierto"
    exit 0
}

$panelPid = Get-Content $pidFile -ErrorAction SilentlyContinue
if (-not $panelPid -or $panelPid -eq "") {
    Write-Host "El panel no estaba abierto (PID vacío)"
    Remove-Item $pidFile -Force -ErrorAction SilentlyContinue
    exit 0
}

try {
    $proceso = Get-Process -Id $panelPid -ErrorAction Stop
}
catch {
    Write-Host "El proceso $panelPid ya no existe"
    Remove-Item $pidFile -Force -ErrorAction SilentlyContinue
    exit 0
}

function Obtener-HijosDotnet {
    param([int]$PadreId)
    $hijos = @()
    try {
        $procesos = Get-CimInstance Win32_Process -Filter "ParentProcessId=$PadreId" -ErrorAction SilentlyContinue
        foreach ($p in $procesos) {
            if ($p.Name -like "*dotnet*") {
                $hijos += $p.ProcessId
                $hijos += Obtener-HijosDotnet $p.ProcessId
            }
        }
    }
    catch { }
    return $hijos
}

$hijos = Obtener-HijosDotnet $panelPid
$todosPids = @($panelPid) + $hijos

foreach ($id in $todosPids) {
    try {
        Stop-Process -Id $id -Force -ErrorAction SilentlyContinue
    }
    catch { }
}

Start-Sleep -Milliseconds 500

$queda = $false
foreach ($id in $todosPids) {
    if (Get-Process -Id $id -ErrorAction SilentlyContinue) {
        $queda = $true
    }
}

if ($queda) {
    foreach ($id in $todosPids) {
        try {
            Stop-Process -Id $id -Force -ErrorAction SilentlyContinue
        }
        catch { }
    }
}

Remove-Item $pidFile -Force -ErrorAction SilentlyContinue
Write-Host "Panel cerrado correctamente"
exit 0