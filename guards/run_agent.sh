#!/bin/bash
# Wrapper to run agent command with timeout and validate changes afterwards.

set -uo pipefail  # sin -e: el control debe correr aunque el agente falle o se corte

usage() {
    echo "Uso: $0 --task <id> --allow <glob> [--allow ...] --base <sha> -- <comando del agente>"
    exit 1
}

TASK=""
ALLOWS=()
BASE=""
AGENT_CMD=()

# Parse arguments
while [[ $# -gt 0 ]]; do
    case $1 in
        --task)
            TASK="$2"
            shift 2
            ;;
        --allow)
            ALLOWS+=("$2")
            shift 2
            ;;
        --base)
            BASE="$2"
            shift 2
            ;;
        --)
            shift
            AGENT_CMD=("$@")
            break
            ;;
        *)
            echo "Argumento desconocido: $1"
            usage
            ;;
    esac
done

if [[ -z "$TASK" ]]; then
    echo "ERROR: --task es requerido"
    usage
fi

if [[ ${#ALLOWS[@]} -eq 0 ]]; then
    echo "ERROR: Al menos un --allow es requerido"
    usage
fi

if [[ -z "$BASE" ]]; then
    echo "ERROR: --base es requerido"
    usage
fi

if [[ ${#AGENT_CMD[@]} -eq 0 ]]; then
    echo "ERROR: Comando del agente requerido después de --"
    usage
fi

# Save HEAD before running agent
HEAD_BEFORE=$(git rev-parse HEAD)
echo "HEAD guardado: $HEAD_BEFORE"

# Timeout configurable con AGENT_TIMEOUT (segundos, por defecto 1800)
TIMEOUT_SECONDS="${AGENT_TIMEOUT:-1800}"
echo "Ejecutando agente con timeout ${TIMEOUT_SECONDS}s: ${AGENT_CMD[*]}"
AGENT_EXIT=0
timeout "$TIMEOUT_SECONDS" "${AGENT_CMD[@]}" || AGENT_EXIT=$?

if [[ $AGENT_EXIT -eq 124 ]]; then
    echo "============================================"
    echo "  AGENT TIMEOUT (${TIMEOUT_SECONDS}s)"
    echo "============================================"
    AGENT_RESULT="timeout"
elif [[ $AGENT_EXIT -ne 0 ]]; then
    echo "============================================"
    echo "  AGENT FALLÓ (exit $AGENT_EXIT)"
    echo "============================================"
    AGENT_RESULT="failed"
else
    AGENT_RESULT="ok"
fi

# Run guard check
echo "Ejecutando validación de cambios..."
ALLOW_ARGS=()
for a in "${ALLOWS[@]}"; do
    ALLOW_ARGS+=(--allow "$a")
done
PY=python; command -v python >/dev/null 2>&1 || PY=python3
GUARD_EXIT=0
"$PY" guards/check_agent_changes.py --task "$TASK" "${ALLOW_ARGS[@]}" --base "$BASE" || GUARD_EXIT=$?

# Final verdict
echo ""
echo "============================================"
if [[ $GUARD_EXIT -eq 0 && $AGENT_RESULT != "ok" ]]; then
    echo "  VEREDICTO: FALLA (el agente no terminó bien)"
    echo "  Evidencia: agent=$AGENT_RESULT, guard=passed"
    echo "============================================"
    echo "VEREDICTO: FALLA, evidencia: (agent=$AGENT_RESULT, guard=passed), EXIT 2"
    exit 2
elif [[ $GUARD_EXIT -eq 0 ]]; then
    echo "  VEREDICTO: OK"
    echo "  Evidencia: agent=$AGENT_RESULT, guard=passed"
    echo "============================================"
    echo "VEREDICTO: OK, evidencia: (agent=$AGENT_RESULT, guard=passed), EXIT 0"
    exit 0
else
    echo "  GUARD FALLA"
    echo "  VEREDICTO: FALLA"
    echo "  Evidencia: agent=$AGENT_RESULT, guard=failed"
    echo "============================================"
    echo "VEREDICTO: FALLA, evidencia: (agent=$AGENT_RESULT, guard=failed), EXIT 1"
    exit 1
fi