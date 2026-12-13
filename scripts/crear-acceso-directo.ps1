# crear-acceso-directo.ps1 - Crea accesos directos en el escritorio
# Compatible con PowerShell 5.1

$root = Split-Path $PSScriptRoot -Parent
$escritorio = [Environment]::GetFolderPath("Desktop")
$shell = New-Object -ComObject WScript.Shell

$psPath = "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe"
$panelScript = Join-Path $root "scripts\panel.ps1"
$cerrarScript = Join-Path $root "scripts\panel-cerrar.ps1"

$argsPanel = "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File `"$panelScript`""
$accesoPanel = $shell.CreateShortcut("$escritorio\Factory - Panel.lnk")
$accesoPanel.TargetPath = $psPath
$accesoPanel.Arguments = $argsPanel
$accesoPanel.WorkingDirectory = $root
$accesoPanel.IconLocation = "$env:SystemRoot\System32\shell32.dll,13"
$accesoPanel.Description = "Abre el panel de Seniority Factory"
$accesoPanel.Save()

$argsCerrar = "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File `"$cerrarScript`""
$accesoCerrar = $shell.CreateShortcut("$escritorio\Factory - Cerrar panel.lnk")
$accesoCerrar.TargetPath = $psPath
$accesoCerrar.Arguments = $argsCerrar
$accesoCerrar.WorkingDirectory = $root
$accesoCerrar.IconLocation = "$env:SystemRoot\System32\shell32.dll,27"
$accesoCerrar.Description = "Cierra el panel de Seniority Factory"
$accesoCerrar.Save()

Write-Host "Creado: $escritorio\Factory - Panel.lnk"
Write-Host "Creado: $escritorio\Factory - Cerrar panel.lnk"
exit 0