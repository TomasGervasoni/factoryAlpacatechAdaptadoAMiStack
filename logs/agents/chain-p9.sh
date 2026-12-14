#!/bin/bash
# Cadena p9: una tarea por vez bajo guard; si build/test falla, frena. Commit local por tarea (sin push).
cd "$(dirname "$0")/../.." || exit 1
set -f
export NVIDIA_API_KEY="$NVIDIA_API_KEY_2"  # clave propia de la factory (la otra la usa el enlatado)
ST=logs/agents/chain-p9.status
declare -A ALLOW=(
 [p9c]="src/** tests/**" [p9n]="src/Factory.Dashboard/wwwroot/index.html" [p10a]="src/Factory.Dashboard/** tests/** docs/**"
 [p9d]="src/Factory.Dashboard/** tests/**" [p9e]="src/Factory.Dashboard/wwwroot/index.html" [p9f]="prompts/** docs/build/**"
 [p9g]="src/** tests/**" [p9h]="src/** tests/**" [p9m]="src/** tests/** docs/build/**" [p9i]="src/** tests/** docs/build/**"
 [p9j]="src/Factory.Dashboard/** tests/**" [p9k]="src/Factory.Dashboard/wwwroot/index.html" [p9l]="src/** tests/** docs/build/**")
for id in p9m p9i p9j p9k p9l; do
  echo "$id START $(date +%T)" >> $ST
  [ -n "$(git status --short)" ] && { echo "$id STOP arbol-sucio" >> $ST; exit 2; }
  if [ ! -f logs/agents/$id.txt ]; then
    n=$(grep -m1 -oE "Task [0-9]+ \($id\)" docs/superpowers/plans/2026-12-13-p9-diseno-plan.md | grep -oE "[0-9]+")
    cat > logs/agents/$id.txt <<P
Fase 9, tarea $id. Repo seniority-factory (.NET, xUnit). Implementá SOLO la "Task $n ($id)" del plan docs/superpowers/plans/2026-12-13-p9-diseno-plan.md (leé esa sección y la de Global Constraints; NO hagas otras tasks). Archivos permitidos: los de su bloque Files. NO explores de más. Si el archivo es grande (index.html) NO lo leas entero: usá grep y ediciones chicas. TDD: tests primero, verlos fallar, implementar.
Verificá: dotnet build Factory.sln --artifacts-path .artifacts/$id (0 errores) y dotnet test Factory.sln --artifacts-path .artifacts/$id (todo verde). NO hagas commit.
Al final imprimí: VEREDICTO: OK|FALLA, evidencia:, EXIT <código>.
P
  fi
  args=(); for g in ${ALLOW[$id]}; do args+=(--allow "$g"); done
  for intento in 1 2 3 4 5 6; do
  AGENT_TIMEOUT=3600 bash guards/run_agent.sh --task $id "${args[@]}" --base $(git rev-parse HEAD) -- opencode run -m nvidia/nvidia/nemotron-3-ultra-550b-a55b "$(cat logs/agents/$id.txt)" > logs/agents/$id.out 2>&1
  rc=$?
  # 429 de NVIDIA: si el árbol quedó limpio, esperar 10 min y repetir la tarea en vez de abortar la tanda
  if grep -qE "^.{0,12}Error: .*(429|Too Many Requests)" logs/agents/$id.out; then git checkout -- . ; git clean -fdq src tests docs prompts; echo "$id ESPERA-429 intento $intento $(date +%T)" >> $ST; sleep 600; continue; fi
  break
  done
  if grep -qE "^.{0,12}Error: .*(429|Too Many Requests)" logs/agents/$id.out; then echo "$id STOP 429-clave-NVIDIA" >> $ST; exit 3; fi
  [ $rc -ne 0 ] && { echo "$id STOP guard-exit-$rc" >> $ST; exit 4; }
  dotnet build Factory.sln --artifacts-path .artifacts/claude -v q > logs/agents/$id.build 2>&1 || { echo "$id STOP build-falla" >> $ST; exit 5; }
  dotnet test Factory.sln --artifacts-path .artifacts/claude --no-build -v q > logs/agents/$id.test 2>&1 || { echo "$id STOP tests-fallan" >> $ST; exit 6; }
  if [ "$id" = p9n ] || [ "$id" = p9e ] || [ "$id" = p9k ]; then
    sed -n '/<script>/,/<\/script>/p' src/Factory.Dashboard/wwwroot/index.html | sed '1d;$d' > .artifacts/panel.js && node --check .artifacts/panel.js || { echo "$id STOP js-invalido" >> $ST; exit 7; }
  fi
  git add -A ':!logs/agents/*.out' ':!logs/agents/*.build' ':!logs/agents/*.test' ':!logs/agents/chain-p9.status'
  git commit -q -m "$id: tarea de la fase 9 (Nemotron bajo guard, verificada con build y tests)

Co-Authored-By: Claude Sonnet 5.5 <noreply@anthropic.com>" && echo "$id OK $(date +%T)" >> $ST
done
echo "CADENA COMPLETA" >> $ST
