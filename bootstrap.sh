#!/usr/bin/env bash
#
# Bootstrap idempotente de Seniority Factory en Linux/macOS.
# Verifica .NET 11, restaura y compila, crea data/ y docs/factory, inicializa la
# CLI y corre un smoke offline. No instala software ni requiere claves de APIs.
#
# Uso:
#   ./bootstrap.sh
#   ./bootstrap.sh --skip-smoke
#
set -euo pipefail

SCRIPT_DIR="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
cd "$SCRIPT_DIR"

SKIP_SMOKE=0

for arg in "$@"; do
    case "$arg" in
        --skip-smoke)
            SKIP_SMOKE=1
            ;;
        -h|--help)
            sed -n '2,10p' "${BASH_SOURCE[0]}" | sed 's/^# \{0,1\}//'
            exit 0
            ;;
        *)
            echo "Opción desconocida: $arg" >&2
            echo "Usá --skip-smoke o --help." >&2
            exit 2
            ;;
    esac
done

if [ -t 1 ]; then
    C_RESET=$'\033[0m'
    C_CYAN=$'\033[36m'
    C_GREEN=$'\033[32m'
    C_YELLOW=$'\033[33m'
    C_RED=$'\033[31m'
    C_DIM=$'\033[2m'
else
    C_RESET=""
    C_CYAN=""
    C_GREEN=""
    C_YELLOW=""
    C_RED=""
    C_DIM=""
fi

step() { printf '%s==> %s%s\n' "$C_CYAN" "$*" "$C_RESET"; }
ok()   { printf '    %s%s%s\n' "$C_GREEN" "$*" "$C_RESET"; }
warn() { printf '    %sAVISO: %s%s\n' "$C_YELLOW" "$*" "$C_RESET" >&2; }
fail() {
    printf '\n%sERROR:%s %s\n' "$C_RED" "$C_RESET" "$*" >&2
    exit 1
}

printf '\nSeniority Factory — bootstrap (Linux/macOS)\n'
printf 'Repo: %s\n\n' "$SCRIPT_DIR"

# --- 1. Requisitos -----------------------------------------------------------

step "Verificando requisitos"

OS_NAME="$(uname -s 2>/dev/null || echo desconocido)"
case "$OS_NAME" in
    Linux|Darwin)
        ok "Sistema operativo: $OS_NAME"
        ;;
    MINGW*|MSYS*|CYGWIN*)
        warn "Parece Windows (Git Bash/MSYS). Usá bootstrap.ps1 para el flujo soportado."
        ;;
    *)
        warn "Sistema operativo no reconocido: $OS_NAME. El bootstrap puede fallar."
        ;;
esac

[ -f "Factory.sln" ] || fail "No encuentro Factory.sln. Ejecutá el script desde la raíz del repo."
[ -f "global.json" ] || warn "No encuentro global.json; la versión del SDK no estará fijada por el repo."

if ! command -v dotnet >/dev/null 2>&1; then
    cat >&2 <<'EOF'

No se encontró el comando 'dotnet'.
Instalá el SDK de .NET 11 desde:
  https://dotnet.microsoft.com/download/dotnet/11.0
Después volvé a abrir la terminal y verificá con:
  dotnet --list-sdks

EOF
    exit 1
fi

if ! DOTNET_VERSION="$(dotnet --version 2>/dev/null)"; then
    fail "No pude resolver la versión del SDK. Revisá que .NET 11 esté instalado y que global.json sea válido."
fi

DOTNET_VERSION="${DOTNET_VERSION%%$'\r'*}"
DOTNET_VERSION="$(printf '%s' "$DOTNET_VERSION" | head -n 1)"
DOTNET_MAJOR="${DOTNET_VERSION%%.*}"

case "$DOTNET_MAJOR" in
    ''|*[!0-9]*)
        fail "Versión de .NET inesperada: '$DOTNET_VERSION'."
        ;;
esac

if [ "$DOTNET_MAJOR" -lt 11 ]; then
    cat >&2 <<EOF

Se encontró .NET $DOTNET_VERSION, pero la Factory requiere .NET 11.
Instalá el SDK 11 desde:
  https://dotnet.microsoft.com/download/dotnet/11.0
Después verificá con:
  dotnet --list-sdks

EOF
    exit 1
fi
ok "SDK .NET $DOTNET_VERSION"

if command -v git >/dev/null 2>&1; then
    ok "git disponible"
else
    warn "git no está disponible. La demo offline funciona, pero ship/review de ramas lo van a necesitar."
fi

# --- 2. Directorios ----------------------------------------------------------

step "Preparando directorios de trabajo"

if [ -d "data" ]; then
    ok "Ya existe data/"
else
    mkdir -p data
    ok "Creado data/"
fi

if [ -d "docs/factory" ]; then
    ok "Ya existe docs/factory/"
else
    mkdir -p docs/factory
    ok "Creado docs/factory/"
fi

# --- 3. Restore y build ------------------------------------------------------

step "Restaurando paquetes (dotnet restore)"
if ! dotnet restore Factory.sln; then
    fail "dotnet restore falló. Revisá la salida anterior y la conectividad con NuGet."
fi

step "Compilando en Release (dotnet build -c Release)"
if ! dotnet build Factory.sln -c Release --no-restore; then
    fail "La compilación falló. Corregí los errores y volvé a ejecutar el bootstrap."
fi

# --- 4. Inicialización de la Factory ----------------------------------------

step "Inicializando la Factory (init)"
if ! dotnet run --project src/Factory.CLI -c Release --no-build -- init; then
    fail "factory init falló. Revisá data/ y factory.json antes de reintentar."
fi
ok "Base local y configuración inicializadas"

step "Verificando la CLI (--help)"
if ! dotnet run --project src/Factory.CLI -c Release --no-build -- --help; then
    fail "factory --help falló. La CLI no quedó operativa."
fi

# --- 5. Smoke opcional -------------------------------------------------------

if [ "$SKIP_SMOKE" -eq 1 ]; then
    step "Smoke omitido (--skip-smoke)"
    warn "Corré 'dotnet run --project src/Factory.CLI -c Release --no-build -- demo --reset' cuando quieras validar el pipeline."
else
    step "Smoke offline: demo --reset"
    if ! dotnet run --project src/Factory.CLI -c Release --no-build -- demo --reset; then
        fail "El smoke de demo falló. Revisá docs/factory/ y volvé a intentar."
    fi
    ok "Demo offline completada sin claves"
fi

# --- 6. Próximos pasos -------------------------------------------------------

printf '\n%sBootstrap completado.%s\n\n' "$C_GREEN" "$C_RESET"
cat <<'EOF'
Próximos pasos:
  1. Definí el shim para usar la CLI como 'factory':
       factory() { dotnet run --project src/Factory.CLI -c Release --no-build -- "$@"; }
  2. Corré la demo completa:
       factory demo --reset
       factory status
  3. Leé docs/RUNBOOK.md para el flujo real y la operación.
  4. Para el flujo con APIs, exportá NVIDIA_API_KEY, ANTHROPIC_API_KEY y OPENAI_API_KEY.
     No las pegues en factory.json, prompts ni artefactos.
  5. Revisá policies/ y ejecutá 'opa test policies/ -v' si tenés OPA instalado.

EOF

printf '%sNo se requieren claves para la demo ni para el modo --offline.%s\n' "$C_DIM" "$C_RESET"
