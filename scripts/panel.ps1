# panel.ps1 - Lanzador del panel Seniority Factory
# Compatible con PowerShell 5.1

$root = Split-Path $PSScriptRoot -Parent

function Mostrar-Mensaje {
    param([string]$Titulo, [string]$Mensaje)
    Add-Type -AssemblyName System.Windows.Forms
    [System.Windows.Forms.MessageBox]::Show($Mensaje, $Titulo, 'OK', 'Error') | Out-Null
}

$urlApi = "http://127.0.0.1:5080/api/tickets"
$urlPanel = "http://127.0.0.1:5080"

try {
    $respuesta = Invoke-WebRequest -Uri $urlApi -UseBasicParsing -TimeoutSec 2 -ErrorAction Stop
    if ($respuesta.StatusCode -eq 200) {
        Start-Process $urlPanel
        exit 0
    }
}
catch {
    # El panel no responde, continuar con el arranque
}

$proyecto = "$root\src\Factory.Dashboard"
$artifacts = "$root\.artifacts\panel"

if (-not (Test-Path $proyecto)) {
    Mostrar-Mensaje "Error" "No se encontró el proyecto en: $proyecto"
    exit 1
}

$buildResult = dotnet build "$proyecto" -c Release --artifacts-path "$artifacts" -v q
$lastExitCode = $LASTEXITCODE
if ($lastExitCode -ne 0) {
    Mostrar-Mensaje "Error de compilación" "Falló dotnet build:`n$buildResult"
    exit 1
}

$pidFile = "$artifacts\panel.pid"
$arguments = "run", "--project", "$proyecto", "-c", "Release", "--artifacts-path", "$artifacts", "--no-build"
$process = Start-Process dotnet -ArgumentList $arguments -WorkingDirectory $root -WindowStyle Hidden -PassThru

if (-not $process) {
    Mostrar-Mensaje "Error" "No se pudo iniciar el proceso dotnet"
    exit 1
}

$process.Id | Out-File -FilePath $pidFile -Encoding UTF8

$timeout = 60
$inicio = Get-Date
$listo = $false

while (((Get-Date) - $inicio).TotalSeconds -lt $timeout) {
    try {
        $respuesta = Invoke-WebRequest -Uri $urlApi -UseBasicParsing -TimeoutSec 2 -ErrorAction Stop
        if ($respuesta.StatusCode -eq 200) {
            $listo = $true
            break
        }
    }
    catch {
        # Esperar y reintentar
    }
    Start-Sleep -Seconds 1
}

if (-not $listo) {
    Mostrar-Mensaje "Error" "El panel no arrancó en 60 segundos"
    exit 1
}

Start-Process $urlPanel
exit 0