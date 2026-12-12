# Acceptance Criteria Audit — SPEC 001 Pipeline Engine

| AC | Status | Evidence | What is Missing |
|----|--------|----------|-----------------|
| **AC-01** | **PARTIAL** | Solution builds core projects; `dotnet build Factory.sln -c Release` fails on `Factory.CLI` (CS0234, CS0246) | `Factory.CLI` doesn't compile: missing `Factory.CLI.Commands` namespace, `Factory.Agents` namespace, and `IPolicyEngine`/`PolicyDecision` imports |
| **AC-02** | **MISSING** | Commands registered in `Program.cs:78-89` but no implementations exist | All 11 command classes (`InitCommand`, `SpecCommand`, `PlanCommand`, `BuildCommand`, `ReviewCommand`, `VerifyCommand`, `ShipCommand`, `LearnCommand`, `RunCommand`, `StatusCommand`, `ResumeCommand`, `DemoCommand`) are **not implemented**; `--help` cannot run |
| **AC-03** | **MISSING** | `SqliteStateStore.InitializeDatabase()` uses `CREATE TABLE IF NOT EXISTS` (line 26-43) | No `InitCommand` implementation; no test class `InitCommandTests` exists; idempotent directory creation (`data/`, `docs/factory/`, `factory.json`) not implemented |
| **AC-04** | **MISSING** | `SpecPhaseRunner` exists (lines 24-74) but depends on `IAgent` | `IAgent` implementations missing (`Factory.Agents` has **zero source files**); no `SpecCommand`; no `SpecPhaseTests` test class; `--offline` mode not wired |
| **AC-05** | **MISSING** | `PlanPhaseRunner` exists (lines 24-86) but depends on `IAgent` | Same as AC-04: no agent implementations, no `PlanCommand`, no `PlanPhaseTests` |
| **AC-06** | **OK** | `ReviewReconcilerTests.cs` covers deduplication (line 9-25), severity (line 43-53), 3 skeptics + tie-breaker (line 55-68), worklist (line 71-86); `OfflineReview` implements 3 skeptics (lines 21-26) | None — core logic implemented and tested |
| **AC-07** | **PARTIAL** | `VerifyPhaseRunner` executes scripts with timeout (lines 101-146), writes `results` + `gaps` (lines 80-85) | No `VerifyRunnerTests` class; no test covering pass/fail/timeout scenarios; artifacts not saved as `test-results.json`/`gaps.json` files (only in memory) |
| **AC-08** | **PARTIAL** | `ShipPhaseRunner` generates PR body + QA notes (lines 93-191); `LearnPhaseRunner` generates patterns + regression tests (lines 110-260) | Both require API keys (ModelRouter, GitHub, Linear); no offline implementation; no `ShipLearnOfflineTests`; `ShipCommand`/`LearnCommand` missing |
| **AC-09** | **OK** | `policies/merge_gates.rego` has 5 tests (lines 185-272) with `default allow := false`; `BuiltInPolicyEngine` mirrors deny-by-default (lines 31-35, 52-62) | None — policies valid and deny-by-default |
| **AC-10** | **MISSING** | No `DemoCommand` registered or implemented; no `--reset` or `--offline` flag handling in CLI | Entire demo command missing; pipeline cannot run end-to-end offline |

## Summary
- **OK**: 2/10 (AC-06, AC-09)
- **PARTIAL**: 3/10 (AC-01, AC-07, AC-08)  
- **MISSING**: 5/10 (AC-02, AC-03, AC-04, AC-05, AC-10)

## Root Causes
1. **Factory.Agents project is empty** — no `SpecAgent`, `PlanAgent`, `BuildAgent`, `ReviewAgent`, `VerifyAgent`, `ShipAgent`, `LearnAgent` implementations
2. **All CLI commands missing** — registered in `Program.cs` but classes don't exist
3. **Test classes referenced in spec don't exist** — `InitCommandTests`, `SpecPhaseTests`, `PlanPhaseTests`, `AdversarialReviewTests`, `VerifyRunnerTests`, `ShipLearnOfflineTests`
4. **CLI doesn't compile** — missing imports, missing command assemblies
5. **No offline/demo wiring** — `--offline` flag not implemented; `demo --reset` command absent