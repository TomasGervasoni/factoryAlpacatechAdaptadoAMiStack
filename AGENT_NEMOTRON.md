# QUICK REFERENCE — NEMOTRON (Workstream A)

## 🎯 TU OWNERSHIP PRINCIPAL
| Componente | Archivos clave |
|---|---|
| **PipelineEngine + State Machine** | `src/Factory.Orchestration/PipelineEngine.cs`, `PhaseRunners/*` |
| **SqliteFactoryStore** | `src/Factory.Orchestration/Storage/SqliteFactoryStore.cs` |
| **Review Adversarial (6 reviewers + 3 skeptics)** | `src/Factory.Review/AdversarialReviewEngine.cs`, `prompts/review/*` |
| **ModelRouter + AgentRunner + PromptLoader** | `src/Factory.Agents/*` |
| **CLI Commands** | `src/Factory.CLI/*` |
| **Spec / Plan Phase Runners** | `SpecPhaseRunner.cs`, `PlanPhaseRunner.cs` |

## 📋 TUS TAREAS SPRINT 0 (Workstream A)
- [ ] **A1** PipelineEngine state machine + reanudación (AC-01, AC-03, AC-10)
- [ ] **A2** Spec + Plan phase runners offline-first (AC-04, AC-05)
- [ ] **A3** Review adversarial: 6 reviewers + dedup + skeptics (AC-06)
- [ ] **A4** ModelRouter + AgentRunner + PromptLoader (AC-02, AC-10)
- [ ] **A5** CLI commands + factory.json (AC-02)

## 🤝 ZONAS COMPARTIDAS (requiere ACK en COORDINATION.log)
| Archivo | Tu parte | Owner secundario |
|---|---|---|
| `Factory.Core/Models/Run.cs` | `Run`, `Phase`, `RunStatus`, `PhaseStatus` | DeepSeek |
| `Factory.Core/Models/Finding.cs` | `Finding`, `Severity`, `FindingCategory`, `AdversarialVerdict` | DeepSeek |
| `Factory.Core/Models/Review*.cs` | `ReviewReport`, `WorkItem`, `Worklist` | DeepSeek |
| `Factory.Core/Abstractions/IStateStore.cs` | ✅ Tuya | DeepSeek (lee) |
| `Factory.Core/Abstractions/IPolicyEngine.cs` | ✅ Tuya | DeepSeek (lee) |
| `ARCHITECTURE.md` | Secciones 1-12 | DeepSeek (13-20) |
| `RUNBOOK.md` | §1-6 (pipeline, review, verify) | DeepSeek (§7-12) |
| `factory.json` | Anunciar cambios | DeepSeek |

## 🔄 PUNTOS DE SINCRONIZACIÓN OBLIGATORIOS
1. **Después de A1+A2+A3 DONE** → `factory demo --reset` debe pasar (AC-10) con DeepSeek (B1)
2. **Review output** → DeepSeek consume `review-input.json`, `unified_findings.json` en Verify/Ship
3. **Learn input** → DeepSeek produce `test-results.json` + `gaps.json` → tú usas en Learn (patrones)

## 🚀 INICIO DE SESIÓN (copy-paste en terminal)
```powershell
cd C:\Users\tomas\Desktop\Portfolio\factory\seniority-factory
git pull --rebase
cat COORDINATION.log | tail -30
factory status
dotnet build Factory.sln -c Release
# Anunciar en COORDINATION.log: [DATE] NEMOTRON START <archivos> <notas>
```

## ⚡ COMANDOS ÚTILES
```powershell
# Demo offline (valida AC-10)
factory demo --reset

# Ver estado
factory status

# Log de coordinación
echo "[$(Get-Date -Format 'yyyy-MM-dd HH:mm')] NEMOTRON START <archivos> <notas>" >> COORDINATION.log

# Tests por componente
dotnet test tests/Factory.Core.Tests --filter "FullyQualifiedName~PipelineEngineTests"
dotnet test tests/Factory.Review.Tests --filter "FullyQualifiedName~AdversarialReviewTests"
dotnet test tests/Factory.Core.Tests --filter "FullyQualifiedName~SpecPhaseTests|PlanPhaseTests"
```

## 🚫 NO TOCAR (son de DeepSeek)
- `src/Factory.Verify/*` (VerifyPhaseRunner)
- `src/Factory.Ship/*` (ShipPhaseRunner, Git ops)
- `src/Factory.Learn/*` (LearnPhaseRunner)
- `src/Factory.Integrations/*` (GitHub/Linear contracts)
- `src/Factory.Git/*` (Git operations)
- `tests/Factory.Verify.Tests/*`

## 📝 TU LOG PERSONAL (opcional)
Mantené `NEMOTRON_NOTES.md` local para decisiones de diseño, TODOs, blockers. No commitear.