# policies/merge_gates.rego
#
# QUÉ HACE
#   Decide si una feature puede mergearse. Es deny-by-default y solo permite con
#   evidencia completa: 0 blockers, concerns abiertos en 0, verify passed, QA notes
#   presentes, rama feature/* y al menos 1 aprobación humana.
#
# INPUT (JSON)
#   {
#     "feature_id": "feat-001-pipeline-engine",
#     "branch": "feature/feat-001-pipeline-engine",
#     "review": {
#       "completed": true,
#       "blockers": 0,
#       "concerns_open": 0,
#       "concerns_accepted": 1,
#       "accepted_rationale": "F-03 aceptado: deuda de performance con ticket ENL-150"
#     },
#     "verify": {
#       "status": "passed",
#       "artifact": "docs/factory/feat-001-pipeline-engine/test-results.json"
#     },
#     "qa_notes": "docs/factory/feat-001-pipeline-engine/qa-notes.md",
#     "approvals": 1,
#     "evidence": [
#       "docs/factory/feat-001-pipeline-engine/review.json",
#       "docs/factory/feat-001-pipeline-engine/test-results.json",
#       "docs/factory/feat-001-pipeline-engine/qa-notes.md"
#     ]
#   }
#
# USO
#   opa eval -d policies/merge_gates.rego -i merge-input.json "data.factory.gates.allow"
#   opa eval -d policies/merge_gates.rego -i merge-input.json "data.factory.gates.deny"
#   opa eval -d policies/merge_gates.rego -i merge-input.json "data.factory.gates.decision"
#   opa test policies/merge_gates.rego -v
#
# NOTA: el gate embebido en la CLI es roadmap. En Sprint 0 esta policy se evalúa
# con OPA en CI o a mano; el reviewer humano aplica la misma lista.

package factory.gates

import rego.v1

default allow := false

required_evidence := {"review.json", "test-results.json", "qa-notes.md"}

feature_id := object.get(input, "feature_id", "")
branch := object.get(input, "branch", "")
qa_notes := object.get(input, "qa_notes", "")
approvals := object.get(input, "approvals", 0)
evidence := object.get(input, "evidence", [])

review := object.get(input, "review", {})
review_completed := object.get(review, "completed", false)
blockers := object.get(review, "blockers", 0)
concerns_open := object.get(review, "concerns_open", 0)
concerns_accepted := object.get(review, "concerns_accepted", 0)
accepted_rationale := object.get(review, "accepted_rationale", "")

verify := object.get(input, "verify", {})
verify_status := object.get(verify, "status", "")

feature_prefix := sprintf("docs/factory/%s/", [feature_id])

valid_input if {
	is_string(feature_id)
	feature_id != ""
	is_string(branch)
	is_string(qa_notes)
	is_number(approvals)
	is_number(blockers)
	is_number(concerns_open)
	is_number(concerns_accepted)
	is_boolean(review_completed)
	is_string(verify_status)
	is_array(evidence)
}

qa_notes_ok if {
	startswith(qa_notes, feature_prefix)
	endswith(qa_notes, "qa-notes.md")
}

accepted_rationale_ok if {
	is_string(accepted_rationale)
	accepted_rationale != ""
}

has_evidence(name) if {
	some path in evidence
	endswith(path, name)
}

missing_evidence contains name if {
	some name in required_evidence
	not has_evidence(name)
}

invalid_evidence if {
	some path in evidence
	not startswith(path, feature_prefix)
}

evidence_ok if {
	count(evidence) >= 3
	not invalid_evidence
}

# --- Denegaciones ------------------------------------------------------------

deny contains "input inválido: faltan campos o tipos incorrectos" if {
	not valid_input
}

deny contains msg if {
	blockers > 0
	msg := sprintf("merge bloqueado: %d blocker(s) sin resolver", [blockers])
}

deny contains "review incompleto: falta completar la fase review" if {
	not review_completed
}

deny contains msg if {
	concerns_open > 0
	msg := sprintf("merge bloqueado: %d concern(s) abiertos sin resolver ni aceptar", [concerns_open])
}

deny contains "concerns aceptados sin justificación registrada" if {
	concerns_accepted > 0
	not accepted_rationale_ok
}

deny contains msg if {
	verify_status != "passed"
	msg := sprintf("verify no pasó: status=%q", [verify_status])
}

deny contains "qa-notes ausente, vacío o fuera del feature" if {
	not qa_notes_ok
}

deny contains msg if {
	not startswith(branch, "feature/")
	msg := sprintf("la rama %q no cumple feature/*", [branch])
}

deny contains "la rama feature/ no identifica una feature" if {
	branch == "feature/"
}

deny contains msg if {
	approvals < 1
	msg := "falta al menos 1 aprobación humana"
}

deny contains msg if {
	some name in missing_evidence
	msg := sprintf("falta evidencia requerida: %s", [name])
}

deny contains msg if {
	some path in evidence
	not startswith(path, feature_prefix)
	msg := sprintf("evidencia fuera del feature: %s", [path])
}

# --- Permitido explícito -----------------------------------------------------

allow if {
	valid_input
	evidence_ok
	count(deny) == 0
}

decision := {
	"allow": allow,
	"violations": [violation | some violation in deny],
}

# --- Pruebas de humo (opa test) ---------------------------------------------

test_allow_with_full_evidence if {
	result := allow with input as {
		"feature_id": "feat-001-pipeline-engine",
		"branch": "feature/feat-001-pipeline-engine",
		"review": {
			"completed": true,
			"blockers": 0,
			"concerns_open": 0,
			"concerns_accepted": 1,
			"accepted_rationale": "F-03 aceptado con ticket de seguimiento",
		},
		"verify": {"status": "passed"},
		"qa_notes": "docs/factory/feat-001-pipeline-engine/qa-notes.md",
		"approvals": 1,
		"evidence": [
			"docs/factory/feat-001-pipeline-engine/review.json",
			"docs/factory/feat-001-pipeline-engine/test-results.json",
			"docs/factory/feat-001-pipeline-engine/qa-notes.md",
		],
	}
	result == true
}

test_blocker_denies if {
	result := allow with input as {
		"feature_id": "feat-001-pipeline-engine",
		"branch": "feature/feat-001-pipeline-engine",
		"review": {"completed": true, "blockers": 1, "concerns_open": 0, "concerns_accepted": 0},
		"verify": {"status": "passed"},
		"qa_notes": "docs/factory/feat-001-pipeline-engine/qa-notes.md",
		"approvals": 1,
		"evidence": [
			"docs/factory/feat-001-pipeline-engine/review.json",
			"docs/factory/feat-001-pipeline-engine/test-results.json",
			"docs/factory/feat-001-pipeline-engine/qa-notes.md",
		],
	}
	result == false
}

test_verify_failed_denies if {
	result := allow with input as {
		"feature_id": "feat-001-pipeline-engine",
		"branch": "feature/feat-001-pipeline-engine",
		"review": {"completed": true, "blockers": 0, "concerns_open": 0, "concerns_accepted": 0},
		"verify": {"status": "failed"},
		"qa_notes": "docs/factory/feat-001-pipeline-engine/qa-notes.md",
		"approvals": 1,
		"evidence": [
			"docs/factory/feat-001-pipeline-engine/review.json",
			"docs/factory/feat-001-pipeline-engine/test-results.json",
			"docs/factory/feat-001-pipeline-engine/qa-notes.md",
		],
	}
	result == false
}

test_missing_qa_denies if {
	result := allow with input as {
		"feature_id": "feat-001-pipeline-engine",
		"branch": "feature/feat-001-pipeline-engine",
		"review": {"completed": true, "blockers": 0, "concerns_open": 0, "concerns_accepted": 0},
		"verify": {"status": "passed"},
		"qa_notes": "",
		"approvals": 1,
		"evidence": [
			"docs/factory/feat-001-pipeline-engine/review.json",
			"docs/factory/feat-001-pipeline-engine/test-results.json",
		],
	}
	result == false
}

test_branch_main_denies if {
	result := allow with input as {
		"feature_id": "feat-001-pipeline-engine",
		"branch": "main",
		"review": {"completed": true, "blockers": 0, "concerns_open": 0, "concerns_accepted": 0},
		"verify": {"status": "passed"},
		"qa_notes": "docs/factory/feat-001-pipeline-engine/qa-notes.md",
		"approvals": 1,
		"evidence": [
			"docs/factory/feat-001-pipeline-engine/review.json",
			"docs/factory/feat-001-pipeline-engine/test-results.json",
			"docs/factory/feat-001-pipeline-engine/qa-notes.md",
		],
	}
	result == false
}
