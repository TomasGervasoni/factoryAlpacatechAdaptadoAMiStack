# LOG de tareas de agentes

Convención: tarea `p<fase><letra>` → prompt `logs/agents/pXy.txt`, salida `logs/agents/pXy.out`, resumen acá.
Fases 1–6 (anteriores a la convención): ver PROGRESO.md (19/19 ✅).

# Fase 7a
p7a (fase 7, tarea a) — CI: actions a Node 24 + demo offline exit 0 en Linux. Agente: nemotron. (Lanzada como w7; log en docs/build/w7-ci-polish.out.)
Estado: 🔄

# Fase 7a
(ya arriba) ❌ timeout 124 sin cambios.

# Fase 7b
p7b (fase 7, tarea b) — reintento de p7a: actions a la última mayor (solo factory.yml). nemotron ⚡. 🔄

# Fase 7c
p7c (fase 7, tarea c) — reintento de p7a: demo offline exit 0 en Linux (solo src/tests). nemotron ⚡. 🔄

# Fase 8a
p8a (fase 8, tarea a) — Panel local en 127.0.0.1:5080 para meter tickets y ver el avance de cada fase. nemotron. 🔄

# Fase 9a
p9a (fase 9, tarea a) — Controles en Python (guards/) que frenan agentes fuera de su tarea. nemotron ⚡ paralelo con p8a (carpetas distintas). 🔄

# Fase 8a
❌ timeout 124 sin cambios.
# Fase 8e
p8e — reintento de p8a, backend del panel. codex ⚡. 🔄
# Fase 8f
p8f — reintento de p8a, página con diseño Stitch. nemotron ⚡. 🔄

# Fase 8e
☑️ backend escrito por codex (compila) — codex quedó sin cuota hasta 2027-01-11.
# Fase 8f
☑️ index.html con diseño Stitch.
# Fase 8b
p8b — verify del panel (puede arreglar src/Factory.Dashboard). nemotron. 🔄

# Fase 9a
❌ timeout 124 sin archivos.
# Fase 9d
p9d — reintento de p9a: script de controles (sin tests). gemini (solo edición). 🔄

# Fase 9d
❌ gemini no corre: carpeta no confiable (trust).
# Fase 9e
p9e — reintento de p9d: script de controles. nemotron. 🔄

# Fase 9e
☑️ guards/check_agent_changes.py + run_agent.sh.
# Fase 9c
p9c — tests de los controles. nemotron. 🔄

# Fase 8b / 9c
⏸️ cortadas por falta de memoria de la PC (2026-12-13), sin veredicto.

# Fase 9f
p9f — reintento de p9c (cortada por memoria): tests de los controles. nemotron. 🔄

# Fase 9f
✅ 30 tests de controles OK (verificado por Claude), commit.
# Fase 8g
p8g — carpeta externa (--repo). nemotron bajo guards. 🔄

# Fase 8g
❌ cortada a los 300 s por bug del envoltorio (arreglado y probado).
# Fase 8i
p8i — reintento de p8g: --repo carpeta externa. nemotron bajo guards. 🔄

# Fase 8i
❌ timeout 2400 sin cambios (control OK).
# Fase 8l
p8l — reintento de p8i: carpeta externa. gemini bajo guards. ⏳

# Fase 8l
❌ Gemini sin cuota (429, límite diario free tier 20). Guard arreglado: agente fallido => FALLA exit 2.
# Fase 8l1
p8l1 — --repo parte 1 (RepoContext, Program, Verify). nemotron bajo guards. 🔄

# Fase 8l1
✅ --repo global, Git/artefactos (docs/factory/<id>)/Verify en carpeta del proyecto. build 0 err, 67 tests OK (verificado por Claude). 8cdcbcf
# Fase 8l2
p8l2 — RepoPath en Run/SQLite, resume/status, Verify/Demo, error amable. nemotron bajo guards. 🔄

# Fase 8l2
✅ RepoPath en Run/SQLite (+migración), resume avisa si la carpeta difiere, status la muestra, error amable. build 0 err, 67 tests OK (verificado por Claude).
# Fase 8l3
p8l3 — builder solo escribe dentro de la carpeta del proyecto + tests. nemotron bajo guards. 🔄

# Fase 8l3
✅ builder rechaza archivos fuera de la carpeta del proyecto (RepoContext.Contains) + 4 tests. build 0 err, 71 tests OK (verificado por Claude).
# Fase 8h1
p8h1 — panel backend: carpeta por ticket (provider por ticket, de a uno). nemotron bajo guards. 🔄

# Fase 8h1
✅ panel: carpeta por ticket (400 si no existe), artefactos en <proyecto>/docs/factory, ticket offline 7/7 fases OK (smoke por Claude). Arreglo Claude: BuildCommand escapaba mal el texto (Spectre markup) => Build fallaba.
# Fase 8h2
p8h2 — panel pantalla: campo Carpeta del proyecto. nemotron bajo guards. 🔄

# Fase 8h2
✅ campo Carpeta del proyecto en el panel (recuerda la última, error 400 en el modal, 📁 en encabezado y lista). Nemotron timeout 1800 sin cambios → hecho por Claude; JS OK (node --check), build OK.
# Fase 8c
p8c — ícono: lanzador + acceso directo. nemotron bajo guards. 🔄

# Fase 8c
✅ ícono: scripts/panel.ps1, panel-cerrar.ps1, crear-acceso-directo.ps1; accesos en el escritorio abren/cierran el panel (probado por Claude). Bugs de Nemotron arreglados por Claude ($root, $pid).
