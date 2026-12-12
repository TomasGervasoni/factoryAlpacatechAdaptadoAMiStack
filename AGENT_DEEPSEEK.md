# QUICK REFERENCE — DEEPSEEK (Workstream B)

## 🎯 TU OWNERSHIP PRINCIPAL
| Componente | Archivos clave |
|---|---|
| **VerifyPhaseRunner** | `src/Factory.Verify/VerifyPhaseRunner.cs` |
| **ShipPhaseRunner** | `src/Factory.Ship/ShipPhaseRunner.cs` |
| **LearnPhaseRunner** | `src/Factory.Learn/LearnPhaseRunner.cs` |
| **Git Operations** | `src/Factory.Git/*` |
| **Integrations (Contracts)** | `src/Factory.Integrations/*` |

## 📋 TUS TAREAS SPRINT 0 (Workstream B)
- [ ] **B1** VerifyPhaseRunner: ejecución criteria.json con timeout (AC-07)
- [ ] **B2** ShipPhaseRunner: PR body + QA notes + Git ops (AC-08)
- [ ] **B3** LearnPhaseRunner: patterns + regression + AGENTS.md proposals (AC-08)
- [ ] **B4** Integrations contracts (GitHub/Linear) — preparar para roadmap
- [ ] **B5** Tests Verify/Ship/Learn + CI pipeline (AC-07, AC-08, AC-09)

## 🤝 ZONAS COMPARTIDAS (requiere ACK en COORDINATION.log)
| Archivo | Tu parte | Owner principal |
|---|---|---|
| `Factory.Core/Models/Verify.cs` | ✅ Tuya | Nemotron (lee) |
| `Factory.Core/Models/Ship.cs` | ✅ Tuya | Nemotron (lee) |
| `Factory.Core/Models/Learn.cs` | ✅ Tuya | Nemotron (lee) |
| `Factory.Core/Models/Plan.cs` | ✅ Tuya | Nemotron (lee) |
| `Factory.Core/Models/Spec.cs` | ✅ Tuya | Nemotron (lee) |
| `Factory.Core/Abstractions/IProcessRunner.cs` | ✅ Tuya | Nemotron (lee) |
| `Factory.Core/Abstractions/IClock.cs` | ✅ Tuya | Nemotron (lee) |
| `ARCHITECTURE.md` | Secciones 13-20 | Nemotron (1-12) |
| `RUNBOOK.md` | §7-12 (ship, learn, operación, CI) | Nemotron (§1-6) |
| `factory.json` | Anunciar cambios | Nemotron |

## 🔄 PUNTOS DE SINCRONIZACIÓN OBLIGATORIOS
1. **Después de B1 DONE** → `factory demo --reset` debe pasar (AC-10) con Nemotron (A1+A2+A3)
2. **Verify output** → Nemotron consume `test-results.json` + `gaps.json` en Learn (patrones)
3. **Review input** → Nemotron produce `review-input.json`, `unified_findings.json` → tú consumes en Verify/Ship

## 🚀 INICIO DE SESIÓN (copy-paste en terminal)
```powershell
cd C:\Users\tomas\Desktop\Portfolio\factory\seniority-factory
git pull --rebase
cat COORDINATION.log | tail -30
factory status
dotnet build Factory.sln -c Release
# Anunciar en COORDINATION.log: [DATE] DEEPSEEK START <archivos> <notas>
```

## ⚡ COMANDOS ÚTILES
```powershell
# Demo offline (valida AC-10)
factory demo --reset

# Ver estado
factory status

# Log de coordinación
echo "[$(Get-Date -Format 'yyyy-MM-dd HH:mm')] DEEPSEEK START <archivos> <notas>" >> COORDINATION.log

# Tests por componente
dotnet test tests/Factory.Verify.Tests --filter "FullyQualifiedName~VerifyRunnerTests"
dotnet test tests/Factory.Core.Tests --filter "FullyQualifiedName~ShipLearnOfflineTests"
dotnet test tests/Factory.Core.Tests --filter "FullyQualifiedName~VerifyRunnerTests"
```

## 🚫 NO TOCAR (son de Nemotron)
- `src/Factory.Orchestration/*` (PipelineEngine, PhaseRunners, SqliteFactoryStore)
- `src/Factory.Review/*` (AdversarialReviewEngine, reviewers, skeptics)
- `src/Factory.Agents/*` (ModelRouter, AgentRunner, PromptLoader)
- `src/Factory.CLI/*` (CLI commands)
- `src/Factory.Core/Services/ModelRouter.cs` (parte de Agents)
- `prompts/review/*` (6 reviewers + 3 skeptics prompts)
- `tests/Factory.Review.Tests/*`

## 📝 TU LOG PERSONAL (opcional)
Mantené `DEEPSEEK_NOTES.md` local para decisiones de diseño, TODOs, blockers. No commitear.